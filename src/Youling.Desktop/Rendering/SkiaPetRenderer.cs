using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;
using Youling.Application.Expressions;
using Youling.Renderer.Rig;

namespace Youling.Desktop.Rendering;

/// <summary>
/// 2.5D 探针渲染器：骨骼、关键帧和表情来自本地清单，Skia 输出预乘 Alpha 位图。
/// </summary>
public sealed class SkiaPetRenderer : IDisposable
{
    private readonly RigManifest _manifest;
    private readonly RigAnimationSampler _sampler = new();
    private readonly SKBitmap _bitmap;
    private readonly WriteableBitmap _writeable;
    private readonly byte[] _pixelBuffer;
    private PetExpression _expression = PetExpression.Neutral;
    private PetMotionCue _motion = PetMotionCue.Breathe;
    private bool _speaking;

    public SkiaPetRenderer(RigManifest manifest, int width, int height)
    {
        _manifest = manifest ?? throw new ArgumentNullException(nameof(manifest));
        Width = width;
        Height = height;
        _bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        _writeable = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
        _pixelBuffer = new byte[checked(width * height * 4)];
    }

    public int Width { get; }

    public int Height { get; }

    public ImageSource Surface => _writeable;

    public void Apply(PetExpression? expression, PetMotionCue? motion, bool reducedMotion = false)
    {
        if (expression is { } value)
        {
            _expression = value;
        }

        if (motion is { } cue)
        {
            _motion = reducedMotion ? PetMotionCue.None : cue;
        }
    }

    public void SetSpeaking(bool speaking)
    {
        _speaking = speaking;
    }

    public void Render(float elapsedSeconds)
    {
        var animationId = ResolveAnimation(_motion, _speaking);
        using var canvas = new SKCanvas(_bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(Width / (float)_manifest.CanvasWidth, Height / (float)_manifest.CanvasHeight);

        var pose = _sampler.Sample(_manifest, animationId, Math.Max(0, elapsedSeconds));
        var world = _sampler.ComposeWorld(_manifest, pose);

        DrawShadow(canvas, world);
        DrawBody(canvas, world);
        DrawEars(canvas, world);
        DrawHead(canvas, world);
        DrawExpression(canvas, world);
        DrawIdentityPatch(canvas, world);

        Marshal.Copy(_bitmap.GetPixels(), _pixelBuffer, 0, _pixelBuffer.Length);
        _writeable.WritePixels(
            new System.Windows.Int32Rect(0, 0, Width, Height),
            _pixelBuffer,
            Width * 4,
            0);
    }

    public void Dispose()
    {
        _bitmap.Dispose();
    }

    private static string ResolveAnimation(PetMotionCue motion, bool speaking)
    {
        if (speaking)
        {
            return "talk";
        }

        return motion switch
        {
            PetMotionCue.Observe => "observe",
            PetMotionCue.Play => "play",
            PetMotionCue.Rest or PetMotionCue.Settle => "sleepy",
            PetMotionCue.SeriousSit => "serious",
            _ => "idle"
        };
    }

    private static void DrawShadow(SKCanvas canvas, IReadOnlyDictionary<string, Matrix3x2> world)
    {
        using var shadow = new SKPaint
        {
            Color = new SKColor(40, 48, 58, 45),
            IsAntialias = true,
            MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 8)
        };
        var root = world["root"];
        canvas.DrawOval(root.M31, root.M32 + 4, 146, 28, shadow);
    }

    private static void DrawBody(SKCanvas canvas, IReadOnlyDictionary<string, Matrix3x2> world)
    {
        canvas.Save();
        ApplyWorld(canvas, world["body"]);
        using var fill = Solid(0xFF8CA6B8);
        using var stroke = Outline();
        var rect = new SKRoundRect(new SKRect(-82, -58, 82, 72), 54, 54);
        canvas.DrawRoundRect(rect, fill);
        canvas.DrawRoundRect(rect, stroke);
        using var seam = new SKPaint
        {
            Color = new SKColor(0xFF6F8A9C),
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 5,
            StrokeCap = SKStrokeCap.Round
        };
        using var path = new SKPath();
        path.MoveTo(-62, 10);
        path.QuadTo(0, 34, 62, 10);
        canvas.DrawPath(path, seam);
        canvas.Restore();
    }

