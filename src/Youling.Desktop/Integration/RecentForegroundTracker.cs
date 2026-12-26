using System.Runtime.InteropServices;

namespace Youling.Desktop.Integration;

/// <summary>
/// Remembers the last application window in front of the companion. Opening the
/// pet menu can temporarily make a Youling window foreground; "look now" must
/// still target the app the user was using immediately before that click.
/// </summary>
internal sealed class RecentForegroundTracker(Func<nint, bool>? isOpen = null)
{
    private readonly Func<nint, bool> _isOpen = isOpen ?? IsWindow;
    private long _lastExternal;

    public nint CurrentExternal(nint foreground, bool foregroundIsYouling)
    {
        if (foreground != 0 && !foregroundIsYouling) _lastExternal = foreground.ToInt64();
        return _lastExternal != 0 && _isOpen(new nint(_lastExternal)) ? new nint(_lastExternal) : 0;
    }

    public void Clear() => _lastExternal = 0;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(nint handle);
}
