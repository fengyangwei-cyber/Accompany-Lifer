using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Youling.Application.Expressions;
using Youling.Application.Life;
using Youling.Desktop.Rendering;
using Youling.Desktop.Integration;
using Youling.Renderer.HitTesting;
using Youling.Renderer.Rig;
using WpfContextMenu = System.Windows.Controls.ContextMenu;
using WpfMenuItem = System.Windows.Controls.MenuItem;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfColorConverter = System.Windows.Media.ColorConverter;
using WpfFontWeights = System.Windows.FontWeights;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;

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
    private const double PetWidth = 280;
    private const double BubbleWidth = 272;

    private readonly AlphaHitRegion _hitRegion;
    private readonly DispatcherTimer _cursorTimer;
    private readonly SkiaPetRenderer _renderer;
    private readonly SurfacePerformanceMonitor _performance;
    private readonly Stopwatch _clock = new();
    private readonly WpfContextMenu _menu;
    private readonly WpfMenuItem _inputToggle = new() { Header = "显示输入栏", IsCheckable = true };
    public bool MusicPlaying
    {
        get => _renderer.MusicPlaying;
        set
        {
            _renderer.MusicPlaying = value;
            if (!value && _renderer.PreviewAction == CompanionActionId.HeadphoneDance)
            {
                _renderer.PreviewAction = CompanionActionId.None;
                _returnAt = 0;
                _animationStartedAt = _clock.Elapsed.TotalSeconds;
                _renderer.Apply(PetExpression.Neutral, PetMotionCue.Breathe, _reducedMotion);
            }
        }
    }
    private readonly WpfMenuItem _gestures = new() { Header = "互动" };
    private double _returnAt;
    private readonly DispatcherTimer _frameTimer;
    private readonly TimeSpan? _autoCloseAfter;
    private nint _windowHandle;
    private bool _clickThrough;
    private bool _reducedMotion;
    private double _animationStartedAt;
    private SpiritAsset? _spirit;
    private bool _bubbleVisible;
    private bool _bubbleOnLeft;
    private double _noteExpiresAt;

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
        _renderer = new SkiaPetRenderer(manifest, width: 360, height: 360);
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

    public Func<PetCommand?>? ActiveMode { get; set; }
    public Func<bool>? CommonStoryActive { get; set; }
    public Func<VoiceSessionMode>? VoiceMode { get; set; }
    public long MenuTarget { get; private set; }
    internal WpfContextMenu CompanionMenu => _menu;
    internal CompanionActionId ActivePreviewAction => _renderer.PreviewAction;
    public string? LastMetricsPath { get; private set; }

    public event Action? TalkRequested;
    public event Action<string>? MessageSubmitted;
    public event Action<PetCommand>? CommandRequested;
    public event Action<CompanionActionPreset>? ActionRequested;
    public event Action<bool>? InputVisibilityChanged;
    public void ShowScene(string status)
    {
        SceneLabel.Text = status;
        SceneBadge.Visibility = status.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ShowNote(string? note)
    {
        if (note == null)
        {
            NoteText.Text = "";
            NoteKickerRow.Visibility = Visibility.Collapsed;
            _noteExpiresAt = 0;
            CollapseBubble();
            return;
        }
        PresentNote(note, null, null, null, 0);
    }

    private void PresentNote(
        string text,
        string? kicker,
        string? glyph,
        string? accent,
        double visibleSeconds)
    {
        if (!_bubbleVisible) ExpandBubble();
        NoteText.Text = text;
        NoteKickerRow.Visibility = kicker == null ? Visibility.Collapsed : Visibility.Visible;
        if (kicker != null)
        {
            NoteKicker.Text = kicker;
            NoteGlyph.Text = glyph ?? "鲸";
            NoteBadge.Background = new WpfSolidColorBrush(
                (WpfColor)WpfColorConverter.ConvertFromString(accent ?? "#67B6B1"));
        }
        _noteExpiresAt = visibleSeconds > 0 ? _clock.Elapsed.TotalSeconds + visibleSeconds : 0;
        Note.Visibility = Visibility.Visible;
    }
    public void SetInput(string text) => PetInput.Text = text ?? "";
    public void SetInputVisible(bool visible)
    {
        _inputToggle.IsChecked = visible;
        InputBar.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        InputRow.Height = new GridLength(visible ? 62 : 0);
        Height = visible ? 282 : 220;
        if (visible && Top + Height > SystemParameters.WorkArea.Bottom)
            Top = Math.Max(SystemParameters.WorkArea.Top, SystemParameters.WorkArea.Bottom - Height);
    }

    private void ExpandBubble()
    {
        var work = SystemParameters.WorkArea;
        _bubbleOnLeft = double.IsNaN(Left) || Left >= work.Left + BubbleWidth + 8;
        _bubbleVisible = true;
        if (_bubbleOnLeft)
        {
            Left -= BubbleWidth;
            LeadColumn.Width = new GridLength(BubbleWidth);
            TrailColumn.Width = new GridLength(PetWidth);
            System.Windows.Controls.Grid.SetColumn(Note, 0);
            System.Windows.Controls.Grid.SetColumn(PetContent, 1);
            System.Windows.Controls.Grid.SetColumn(InputBar, 1);
        }
        else
        {
            LeadColumn.Width = new GridLength(PetWidth);
            TrailColumn.Width = new GridLength(BubbleWidth);
            System.Windows.Controls.Grid.SetColumn(PetContent, 0);
            System.Windows.Controls.Grid.SetColumn(InputBar, 0);
            System.Windows.Controls.Grid.SetColumn(Note, 1);
        }
        Width = PetWidth + BubbleWidth;
    }

    private void CollapseBubble()
    {
        if (!_bubbleVisible) return;
        if (_bubbleOnLeft)
        {
            Left += BubbleWidth;
        }
        LeadColumn.Width = new GridLength(0);
        TrailColumn.Width = new GridLength(PetWidth);
        System.Windows.Controls.Grid.SetColumn(PetContent, 1);
        System.Windows.Controls.Grid.SetColumn(InputBar, 1);
        System.Windows.Controls.Grid.SetColumn(Note, 0);
        Note.Visibility = Visibility.Collapsed;
        _noteExpiresAt = 0;
        Width = PetWidth;
        _bubbleVisible = false;
    }
    internal void CheckDefaultWhale()
    {
        SetSpirit(SpiritAsset.DefaultWhale());
        if (_gestures.Items.Count < 10 || !SkiaPetRenderer.HasWhalePoses)
            throw new InvalidDataException("鲸鲸小剧场资源不完整。");
        _renderer.Render(.35f);
        var surface = (System.Windows.Media.Imaging.BitmapSource)_renderer.Surface;
        var pixels = new byte[surface.PixelWidth * surface.PixelHeight * 4];
        surface.CopyPixels(pixels, surface.PixelWidth * 4, 0);
        if (Enumerable.Range(0, pixels.Length / 4).Count(i => pixels[i * 4 + 3] > 100) < 3000)
            throw new InvalidDataException("鲸鲸默认形象为空。");
    }

    public void SetSpirit(SpiritAsset? asset)
    {
        _spirit = asset;
        _renderer.SetSpirit(asset);
        _gestures.Items.Clear();
        _gestures.Icon = asset?.ArchetypeId == "tide"
            ? new System.Windows.Controls.Image { Width = 26, Height = 26, Margin = new Thickness(-5, -3, 0, -3),
                Source = SkiaPetRenderer.Thumbnail(CompanionActionId.LanternGreeting) }
            : "\uE899";
        if (asset?.ArchetypeId == "tide")
        {
            _gestures.Header = "鲸鲸的小剧场";
            _gestures.ToolTip = "十个小动作，点开就能看鲸鲸演给你。";
            foreach (var preset in CompanionActionPresets.All) AddWhalePreview(preset);
        }
        else if (asset?.ArchetypeId == "fish")
        {
            _gestures.Header = "鱼宝的浅水湾";
            AddPreview("跃出水面", PetExpression.Happy, PetMotionCue.Play);
            AddPreview("吐一串泡泡", PetExpression.Curious, PetMotionCue.Observe);
            AddPreview("潜入浅水", PetExpression.Caring, PetMotionCue.Rest);
        }
        else
        {
            _gestures.Header = "互动";
            if (ArchetypeCatalog.ActionFor(asset?.ArchetypeId) is { } action)
                AddPreview(action.Name, action.Expression, action.Motion);
            AddPreview("打个招呼", PetExpression.Happy, PetMotionCue.Play);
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
        if (_noteExpiresAt > 0) ShowNote(null);
        _returnAt = 0;
        _renderer.PreviewDance = false;
        _renderer.PreviewAction = CompanionActionId.None;
        _renderer.SetSpeaking(false);
        _renderer.Apply(face, motion, _reducedMotion);
        _animationStartedAt = _clock.Elapsed.TotalSeconds;
        _renderer.Render(.35f);
        _frozen = freeze;
        if (freeze) _frameTimer.Stop();
        else _frameTimer.Start();
        _gestures.IsEnabled = !freeze;
    }

    private WpfContextMenu BuildMenu()
    {
        var menu = new WpfContextMenu();
        _inputToggle.Click += (_, _) => ChangeInputVisibility(_inputToggle.IsChecked);
        var reduceMotion = new WpfMenuItem
        {
            Header = "减少动态效果",
            IsCheckable = true,
            IsChecked = _reducedMotion
        };
        reduceMotion.Click += (_, _) =>
        {
            _reducedMotion = reduceMotion.IsChecked;
            _renderer.Apply(PetExpression.Neutral, PetMotionCue.Breathe, _reducedMotion);
            _renderer.PreviewDance = false;
            _renderer.PreviewAction = CompanionActionId.None;
            _animationStartedAt = _clock.Elapsed.TotalSeconds;
        };
        PetCommands.Build(this, menu, _gestures, _inputToggle,
            command => CommandRequested?.Invoke(command), () => ActiveMode?.Invoke(), () => TalkRequested?.Invoke(),
            reduceMotion, () => CommonStoryActive?.Invoke() == true,
            voiceMode: () => VoiceMode?.Invoke() ?? VoiceSessionMode.Off);
        return menu;
    }

    private void AddPreview(string header, PetExpression expression, PetMotionCue motion, bool dance = false)
    {
        var item = new WpfMenuItem { Header = header, Style = (Style)FindResource("SeaActionItemStyle") };
        item.Click += (_, _) =>
        {
            if (_frozen) return;
            _renderer.PreviewDance = dance && !_reducedMotion;
            _renderer.Apply(expression, motion, _reducedMotion);
            _animationStartedAt = _clock.Elapsed.TotalSeconds;
            _returnAt = _animationStartedAt + (dance ? 7.68 : 4.5);
        };
        _gestures.Items.Add(item);
    }

    private void AddWhalePreview(CompanionActionPreset preset)
    {
        var card = new System.Windows.Controls.Grid { Width = 286 };
        card.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = GridLength.Auto });
        card.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition());
        var badge = new System.Windows.Controls.Border
        {
            Width = 42, Height = 42, Margin = new Thickness(0, 0, 10, 0),
            CornerRadius = new CornerRadius(12),
            Background = new WpfSolidColorBrush(WpfColor.FromRgb(238, 248, 251)),
            Child = new System.Windows.Controls.Image { Source = SkiaPetRenderer.Thumbnail(preset.Id) }
        };
        card.Children.Add(badge);
        var words = new System.Windows.Controls.StackPanel
        {
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        };
        words.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = preset.Title,
            Foreground = new WpfSolidColorBrush(WpfColor.FromRgb(35, 70, 83)),
            FontSize = 13,
            FontWeight = WpfFontWeights.SemiBold
        });
        words.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = preset.Tagline,
            Foreground = new WpfSolidColorBrush(WpfColor.FromRgb(103, 128, 132)),
            FontSize = 10.5,
            Margin = new Thickness(0, 2, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        System.Windows.Controls.Grid.SetColumn(words, 1);
        card.Children.Add(words);

        var item = new WpfMenuItem
        {
            Header = card,
            Style = (Style)FindResource("SeaActionItemStyle"),
            ToolTip = preset.Tagline
        };
        item.Click += (_, _) =>
        {
            PlayAction(preset);
            ActionRequested?.Invoke(preset);
        };
        _gestures.Items.Add(item);
    }

    public void PlayAction(CompanionActionPreset preset, string? message = null)
    {
        if (_frozen) return;
        _renderer.PreviewDance = false;
        _renderer.PreviewAction = preset.Id;
        _renderer.Apply(preset.Expression, preset.Motion, _reducedMotion);
        _animationStartedAt = _clock.Elapsed.TotalSeconds;
        _returnAt = 0; // 保留插画直到下一次轮播或用户互动，气泡仍按时收起。
        PresentNote(message ?? preset.Tagline, preset.Title, preset.Glyph, preset.Accent,
            preset.DurationSeconds + 1.2);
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
        if (_noteExpiresAt > 0 && now >= _noteExpiresAt)
        {
            NoteText.Text = "";
            NoteKickerRow.Visibility = Visibility.Collapsed;
            _noteExpiresAt = 0;
            CollapseBubble();
        }
        if (_returnAt > 0 && now >= _returnAt)
        {
            _returnAt = 0;
            _renderer.PreviewDance = false;
            _renderer.PreviewAction = CompanionActionId.None;
            _renderer.Apply(PetExpression.Neutral, PetMotionCue.Breathe, _reducedMotion);
            _animationStartedAt = now;
        }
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

        var petOffset = _bubbleVisible && _bubbleOnLeft ? BubbleWidth : 0d;
        var local = PointFromScreen(new System.Windows.Point(cursor.X, cursor.Y));
        var overPet = local.X >= petOffset + 30 && local.X < petOffset + 250 && local.Y >= 0 && local.Y < 220 &&
            _hitRegion.IsHit((local.X - petOffset - 30) / 220d, local.Y / 220d);
        var overInput = local.X >= petOffset + 8 && local.X < petOffset + PetWidth - 8 &&
            local.Y >= 220 && local.Y < ActualHeight;
        if (!overPet && !overInput)
        {
            SetClickThrough(enabled: true);
            return;
        }
        SetClickThrough(false);
    }

    private void PetTalk_Click(object sender, RoutedEventArgs e) => TalkRequested?.Invoke();

    private void CollapseInput_Click(object sender, RoutedEventArgs e) => ChangeInputVisibility(false);

    private void ChangeInputVisibility(bool visible)
    {
        SetInputVisible(visible);
        InputVisibilityChanged?.Invoke(visible);
    }

    private void PetSend_Click(object sender, RoutedEventArgs e) => SubmitPetInput();

    private void PetInput_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        SubmitPetInput();
    }

    private void SubmitPetInput()
    {
        var text = PetInput.Text.Trim();
        if (text.Length == 0)
        {
            PetInput.Focus();
            return;
        }
        PetInput.Clear();
        MessageSubmitted?.Invoke(text);
    }

    private void PetInput_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) =>
        InputHint.Visibility = PetInput.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void PetInput_Click(object sender, MouseButtonEventArgs e)
    {
        Activate();
        PetInput.Focus();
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
        MenuTarget = Youling.Infrastructure.Windows.UiAutomation.WindowsForegroundWindowAccessor.GetForegroundWindowHandle().ToInt64();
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