    private static void DrawEars(SKCanvas canvas, IReadOnlyDictionary<string, Matrix3x2> world)
    {
        using var fill = Solid(0xFF829BAD);
        using var stroke = Outline();

        canvas.Save();
        ApplyWorld(canvas, world["earLeft"]);
        canvas.RotateDegrees(-6);
        using var left = new SKPath();
        left.MoveTo(0, 20);
        left.CubicTo(-22, -8, -26, -74, 0, -104);
        left.CubicTo(24, -70, 22, -18, 0, 20);
        canvas.DrawPath(left, fill);
        canvas.DrawPath(left, stroke);
        canvas.Restore();

        canvas.Save();
        ApplyWorld(canvas, world["earRight"]);
        canvas.RotateDegrees(8);
        using var right = new SKPath();
        right.MoveTo(0, 20);
        right.CubicTo(-24, -8, -20, -82, 14, -112);
        right.CubicTo(38, -72, 28, -18, 0, 20);
        canvas.DrawPath(right, fill);
        canvas.DrawPath(right, stroke);
        using var stitch = new SKPaint
        {
            Color = new SKColor(0xFFD17B4B),
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 7,
            StrokeCap = SKStrokeCap.Round
        };
        canvas.DrawLine(4, -84, 18, -80, stitch);
        canvas.DrawLine(14, -80, 22, -64, stitch);
        canvas.Restore();
    }

    private static void DrawHead(SKCanvas canvas, IReadOnlyDictionary<string, Matrix3x2> world)
    {
        canvas.Save();
        ApplyWorld(canvas, world["head"]);
        using var fill = Solid(0xFF9BB3C3);
        using var stroke = Outline();
        var rect = new SKRoundRect(new SKRect(-78, -64, 78, 62), 58, 58);
        canvas.DrawRoundRect(rect, fill);
        canvas.DrawRoundRect(rect, stroke);
        canvas.Restore();
    }

    private void DrawExpression(SKCanvas canvas, IReadOnlyDictionary<string, Matrix3x2> world)
    {
        canvas.Save();
        ApplyWorld(canvas, world["face"]);

        using var eye = Solid(0xFF3C2E28);
        using var buttonGlint = Solid(0xFFC6A780);
        using var line = new SKPaint
        {
            Color = new SKColor(0xFF3C2E28),
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 6,
            StrokeCap = SKStrokeCap.Round
        };
        using var cheek = Solid(0x88D98E88);

        var eyeHeight = _expression == PetExpression.Sleepy ? 4 : 20;
        canvas.DrawOval(-37, -8, 13, eyeHeight, eye);
        canvas.DrawOval(37, -8, 13, eyeHeight, eye);
        if (_expression != PetExpression.Sleepy)
        {
            canvas.DrawCircle(-39, -12, 3.5f, buttonGlint);
            canvas.DrawCircle(35, -12, 3.5f, buttonGlint);
        }

        if (_expression is PetExpression.Happy or PetExpression.Caring)
        {
            canvas.DrawCircle(-53, 12, 10, cheek);
            canvas.DrawCircle(53, 12, 10, cheek);
        }

        using var mouth = new SKPath();
        switch (_expression)
        {
            case PetExpression.Serious:
            case PetExpression.Focused:
                mouth.MoveTo(-13, 28);
                mouth.LineTo(13, 28);
                break;
            case PetExpression.Worried:
                mouth.MoveTo(-15, 33);
                mouth.QuadTo(0, 22, 15, 33);
                break;
            case PetExpression.Happy:
                mouth.MoveTo(-18, 20);
                mouth.QuadTo(0, 45, 18, 20);
                break;
            case PetExpression.Curious:
                mouth.MoveTo(-6, 27);
                mouth.QuadTo(0, 36, 8, 27);
                break;
            default:
                mouth.MoveTo(-14, 25);
                mouth.QuadTo(0, 38, 14, 25);
                break;
        }

        canvas.DrawPath(mouth, line);
        canvas.Restore();
    }

    private static void DrawIdentityPatch(SKCanvas canvas, IReadOnlyDictionary<string, Matrix3x2> world)
    {
        canvas.Save();
        ApplyWorld(canvas, world["body"]);
        canvas.Translate(42, 12);
        canvas.RotateDegrees(8);
        using var patch = Solid(0xFFD6804D);
        using var stitch = new SKPaint
        {
            Color = new SKColor(0xFFFFE0BD),
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 3,
            StrokeCap = SKStrokeCap.Round
        };
        var rect = new SKRect(-21, -18, 21, 18);
        canvas.DrawRect(rect, patch);
        canvas.DrawLine(-13, -10, -5, -2, stitch);
        canvas.DrawLine(13, -10, 5, -2, stitch);
        canvas.DrawLine(-13, 10, -5, 3, stitch);
        canvas.DrawLine(13, 10, 5, 3, stitch);
        canvas.Restore();
    }

    private static SKPaint Solid(uint color) =>
        new()
        {
            Color = new SKColor(color),
            IsAntialias = true,
            Style = SKPaintStyle.Fill
        };

    private static SKPaint Outline() =>
        new()
        {
            Color = new SKColor(0xFF526B7D),
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 6
        };

    private static void ApplyWorld(SKCanvas canvas, Matrix3x2 matrix)
    {
        canvas.Concat(new SKMatrix(
            matrix.M11,
            matrix.M12,
            matrix.M31,
            matrix.M21,
            matrix.M22,
            matrix.M32,
            0,
            0,
            1));
    }
}

