using System.Runtime.InteropServices;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Youling.Application.Expressions;
using Youling.Desktop.Integration;
using Youling.Desktop.Rendering;
using WpfContextMenu = System.Windows.Controls.ContextMenu;
using WpfMenuItem = System.Windows.Controls.MenuItem;

namespace Youling.Desktop;

public partial class VrmPetWindow : Window, ICompanionPetWindow
{
    internal bool IsReady => _host != null;
    private readonly WpfContextMenu _menu = new();
    private VrmWebViewHost? _host;
    private SpiritAsset? _spirit;
    private string _emotion = "neutral";
    private string _motion = "breathe";
    private bool _speaking;
    private string? _note;
    private bool _loading;

    public event Action? TalkRequested;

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
        if (IsLoaded) _ = EnsureLoadedAsync();
    }

    public void ShowNote(string? note)
    {
        _note = note;
        if (_host != null) _ = _host.ExecuteAsync($"window.youlingVrm.showNote({System.Text.Json.JsonSerializer.Serialize(note ?? "")})");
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
            _host.PatRequested += () => React(PetExpression.Happy, PetMotionCue.Play, false);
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
        AddAction("待机", "neutral", "breathe");
        AddAction("观察", "curious", "observe");
        AddAction("开心", "happy", "play");
        AddAction("安静陪伴", "caring", "settle");
        var talk = new WpfMenuItem { Header = "说话 · DeepSeek 转写" };
        talk.Click += (_, _) => TalkRequested?.Invoke();
        _menu.Items.Add(talk);
        var close = new WpfMenuItem { Header = "收起伙伴" };
        close.Click += (_, _) => Close();
        _menu.Items.Add(new Separator());
        _menu.Items.Add(close);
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
        _menu.Items.Add(item);
    }

    private void OpenMenu(int x, int y)
    {
        _menu.PlacementTarget = this;
        _menu.Placement = PlacementMode.Relative;
        _menu.HorizontalOffset = x;
        _menu.VerticalOffset = y;
        _menu.IsOpen = true;
    }
}
