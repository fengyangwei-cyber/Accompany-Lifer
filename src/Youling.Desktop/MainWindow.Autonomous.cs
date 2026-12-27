using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using Youling.Application.Expressions;
using Youling.Application.Life;
using Youling.Application.Memory;
using Youling.Contracts.Sensing;
using Youling.Desktop.Integration;
using Youling.Gateway.Protocol;
using Youling.Infrastructure.Local.Memory;
using Youling.Infrastructure.Windows.Cloud;
using Youling.Infrastructure.Windows.Ipc;

namespace Youling.Desktop;

public partial class MainWindow
{
    private AutonomousScreenSession? _autonomous;
    private readonly CompanionActivityMemory _activityMemory =
        new(new DpapiCompanionActivityStore());

    private void BeginAutonomousCompanion(bool fromUser)
    {
        if (_closed || _autonomous != null || _watch != null || _preview != null) return;
        if (Frozen || _schedule.FocusRemaining != null || !IsEnabled)
        {
            Feedback.Text = "退出安静、专注或暂停状态后，才能开启自主看屏陪伴。";
            return;
        }
        if (!CloudReady || _dialogue == null || SceneClient.Pipe == null)
        {
            Feedback.Text = "自主看屏需要已启用的云端对话和本机感知服务。";
            if (fromUser)
                System.Windows.MessageBox.Show(this,
                    "自主看屏会把普通前台窗口的画面交给云端模型判断是否需要陪你说话，因此需要先启用云端对话和感知服务。",
                    "还不能开启自主看屏", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!_preferences.AllowAutonomousScreen && fromUser)
        {
            var consent = System.Windows.MessageBox.Show(this,
                "开启一次后，桌宠会一直陪到本次运行结束，并按下面的规则自主看屏：\n\n"
                + "• 只在普通应用窗口稳定处于前台时读取当前画面；切换窗口后会自动跟上，不需要再次点它。\n"
                + "• 画面交给 DeepSeek 判断场景和是否需要开口，按现有云端额度计费，不会把截图保存到磁盘。\n"
                + "• 即使当时没有开口，模型概括出的“你正在做什么”也会进入近期共同经历和短期记忆，让后续聊天知道刚才发生了什么；不记录密码、账号、代码正文或具体字段值。\n"
                + "• 画面变化不够或处于写作、编程、专注工作时保持安静；视频最多约 14 秒复查，文档和工作约 75 秒。\n"
                + "• 每小时最多观察 20 次，本次运行最多 160 次；达到上限后自动回到本机陪伴。\n"
                + "• 密码、支付、会议、远程桌面、DRM 或其他受保护窗口会在本机静默跳过，不保存、不上传，也不会反复弹提示。\n"
                + "• 会记住这次授权，下次启动可继续；随时可在“实时陪伴”或桌宠右键选择停止并撤销授权。",
                "开启自主看屏陪伴？", MessageBoxButton.OKCancel, MessageBoxImage.Information);
            if (consent != MessageBoxResult.OK) return;
            _preferences = _preferences with { AllowAutonomousScreen = true };
            SaveAutonomousConsent();
        }

        if (_petProbe == null) OpenPetProbe_Click(this, new RoutedEventArgs());
        _watch = new CancellationTokenSource();
        _autonomous = new AutonomousScreenSession(Environment.TickCount64);
        _nextSample = 0;
        _nextGreeting = 0;
        _pendingGreeting = true;
        _sceneText = "自主陪伴中 · 正在熟悉当前窗口";
        SceneButton.Content = "结束看屏";
        _petProbe?.ShowNote("自主看屏已开启。我会自己留意合适的时候，受保护窗口会安静跳过。");
        _dismissAt = Environment.TickCount64 + 6000;
        Feedback.Text = "已开启自主看屏陪伴，不需要逐窗口点击；Esc 或再次点“结束看屏”可停止。";
        PollScene();
    }

    private void SaveAutonomousConsent()
    {
        try { _preferences.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Feedback.Text = "自主看屏仅在本次运行生效，授权设置未能保存。";
        }
    }

    private void RevokeAutonomousCompanion()
    {
        if (!_preferences.AllowAutonomousScreen) return;
        _preferences = _preferences with { AllowAutonomousScreen = false };
        try { _preferences.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Feedback.Text = "本次已停止，但授权设置未能写回本机。";
        }
    }

    private void RestoreAutonomousCompanionIfAllowed()
    {
        if (_closed || !_ready || _watch != null || _preview != null || _autonomous != null ||
            !_preferences.AllowAutonomousScreen || Frozen || _schedule.FocusRemaining != null ||
            _safety || VoiceMode == VoiceSessionMode.Conversation || _operation != null || !CloudReady ||
            SceneClient.Pipe == null ||
            Environment.GetEnvironmentVariable("YOULING_VERIFY") == "1")
            return;
        BeginAutonomousCompanion(fromUser: false);
    }

    private async Task ObserveAutonomousAsync(AutonomousScreenSession session, CancellationTokenSource watch)
    {
        var now = Environment.TickCount64;
        if (!session.FrameDue(now) || !CloudReady || _dialogue == null || !CanObserveScreen || Frozen) return;
        if (LimitMessage() is { } limit)
        {
            session.Defer(now, SceneReadIssue.Unavailable);
            _sceneText = "自主陪伴中 · 云端额度暂歇，本机仍陪着你";
            UpdateLiveStatus();
            Feedback.Text = limit;
            return;
        }

        SceneSample sample;
        try
        {
            sample = await SceneClient.ReadAsync(true, watch.Token);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidDataException
            or UnauthorizedAccessException or JsonException or System.Runtime.InteropServices.COMException)
        {
            if (watch.IsCancellationRequested || watch != _watch) return;
            session.Defer(now, SceneReadIssue.Timeout);
            _sceneBusy = true;
            _sceneText = "自主陪伴中 · 稍后再自己看看";
            UpdateLiveStatus();
            return;
        }

        try
        {
            if (watch != _watch || watch.IsCancellationRequested || sample.Preview == null || sample.Window == 0)
            {
                session.Defer(now, sample.Issue);
                _sceneBusy = true;
                // 受保护、正在切换或不适合读取的窗口全部静默处理，不连续弹“被隐藏”。
                _sceneText = "自主陪伴中 · 安静等待合适画面";
                UpdateLiveStatus();
                return;
            }
            if (!CanObserveScreen || sample.Blocked || CurrentForeground() != sample.Window) return;
            var decision = session.Evaluate(sample.Window, sample.Preview, Environment.TickCount64, _scene);
            if (decision == AutonomousFrameDecision.Ready)
            {
                _sceneBusy = false;
                _sceneText = $"自主陪伴中 · {ScreenObservationPolicy.Label(_scene)} · 已自主观察 {session.Sent} 次";
                UpdateLiveStatus();
                await CommentAutonomousAsync(session, watch, sample.Preview, sample.Window);
            }
            else if (decision == AutonomousFrameDecision.Throttled)
            {
                _sceneText = $"自主陪伴中 · 本小时已看 {AutonomousScreenSession.HourlyObservationLimit} 次，继续本机陪伴";
                UpdateLiveStatus();
            }
            else if (decision == AutonomousFrameDecision.Unchanged)
            {
                _sceneText = $"自主陪伴中 · {ScreenObservationPolicy.Label(_scene)} · 画面相近，安静陪着";
                UpdateLiveStatus();
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
        {
            session.Defer(now, SceneReadIssue.CaptureFailed);
            _sceneText = "自主陪伴中 · 刚才那帧不适合观察，稍后再看";
            UpdateLiveStatus();
        }
        finally
        {
            if (sample.Preview != null) Array.Clear(sample.Preview);
        }
    }

    private async Task CommentAutonomousAsync(
        AutonomousScreenSession session,
        CancellationTokenSource watch,
        byte[] jpeg,
        long window)
    {
        if (_dialogue == null || watch != _watch || watch.IsCancellationRequested) return;
        try
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(watch.Token);
            stop.CancelAfter(TimeSpan.FromSeconds(40));
            var previous = session.LastComment.Length == 0
                ? "无"
                : session.LastComment[..Math.Min(80, session.LastComment.Length)];
            var answer = await _dialogue.AskAsync(
                AutonomousObservationPrompt.Build(previous),
                stop.Token, _preferences.Name, jpeg: Convert.ToBase64String(jpeg));
            if (watch != _watch || stop.IsCancellationRequested || Frozen) return;
            if (CurrentForeground() != window)
            {
                _sceneText = "自主陪伴中 · 已切换窗口，等待新画面稳定";
                UpdateLiveStatus();
                return;
            }
            var judgment = ParseCompanionObservation(answer);
            session.AnalysisSucceeded();
            var observedAt = Environment.TickCount64;
            if (judgment.Scene != SceneKind.Unknown) session.ObserveScene(judgment.Scene, observedAt);
            _scene = judgment.Scene == SceneKind.Unknown ? _scene : judgment.Scene;
            _sceneText = $"自主陪伴中 · {ScreenObservationPolicy.Label(_scene)} · 已自主观察 {session.Sent} 次";
            UpdateLiveStatus();
            var canSpeakNow = judgment.Speak && judgment.Comment.Length is >= 2 and <= 80 &&
                session.CanSpeak(observedAt, _scene) && CanComment;
            var remembered = _cloud.AllowMemory ? _activityMemory.Record(
                _scene, judgment.Summary, canSpeakNow ? judgment.Comment : "", DateTimeOffset.Now)
                : CompanionActivityRecordResult.Rejected;
            if (_cloud.AllowMemory && remembered == CompanionActivityRecordResult.Rejected)
            {
                judgment.Summary = CompanionActivityMemory.SafeFallback(_scene);
                remembered = _activityMemory.Record(_scene, judgment.Summary, "", DateTimeOffset.Now);
            }
            if (remembered == CompanionActivityRecordResult.Added &&
                _cloud.AllowMemory && Environment.GetEnvironmentVariable("YOULING_VERIFY") != "1")
                _ = RememberObservedActivityAsync(_scene, judgment.Summary, DateTimeOffset.Now);

            if (canSpeakNow)
            {
                session.MarkSpoke(observedAt, judgment.Comment);
                CompanionActionPreset? action = null;
                if (CompanionGreetingPresets.ForScene(_scene) is { } greetingKind)
                    action = CompanionActionRules.ForGreetingPreset(greetingKind);
                _sceneText = $"自主陪伴中 · {ScreenObservationPolicy.Label(_scene)} · 刚刚接了一句";
                UpdateLiveStatus();
                ShowSceneNote(judgment.Comment, action, speak: true);
            }
            else if (!judgment.Speak || judgment.Comment.Length is < 2 or > 80)
            {
                _sceneText = $"自主陪伴中 · {ScreenObservationPolicy.Label(_scene)} · 先安静陪着";
                UpdateLiveStatus();
            }
            else if (!session.CanSpeak(observedAt, _scene))
            {
                _sceneText = $"自主陪伴中 · {ScreenObservationPolicy.Label(_scene)} · 刚聊过，先安静看一会儿";
                UpdateLiveStatus();
            }
            else if (!CanComment)
            {
                _sceneText = $"自主陪伴中 · {ScreenObservationPolicy.Label(_scene)} · 等你忙完手边这句再说";
                UpdateLiveStatus();
            }
        }
        catch (ArgumentException)
        {
            if (watch != _watch || watch.IsCancellationRequested) return;
            session.Defer(Environment.TickCount64, SceneReadIssue.Unavailable);
            _sceneText = "自主陪伴中 · 判断指令未通过本地检查，本次没有上传";
            UpdateLiveStatus();
        }
        catch (OperationCanceledException)
        {
            if (watch != _watch || watch.IsCancellationRequested) return;
            session.AnalysisFailed(Environment.TickCount64);
            _sceneText = "自主陪伴中 · 云端判断超时，稍后我会自己再试";
            UpdateLiveStatus();
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or TimeoutException
            or InvalidDataException or JsonException or NotSupportedException)
        {
            if (watch != _watch || watch.IsCancellationRequested) return;
            session.AnalysisFailed(Environment.TickCount64);
            _sceneText = ex switch
            {
                DialogueGatewayException { Code: "provider_timeout" } =>
                    "自主陪伴中 · 云端判断超时，稍后我会自己再试",
                DialogueGatewayException { Code: "provider_output_invalid" or "provider_stream_mismatch" } =>
                    "自主陪伴中 · 云端回复未通过校验，稍后我会自己再试",
                DialogueGatewayException { Code: "provider_quota_reached" or "quota_exceeded" } =>
                    "自主陪伴中 · 云端额度暂歇，本机仍陪着你",
                DialogueGatewayException =>
                    "自主陪伴中 · 云端连接暂时中断，稍后我会自己再试",
                _ when ex is JsonException or InvalidDataException =>
                    "自主陪伴中 · 云端返回格式异常，稍后我会自己再试",
                _ => "自主陪伴中 · 云端连接暂时中断，稍后我会自己再试"
            };
            UpdateLiveStatus();
        }
    }

    private async Task RememberObservedActivityAsync(
        SceneKind scene,
        string summary,
        DateTimeOffset now)
    {
        try
        {
            var path = Path.Combine(CloudPreferences.DirectoryPath, "memories.db");
            var service = new CompanionMemoryService(new SqliteMemoryStore(path));
            await service.InitializeAsync();
            await service.RememberObservedActivityAsync(
                MemoryJournalWindow.LocalPetId,
                CompanionActivityMemory.SceneLabel(scene),
                summary,
                now);
        }
        catch (Exception ex) when (ex is IOException or Microsoft.Data.Sqlite.SqliteException
            or UnauthorizedAccessException or OperationCanceledException) { }
    }
}
