using System.IO;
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
        if (_petProbe is null || !_petProbe.IsLoaded)
        {
            _petProbe = new PetWindow();
            _petProbe.Show();
        }

        _petProbe.Activate();
    }

    private void OpenMemoryJournal_Click(object sender, RoutedEventArgs e)
    {
        new MemoryJournalWindow().ShowDialog();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await _controls.InitializeAsync(CancellationToken.None);
            _tray ??= new TrayService(this, _controls, UpdateControlStatus);
            _globalHotKey ??= new GlobalHotKeyService(
                this,
                () => _ = ToggleQuietAsync());
            UpdateControlStatus();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            ControlStatusText.Text = "读取控制状态失败；没有覆盖原文件，请检查本地存储。";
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

    private void UpdateControlStatus()
    {
        var now = DateTimeOffset.UtcNow;
        var state = _controls.State;
        ControlStatusText.Text = state.IsPausedAt(now)
            ? $"已暂停至 {state.PausedUntil!.Value.ToLocalTime():HH:mm}；麦克风与屏幕仍未由此界面启用。"
            : state.QuietMode || state.QuietUntil is { } quietUntil && quietUntil > now
                ? "当前立即安静：不主动说话、不主动玩耍；用户主动互动仍可回应。"
                : $"正常主动陪伴；全局立即安静快捷键 {_globalHotKey?.Gesture ?? "Ctrl+Alt+Q"} " +
                  $"{(_globalHotKey?.Registered == true ? "已注册" : "待注册或不可用")}。所有采集仍由真实能力状态决定。";
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        _globalHotKey?.Dispose();
        _tray?.Dispose();
        _controlStore.Dispose();
    }
}

internal sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}


