using System.IO;
using System.Windows;
using Youling.Application.Control;

namespace Youling.Desktop.Integration;

/// <summary>
/// 托盘快捷操作。只调用本地控制状态机，不声称麦克风或屏幕已经开启/关闭。
/// </summary>
public sealed class TrayService : IDisposable
{
    private readonly Window _window;
    private readonly ControlStateCoordinator _controls;
    private readonly Action _refreshStatus;
    private readonly NotifyIcon _icon;
    private bool _disposed;

    public TrayService(
        Window window,
        ControlStateCoordinator controls,
        Action refreshStatus)
    {
        _window = window ?? throw new ArgumentNullException(nameof(window));
        _controls = controls ?? throw new ArgumentNullException(nameof(controls));
        _refreshStatus = refreshStatus ?? throw new ArgumentNullException(nameof(refreshStatus));

        var menu = new ContextMenuStrip();
        menu.Items.Add("显示控制中心", null, (_, _) => ShowWindow());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("立即安静 / 恢复主动", null, (_, _) => RunAndRefresh(controls.SetQuietAsync(
            !controls.State.IsQuietAt(DateTimeOffset.UtcNow),
            duration: null,
            CancellationToken.None).AsTask()));
        menu.Items.Add("暂停 15 分钟", null, (_, _) => RunAndRefresh(controls.PauseAsync(
            TimeSpan.FromMinutes(15),
            CancellationToken.None).AsTask()));
        menu.Items.Add("暂停 1 小时", null, (_, _) => RunAndRefresh(controls.PauseAsync(
            TimeSpan.FromHours(1),
            CancellationToken.None).AsTask()));
        menu.Items.Add("结束暂停", null, (_, _) => RunAndRefresh(controls.ResumeAsync(
            CancellationToken.None).AsTask()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出有灵", null, (_, _) => _window.Dispatcher.Invoke(() =>
        {
            _window.Show();
            System.Windows.Application.Current.Shutdown();
        }));

        // Native ownership is disposed when this service is disposed.
        _icon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "有灵 · 本地生命",
            ContextMenuStrip = menu,
            Visible = true
        };
        _icon.DoubleClick += (_, _) => ShowWindow();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
    }

    private void ShowWindow()
    {
        _window.Dispatcher.Invoke(() =>
        {
            _window.Show();
            if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
            _window.Activate();
        });
    }

    private async void RunAndRefresh(Task operation)
    {
        try
        {
            await operation.ConfigureAwait(true);
            _window.Dispatcher.Invoke(_refreshStatus);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _window.Dispatcher.Invoke(() => _refreshStatus());
        }
    }
}

