using System.Threading.Channels;
using Youling.Contracts.Capabilities;
using Youling.Sense.Capture;

namespace Youling.Sense.Capabilities;

/// <summary>
/// Sense 本地能力边界。只有收到有效短时租约才启动采集句柄；
/// 撤销、租约过期或宿主停止续约都会先关闭句柄，再报告实际状态。
/// </summary>
public sealed class CapabilityLeaseCoordinator : IAsyncDisposable
{
    private readonly object _sync = new();
    private readonly SemaphoreSlim _mutationGate = new(1, 1);
    private readonly Dictionary<CapabilityKind, ICaptureAdapter> _adapters;
    private readonly Dictionary<CapabilityKind, ActiveLease> _activeLeases = [];
    private readonly Dictionary<CapabilityKind, CapabilitySnapshot> _lastSnapshots = [];
    private readonly HashSet<Guid> _retiredLeaseIds = [];
    private readonly Channel<CapabilityStateChanged> _stateChanges =
        Channel.CreateBounded<CapabilityStateChanged>(
            new BoundedChannelOptions(64)
            {
                SingleReader = false,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.DropOldest
            });
    private readonly ISenseClock _clock;
    private readonly TimeSpan _maximumLeaseDuration;
    private long _stateSequence;
    private long _forwardedProbeCount;
    private bool _initialized;
    private bool _emergencyStopped;
    private int _disposed;

