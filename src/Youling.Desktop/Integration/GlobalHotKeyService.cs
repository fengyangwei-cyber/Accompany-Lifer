using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Youling.Desktop.Integration;

/// <summary>
/// Ctrl+Alt+Q 全局切换立即安静。注册失败不影响控制中心按钮，并可通过 Registered 查询原因。
/// </summary>
public sealed class GlobalHotKeyService : IDisposable
{
    private const int HotKeyId = 0x594C;
    private const int WmHotKey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModNoRepeat = 0x4000;
    private const uint KeyQ = 0x51;
    private const uint KeyV = 0x56;
    private readonly Action? _voice;
    public bool VoiceRegistered { get; private set; }

    private readonly Window _window;
    private readonly Action _callback;
    private HwndSource? _source;
    private nint _handle;
    private bool _disposed;

    public GlobalHotKeyService(Window window, Action callback, Action? voice = null)
    {
        _voice = voice;
        _window = window ?? throw new ArgumentNullException(nameof(window));
        _callback = callback ?? throw new ArgumentNullException(nameof(callback));
        if (new WindowInteropHelper(window).Handle is { } existing && existing != 0)
        {
            Attach(existing);
        }
        else
        {
            window.SourceInitialized += Window_SourceInitialized;
        }
    }

    public bool Registered { get; private set; }

    public string Gesture => "Ctrl+Alt+Q";

    private void Window_SourceInitialized(object? sender, EventArgs e) =>
        Attach(new WindowInteropHelper(_window).Handle);

    private void Attach(nint handle)
    {
        _handle = handle;
        _source = HwndSource.FromHwnd(handle);
        _source?.AddHook(WindowProcedure);
        VoiceRegistered = _voice != null && RegisterHotKey(handle, HotKeyId + 1, ModControl | ModAlt | ModNoRepeat, KeyV);
        Registered = RegisterHotKey(handle, HotKeyId, ModControl | ModAlt | ModNoRepeat, KeyQ);
    }

    private nint WindowProcedure(
        nint hwnd,
        int message,
        nint wParam,
        nint lParam,
        ref bool handled)
    {
        if (message == WmHotKey && wParam.ToInt64() == HotKeyId)
        {
            _callback();
            handled = true;
        }

        if (message == WmHotKey && wParam.ToInt64() == HotKeyId + 1 && VoiceRegistered)
        {
            _voice?.Invoke();
            handled = true;
        }
        return 0;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _window.SourceInitialized -= Window_SourceInitialized;
        if (_handle != 0)
        {
            if (VoiceRegistered) UnregisterHotKey(_handle, HotKeyId + 1);
            if (Registered)
            {
                UnregisterHotKey(_handle, HotKeyId);
            }

            _source?.RemoveHook(WindowProcedure);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint windowHandle, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint windowHandle, int id);
}

