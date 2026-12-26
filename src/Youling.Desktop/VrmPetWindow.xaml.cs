using System.Runtime.InteropServices;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Youling.Application.Expressions;
using Youling.Application.Life;
using Youling.Desktop.Integration;
using Youling.Desktop.Rendering;
using WpfContextMenu = System.Windows.Controls.ContextMenu;
using WpfMenuItem = System.Windows.Controls.MenuItem;

namespace Youling.Desktop;

public partial class VrmPetWindow : Window, ICompanionPetWindow
{
    private const double ModelWidth = 320;
    private const double BubbleWidth = 272;
    internal bool IsReady => _host != null;
    private readonly WpfContextMenu _menu = new();
    private readonly WpfMenuItem _inputToggle = new() { Header = "显示输入栏", IsCheckable = true };
    private readonly WpfMenuItem _actions = new() { Header = "鲸鲸的小剧场", Visibility = Visibility.Collapsed };
    private VrmWebViewHost? _host;
    private SpiritAsset? _spirit;
    private string _emotion = "neutral";
    private string _motion = "breathe";
    private bool _speaking;
    private string? _note;
    private bool _loading;
    private bool _bubbleVisible;
    private bool _bubbleOnLeft;

    public event Action? TalkRequested;
    public event Action<string>? MessageSubmitted;
    public event Action<PetCommand>? CommandRequested;
    public event Action<CompanionActionPreset>? ActionRequested;
    public event Action<bool>? InputVisibilityChanged;
    public Func<PetCommand?>? ActiveMode { get; set; }
    public Func<bool>? CommonStoryActive { get; set; }
    public Func<VoiceSessionMode>? VoiceMode { get; set; }
    public long MenuTarget { get; private set; }
    internal WpfContextMenu CompanionMenu => _menu;

    public VrmPetWindow()
    {
        InitializeComponent();
        BuildMenu();
        Loaded += async (_, _) => await EnsureLoadedAsync();
        Closed += (_, _) => _host?.Dispose();
    }

    public void SetCoat(int coat) { }

    public void SetSpirit(SpiritAsset? asset)
    {
        _spirit = asset;
        ConfigureActions(asset);
        if (IsLoaded) _ = EnsureLoadedAsync();
    }

    public void PlayAction(CompanionActionPreset preset, string? message = null)
    {
        React(preset.Expression, preset.Motion, false);
        ShowNote(message ?? preset.Tagline);
    }

