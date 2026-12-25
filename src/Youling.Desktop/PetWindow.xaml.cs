using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Youling.Application.Expressions;
using Youling.Desktop.Rendering;
using Youling.Desktop.Integration;
using Youling.Renderer.HitTesting;
using Youling.Renderer.Rig;
using WpfContextMenu = System.Windows.Controls.ContextMenu;
using WpfMenuItem = System.Windows.Controls.MenuItem;
using WpfSeparator = System.Windows.Controls.Separator;

namespace Youling.Desktop;

/// <summary>
/// A1/A4 探针：透明顶层表面、SkiaSharp 2.5D 骨骼采样、Alpha 命中与性能记录。
/// 它不接入真实屏幕理解、语音或模型。
/// </summary>
public partial class PetWindow : Window, ICompanionPetWindow
{
    private const int ExtendedStyleIndex = -20;
    private const long TransparentStyle = 0x00000020;
    private const double CursorPollIntervalMilliseconds = 50;

    private readonly AlphaHitRegion _hitRegion;
    private readonly DispatcherTimer _cursorTimer;
    private readonly SkiaPetRenderer _renderer;
    private readonly SurfacePerformanceMonitor _performance;
    private readonly Stopwatch _clock = new();
    private readonly WpfContextMenu _menu;
    private WpfMenuItem? _signatureAction;
    private readonly DispatcherTimer _frameTimer;
    private readonly TimeSpan? _autoCloseAfter;
    private nint _windowHandle;
    private bool _clickThrough;
    private bool _reducedMotion;
    private double _animationStartedAt;
    private SpiritAsset? _spirit;

    public PetWindow(
        int targetFps = 30,
        bool reducedMotion = false,
        TimeSpan? autoCloseAfter = null)
    {
        InitializeComponent();

        _reducedMotion = reducedMotion;
        _autoCloseAfter = autoCloseAfter;
        var rigRoot = Path.Combine(
            AppContext.BaseDirectory,
            "assets",
            "rigs",
            "probe-sprite");
        var manifest = new RigAssetLibrary()
            .LoadAsync(rigRoot)
            .AsTask()
            .GetAwaiter()
            .GetResult();
        _renderer = new SkiaPetRenderer(manifest, width: 220, height: 220);
        SurfaceImage.Source = _renderer.Surface;

        _performance = new SurfacePerformanceMonitor(targetFps);
        _frameTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromSeconds(1d / targetFps)
        };
        _frameTimer.Tick += FrameTimer_Tick;
        _hitRegion = new AlphaHitRegion(
            RasterMasks.CreateEllipse(128, 128),
            width: 128,
            height: 128);

