using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Wpf;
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
    private readonly Dictionary<string, (string Name, string Story, int Temper, int Style, double Face)> _drafts = new();
    private string Mode => _artMode ? "art" : _modelMode ? "model" : _ideaMode ? "idea" : "photo";
    private bool _loadedModel;
    private bool _loadingModel;
    private bool _artMode;
    private byte[]? _art;
    private string _artId = "";
    private bool _ideaMode;
    private bool _modelMode;
    private string _modelFile = "";
    private byte[]? _modelPreviewPng;
    private WebView2? _modelView;
    private VrmWebViewHost? _vrmHost;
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

        Reset.IsEnabled = _existing;
        PetName.Text = profile.Name;
        Face.Value = asset?.FaceY ?? 50;
        StyleChoice.SelectedIndex = asset?.Style ?? 0;
        Temper.SelectedIndex = asset?.Temperament ?? 0;
        Story.Text = asset?.Story ?? "";
        _png = asset?.Png;
        _modelFile = asset?.ModelFile ?? "";
        _modelPreviewPng = _modelFile.Length > 0 ? asset?.Png : null;
        _modelMode = _modelFile.Length > 0;
        Persona.ItemsSource = Personas.Select(x => x.Name).ToArray();
        Persona.SelectedIndex = 0;
        _ideaMode = true;
        _modelMode = false;
        if (asset != null)
        {
            if (asset.ArchetypeId.StartsWith("art-", StringComparison.Ordinal))
            {
                _art = asset.Png;
                _artId = asset.ArchetypeId;
                Credits.Text = asset.Credit;
            }
            var kind = _art != null ? "art" : _modelFile.Length > 0 ? "model" : asset.ArchetypeId.Length > 0 ? "idea" : "photo";
            _drafts[kind] = (profile.Name, asset.Story, asset.Temperament, asset.Style, asset.FaceY);
            if (kind == "photo") _photoPng = asset.Png;
        }
        var bunny = ArchetypeCatalog.Match("") with { Name = "星愿兔", Summary = "会把没说完的心事，悄悄收进星星里。" };
        var cards = ArchetypeCatalog.All.Append(bunny).ToArray();
        foreach (var item in cards)
        {
            using var stream = new MemoryStream(ArchetypeArtwork.Render(item));
            var image = new System.Windows.Media.Imaging.BitmapImage();
            image.BeginInit();
            image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.DecodePixelWidth = 220;
            image.EndInit();
            var panel = new System.Windows.Controls.StackPanel();
            panel.Children.Add(new System.Windows.Controls.Image { Source = image, Height = 92 });
            panel.Children.Add(new System.Windows.Controls.TextBlock { Text = item.Name, TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0,5,0,0) });
            var choice = new WpfButton { Content = panel, Tag = item, Margin = new Thickness(4),
                Padding = new Thickness(2,7,2,7), FontSize = 11.5, ToolTip = item.Summary };
            choice.Click += Preset_Click;
            PresetPanel.Children.Add(choice);
        }
        _ready = true;
        UpdateModePanels();
        ApplyArchetype(cards.FirstOrDefault(x => x.Id == asset?.ArchetypeId) ?? cards[0],
            "也可以写下偏好，比如「安静的修仙少年」。");
        RestoreDraft();
        if (_art != null) Mode_Click(ArtButton, new RoutedEventArgs());
        Closed += (_, _) => { _stop.Cancel(); _vrmHost?.Dispose(); _renderer.Dispose(); };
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
        _artMode ? _artId : _ideaMode ? _selectedArchetype?.Id ?? "" : "", _modelMode ? _modelFile : "",
        _artMode || _ideaMode, _artMode ? Credits.Text.Trim() : "");

    private void RestoreDraft()
    {
        if (_drafts.TryGetValue(Mode, out var draft))
        {
            PetName.Text = draft.Name;
            Story.Text = draft.Story;
            Temper.SelectedIndex = draft.Temper;
            StyleChoice.SelectedIndex = draft.Style;
            Face.Value = draft.Face;
        }
        else if (!_ideaMode)
        {
            PetName.Text = Profile.Name;
            Story.Clear();
            Temper.SelectedIndex = StyleChoice.SelectedIndex = 0;
            Face.Value = 50;
        }
        Refresh();
    }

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
            if (Mode == "photo") _png = _photoPng;
        }
        catch (InvalidDataException) { _photoPng = null; if (Mode == "photo") _png = null; Status.Text = "轮廓过小，请降低去背景强度。"; }
        Refresh();
    }

    private void Refresh()
    {
        if (_modelMode)
        {
            Save.IsEnabled = _loadedModel && VrmModelStore.IsStored(_modelFile);
            Empty.Visibility = string.IsNullOrEmpty(_modelFile) ? Visibility.Visible : Visibility.Collapsed;
            Preview.Visibility = Visibility.Collapsed;
            if (_modelView != null)
                _modelView.Visibility = string.IsNullOrEmpty(_modelFile) ? Visibility.Collapsed : Visibility.Visible;
            return;
        }
        if (_modelView != null) _modelView.Visibility = Visibility.Collapsed;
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
        _drafts[Mode] = (PetName.Text, Story.Text, Temper.SelectedIndex, StyleChoice.SelectedIndex, Face.Value);
        _artMode = sender == ArtButton;
        _ideaMode = sender == IdeaModeButton;
        _modelMode = sender == ModelModeButton;
        UpdateModePanels();
        _png = _artMode ? _art : _modelMode ? _modelPreviewPng : _ideaMode ? _archetypePng : _photoPng;
        MatchInfo.Visibility = _ideaMode ? Visibility.Visible : Visibility.Collapsed;
        RestoreDraft();
        Status.Text = _artMode ? "立绘只在本机显示。聊天使用名字和故事，形象不绑定模型服务。" : _modelMode
            ? "只导入你拥有许可的 VRM。模型保存在本机，不上传到云端。"
            : _ideaMode
                ? "写下外形、性格或喜欢的角色气质，我会匹配一个原创造型与故事。"
                : "选择照片后在本机抠图；点击识别特征并确认后才发送物品图。";
        if (_modelMode && !string.IsNullOrEmpty(_modelFile)) _ = EnsureVrmPreviewAsync();
        Refresh();
    }

    private void UpdateModePanels()
    {
        ArtPanel.Visibility = _artMode ? Visibility.Visible : Visibility.Collapsed;
        ArtButton.ClearValue(FrameworkElement.StyleProperty);
        FacePanel.Visibility = _artMode || _ideaMode || _modelMode ? Visibility.Collapsed : Visibility.Visible;
        PhotoPanel.Visibility = _artMode || _modelMode || _ideaMode ? Visibility.Collapsed : Visibility.Visible;
        IdeaPanel.Visibility = _ideaMode ? Visibility.Visible : Visibility.Collapsed;
        ModelPanel.Visibility = _modelMode ? Visibility.Visible : Visibility.Collapsed;
        PhotoModeButton.ClearValue(FrameworkElement.StyleProperty);
        IdeaModeButton.ClearValue(FrameworkElement.StyleProperty);
        ModelModeButton.ClearValue(FrameworkElement.StyleProperty);
        (_artMode ? ArtButton : _modelMode ? ModelModeButton : _ideaMode ? IdeaModeButton : PhotoModeButton)
            .SetResourceReference(FrameworkElement.StyleProperty, "Primary");
    }

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is WpfButton { Tag: ArchetypeProfile profile })
        {
            if (!string.IsNullOrWhiteSpace(DescriptionBox.Text)) DescriptionBox.Clear();
            ApplyArchetype(profile, "选好了？给它取个名字吧。");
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
            ? "用星愿兔的外形，配上你写下的故事。"
            : $"匹配到「{profile.Name}」的气质：{profile.Summary}";
        ApplyArchetype(profile, message);
    }

    private async void PickModel_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "授权 VRM 模型|*.vrm;*.glb", Multiselect = false, Title = "选择你拥有使用许可的 VRM 模型"
        };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            var info = VrmModelStore.Import(picker.FileName);
            _loadedModel = false;
            _modelFile = info.StoredFile;
            _modelPreviewPng = null;
            _modelMode = true;
            _ideaMode = false;
            UpdateModePanels();
            if (string.IsNullOrWhiteSpace(PetName.Text) || PetName.Text == "小绒")
                PetName.Text = info.DisplayName[..Math.Min(10, info.DisplayName.Length)];
            if (string.IsNullOrWhiteSpace(Story.Text))
                Story.Text = $"来自用户导入并确认授权的 VRM 模型「{info.DisplayName}」。可以在故事与说话气质里补充它的性格。";
            ModelInfo.Text = $"已保存在本机：{info.DisplayName}\n" +
                $"作者：{(info.Authors.Count == 0 ? "模型未声明" : string.Join("、", info.Authors))}\n" +
                $"许可：{info.LicenseUrl}\n商业使用：{info.CommercialUsage} · 修改：{info.Modification} · 分发：{info.Redistribution}";
            MatchInfo.Text = "模型已保存在本机并只用于本应用。具体授权范围以模型内嵌元数据和作者许可为准。";
            Status.Text = "正在加载 VRM 骨骼、贴图与表情…";
            Refresh();
            await EnsureVrmPreviewAsync();
            if (_loadedModel) Status.Text = "VRM 已成功加载。可双击预览摸头，或保存后带到桌面。";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
            or InvalidOperationException or COMException or TimeoutException)
        {
            Status.Text = "模型无法导入：" + ex.Message;
        }
    }

    private async Task EnsureVrmPreviewAsync()
    {
        if (_loadedModel || _loadingModel || string.IsNullOrEmpty(_modelFile) || !VrmModelStore.IsStored(_modelFile)) return;
        _loadingModel = true;
        PickModelButton.IsEnabled = false;
        try
        {
            if (_modelView == null)
            {
                _modelView = new WebView2
                {
                    Visibility = Visibility.Visible,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
                    VerticalAlignment = System.Windows.VerticalAlignment.Stretch, Margin = new Thickness(8)
                };
                System.Windows.Controls.Panel.SetZIndex(_modelView, 10);
                PreviewStage.Children.Add(_modelView);
                _vrmHost = await VrmWebViewHost.CreateAsync(_modelView);
                _vrmHost.PatRequested += async () =>
                    await _vrmHost.SetStateAsync(new VrmRenderState("happy", "play", false, ""));
            }
            var loaded = await _vrmHost!.LoadModelAsync(_modelFile, _stop.Token);
            if (!loaded) throw new InvalidDataException("模型不是有效的 VRM，或包含无法读取的扩展。");
            await _vrmHost.SetStateAsync(new VrmRenderState("neutral", "breathe", false, ""));
            _loadedModel = true;
            Refresh();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException
            or COMException or TimeoutException or OperationCanceledException)
        {
            Status.Text = "VRM 预览未能加载：" + ex.Message;
        }
        finally { _loadingModel = false; PickModelButton.IsEnabled = true; }
    }

    private void ApplyArchetype(ArchetypeProfile profile, string message)
    {
        foreach (WpfButton card in PresetPanel.Children)
        {
            if (card.Tag is not ArchetypeProfile item) continue;
            bool selected = item.Id == profile.Id;
            card.Background = new System.Windows.Media.SolidColorBrush(selected
                ? System.Windows.Media.Color.FromRgb(228,236,255) : System.Windows.Media.Color.FromRgb(248,249,253));
            card.BorderBrush = selected ? System.Windows.Media.Brushes.SlateBlue : System.Windows.Media.Brushes.Transparent;
        }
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
            Status.Text = "正在识别外观特征…";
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
        if (WpfMessageBox.Show(this,"移除当前物灵图片与故事，恢复鲸鲸形象？记忆和日记保留。","鲸鲸在场",MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        try { SpiritAsset.Reset(); DialogResult = true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status.Text = "无法移除，请检查存储权限。"; }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_modelMode)
        {
            if (!_loadedModel || !VrmModelStore.IsStored(_modelFile)) return;
            await EnsureVrmPreviewAsync();
            if (_vrmHost == null || _modelView == null) return;
            try
            {
                if (!_modelMode) return;
                _modelPreviewPng = await _vrmHost.CapturePngAsync();
                if (!_modelMode || !_loadedModel) return;
                _png = _modelPreviewPng;
            }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException
                or COMException or TimeoutException)
            {
                Status.Text = "没有取得模型预览，请等待模型完全显示后再保存。";
                return;
            }
        }
        else if (_png == null) return;
        if (string.IsNullOrWhiteSpace(PetName.Text) || !PetName.Text.Trim().All(char.IsLetterOrDigit))
        { Status.Text = "名字可用中文、字母和数字，最多 10 个字。"; return; }
        if (_existing && (_artMode || _photo != null || _archetypePng != null ||
            (_modelMode && !string.IsNullOrEmpty(_modelFile))) &&
            WpfMessageBox.Show(this,"替换当前外观和故事？现有记忆和日记仍会保留。","鲸鲸在场",MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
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
