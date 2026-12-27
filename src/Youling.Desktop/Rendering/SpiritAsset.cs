using System.IO;
using System.Text.Json;
using SkiaSharp;
using Windows.AI.MachineLearning;
using Youling.Gateway.Protocol;
using Youling.Application.Expressions;

namespace Youling.Desktop.Rendering;

public sealed record SpiritAsset(byte[] Png, string Story, int FaceY, int Style, int Temperament,
    string ArchetypeId = "", string ModelFile = "", bool Illustrated = false, string Credit = "")
{
    internal static SpiritAsset DefaultWhale()
    {
        var profile = Integration.ArchetypeCatalog.Find("tide")
            ?? throw new InvalidDataException("内置鲸鲸角色缺失。");
        return new(SkiaPetRenderer.DefaultWhalePng(), profile.Story, profile.FaceY,
            profile.Style, profile.Temperament, profile.Id, Illustrated: true);
    }

    private static string Location => Path.Combine(CloudPreferences.DirectoryPath, "spirit.json");
    public void Save() => CloudPreferences.Write(Location, JsonSerializer.SerializeToUtf8Bytes(this));
    public static void Reset() => File.Delete(Location);
    public static SpiritAsset? Load()
    {
        try
        {
            if (!File.Exists(Location)) return null;
            var asset = JsonSerializer.Deserialize<SpiritAsset>(File.ReadAllText(Location));
            if (asset is { Png.Length: > 0 and < 4000000, FaceY: >= 10 and <= 90, Style: >= 0 and <= 2 })
                return asset;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return null;
    }
}

internal sealed record PhotoSubject(int Width, int Height, SKColor[] Pixels, float[]? Mask)
{
    public static PhotoSubject Open(string path)
    {
        if (new FileInfo(path).Length > 24 * 1024 * 1024) throw new InvalidDataException();
        using var codec = SKCodec.Create(path) ?? throw new InvalidDataException();
        if ((long)codec.Info.Width * codec.Info.Height > 50000000) throw new InvalidDataException();
        var size = codec.GetScaledDimensions(Math.Min(1f, 900f / Math.Max(codec.Info.Width, codec.Info.Height)));
        using var raw = SKBitmap.Decode(codec, new SKImageInfo(size.Width, size.Height)) ?? throw new InvalidDataException();
        var rotate = codec.EncodedOrigin switch
        {
            SKEncodedOrigin.RightTop => 90, SKEncodedOrigin.LeftBottom => -90,
            SKEncodedOrigin.BottomRight => 180, _ => 0
        };
        var ratio = Math.Min(1d, 720d / Math.Max(raw.Width, raw.Height));
        var w = Math.Max(1,(int)(raw.Width * ratio));
        var h = Math.Max(1,(int)(raw.Height * ratio));
        using var source = Math.Abs(rotate) == 90 ? new SKBitmap(h,w) : new SKBitmap(w,h);
        using (var canvas = new SKCanvas(source))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.Translate(source.Width / 2f, source.Height / 2f);
            canvas.RotateDegrees(rotate);
            canvas.DrawBitmap(raw, new SKRect(-w/2f,-h/2f,w/2f,h/2f));
        }
        var pixels = source.Pixels;
        if (pixels.Count(c => c.Alpha == 0) > pixels.Length / 8)
            return new(source.Width, source.Height, pixels, pixels.Select(x => x.Alpha / 255f).ToArray());
        var model = Path.Combine(Environment.GetEnvironmentVariable("YOULING_MODELS") ?? "", "u2netp.onnx");
        float[]? mask = null;
        if (File.Exists(model))
        {
            try { mask = Segment(source, model); }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException
                or ArgumentException or NotSupportedException or IOException) { }
        }
        return new(source.Width, source.Height, pixels, mask);
    }

    private static float[] Segment(SKBitmap source, string path)
    {
        const int n = 320;
        using var resized = source.Resize(new SKImageInfo(n, n), new SKSamplingOptions(SKFilterMode.Linear));
        var input = new float[n*n*3];
        var colors = resized.Pixels;
        for (int i=0; i<colors.Length; i++)
        {
            input[i] = (colors[i].Red/255f - .485f)/.229f;
            input[i+n*n] = (colors[i].Green/255f - .456f)/.224f;
            input[i+2*n*n] = (colors[i].Blue/255f - .406f)/.225f;
        }
        using var model = LearningModel.LoadFromFilePath(Path.GetFullPath(path));
        using var session = new LearningModelSession(model, new LearningModelDevice(LearningModelDeviceKind.Cpu));
        var binding = new LearningModelBinding(session);
        using var tensor = TensorFloat.CreateFromArray(new long[]{1,3,n,n}, input);
        binding.Bind(model.InputFeatures[0].Name, tensor);
        var evaluation = session.Evaluate(binding, "");
        using var output = (TensorFloat)evaluation.Outputs[model.OutputFeatures[0].Name];
        var scores = output.GetAsVectorView().ToArray();
        var min = scores.Min();
        var span = Math.Max(.0001f, scores.Max()-min);
        var mask = new float[source.Width*source.Height];
        for (int y=0; y<source.Height; y++)
        for (int x=0; x<source.Width; x++)
            mask[y*source.Width+x] = (scores[(y*n/source.Height)*n+x*n/source.Width]-min)/span;
        return mask;
    }

    public byte[] Cut(int threshold)
    {
        var pixels = Pixels.ToArray();
        int l=Width, r=0, t=Height, b=0;
        for (int i=0; i<pixels.Length; i++)
        {
            var x=i%Width;
            var y=i/Width;
            var alpha = Mask == null || threshold == 0 ? 1f : Math.Clamp((Mask[i]-threshold/100f)*6f+.5f,0,1);
            pixels[i] = pixels[i].WithAlpha((byte)(pixels[i].Alpha*alpha));
            if (pixels[i].Alpha < 40) continue;
            l=Math.Min(l,x); r=Math.Max(r,x); t=Math.Min(t,y); b=Math.Max(b,y);
        }
        if (r-l<10 || b-t<10) throw new InvalidDataException();
        using var original = new SKBitmap(Width, Height);
        original.Pixels = pixels;
        using var cropped = new SKBitmap();
        if (!original.ExtractSubset(cropped,new SKRectI(l,t,r+1,b+1))) throw new InvalidDataException();
        using var result = cropped.Encode(SKEncodedImageFormat.Png,100);
        return result.ToArray();
    }
}
