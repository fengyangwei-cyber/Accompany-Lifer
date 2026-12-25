using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using SkiaSharp;
using Youling.Application.Expressions;
using Youling.Desktop.Integration;
using Youling.Desktop.Rendering;
using Youling.Renderer.Rig;
using WpfButton = System.Windows.Controls.Button;
using WpfMessageBox = System.Windows.MessageBox;

namespace Youling.Desktop;

internal partial class HatchWindow : Window
{
    private readonly SkiaPetRenderer _renderer;
    private readonly DialogueClient? _dialogue;
    private readonly CancellationTokenSource _stop = new();
    private readonly bool _existing;
    private PhotoSubject? _photo;
    private byte[]? _photoPng;
    private byte[]? _archetypePng;
    private ArchetypeProfile? _selectedArchetype;
    private readonly string _initialArchetypeId;
    private bool _ideaMode;
    private byte[]? _png;
    private int _generation;
    private bool _ready;
    public CompanionPreferences Profile { get; private set; }

    public HatchWindow(CompanionPreferences profile, SpiritAsset? asset, DialogueClient? dialogue)
    {
        InitializeComponent();
        Profile = profile;
        _dialogue = dialogue;
        var manifest = new RigAssetLibrary().LoadAsync(Path.Combine(AppContext.BaseDirectory,"assets","rigs","probe-sprite"))
            .AsTask().GetAwaiter().GetResult();
        _renderer = new(manifest, 440, 440);
        Preview.Source = _renderer.Surface;
        _existing = asset != null;
        _initialArchetypeId = asset?.ArchetypeId ?? "";
        Reset.IsEnabled = _existing;
        PetName.Text = profile.Name;
        Face.Value = asset?.FaceY ?? 50;
        StyleChoice.SelectedIndex = asset?.Style ?? 0;
        Temper.SelectedIndex = asset?.Temperament ?? 0;
        Story.Text = asset?.Story ?? "";
        _png = asset?.Png;
        foreach (var item in ArchetypeCatalog.All)
        {
            var choice = new WpfButton
            {
                Content = item.Name, Tag = item.Id, Margin = new Thickness(0, 0, 6, 6),
                Padding = new Thickness(10, 5, 10, 5), FontSize = 12
            };
            choice.Click += Preset_Click;
            PresetPanel.Children.Add(choice);
        }
        _ready = true;
        PhotoModeButton.SetResourceReference(FrameworkElement.StyleProperty, "Primary");
        Status.Text = "物品抠图在本机完成；也可以直接选择或描述一个喜欢的角色原型。";
        Refresh();
        Closed += (_, _) => { _stop.Cancel(); _renderer.Dispose(); };
    }

