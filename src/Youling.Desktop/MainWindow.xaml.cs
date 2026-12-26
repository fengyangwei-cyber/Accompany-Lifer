using System.IO;
using Youling.Application.Expressions;
using Youling.Desktop.Rendering;
using Youling.Renderer.Rig;
using System.Windows.Threading;
using System.Windows;
using Youling.Application.Abstractions;
using Youling.Application.Control;
using Youling.Desktop.Integration;
using Youling.Infrastructure.Local.Controls;

namespace Youling.Desktop;

public partial class MainWindow : Window
{
    private readonly JsonControlStateStore _controlStore;
    private readonly ControlStateCoordinator _controls;
    private ICompanionPetWindow? _petProbe;
    private TrayService? _tray;
    private GlobalHotKeyService? _globalHotKey;

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private SkiaPetRenderer? _portrait;
    private bool _paused;
    private bool _quiet;
    private bool _closed;
    private bool _ready;
    private bool _checking;

    private async Task RefreshPrivacyAsync()
    {
        if (_checking || _closed) return;
        _checking = true;
        try
        {
            var snapshots = await Infrastructure.Windows.Ipc.SenseStatusClient.QueryAsync();
            if (snapshots is not { Count: > 0 })
            {
                Privacy.Text = "感知服务未连接，无法确认采集状态";
                return;
            }

            Privacy.Text = "此刻采集    " + string.Join("     ·     ", snapshots.Select(s =>
                (s.Capability switch
                {
                    Contracts.Capabilities.CapabilityKind.ScreenUnderstanding => "屏幕",
                    Contracts.Capabilities.CapabilityKind.Microphone => "麦克风",
                    Contracts.Capabilities.CapabilityKind.SystemAudio => "系统声音",
                    Contracts.Capabilities.CapabilityKind.UiAutomation => "窗口控件",
                    Contracts.Capabilities.CapabilityKind.CloudModel => "云端模型",
                    _ => "其他"
                }) + (s.IsEnabled ? " 采集中" : " 空闲")));
        }
        finally { _checking = false; }
    }

    public MainWindow()
    {
        InitializeComponent();

        var stateRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Youling");
        _controlStore = new JsonControlStateStore(Path.Combine(stateRoot, "control-state.json"));
        _controls = new ControlStateCoordinator(_controlStore, new SystemClock());

        Loaded += MainWindow_Loaded;
        Closed += MainWindow_Closed;
    }

