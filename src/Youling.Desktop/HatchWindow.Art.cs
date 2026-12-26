using System.IO;
using System.Windows;
using SkiaSharp;

namespace Youling.Desktop;

internal partial class HatchWindow
{
    private static readonly (string Name, string Story)[] Personas =
    [
        ("自己写", "在右侧展开故事与个性，写下你希望它怎么陪你。"),
        ("鲸鱼娘 · 慢热俏皮", "来自蓝色海湾的鲸鱼娘，爱吃白饭，会轻轻吐槽。你熬夜时先问进度，再陪你定一个小收尾。"),
        ("白龙娘 · 温柔可靠", "守着云端图书馆的白龙，温柔而有主见。先听你说完，再把难题拆成一个容易开始的小步骤。"),
        ("橘发书友 · 细腻耐心", "抱着一本写满便签的旧书，喜欢听你的故事，善于留意情绪，不急着给建议。"),
        ("星空猫娘 · 好奇跳脱", "爱给星星起名字，遇到难题会提出意想不到的类比，分享灵感时轻快简短。"),
        ("墨色学者 · 沉静严谨", "喜欢把观察写进黑色笔记本，说话有条理，能坦然承认不确定的事。"),
        ("金发冒险家 · 直率幽默", "爱冒险，擅长用轻松的玩笑化解压力，知道什么时候该安静陪伴。"),
        ("月光琴师 · 柔和敏锐", "在月光下写曲子，擅长捕捉细微的心情变化，愿意陪你回想一天里的小事。"),
        ("青衣扇客 · 清雅机敏", "随身带着折扇，偶尔用一句俏皮的古语，说起正事来简洁明白。")
    ];

    private void Persona_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (Persona.SelectedIndex < 0) return;
        var style = Personas[Persona.SelectedIndex];
        PersonaHint.Text = style.Story;
        if (!_ready || !_artMode) return;
        Story.Text = Persona.SelectedIndex == 0 ? "" : style.Story;
        if (Persona.SelectedIndex != 0) PetName.Text = style.Name.Split(' ')[0];
    }

    private void Archive_Click(object sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            "https://fisharchive.cc/characters") { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { Status.Text = "请用浏览器打开 fisharchive.cc/characters"; }
    }

    internal static byte[] ReadIllustration(string path)
    {
        if (new FileInfo(path).Length > 24 * 1024 * 1024) throw new InvalidDataException();
        using var stream = File.OpenRead(path);
        using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException();
        if ((long)codec.Info.Width * codec.Info.Height > 24000000) throw new InvalidDataException();
        using var source = SKBitmap.Decode(codec) ?? throw new InvalidDataException();
        var ratio = Math.Min(1d, 900d / Math.Max(source.Width, source.Height));
        using var small = source.Resize(new SKImageInfo(Math.Max(1, (int)(source.Width * ratio)),
            Math.Max(1, (int)(source.Height * ratio))), new SKSamplingOptions(SKFilterMode.Linear))
            ?? throw new InvalidDataException();
        using var png = small.Encode(SKEncodedImageFormat.Png, 100) ?? throw new InvalidDataException();
        return png.ToArray();
    }

    private void Art_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.OpenFileDialog { Filter = "角色立绘|*.png;*.webp;*.jpg;*.jpeg" };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            _art = _png = ReadIllustration(picker.FileName);
            _artId = "art-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(_art))[..20];
            Credits.Clear();
            Status.Text = "已载入立绘，可选择说话风格或自己写故事。";
            Refresh();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        { Status.Text = "图片无法打开，请选用 24 MB、2400 万像素以内的静态立绘。"; }
    }
}