    public CapabilityLeaseCoordinator(
        IEnumerable<ICaptureAdapter> adapters,
        ISenseClock clock,
        TimeSpan? maximumLeaseDuration = null)
    {
        ArgumentNullException.ThrowIfNull(adapters);
        ArgumentNullException.ThrowIfNull(clock);

        _clock = clock;
        _maximumLeaseDuration = maximumLeaseDuration ?? CapabilityProtocol.MaximumLeaseDuration;
        if (_maximumLeaseDuration <= TimeSpan.Zero
            || _maximumLeaseDuration > CapabilityProtocol.MaximumLeaseDuration)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumLeaseDuration),
                $"Maximum lease duration must be positive and no longer than {CapabilityProtocol.MaximumLeaseDuration}.");
        }

        _adapters = [];
        foreach (var adapter in adapters)
        {
            ArgumentNullException.ThrowIfNull(adapter);
            if (!Enum.IsDefined(adapter.Capability))
            {
                throw new ArgumentException("Capture adapter has an unknown capability.", nameof(adapters));
            }

            if (!_adapters.TryAdd(adapter.Capability, adapter))
            {
                throw new ArgumentException(
                    $"More than one capture adapter was registered for {adapter.Capability}.",
                    nameof(adapters));
            }
        }
    }

    public ChannelReader<CapabilityStateChanged> StateChanges => _stateChanges.Reader;

    public DateTimeOffset? LastHostHeartbeatAt { get; private set; }

    public bool IsEmergencyStopped
    {
        get
        {
            lock (_sync)
            {
                return _emergencyStopped;
            }
        }
    }

    public int ActiveLeaseCount
    {
        get
        {
            lock (_sync)
            {
                return _activeLeases.Count;
            }
        }
    }

    public long ForwardedProbeCount
    {
        get
        {
            lock (_sync)
            {
                return _forwardedProbeCount;
            }
        }
    }

    /// <summary>
    /// 显式停掉适配器中的残留工作，为默认不采集建立可观察基线。
    /// </summary>
    public async ValueTask InitializeAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _mutationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized)
            {
                return;
            }

            foreach (var (capability, adapter) in _adapters)
            {
                var stopped = await TryStopAdapterAsync(adapter).ConfigureAwait(false);
                PublishSnapshot(
                    capability,
                    leaseId: null,
                    stopped ? "default-disabled" : "default-stop-failed");
            }

            _initialized = true;
        }
        finally
        {
            _mutationGate.Release();
        }
    }

    public async ValueTask<CapabilityLeaseAcknowledgement> HandleAsync(
        CapabilityProtocolMessage message,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(message);

        if (message.ProtocolVersion != CapabilityProtocol.CurrentVersion)
        {
            return Acknowledge(
                message,
                CapabilityLeaseResult.RejectedUnsupportedVersion,
                leaseId: null,
                capability: null,
                effectiveExpiresAt: null,
                $"Unsupported protocol version {message.ProtocolVersion}.");
        }

        if (!IsCommonMessageValid(message))
        {
            return Acknowledge(
                message,
                CapabilityLeaseResult.RejectedInvalidMessage,
                leaseId: null,
                capability: null,
                effectiveExpiresAt: null,
                "Message ID and sent time are required.");
        }

        await _mutationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _clock.UtcNow;
            await StopExpiredLeasesAsync(now).ConfigureAwait(false);

            if (_emergencyStopped
                && message is CapabilityLeaseGrant or CapabilityLeaseRenewal)
            {
                return message switch
                {
                    CapabilityLeaseGrant grant => Reject(
                        grant,
                        CapabilityLeaseResult.RejectedEmergencyStop,
                        "Emergency stop is latched; restart Sense before requesting capture.",
                        grant.Lease?.LeaseId,
                        grant.Lease?.Capability),
                    CapabilityLeaseRenewal renewal => Reject(
                        renewal,
                        CapabilityLeaseResult.RejectedEmergencyStop,
                        "Emergency stop is latched; restart Sense before renewing capture.",
                        renewal.LeaseId,
                        renewal.Capability),
                    _ => throw new InvalidOperationException("Unreachable capability command type.")
                };
            }

            return message switch
            {
                CapabilityLeaseGrant grant => await HandleGrantAsync(grant, now, cancellationToken)
                    .ConfigureAwait(false),
                CapabilityLeaseRenewal renewal => HandleRenewal(renewal, now),
                CapabilityLeaseRevoke revoke => await HandleRevokeAsync(revoke)
                    .ConfigureAwait(false),
                CapabilityStopRequest stop => await StopCapabilityAsync(stop).ConfigureAwait(false),
                HostHeartbeat heartbeat => HandleHeartbeat(heartbeat),
                _ => Acknowledge(
                    message,
                    CapabilityLeaseResult.RejectedInvalidMessage,
                    leaseId: null,
                    capability: null,
                    effectiveExpiresAt: null,
                    "Message is not a Sense-bound capability command.")
            };
        }
        finally
        {
            _mutationGate.Release();
        }
    }

    /// <summary>
    /// 停掉所有租约并锁存紧急状态。停止失败的句柄保留关联，由后续扫描持续重试。
    /// </summary>
    public async ValueTask<CapabilityEmergencyStopAcknowledgement> EmergencyStopAsync(
        CapabilityEmergencyStopRequest request,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(request);

        if (request.ProtocolVersion != CapabilityProtocol.CurrentVersion)
        {
            return EmergencyAcknowledgement(
                request,
                CapabilityEmergencyStopResult.RejectedUnsupportedVersion,
                leasesStopped: 0,
                captureStillActive: false,
                $"Unsupported protocol version {request.ProtocolVersion}.");
        }

        if (!IsCommonMessageValid(request)
            || string.IsNullOrWhiteSpace(request.Reason)
            || request.Reason.Length > CapabilityProtocol.MaximumScopeLength)
        {
            return EmergencyAcknowledgement(
                request,
                CapabilityEmergencyStopResult.RejectedInvalidMessage,
                leasesStopped: 0,
                captureStillActive: false,
                "Emergency-stop fields are invalid.");
        }

        await _mutationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_sync)
            {
                _emergencyStopped = true;
            }

            List<ActiveLease> activeLeases;
            lock (_sync)
            {
                activeLeases = _activeLeases.Values.ToList();
            }

            var leasesStopped = 0;
            foreach (var active in activeLeases)
            {
                if (await StopLeaseAsync(active, "emergency-stop").ConfigureAwait(false))
                {
                    leasesStopped++;
                }
            }

            // 防御性处理：即使没有对应租约，也不能让已工作的句柄在紧急停止后继续运行。
            var orphanHandleStopped = false;
            var activeCapabilities = activeLeases
                .Select(active => active.Lease.Capability)
                .ToHashSet();
            foreach (var adapter in _adapters.Values.Where(adapter =>
                         adapter.IsCapturing && !activeCapabilities.Contains(adapter.Capability)))
            {
                if (await TryStopAdapterAsync(adapter).ConfigureAwait(false) && !adapter.IsCapturing)
                {
                    orphanHandleStopped = true;
                    PublishSnapshot(adapter.Capability, leaseId: null, "emergency-stop");
                }
                else
                {
                    PublishSnapshot(adapter.Capability, leaseId: null, "capture-stop-failed");
                }
            }

            var captureStillActive = _adapters.Values.Any(adapter => adapter.IsCapturing);
            var result = captureStillActive
                ? CapabilityEmergencyStopResult.CaptureStopFailed
                : leasesStopped > 0 || orphanHandleStopped
                    ? CapabilityEmergencyStopResult.Stopped
                    : CapabilityEmergencyStopResult.AlreadyStopped;
            return EmergencyAcknowledgement(
                request,
                result,
                leasesStopped,
                captureStillActive,
                captureStillActive
                    ? "Emergency state is latched, but at least one capture handle is still active."
                    : "Emergency state is latched and every registered capture handle is stopped.");
        }
        finally
        {
            _mutationGate.Release();
        }
    }

    /// <summary>
    /// 可由轮询监督器或模拟时钟测试直接调用，使过期路径不依赖真实等待时间。
    /// </summary>
    public async ValueTask<int> ExpireLeasesAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await _mutationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await StopExpiredLeasesAsync(_clock.UtcNow).ConfigureAwait(false);
        }
        finally
        {
            _mutationGate.Release();
        }
    }

    public CapabilitySnapshot GetSnapshot(CapabilityKind capability)
    {
        ThrowIfDisposed();
        if (!Enum.IsDefined(capability))
        {
            throw new ArgumentOutOfRangeException(nameof(capability));
        }

        lock (_sync)
        {
            _adapters.TryGetValue(capability, out var adapter);
            _activeLeases.TryGetValue(capability, out var activeLease);
            var isActuallyCapturing = adapter?.IsCapturing == true;
            var hasUnexpiredLease = activeLease is not null && activeLease.Lease.ExpiresAt > _clock.UtcNow;
            if (_lastSnapshots.TryGetValue(capability, out var lastSnapshot)
                && lastSnapshot.IsEnabled == isActuallyCapturing
                && (!isActuallyCapturing || hasUnexpiredLease))
            {
                return lastSnapshot;
            }

            var reason = (isActuallyCapturing, hasUnexpiredLease) switch
            {
                (true, true) => "capture-active",
                (true, false) => "capture-active-without-valid-lease",
                (false, true) => "lease-accepted-capture-inactive",
                _ => "no-active-lease"
            };

            return new CapabilitySnapshot(capability, isActuallyCapturing, _clock.UtcNow, reason);
        }
    }

    public IReadOnlyList<CapabilitySnapshot> GetSnapshots() =>
        _adapters.Keys
            .OrderBy(capability => capability)
            .Select(GetSnapshot)
            .ToList();

    private async ValueTask<CapabilityLeaseAcknowledgement> HandleGrantAsync(
        CapabilityLeaseGrant grant,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var lease = grant.Lease;
        if (lease is null
            || lease.LeaseId == Guid.Empty
            || !Enum.IsDefined(lease.Capability)
            || string.IsNullOrWhiteSpace(lease.Scope)
            || lease.Scope.Length > CapabilityProtocol.MaximumScopeLength
            || lease.GrantedAt == default
            || lease.ExpiresAt == default)
        {
            return Reject(grant, CapabilityLeaseResult.RejectedInvalidMessage, "Lease fields are invalid.");
        }

        if (lease.ExpiresAt <= now)
        {
            return Reject(
                grant,
                CapabilityLeaseResult.RejectedExpired,
                "Lease has already expired.",
                lease.LeaseId,
                lease.Capability);
        }

        if (lease.ExpiresAt - lease.GrantedAt > _maximumLeaseDuration
            || lease.ExpiresAt - now > _maximumLeaseDuration)
        {
            return Reject(
                grant,
                CapabilityLeaseResult.RejectedLeaseTooLong,
                $"Lease duration cannot exceed {_maximumLeaseDuration}.",
                lease.LeaseId,
                lease.Capability);
        }

        if (!HasValidSystemAudioScope(lease.Capability, grant.SystemAudioScope))
        {
            return Reject(
                grant,
                CapabilityLeaseResult.RejectedInvalidMessage,
                "System-audio scope is missing or invalid for this capability.",
                lease.LeaseId,
                lease.Capability);
        }

        if (!_adapters.TryGetValue(lease.Capability, out var adapter))
        {
            return Reject(
                grant,
                CapabilityLeaseResult.RejectedCaptureUnavailable,
                $"No capture adapter is registered for {lease.Capability}.",
                lease.LeaseId,
                lease.Capability);
        }

        if (_retiredLeaseIds.Contains(lease.LeaseId))
        {
            return Reject(
                grant,
                CapabilityLeaseResult.RejectedLeaseRetired,
                "A stopped lease ID cannot be reused.",
                lease.LeaseId,
                lease.Capability);
        }

        if (FindActiveLease(lease.LeaseId) is { } leaseWithSameId)
        {
            if (leaseWithSameId.Lease == lease
                && leaseWithSameId.SystemAudioScope == grant.SystemAudioScope)
            {
                return Acknowledge(
                    grant,
                    CapabilityLeaseResult.AlreadyAccepted,
                    lease,
                    lease.ExpiresAt,
                    "The identical lease is already active.");
            }

            return Reject(
                grant,
                CapabilityLeaseResult.RejectedLeaseMismatch,
                "An active lease ID cannot be reused with different fields.",
                lease.LeaseId,
                lease.Capability);
        }

        if (_activeLeases.TryGetValue(lease.Capability, out var previous))
        {
            if (!await StopLeaseAsync(previous, "lease-replaced").ConfigureAwait(false))
            {
                return Reject(
                    grant,
                    CapabilityLeaseResult.RejectedCaptureStopFailed,
                    "The previous capture handle did not stop.",
                    lease.LeaseId,
                    lease.Capability);
            }
        }

        var registration = AddRegistration(adapter);
        AddActiveLease(new ActiveLease(lease, registration, grant.SystemAudioScope));
        var activation = new CaptureActivation(lease, grant.SystemAudioScope);

        try
        {
            await adapter.StartAsync(activation, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await RevertFailedStartAsync(adapter, registration, lease.LeaseId).ConfigureAwait(false);
            throw;
        }
        catch
        {
            var stopped = await RevertFailedStartAsync(adapter, registration, lease.LeaseId)
                .ConfigureAwait(false);
            return Acknowledge(
                grant,
                stopped
                    ? CapabilityLeaseResult.RejectedCaptureStartFailed
                    : CapabilityLeaseResult.RejectedCaptureStopFailed,
                lease.LeaseId,
                lease.Capability,
                effectiveExpiresAt: null,
                stopped
                    ? "Capture adapter did not enter the active state."
                    : "Capture adapter reported active after a failed start and did not stop.");
        }

        if (!adapter.IsCapturing)
        {
            await RevertFailedStartAsync(adapter, registration, lease.LeaseId).ConfigureAwait(false);
            return Acknowledge(
                grant,
                CapabilityLeaseResult.RejectedCaptureStartFailed,
                lease.LeaseId,
                lease.Capability,
                effectiveExpiresAt: null,
                "Capture adapter returned without an active handle.");
        }

        PublishSnapshot(lease.Capability, lease.LeaseId, "lease-accepted");
        return Acknowledge(
            grant,
            CapabilityLeaseResult.Accepted,
            lease,
            lease.ExpiresAt,
            "Lease accepted and capture handle started.");
    }

    private CapabilityLeaseAcknowledgement HandleRenewal(
        CapabilityLeaseRenewal renewal,
        DateTimeOffset now)
    {
        if (renewal.LeaseId == Guid.Empty
            || !Enum.IsDefined(renewal.Capability)
            || renewal.ExpiresAt == default)
        {
            return Reject(renewal, CapabilityLeaseResult.RejectedInvalidMessage, "Renewal fields are invalid.");
        }

        if (!_activeLeases.TryGetValue(renewal.Capability, out var active))
        {
            return Reject(
                renewal,
                _retiredLeaseIds.Contains(renewal.LeaseId)
                    ? CapabilityLeaseResult.RejectedLeaseRetired
                    : CapabilityLeaseResult.RejectedLeaseNotActive,
                "No matching active lease can be renewed.",
                renewal.LeaseId,
                renewal.Capability);
        }

        if (active.Lease.LeaseId != renewal.LeaseId)
        {
            return Reject(
                renewal,
                CapabilityLeaseResult.RejectedLeaseMismatch,
                "Lease ID does not match the active lease for this capability.",
                renewal.LeaseId,
                renewal.Capability);
        }

        if (renewal.ExpiresAt - now > _maximumLeaseDuration)
        {
            return Reject(
                renewal,
                CapabilityLeaseResult.RejectedLeaseTooLong,
                $"Renewal cannot exceed {_maximumLeaseDuration} from now.",
                renewal.LeaseId,
                renewal.Capability);
        }

        if (renewal.ExpiresAt < active.Lease.ExpiresAt)
        {
            return Reject(
                renewal,
                CapabilityLeaseResult.RejectedInvalidMessage,
                "Renewal cannot shorten an active lease.",
                renewal.LeaseId,
                renewal.Capability);
        }

        if (renewal.ExpiresAt == active.Lease.ExpiresAt)
        {
            return Acknowledge(
                renewal,
                CapabilityLeaseResult.AlreadyAccepted,
                active.Lease.LeaseId,
                active.Lease.Capability,
                active.Lease.ExpiresAt,
                "The lease already has this expiration.");
        }

        var renewedLease = active.Lease with { ExpiresAt = renewal.ExpiresAt };
        ReplaceActiveLease(active, renewedLease);
        PublishSnapshot(renewal.Capability, renewal.LeaseId, "lease-renewed");
        return Acknowledge(
            renewal,
            CapabilityLeaseResult.Accepted,
            renewal.LeaseId,
            renewal.Capability,
            renewal.ExpiresAt,
            "Lease expiration extended.");
    }

    private async ValueTask<CapabilityLeaseAcknowledgement> StopCapabilityAsync(CapabilityStopRequest stop)
    {
        if (!_adapters.ContainsKey(stop.Capability))
            return Reject(stop, CapabilityLeaseResult.RejectedUnknownCapability, "Unsupported capability.");
        var active = _activeLeases.GetValueOrDefault(stop.Capability);
        if (active != null && !await StopLeaseAsync(active, "user-stop").ConfigureAwait(false))
            return Reject(stop, CapabilityLeaseResult.RejectedCaptureStopFailed, "Stop failed.");
        if (GetSnapshot(stop.Capability).IsEnabled)
            return Reject(stop, CapabilityLeaseResult.RejectedCaptureStopFailed, "Still active.");
        return Acknowledge(stop, active == null ? CapabilityLeaseResult.AlreadyStopped : CapabilityLeaseResult.Revoked,
            null, stop.Capability, null, "Stopped.");
    }

    private async ValueTask<CapabilityLeaseAcknowledgement> HandleRevokeAsync(
        CapabilityLeaseRevoke revoke)
    {
        if (revoke.LeaseId == Guid.Empty
            || !Enum.IsDefined(revoke.Capability)
            || string.IsNullOrWhiteSpace(revoke.Reason)
            || revoke.Reason.Length > CapabilityProtocol.MaximumScopeLength)
        {
            return Reject(revoke, CapabilityLeaseResult.RejectedInvalidMessage, "Revoke fields are invalid.");
        }

        var activeWithId = FindActiveLease(revoke.LeaseId);
        if (activeWithId is null)
        {
            return Acknowledge(
                revoke,
                CapabilityLeaseResult.AlreadyStopped,
                revoke.LeaseId,
                revoke.Capability,
                effectiveExpiresAt: null,
                "No active lease exists for this ID.");
        }

        if (activeWithId.Lease.Capability != revoke.Capability)
        {
            return Reject(
                revoke,
                CapabilityLeaseResult.RejectedLeaseMismatch,
                "Lease ID does not match the requested capability.",
                revoke.LeaseId,
                revoke.Capability);
        }

        if (!await StopLeaseAsync(activeWithId, "lease-revoked").ConfigureAwait(false))
        {
            return Reject(
                revoke,
                CapabilityLeaseResult.RejectedCaptureStopFailed,
                "Capture handle did not report stopped.",
                revoke.LeaseId,
                revoke.Capability);
        }

        return Acknowledge(
            revoke,
            CapabilityLeaseResult.Revoked,
            revoke.LeaseId,
            revoke.Capability,
            effectiveExpiresAt: null,
            "Lease revoked and capture handle stopped.");
    }

    private CapabilityLeaseAcknowledgement HandleHeartbeat(HostHeartbeat heartbeat)
    {
        LastHostHeartbeatAt = _clock.UtcNow;
        return Acknowledge(
            heartbeat,
            CapabilityLeaseResult.Accepted,
            leaseId: null,
            capability: null,
            effectiveExpiresAt: null,
            "Host liveness recorded; no lease was extended.");
    }

    private async ValueTask<int> StopExpiredLeasesAsync(DateTimeOffset now)
    {
        List<ActiveLease> expired;
        lock (_sync)
        {
            expired = _activeLeases.Values
                .Where(active => _emergencyStopped || active.Lease.ExpiresAt <= now)
                .ToList();
        }

        var stopped = 0;
        foreach (var active in expired)
        {
            if (await StopLeaseAsync(active, "lease-expired").ConfigureAwait(false))
            {
                stopped++;
            }
        }

        return stopped;
    }

    private async ValueTask<bool> StopLeaseAsync(ActiveLease active, string reason)
    {
        active.Registration.Deactivate();
        var adapter = active.Registration.Adapter;
        var stopSucceeded = await TryStopAdapterAsync(adapter).ConfigureAwait(false);
        if (!stopSucceeded || adapter.IsCapturing)
        {
            active.Registration.Activate();
            PublishSnapshot(active.Lease.Capability, active.Lease.LeaseId, "capture-stop-failed");
            return false;
        }

        RemoveActiveLease(active);
        adapter.ProbeObserved -= active.Registration.Handler;
        lock (_sync)
        {
            _retiredLeaseIds.Add(active.Lease.LeaseId);
        }

        PublishSnapshot(active.Lease.Capability, active.Lease.LeaseId, reason);
        return true;
    }

    private async ValueTask<bool> RevertFailedStartAsync(
        ICaptureAdapter adapter,
        CaptureRegistration registration,
        Guid leaseId)
    {
        registration.Deactivate();
        var stopped = await TryStopAdapterAsync(adapter).ConfigureAwait(false);
        if (!stopped || adapter.IsCapturing)
        {
            // 句柄仍在工作时必须保留受租约约束的关联，下一轮过期扫描会继续尝试关闭。
            registration.Activate();
            PublishSnapshot(adapter.Capability, leaseId, "capture-active-after-start-failure");
            return false;
        }

        RemoveActiveLease(registration);
        adapter.ProbeObserved -= registration.Handler;
        PublishSnapshot(adapter.Capability, leaseId, "capture-start-failed");
        return true;
    }

    private static async ValueTask<bool> TryStopAdapterAsync(ICaptureAdapter adapter)
    {
        try
        {
            // 停采不响应调用方取消；否则一次取消就可能留下仍在工作的采集句柄。
            await adapter.StopAsync(CancellationToken.None).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private CaptureRegistration AddRegistration(ICaptureAdapter adapter)
    {
        CaptureRegistration? registration = null;
        EventHandler<CaptureProbeObservedEventArgs> handler = (_, args) =>
            ForwardProbe(registration!, adapter, args.Probe);
        registration = new CaptureRegistration(adapter, handler);
        adapter.ProbeObserved += handler;
        return registration;
    }

    private void ForwardProbe(
        CaptureRegistration registration,
        ICaptureAdapter adapter,
        CaptureProbe probe)
    {
        lock (_sync)
        {
            if (!registration.IsAccepting
                || !adapter.IsCapturing
                || !_activeLeases.TryGetValue(adapter.Capability, out var active)
                || !ReferenceEquals(active.Registration, registration)
                || active.Lease.ExpiresAt <= _clock.UtcNow)
            {
                return;
            }

            // B0 只计数，不把探针当原始采集内容交给日志、模型或 IPC。
            _forwardedProbeCount++;
            _ = probe;
        }
    }

    private void AddActiveLease(ActiveLease activeLease)
    {
        lock (_sync)
        {
            _activeLeases.Add(activeLease.Lease.Capability, activeLease);
        }
    }

    private void ReplaceActiveLease(ActiveLease expected, SensorLease replacement)
    {
        lock (_sync)
        {
            if (_activeLeases.TryGetValue(expected.Lease.Capability, out var current)
                && ReferenceEquals(current, expected))
            {
                _activeLeases[expected.Lease.Capability] =
                    expected with { Lease = replacement };
            }
        }
    }

    private ActiveLease? FindActiveLease(Guid leaseId)
    {
        lock (_sync)
        {
            return _activeLeases.Values.SingleOrDefault(active => active.Lease.LeaseId == leaseId);
        }
    }

    private void RemoveActiveLease(ActiveLease expected)
    {
        lock (_sync)
        {
            if (_activeLeases.TryGetValue(expected.Lease.Capability, out var current)
                && ReferenceEquals(current, expected))
            {
                _activeLeases.Remove(expected.Lease.Capability);
            }
        }
    }

    private void RemoveActiveLease(CaptureRegistration registration)
    {
        lock (_sync)
        {
            var entry = _activeLeases.Values
                .SingleOrDefault(active => ReferenceEquals(active.Registration, registration));
            if (entry is not null)
            {
                _activeLeases.Remove(entry.Lease.Capability);
            }
        }
    }

    private CapabilityStateChanged PublishSnapshot(
        CapabilityKind capability,
        Guid? leaseId,
        string reason)
    {
        var now = _clock.UtcNow;
        var adapter = _adapters.GetValueOrDefault(capability);
        var snapshot = new CapabilitySnapshot(
            capability,
            adapter?.IsCapturing == true,
            now,
            reason);

        CapabilityStateChanged stateChange;
        lock (_sync)
        {
            _lastSnapshots[capability] = snapshot;
            stateChange = new CapabilityStateChanged(
                CapabilityProtocol.CurrentVersion,
                Guid.NewGuid(),
                now,
                ++_stateSequence,
                leaseId,
                snapshot);
        }

        _stateChanges.Writer.TryWrite(stateChange);
        return stateChange;
    }

    private CapabilityLeaseAcknowledgement Reject(
        CapabilityProtocolMessage command,
        CapabilityLeaseResult result,
        string detail,
        Guid? leaseId = null,
        CapabilityKind? capability = null) =>
        Acknowledge(command, result, leaseId, capability, effectiveExpiresAt: null, detail);

    private CapabilityLeaseAcknowledgement Acknowledge(
        CapabilityProtocolMessage command,
        CapabilityLeaseResult result,
        Guid? leaseId,
        CapabilityKind? capability,
        DateTimeOffset? effectiveExpiresAt,
        string detail) =>
        new(
            CapabilityProtocol.CurrentVersion,
            Guid.NewGuid(),
            _clock.UtcNow,
            command.MessageId,
            result,
            leaseId,
            capability,
            effectiveExpiresAt,
            detail);

    private CapabilityEmergencyStopAcknowledgement EmergencyAcknowledgement(
        CapabilityEmergencyStopRequest request,
        CapabilityEmergencyStopResult result,
        int leasesStopped,
        bool captureStillActive,
        string detail) =>
        new(
            CapabilityProtocol.CurrentVersion,
            Guid.NewGuid(),
            _clock.UtcNow,
            request.MessageId,
            result,
            leasesStopped,
            captureStillActive,
            detail);

    private CapabilityLeaseAcknowledgement Acknowledge(
        CapabilityProtocolMessage command,
        CapabilityLeaseResult result,
        SensorLease lease,
        DateTimeOffset effectiveExpiresAt,
        string detail) =>
        Acknowledge(
            command,
            result,
            lease.LeaseId,
            lease.Capability,
            effectiveExpiresAt,
            detail);

    private static bool IsCommonMessageValid(CapabilityProtocolMessage message) =>
        message.MessageId != Guid.Empty && message.SentAt != default;

    private static bool HasValidSystemAudioScope(
        CapabilityKind capability,
        SystemAudioCaptureScope? scope)
    {
        if (capability != CapabilityKind.SystemAudio)
        {
            return scope is null;
        }

        return scope is not null
            && (scope.Mode switch
            {
                SystemAudioCaptureMode.TargetProcessTree =>
                    scope.TargetProcessId is > 0,
                SystemAudioCaptureMode.DeviceLoopback =>
                    scope.TargetProcessId is null,
                _ => false
            });
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _mutationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            List<ActiveLease> activeLeases;
            lock (_sync)
            {
                activeLeases = _activeLeases.Values.ToList();
            }

            foreach (var active in activeLeases)
            {
                active.Registration.Deactivate();
                await TryStopAdapterAsync(active.Registration.Adapter).ConfigureAwait(false);
            }

            lock (_sync)
            {
                _activeLeases.Clear();
            }

            foreach (var adapter in _adapters.Values)
            {
                await TryStopAdapterAsync(adapter).ConfigureAwait(false);
            }
        }
        finally
        {
            _stateChanges.Writer.TryComplete();
            _mutationGate.Release();
            _mutationGate.Dispose();
        }
    }

    private sealed record ActiveLease(
        SensorLease Lease,
        CaptureRegistration Registration,
        SystemAudioCaptureScope? SystemAudioScope);

    private sealed class CaptureRegistration(
        ICaptureAdapter adapter,
        EventHandler<CaptureProbeObservedEventArgs> handler)
    {
        private int _accepting = 1;

        public ICaptureAdapter Adapter { get; } = adapter;
        public EventHandler<CaptureProbeObservedEventArgs> Handler { get; } = handler;
        public bool IsAccepting => Volatile.Read(ref _accepting) != 0;
        public void Activate() => Volatile.Write(ref _accepting, 1);
        public void Deactivate() => Volatile.Write(ref _accepting, 0);
    }
}
