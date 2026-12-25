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
    private PetWindow? _petProbe;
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
        if (_checking) return;
        _checking = true;
        try
        {
            var snapshots = await Infrastructure.Windows.Ipc.SenseStatusClient.QueryAsync();
            if (snapshots is not { Count: > 0 })
            {
                Privacy.Text = "本机模式    ·    感知服务未连接，无法确认采集状态";
                return;
            }

            Privacy.Text = string.Join("     ·     ", snapshots.Select(s =>
                (s.Capability switch
                {
                    Contracts.Capabilities.CapabilityKind.ScreenUnderstanding => "屏幕",
                    Contracts.Capabilities.CapabilityKind.Microphone => "麦克风",
                    Contracts.Capabilities.CapabilityKind.SystemAudio => "系统声音",
                    Contracts.Capabilities.CapabilityKind.UiAutomation => "窗口控件",
                    Contracts.Capabilities.CapabilityKind.CloudModel => "云端模型",
                    _ => "其他"
                }) + (s.IsEnabled ? " 开启中" : " 关闭")));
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
        _petProbe = new PetWindow
        {
            Left = area.Right - 245,
            Top = area.Bottom - 245
        };
        _petProbe.Closed += (_, _) =>
        {
            _petProbe = null;
            PetButton.Content = "请到桌面";
            PetButton.IsEnabled = !_paused;
        };
        _petProbe.Show();
        PetButton.Content = "收起伙伴";
        ShowMode();
    }

    private void Pat_Click(object sender, RoutedEventArgs e)
    {
        Respond("摸摸");
    }

    private void Speak_Click(object sender, RoutedEventArgs e) => Submit();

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
        Respond(Message.Text.Trim());
        Message.Clear();
        Message.Focus();
    }

    private void Mood_Click(object sender, RoutedEventArgs e) =>
        Respond(((System.Windows.Controls.Button)sender).Content.ToString()!);

    private void Respond(string message)
    {
        var reply = LocalReply.Respond(message);
        ReplyTitle.Text = reply.Title;
        ReplyBody.Text = reply.Body;
        if (!_paused) Pose(reply.Face, reply.Motion);
        else if (reply.Motion != PetMotionCue.SeriousSit)
        {
            ReplyTitle.Text = "还在休息中";
            ReplyBody.Text = "结束暂停后再一起玩吧。你的留言没有保存。";
        }
    }

    private void Pose(PetExpression face, PetMotionCue motion)
    {
        _portrait?.Apply(face, motion);
        _portrait?.Render(.35f);
        _petProbe?.React(face, motion, _paused || _quiet);
    }

    private void ShowMode()
    {
        if (_paused) Pose(PetExpression.Sleepy, PetMotionCue.Rest);
        else if (_quiet) Pose(PetExpression.Caring, PetMotionCue.None);
        else Pose(PetExpression.Neutral, PetMotionCue.Breathe);
    }

    private void OpenMemoryJournal_Click(object sender, RoutedEventArgs e)
    {
        new MemoryJournalWindow { Owner = this }.ShowDialog();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var manifest = await new RigAssetLibrary().LoadAsync(
                Path.Combine(AppContext.BaseDirectory, "assets", "rigs", "probe-sprite"));
            if (_closed) return;
            _portrait = new SkiaPetRenderer(manifest, 220, 220);
            Portrait.Source = _portrait.Surface;
            await _controls.InitializeAsync(CancellationToken.None);
            if (_closed) return;
            _tray ??= new TrayService(this, _controls, UpdateControlStatus);
            _globalHotKey ??= new GlobalHotKeyService(
                this,
                () => _ = ToggleQuietAsync());
            Workspace.IsEnabled = true;
            _ready = true;
            UpdateControlStatus();
            _ = RefreshPrivacyAsync();
            var ticks = 0;
            _timer.Tick += (_, _) =>
            {
                if (++ticks % 5 == 0) _ = RefreshPrivacyAsync();
                if (_paused != _controls.State.IsPausedAt(DateTimeOffset.UtcNow) ||
                    _quiet != IsQuiet()) UpdateControlStatus();
            };
            _timer.Start();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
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
            UpdateControlStatus();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ControlStatusText.Text = "控制变化未保存；请检查本地存储后重试。";
        }
    }

    private bool IsQuiet() => _controls.State.QuietMode ||
        _controls.State.QuietUntil > DateTimeOffset.UtcNow;

    private void UpdateControlStatus()
    {
        _paused = _controls.State.IsPausedAt(DateTimeOffset.UtcNow);
        _quiet = IsQuiet();
        Mode.Text = _paused ? "●  已暂停" : _quiet ? "●  安静陪伴" : "●  陪伴中";
        Greeting.Text = _paused ? "休息一下，待会儿见" : _quiet ? "安安静静陪着你" :
            DateTime.Now.Hour switch { < 6 => "夜深了，慢慢来", < 12 => "早安，今天也一起吧", < 18 => "下午好，我在这里", _ => "晚上好，辛苦啦" };
        ControlStatusText.Text = _paused
            ? $"桌宠已静止，{_controls.State.PausedUntil!.Value.ToLocalTime():HH:mm} 恢复。可提前结束暂停。"
            : _quiet ? "停止自主动作，仍会回应你的心情。" : "把我请到桌面，拖动换位置，右键切换动作。";
        PetButton.IsEnabled = !_paused || _petProbe is not null;
        QuietButton.Content = _quiet ? "退出安静模式" : "立即安静";
        Shortcut.Text = _globalHotKey?.Registered == true ? $"快捷键   {_globalHotKey.Gesture}" : "全局快捷键不可用";
        ResumeButton.Visibility = _paused ? Visibility.Visible : Visibility.Collapsed;
        ShowMode();
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        _closed = true;
        _timer.Stop();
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