    private void OpenPetProbe_Click(object sender, RoutedEventArgs e)
    {
        if (!_ready || (_paused && _petProbe is null)) return;
        if (_petProbe is not null)
        {
            _petProbe.Close();
            return;
        }

        var area = SystemParameters.WorkArea;
        ICompanionPetWindow surface = !string.IsNullOrEmpty(_spirit?.ModelFile)
            ? new VrmPetWindow()
            : new PetWindow();
        surface.Left = area.Right - (_spirit?.ModelFile.Length > 0 ? 330 : 245);
        surface.Top = area.Bottom - (_spirit?.ModelFile.Length > 0 ? 470 : 245);
        _petProbe = surface;
        _petProbe.Closed += (_, _) =>
        {
            _petProbe = null;
            if (!_closed) StopScene();
            PetButton.Content = "请到桌面";
            PetButton.IsEnabled = !_paused;
        };
        _petProbe.SetCoat(_preferences.Coat);
        _petProbe.SetSpirit(_spirit);
        _petProbe.SetInputVisible(_preferences.ShowPetInput);
        _petProbe.TalkRequested += () => StartDictation(false, fromPet: true);
        _petProbe.MessageSubmitted += Respond;
        _petProbe.ActiveMode = () => _autonomous != null ? PetCommand.Autonomous :
            _shared != null ? PetCommand.Share : _watch != null ? PetCommand.Local : null;
        _petProbe.CommonStoryActive = () => CommonStoryActive;
        _petProbe.VoiceMode = () => VoiceMode;
        _petProbe.CommandRequested += OnPetCommand;
        _petProbe.ActionRequested += OnCompanionActionRequested;
        _petProbe.InputVisibilityChanged += visible =>
        {
            _preferences = _preferences with { ShowPetInput = visible };
            try { _preferences.Save(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Feedback.Text = "输入栏开关仅本次生效，设置未能保存。";
            }
        };
        _petProbe.Show();
        _nextIdleTheater = Environment.TickCount64 + IdleTheaterIntervalMilliseconds;
        PetButton.Content = "收起伙伴";
        ShowMode();
    }

    private void Pat_Click(object sender, RoutedEventArgs e)
    {
        Respond("摸摸");
    }

    private void Speak_Click(object sender, RoutedEventArgs e)
    {
        if (_operation != null) { StopLive(); Interrupt(); return; }
        Submit();
    }

    private void Message_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter) return;
        e.Handled = true;
        Submit();
    }

    private void Submit()
    {
        if (string.IsNullOrWhiteSpace(Message.Text))
        {
            Message.Focus();
            return;
        }
        if (_dictating) return;
        var input = Message.Text.Trim();
        var fromVoice = _dictatedDraft;
        _dictatedDraft = false;
        Message.Clear();
        if (fromVoice) RespondFromVoice(input);
        else Respond(input);
        Message.Focus();
    }

    private void Mood_Click(object sender, RoutedEventArgs e) =>
        Respond(((System.Windows.Controls.Button)sender).Content.ToString()!);

    private void Pose(PetExpression face, PetMotionCue motion)
    {
        _poseStart = Environment.TickCount64;
        _portrait?.Apply(face, motion);
        _portrait?.Render(.35f);
        _petProbe?.React(face, motion, Frozen);
    }

    private void ShowMode()
    {
        if (_safety) Pose(PetExpression.Serious, PetMotionCue.SeriousSit);
        else if (_paused) Pose(PetExpression.Sleepy, PetMotionCue.Rest);
        else if (_schedule.FocusRemaining != null) Pose(PetExpression.Focused, PetMotionCue.Settle);
        else if (_quiet) Pose(PetExpression.Caring, PetMotionCue.None);
        else Pose(PetExpression.Neutral, PetMotionCue.Breathe);
    }

    private void OpenMemoryJournal_Click(object sender, RoutedEventArgs e)
    {
        Interrupt();
        StopLive();
        StopScene();
        new MemoryJournalWindow { Owner = this }.ShowDialog();
        if (_cloud.AllowMemory) _dialogue?.Clear();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var manifest = await new RigAssetLibrary().LoadAsync(
                Path.Combine(AppContext.BaseDirectory, "assets", "rigs", "probe-sprite"));
            if (_closed) return;
            _portrait = new SkiaPetRenderer(manifest, 360, 360);
            Portrait.Source = _portrait.Surface;
            await _controls.InitializeAsync(CancellationToken.None);
            if (_closed) return;
            _tray ??= new TrayService(this, _controls, UpdateControlStatus);
            RebindVoice();
            Workspace.IsEnabled = true;
            _ready = true;
            InitializeCompanion();
            UpdateControlStatus();
            if (_petProbe == null && _spirit?.ArchetypeId == "tide" && !_paused &&
                Environment.GetEnvironmentVariable("YOULING_VERIFY") != "1" &&
                System.IO.File.Exists(System.IO.Path.Combine(Youling.Gateway.Protocol.CloudPreferences.DirectoryPath, "fisharchive-q.png")))
                OpenPetProbe_Click(this, new RoutedEventArgs());
            _ = RefreshPrivacyAsync();
            var ticks = 0;
            _timer.Tick += (_, _) =>
            {
                CompanionTick();
                if (++ticks % 5 == 0) _ = RefreshPrivacyAsync();
                if (_paused != _controls.State.IsPausedAt(DateTimeOffset.UtcNow) ||
                    _quiet != IsQuiet()) UpdateControlStatus();
            };
            _timer.Start();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Mode.Text = "启动失败";
            ControlStatusText.Text = "无法读取伙伴资源或设置。请检查本地文件后重启。";
            Privacy.Text = "未连接感知服务";
        }
    }

    private async void PauseFifteenMinutes_Click(object sender, RoutedEventArgs e)
    {
        await ApplyControlChangeAsync(
            token => _controls.PauseAsync(TimeSpan.FromMinutes(15), token).AsTask());
    }

    private async void PauseOneHour_Click(object sender, RoutedEventArgs e)
    {
        await ApplyControlChangeAsync(
            token => _controls.PauseAsync(TimeSpan.FromHours(1), token).AsTask());
    }

    private async void ToggleQuiet_Click(object sender, RoutedEventArgs e)
    {
        await ToggleQuietAsync();
    }

    private async Task ToggleQuietAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var enabled = !(_controls.State.QuietMode ||
                        _controls.State.QuietUntil is { } quietUntil && quietUntil > now);
        await ApplyControlChangeAsync(
            token => _controls.SetQuietAsync(enabled, duration: null, token).AsTask());
    }

    private async void Resume_Click(object sender, RoutedEventArgs e)
    {
        await ApplyControlChangeAsync(
            token => _controls.ResumeAsync(token).AsTask());
    }

    private async Task ApplyControlChangeAsync(Func<CancellationToken, Task> change)
    {
        try
        {
            await change(CancellationToken.None);
            if (!_closed) UpdateControlStatus();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            UpdateControlStatus();
            ControlStatusText.Text = "设置仅在本次生效，请检查本地存储。";
        }
    }

    private bool IsQuiet() => _controls.State.QuietMode ||
        _controls.State.QuietUntil > DateTimeOffset.UtcNow;

    private void UpdateControlStatus()
    {
        if (_closed) return;
        _dismissAt = 0;
        _petProbe?.ShowNote(null);
        _paused = _controls.State.IsPausedAt(DateTimeOffset.UtcNow);
        _quiet = IsQuiet();
        if (_paused || _quiet) { _musicStop?.Cancel(); StopLive(); StopScene(); Interrupt(); }
        if (_paused) _schedule.Focus(null);
        Later.Visibility = Visibility.Collapsed;
        UpdateActions();
        Mode.Text = _paused ? "●  已暂停" : _quiet ? "●  安静陪伴" : "●  陪伴中";
        Greeting.Text = _paused ? "休息一下，待会儿见" : _quiet ? "安安静静陪着你" :
            DateTime.Now.Hour switch { < 6 => "夜深了，慢慢来", < 12 => "早安，今天也一起吧", < 18 => "下午好，我在这里", _ => "晚上好，辛苦啦" };
        ControlStatusText.Text = _paused
            ? $"桌宠已静止，{_controls.State.PausedUntil!.Value.ToLocalTime():HH:mm} 恢复。可提前结束暂停。"
            : _quiet ? "停止自主动作，仍会回应你的心情。" : "想聊聊就叫我，想一起看点什么就把窗口指给我。";
        if (!_paused && _schedule.FocusRemaining != null)
        {
            Mode.Text = "●  专注陪伴";
            ControlStatusText.Text = _quiet ? "专注期间保持安静。" : "专注期间不主动打扰。结束时用文字提醒你。";
        }
        PetButton.IsEnabled = !_paused || _petProbe is not null;
        QuietButton.Content = _quiet ? "退出安静模式" : "立即安静";
        Shortcut.Text = _globalHotKey?.Registered == true ? $"快捷键   {_globalHotKey.Gesture}" : "全局快捷键不可用";
        ResumeButton.Visibility = _paused ? Visibility.Visible : Visibility.Collapsed;
        ShowMode();
        RestoreAutonomousCompanionIfAllowed();
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        _closed = true;
        StopCommonStory();
        _commonStoryModelGate.Dispose();
        _timer.Stop();
        _tasks?.Close();
        ShutdownCompanion();
        _gomoku?.Close();
        _petProbe?.Close();
        _portrait?.Dispose();
        _globalHotKey?.Dispose();
        _tray?.Dispose();
        _controlStore.Dispose();
    }
}

internal sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}