    private void Pick_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.OpenFileDialog
            { Multiselect = true, Filter = "照片|*.jpg;*.jpeg;*.png;*.webp" };
        if (picker.ShowDialog(this) != true) return;
        if (picker.FileNames.Length > 5) { Status.Text = "每次最多选择 5 张。"; return; }
        Choice.ItemsSource = picker.FileNames.Select((file,i) => new { Label = $"照片 {i+1}   ·   {Path.GetFileName(file)}", Path = file }).ToArray();
        Choice.DisplayMemberPath = "Label";
        Choice.SelectedValuePath = "Path";
        Choice.SelectedIndex = 0;
    }

    private async void SelectPhoto(object sender, RoutedEventArgs e)
    {
        if (Choice.SelectedValue is not string file) return;
        var id = ++_generation;
        _photo = null;
        _photoPng = null;
        _png = null;
        Refresh();
        Status.Text = "正在提取物品轮廓…";
        try
        {
            var subject = await Task.Run(() => PhotoSubject.Open(file));
            if (_stop.IsCancellationRequested || id != _generation) return;
            _photo = subject;
            Status.Text = subject.Mask == null ? "未能抠图，保留原背景。请检查抠图组件。" : "已提取轮廓。可调节五官和背景，或换一张照片。";
            UpdateCut();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException
            or InvalidOperationException or System.Runtime.InteropServices.COMException)
        { if (id == _generation) Status.Text = "照片无法处理。请使用 24 MB 以内的常规图片。"; }
    }

    private SpiritAsset Current => new(_png!, Story.Text.Trim(), (int)Face.Value,
        Math.Max(0,StyleChoice.SelectedIndex), Math.Max(0,Temper.SelectedIndex),
        _ideaMode ? _selectedArchetype?.Id ?? _initialArchetypeId
            : _photoPng != null ? "" : _initialArchetypeId);

    private void Adjust(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        if (sender == Cut) UpdateCut();
        else Refresh();
    }

    private void UpdateCut()
    {
        try
        {
            _photoPng = _photo?.Cut((int)Cut.Value);
            if (!_ideaMode) _png = _photoPng;
        }
        catch (InvalidDataException) { _photoPng = null; if (!_ideaMode) _png = null; Status.Text = "轮廓过小，请降低去背景强度。"; }
        Refresh();
    }

    private void Refresh()
    {
        Save.IsEnabled = _png != null;
        Analyze.IsEnabled = _dialogue != null && _png != null;
        Cut.IsEnabled = _photo?.Mask != null;
        Empty.Visibility = _png == null ? Visibility.Visible : Visibility.Collapsed;
        Preview.Visibility = _png == null ? Visibility.Collapsed : Visibility.Visible;
        if (_png == null) return;
        _renderer.SetSpirit(Current);
        _renderer.Render(.3f);
    }

    private void Mode_Click(object sender, RoutedEventArgs e)
    {
        _ideaMode = sender == IdeaModeButton;
        PhotoPanel.Visibility = _ideaMode ? Visibility.Collapsed : Visibility.Visible;
        IdeaPanel.Visibility = _ideaMode ? Visibility.Visible : Visibility.Collapsed;
        PhotoModeButton.ClearValue(FrameworkElement.StyleProperty);
        IdeaModeButton.ClearValue(FrameworkElement.StyleProperty);
        (_ideaMode ? IdeaModeButton : PhotoModeButton)
            .SetResourceReference(FrameworkElement.StyleProperty, "Primary");
        _png = _ideaMode ? _archetypePng : _photoPng;
        Status.Text = _ideaMode
            ? "写下外形、性格或喜欢的角色气质，我会匹配一个原创造型与故事。"
            : "选择照片后在本机抠图；点击 DeepSeek 识别并确认后才发送物品图。";
        Refresh();
    }

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is WpfButton { Tag: string id } && ArchetypeCatalog.Find(id) is { } profile)
        {
            if (!string.IsNullOrWhiteSpace(DescriptionBox.Text)) DescriptionBox.Clear();
            ApplyArchetype(profile, "已选择一种气质。可以继续改写故事、性格和配色。");
        }
    }

    private void Match_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(DescriptionBox.Text))
        {
            Status.Text = "写一点它在你心里的样子吧，例如“慢吞吞、爱吃又粘人的大肥鱼”。";
            DescriptionBox.Focus();
            return;
        }
        var profile = ArchetypeCatalog.Match(DescriptionBox.Text);
        var message = profile.Id == "spirit"
            ? "没有套用固定模板，按你的描述生成了一个原创小灵。你可以继续调整。"
            : $"匹配到「{profile.Name}」的气质：{profile.Summary}";
        ApplyArchetype(profile, message);
    }

    private void ApplyArchetype(ArchetypeProfile profile, string message)
    {
        _archetypePng = ArchetypeArtwork.Render(profile);
        _selectedArchetype = profile;
        _png = _archetypePng;
        PetName.Text = profile.Name;
        Story.Text = profile.Story;
        Temper.SelectedIndex = Math.Clamp(profile.Temperament, 0, 2);
        StyleChoice.SelectedIndex = Math.Clamp(profile.Style, 0, 2);
        Face.Value = Math.Clamp(profile.FaceY, 10, 90);
        var bond = CharacterBondStore.Get(profile.Id);
        MatchInfo.Text = $"{profile.Name}\n{profile.Summary}\n推荐声音：{profile.RecommendedVoice}" +
            $"\n当前关系：{CharacterBondStore.DescribeCount(bond.Interactions)}（{bond.Interactions} 次互动）";
        Status.Text = message;
        Refresh();
    }

    private async void Analyze_Click(object sender, RoutedEventArgs e)
    {
        if (_dialogue == null || _png == null) return;
        if (WpfMessageBox.Show(this, "仅发送当前物品图给 DeepSeek，按 API 计费。画面可能包含未去掉的背景。将用识别结果建议五官与颜色，已有故事保持不变。", "识别特征",
                MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        var current = _png;
        try
        {
            using var body = SKBitmap.Decode(current);
            using var white = new SKBitmap(body.Width, body.Height);
            using var canvas = new SKCanvas(white);
            canvas.Clear(SKColors.White);
            canvas.DrawBitmap(body,0,0);
            using var jpeg = white.Encode(SKEncodedImageFormat.Jpeg,82);
            if (jpeg.Size > 524288) throw new InvalidDataException();
            Analyze.IsEnabled = false;
            Status.Text = "DeepSeek 正在识别外观特征…";
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(45));
            var answer = await _dialogue.AskAsync("观察物品。只返回 JSON 对象，不用代码块。features 是中文字符串，50字内写出物品及三个可见特征。faceY 是放置眼睛且不遮挡标志的纵向百分数整数20至80。style 是配色整数，0黄1绿2粉。", timeout.Token,
                jpeg: Convert.ToBase64String(jpeg.ToArray()));
            if (_stop.IsCancellationRequested || current != _png) return;
            var first = answer.IndexOf('{');
            var last = answer.LastIndexOf('}');
            if (first < 0 || last <= first) throw new InvalidDataException();
            using var doc = JsonDocument.Parse(answer[first..(last+1)]);
            var features = doc.RootElement.GetProperty("features").GetString();
            if (features is not { Length: > 0 and <= 160 }) throw new InvalidDataException();
            Face.Value = Math.Clamp(doc.RootElement.GetProperty("faceY").GetInt32(),20,80);
            StyleChoice.SelectedIndex = Math.Clamp(doc.RootElement.GetProperty("style").GetInt32(),0,2);
            if (string.IsNullOrWhiteSpace(Story.Text)) Story.Text = features;
            Status.Text = features;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or InvalidOperationException
            or HttpRequestException or OperationCanceledException or KeyNotFoundException or FormatException)
        { Status.Text = "没有拿到可用建议，仍可手动编辑并保存。"; }
        finally { if (!_stop.IsCancellationRequested) Refresh(); }
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (WpfMessageBox.Show(this,"移除当前物灵图片与故事，恢复布偶？记忆和日记保留。","有灵",MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        try { SpiritAsset.Reset(); DialogResult = true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status.Text = "无法移除，请检查存储权限。"; }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_png == null) return;
        if (string.IsNullOrWhiteSpace(PetName.Text) || !PetName.Text.Trim().All(char.IsLetterOrDigit))
        { Status.Text = "名字可用中文、字母和数字，最多 10 个字。"; return; }
        if (_existing && (_photo != null || _archetypePng != null) &&
            WpfMessageBox.Show(this,"替换当前外观和故事？现有记忆和日记仍会保留。","有灵",MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        try
        {
            var voice = _ideaMode && _archetypePng != null && _selectedArchetype != null
                ? NeuralVoiceCatalog.Resolve(_selectedArchetype.RecommendedVoice).DisplayName
                : Profile.Voice;
            Profile = Profile with { Name = PetName.Text.Trim(), Voice = voice };
            Profile.Save();
            Current.Save();
            DialogResult = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status.Text = "无法保存，请检查存储权限。"; }
    }
}