        _cursorTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(CursorPollIntervalMilliseconds)
        };
        _cursorTimer.Tick += CursorTimer_Tick;

        _menu = BuildMenu();
        SourceInitialized += PetWindow_SourceInitialized;
        Closed += PetWindow_Closed;
    }

    public string? LastMetricsPath { get; private set; }

    public event Action? TalkRequested;
    public void ShowNote(string? note)
    {
        NoteText.Text = note;
        Note.Visibility = note == null ? Visibility.Collapsed : Visibility.Visible;
    }
    public void SetSpirit(SpiritAsset? asset)
    {
        _spirit = asset;
        _renderer.SetSpirit(asset);
        var action = ArchetypeCatalog.ActionFor(asset?.ArchetypeId);
        if (_signatureAction != null)
        {
            _signatureAction.Header = action?.Name ?? "专属动作";
            _signatureAction.Visibility = action == null ? Visibility.Collapsed : Visibility.Visible;
        }
    }
    public void SetCoat(int coat) => _renderer.Coat = coat;
    private bool _frozen;
    public void SetSpeaking(bool value)
    {
        _renderer.SetSpeaking(value);
        if (value && !_reducedMotion) _frameTimer.Start();
        else if (_frozen)
        {
            _frameTimer.Stop();
            _renderer.Render(.35f);
        }
    }

    public void React(PetExpression face, PetMotionCue motion, bool freeze)
    {
        _renderer.SetSpeaking(false);
        _renderer.Apply(face, motion, _reducedMotion);
        _animationStartedAt = _clock.Elapsed.TotalSeconds;
        _renderer.Render(.35f);
        _frozen = freeze;
        if (freeze) _frameTimer.Stop();
        else _frameTimer.Start();
        foreach (var item in _menu.Items.OfType<WpfMenuItem>().Take(6))
            item.IsEnabled = !freeze;
    }

    private WpfContextMenu BuildMenu()
    {
        var menu = new WpfContextMenu();

        _signatureAction = new WpfMenuItem { Header = "专属动作" };
        _signatureAction.Click += (_, _) =>
        {
            if (ArchetypeCatalog.ActionFor(_spirit?.ArchetypeId) is not { } action) return;
            _renderer.SetSpeaking(false);
            _renderer.Apply(action.Expression, action.Motion, _reducedMotion);
            _animationStartedAt = _clock.Elapsed.TotalSeconds;
            _frozen = false;
            _frameTimer.Start();
        };
        menu.Items.Add(_signatureAction);
        AddPreview(menu, "待机", PetExpression.Neutral, PetMotionCue.Breathe);
        AddPreview(menu, "观察", PetExpression.Curious, PetMotionCue.Observe);
        AddPreview(menu, "开心玩耍", PetExpression.Happy, PetMotionCue.Play);
        AddPreview(menu, "困倦", PetExpression.Sleepy, PetMotionCue.Rest);
        AddPreview(menu, "认真", PetExpression.Serious, PetMotionCue.SeriousSit);
        var talk = new WpfMenuItem { Header = "说话 · DeepSeek 转写" };
        talk.Click += (_, _) => TalkRequested?.Invoke();
        menu.Items.Add(talk);
        menu.Items.Add(new WpfSeparator());

        var stayOnTop = new WpfMenuItem
        {
            Header = "保持置顶",
            IsCheckable = true,
            IsChecked = true
        };
        stayOnTop.Click += (_, _) => Topmost = stayOnTop.IsChecked;
        menu.Items.Add(stayOnTop);

        var reduceMotion = new WpfMenuItem
        {
            Header = "减少动态效果",
            IsCheckable = true,
            IsChecked = _reducedMotion
        };
        reduceMotion.Click += (_, _) =>
        {
            _reducedMotion = reduceMotion.IsChecked;
            _animationStartedAt = _clock.Elapsed.TotalSeconds;
        };
        menu.Items.Add(reduceMotion);

        var close = new WpfMenuItem { Header = "收起伙伴" };
        close.Click += (_, _) => Close();
        menu.Items.Add(close);
        return menu;
    }

    private void AddPreview(
        WpfContextMenu menu,
        string header,
        PetExpression expression,
        PetMotionCue motion,
        bool speaking = false)
    {
        var item = new WpfMenuItem { Header = header };
        item.Click += (_, _) =>
        {
            _renderer.SetSpeaking(speaking);
            _renderer.Apply(expression, motion, _reducedMotion);
            _animationStartedAt = _clock.Elapsed.TotalSeconds;
        };
        menu.Items.Add(item);
    }

    private void PetWindow_SourceInitialized(object? sender, EventArgs e)
    {
        _windowHandle = new WindowInteropHelper(this).Handle;
        SetClickThrough(enabled: true);
        _cursorTimer.Start();
        _clock.Restart();
        _renderer.Apply(PetExpression.Neutral, PetMotionCue.Breathe, _reducedMotion);
        _performance.Start();
        _frameTimer.Start();

        if (_autoCloseAfter is { } delay)
        {
            var timer = new DispatcherTimer { Interval = delay };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                Close();
            };
            timer.Start();
        }
    }

    private void FrameTimer_Tick(object? sender, EventArgs e)
    {
        if (!_clock.IsRunning || !IsVisible)
        {
            return;
        }

        var now = _clock.Elapsed.TotalSeconds;
        var renderStart = Stopwatch.GetTimestamp();
        _renderer.Render((float)(now - _animationStartedAt));
        var renderMilliseconds = Stopwatch.GetElapsedTime(renderStart).TotalMilliseconds;
        _performance.RecordFrame(renderMilliseconds);
    }

    private void CursorTimer_Tick(object? sender, EventArgs e)
    {
        if (_windowHandle == 0 || !GetCursorPos(out var cursor) || !GetWindowRect(_windowHandle, out var bounds))
        {
            SetClickThrough(enabled: true);
            return;
        }

        var insideBounds = cursor.X >= bounds.Left &&
                          cursor.X < bounds.Right &&
                          cursor.Y >= bounds.Top &&
                          cursor.Y < bounds.Bottom;

        if (!insideBounds)
        {
            SetClickThrough(enabled: true);
            return;
        }

        var normalizedX = (cursor.X - bounds.Left) / (double)(bounds.Right - bounds.Left);
        var normalizedY = (cursor.Y - bounds.Top) / (double)(bounds.Bottom - bounds.Top);
        SetClickThrough(!_hitRegion.IsHit(normalizedX, normalizedY));
    }

    private void SetClickThrough(bool enabled)
    {
        if (_windowHandle == 0 || _clickThrough == enabled)
        {
            return;
        }

        var style = GetWindowLongPtr(_windowHandle, ExtendedStyleIndex).ToInt64();
        var updated = enabled ? style | TransparentStyle : style & ~TransparentStyle;
        SetWindowLongPtr(_windowHandle, ExtendedStyleIndex, new nint(updated));
        _clickThrough = enabled;
    }

    private void Body_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            if (e.ClickCount == 2 && TalkRequested != null)
            {
                TalkRequested();
                return;
            }
            DragMove();
        }
    }

    private void Surface_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        _menu.PlacementTarget = SurfaceImage;
        _menu.IsOpen = true;
        e.Handled = true;
    }

    private void PetWindow_Closed(object? sender, EventArgs e)
    {
        _frameTimer.Stop();
        _frameTimer.Tick -= FrameTimer_Tick;
        _cursorTimer.Stop();
        _cursorTimer.Tick -= CursorTimer_Tick;
        if (_clock.IsRunning)
        {
            var snapshot = _performance.Stop();
            LastMetricsPath = WriteMetrics(snapshot);
        }

        _renderer.Dispose();
    }

    private static string? WriteMetrics(SurfacePerformanceSnapshot snapshot)
    {
        try
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Youling",
                "diagnostics");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(
                directory,
                $"surface-probe-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.json");
            File.WriteAllText(
                path,
                JsonSerializer.Serialize(
                    snapshot,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
            return path;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint windowHandle, out NativeRect rect);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern nint GetWindowLongPtr(nint windowHandle, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern nint SetWindowLongPtr(nint windowHandle, int index, nint newValue);
}
