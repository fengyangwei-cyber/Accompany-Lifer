using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;
using Youling.Application.Expressions;
using Youling.Renderer.Rig;

namespace Youling.Desktop.Rendering;

/// <summary>
/// 2.5D 布偶渲染器：骨骼、关键帧和表情来自本地清单，Skia 输出预乘 Alpha 位图。
/// </summary>
public sealed partial class SkiaPetRenderer : IDisposable
{
    private readonly RigManifest _manifest;
    private readonly RigAnimationSampler _sampler = new();
    private readonly SKBitmap _bitmap;
    private readonly WriteableBitmap _writeable;
    private readonly byte[] _pixelBuffer;
    private PetExpression _expression = PetExpression.Neutral;
    private PetMotionCue _motion = PetMotionCue.Breathe;
    private bool _speaking;
    private float _elapsed;
    public int Coat { get; set; }
    private uint Fur => Coat switch { 1 => 0xFFF2CCAB, 2 => 0xFFA5D6BF, _ => 0xFFA5C5DC };
    private uint Edge => Coat switch { 1 => 0xFF79523F, 2 => 0xFF305D54, _ => 0xFF3B536D };
    private uint Scarf => Coat switch { 1 => 0xFFBE5F72, 2 => 0xFFD9913B, _ => 0xFFE78250 };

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
        _elapsed = elapsedSeconds;
        var animationId = ResolveAnimation(_motion, _speaking);
        using var canvas = new SKCanvas(_bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(Width / (float)_manifest.CanvasWidth, Height / (float)_manifest.CanvasHeight);

        var pose = _sampler.Sample(_manifest, animationId, Math.Max(0, elapsedSeconds));
        var world = _sampler.ComposeWorld(_manifest, pose);

        DrawShadow(canvas, world);
        if (_subject != null && _asset != null) DrawSpirit(canvas, _subject, _asset);
        else
        {
            DrawBody(canvas, world);
            DrawEars(canvas, world);
            DrawHead(canvas, world);
            DrawExpression(canvas, world);
            DrawIdentityPatch(canvas, world);
        }

        Marshal.Copy(_bitmap.GetPixels(), _pixelBuffer, 0, _pixelBuffer.Length);
        _writeable.WritePixels(
            new System.Windows.Int32Rect(0, 0, Width, Height),
            _pixelBuffer,
            Width * 4,
            0);
    }