    public void ShowNote(string? note)
    {
        _note = note;
        if (note == null)
        {
            NoteText.Text = "";
            CollapseBubble();
            return;
        }
        if (!_bubbleVisible) ExpandBubble();
        NoteText.Text = note;
        Note.Visibility = Visibility.Visible;
    }
    public void SetInput(string text) => PetInput.Text = text ?? "";
    public void SetInputVisible(bool visible)
    {
        _inputToggle.IsChecked = visible;
        InputBar.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        InputRow.Height = new GridLength(visible ? 64 : 0);
        Height = visible ? 494 : 430;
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
            TrailColumn.Width = new GridLength(ModelWidth);
            Grid.SetColumn(Note, 0);
            Grid.SetColumn(Surface, 1);
            Grid.SetColumn(InputBar, 1);
        }
        else
        {
            LeadColumn.Width = new GridLength(ModelWidth);
            TrailColumn.Width = new GridLength(BubbleWidth);
            Grid.SetColumn(Surface, 0);
            Grid.SetColumn(InputBar, 0);
            Grid.SetColumn(Note, 1);
        }
        Width = ModelWidth + BubbleWidth;
    }

    private void CollapseBubble()
    {
        if (!_bubbleVisible) return;
        if (_bubbleOnLeft) Left += BubbleWidth;
        LeadColumn.Width = new GridLength(ModelWidth);
        TrailColumn.Width = new GridLength(0);
        Grid.SetColumn(Surface, 0);
        Grid.SetColumn(InputBar, 0);
        Grid.SetColumn(Note, 1);
        Note.Visibility = Visibility.Collapsed;
        Width = ModelWidth;
        _bubbleVisible = false;
    }

    public void SetSpeaking(bool value)
    {
        _speaking = value;
        PushState();
    }

    public void React(PetExpression face, PetMotionCue motion, bool freeze)
    {
        _emotion = face switch
        {
            PetExpression.Happy => "happy", PetExpression.Caring => "caring",
            PetExpression.Curious => "curious", PetExpression.Worried => "worried",
            PetExpression.Serious or PetExpression.Focused => "serious", _ => "neutral"
        };
        _motion = motion switch
        {
            PetMotionCue.Play => "play", PetMotionCue.Observe or PetMotionCue.Approach => "observe",
            PetMotionCue.Rest or PetMotionCue.Settle or PetMotionCue.SeriousSit => "settle",
            PetMotionCue.None => "none", _ => "breathe"
        };
        PushState();
    }

    private async Task EnsureLoadedAsync()
    {
        if (_loading || _host != null || string.IsNullOrEmpty(_spirit?.ModelFile)) return;
        _loading = true;
        try
        {
            _host = await VrmWebViewHost.CreateAsync(Surface);
            _host.DragRequested += MoveBy;
            _host.PatRequested += () =>
                PlayAction(CompanionActionPresets.Get(CompanionActionId.LanternGreeting));
            _host.MenuRequested += OpenMenu;
            var loaded = await _host.LoadModelAsync(_spirit!.ModelFile, CancellationToken.None);
            if (!loaded)
            {
                ShowNote("模型未能加载，请重新导入授权文件。");
                return;
            }
            PushState();
            if (_note != null) ShowNote(_note);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException
            or COMException or TimeoutException)
        {
            ShowNote("VRM 桌面伙伴暂不可用。");
        }
        finally { _loading = false; }
    }

    private void PushState()
    {
        if (_host != null)
            _ = _host.SetStateAsync(new VrmRenderState(_emotion, _motion, _speaking, ""));
    }

    private void MoveBy(int dx, int dy)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        Left += dx / Math.Max(.1, dpi.DpiScaleX);
        Top += dy / Math.Max(.1, dpi.DpiScaleY);
    }

    private void BuildMenu()
    {
        _inputToggle.Click += (_, _) => ChangeInputVisibility(_inputToggle.IsChecked);
        PetCommands.Build(this, _menu, _actions, _inputToggle,
            command => CommandRequested?.Invoke(command), () => ActiveMode?.Invoke(), () => TalkRequested?.Invoke(),
            commonStoryActive: () => CommonStoryActive?.Invoke() == true,
            voiceMode: () => VoiceMode?.Invoke() ?? VoiceSessionMode.Off);
        ConfigureActions(null);
    }

    private void AddAction(string header, string emotion, string motion)
    {
        var item = new WpfMenuItem { Header = header };
        item.Click += (_, _) =>
        {
            _emotion = emotion;
            _motion = motion;
            _speaking = false;
            PushState();
        };
        item.Style = (Style)FindResource("SeaActionItemStyle");
        _actions.Items.Add(item);
    }

    private void ConfigureActions(SpiritAsset? asset)
    {
        var whale = asset?.ArchetypeId == "tide";
        _actions.Visibility = Visibility.Visible;
        _actions.Header = whale ? "鲸鲸的小剧场" : "互动";
        _actions.Items.Clear();
        if (!whale)
        {
            AddAction("待机", "neutral", "breathe");
            AddAction("观察", "curious", "observe");
            AddAction("开心", "happy", "play");
            AddAction("安静陪伴", "caring", "settle");
            return;
        }
        foreach (var preset in CompanionActionPresets.All)
        {
            var card = new StackPanel { Margin = new Thickness(2, 3, 6, 3) };
            card.Children.Add(new TextBlock
            {
                Text = preset.Glyph + "  " + preset.Title,
                FontWeight = FontWeights.SemiBold
            });
            card.Children.Add(new TextBlock
            {
                Text = preset.Tagline,
                FontSize = 11,
                Opacity = .68,
                Margin = new Thickness(20, 2, 0, 0)
            });
            var item = new WpfMenuItem { Header = card, ToolTip = preset.Tagline, Style = (Style)FindResource("SeaActionItemStyle") };
            item.Click += (_, _) =>
            {
                PlayAction(preset);
                ActionRequested?.Invoke(preset);
            };
            _actions.Items.Add(item);
        }
    }

    private void OpenMenu(int x, int y)
    {
        MenuTarget = Youling.Infrastructure.Windows.UiAutomation.WindowsForegroundWindowAccessor.GetForegroundWindowHandle().ToInt64();
        _menu.PlacementTarget = this;
        _menu.Placement = PlacementMode.Relative;
        _menu.HorizontalOffset = x;
        _menu.VerticalOffset = y;
        _menu.IsOpen = true;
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
        if (text.Length == 0) { PetInput.Focus(); return; }
        PetInput.Clear();
        MessageSubmitted?.Invoke(text);
    }

    private void PetInput_TextChanged(object sender, TextChangedEventArgs e) =>
        InputHint.Visibility = PetInput.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void PetInput_Click(object sender, MouseButtonEventArgs e)
    {
        Activate();
        PetInput.Focus();
    }
}