    public void Dispose()
    {
        _subject?.Dispose();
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
        using var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 8);
        using var shadow = new SKPaint
        {
            Color = new SKColor(40, 48, 58, 45),
            IsAntialias = true,
            MaskFilter = blur
        };
        var root = world["root"];
        canvas.DrawOval(root.M31, root.M32 + 4, 146, 28, shadow);
    }

    private void DrawBody(SKCanvas canvas, IReadOnlyDictionary<string, Matrix3x2> world)
    {
        canvas.Save();
        ApplyWorld(canvas, world["body"]);
        using var fill = Solid(Fur);
        using var stroke = Outline();
        using var cream = Solid(0xFFFFF4DE);
        using var knit = Solid(Scarf);
        using var fold = Solid(0x33472726);
        canvas.DrawOval(76, 40, 28, 28, cream);
        canvas.DrawOval(76, 40, 28, 28, stroke);
        canvas.DrawOval(0, 4, 85, 90, fill);
        canvas.DrawOval(0, 4, 85, 90, stroke);
        canvas.DrawOval(0, 23, 58, 60, cream);
        foreach (int side in new[] { -1, 1 })
        {
            canvas.DrawOval(52 * side, 73, 38, 26, fill);
            canvas.DrawOval(52 * side, 73, 38, 26, stroke);
            canvas.DrawOval(52 * side, 78, 21, 12, cream);
            canvas.Save();
            canvas.Translate(69 * side, 0);
            canvas.RotateDegrees(side * (_expression == PetExpression.Happy ? 65 : 20));
            canvas.DrawOval(0, 0, 22, 37, fill);
            canvas.DrawOval(0, 0, 22, 37, stroke);
            canvas.Restore();
        }
        canvas.DrawRoundRect(new SKRect(-78, -62, 78, -21), 18, 18, knit);
        canvas.DrawRoundRect(new SKRect(-78, -62, 78, -21), 18, 18, stroke);
        canvas.DrawRoundRect(new SKRect(-78, -48, 78, -34), 7, 7, fold);
        canvas.DrawCircle(-33, -23, 14, cream);
        canvas.DrawCircle(-33, -23, 14, stroke);
        canvas.Restore();
    }

    private void DrawEars(SKCanvas canvas, IReadOnlyDictionary<string, Matrix3x2> world)
    {
        using var fill = Solid(Fur);
        using var pink = Solid(0xFFFFC2B0);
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
        canvas.DrawOval(-1, -40, 8, 39, pink);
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
        canvas.DrawOval(10, -38, 9, 38, pink);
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

    private void DrawHead(SKCanvas canvas, IReadOnlyDictionary<string, Matrix3x2> world)
    {
        canvas.Save();
        ApplyWorld(canvas, world["head"]);
        using var fill = Solid(Fur);
        using var stroke = Outline();
        using var head = new SKPath();
        head.MoveTo(0, -78);
        head.CubicTo(67, -78, 87, -42, 100, 2);
        head.CubicTo(116, 62, 57, 79, 0, 79);
        head.CubicTo(-57, 79, -116, 62, -100, 2);
        head.CubicTo(-87, -42, -67, -78, 0, -78);
        head.Close();
        canvas.DrawPath(head, fill);
        canvas.DrawPath(head, stroke);
        using var cream = Solid(0xFFFFF6E7);
        canvas.DrawOval(0, 26, 57, 38, cream);
        using var light = Solid(0x69FFFFFF);
        canvas.DrawOval(-25, -58, 21, 6, light);
        canvas.DrawCircle(-55, -49, 6, light);
        canvas.Restore();
    }

    private void DrawExpression(SKCanvas canvas, IReadOnlyDictionary<string, Matrix3x2> world)
    {
        canvas.Save();
        ApplyWorld(canvas, world["face"]);

        using var eye = Solid(0xFF3C2E28);
        using var buttonGlint = Solid(0xFFFFFFFF);
        using var line = new SKPaint
        {
            Color = new SKColor(0xFF3C2E28),
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 6,
            StrokeCap = SKStrokeCap.Round
        };
        using var cheek = Solid(0x88D98E88);

        var blink = _motion != PetMotionCue.None && _elapsed % 4.3f is > 4.12f;
        var eyeHeight = _expression is PetExpression.Sleepy or PetExpression.Happy || blink ? 3 : 17;
        canvas.DrawOval(-37, -8, 13, eyeHeight, eye);
        canvas.DrawOval(37, -8, 13, eyeHeight, eye);
        if (eyeHeight > 3)
        {
            canvas.DrawCircle(-39, -12, 3.5f, buttonGlint);
            canvas.DrawCircle(35, -12, 3.5f, buttonGlint);
        }

        canvas.DrawOval(0, 12, 7, 5, eye);
        if (_expression is not (PetExpression.Serious or PetExpression.Worried))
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

        if (_speaking)
            canvas.DrawOval(0, 30, 11, 4 + Math.Abs(MathF.Sin(_elapsed * 12)) * 8, eye);
        else canvas.DrawPath(mouth, line);
        canvas.Restore();
    }

    private void DrawIdentityPatch(SKCanvas canvas, IReadOnlyDictionary<string, Matrix3x2> world)
    {
        canvas.Save();
        ApplyWorld(canvas, world["body"]);
        canvas.Translate(42, 12);
        canvas.RotateDegrees(8);
        using var patch = Solid(Scarf);
        using var stitch = new SKPaint
        {
            Color = new SKColor(0xFFFFE0BD),
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 3,
            StrokeCap = SKStrokeCap.Round
        };
        var rect = new SKRect(-21, -18, 21, 18);
        canvas.DrawRoundRect(rect, 7, 7, patch);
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

    private SKPaint Outline() =>
        new()
        {
            Color = new SKColor(Edge),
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

