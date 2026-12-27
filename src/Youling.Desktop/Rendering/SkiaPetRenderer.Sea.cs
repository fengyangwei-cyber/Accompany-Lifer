using System.IO;
using SkiaSharp;
using Youling.Application.Expressions;
using Youling.Application.Life;
using Youling.Gateway.Protocol;

namespace Youling.Desktop.Rendering;

public sealed partial class SkiaPetRenderer
{
    private static readonly Lazy<SKImage?> WhalePoses = new(() => LoadAtlas("jingjing-classic", 2));
    private static readonly Lazy<SKImage?> Expressions = new(() => LoadAtlas("jingjing", 3));

    private static SKImage? LoadAtlas(string name, int columns)
    {
        try
        {
            using var stream = typeof(SkiaPetRenderer).Assembly.GetManifestResourceStream($"Youling.Desktop.Assets.{name}.png");
            if (stream == null) return null;
            using var sheet = SKBitmap.Decode(stream);
            if (sheet is not { Width: 1254, Height: 1254 }) return null;
            // Keep each sticker's connected silhouette, excluding detached atlas speckles.
            var pixels = sheet.Pixels;
            var visible = new bool[pixels.Length];
            var queue = new Queue<int>();
            void Visit(int i)
            {
                if (visible[i] || pixels[i].Alpha < 88) return;
                visible[i] = true;
                queue.Enqueue(i);
            }
            for (int row = 0; row < columns; row++)
            for (int col = 0; col < columns; col++)
            {
                int cell = sheet.Width / columns;
                Visit((row * cell + cell / 2) * sheet.Width + col * cell + cell / 2);
            }
            while (queue.TryDequeue(out var i))
            {
                if (i % sheet.Width > 0) Visit(i - 1);
                if (i % sheet.Width < sheet.Width - 1) Visit(i + 1);
                if (i >= sheet.Width) Visit(i - sheet.Width);
                if (i + sheet.Width < pixels.Length) Visit(i + sheet.Width);
            }
            for (int i = 0; i < pixels.Length; i++)
                if (!visible[i]) pixels[i] = SKColors.Transparent;
            sheet.Pixels = pixels;
            return SKImage.FromBitmap(sheet);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    private static (SKImage? Art, SKRect Source) PoseFrame(CompanionActionId action, float t)
    {
        int index = action switch
        {
            CompanionActionId.NightPatrol => 0,
            CompanionActionId.BubbleWish => 1,
            CompanionActionId.SeaBreeze => 2,
            CompanionActionId.StarlightCheer => 3,
            CompanionActionId.LuckyTide => 4,
            CompanionActionId.Goodnight => 5,
            CompanionActionId.Daydream => 6,
            CompanionActionId.None => t % 11.7f is (> 3.8f and < 4.04f) or (> 9.1f and < 9.46f) ? 8 : 7,
            _ => -1
        };
        if (index >= 0)
        {
            // The illustrated rows have slightly uneven gutters.
            int top = index < 3 ? 0 : index < 6 ? 415 : 824;
            int bottom = index < 3 ? 415 : index < 6 ? 824 : 1254;
            return (Expressions.Value, SKRect.Create(index % 3 * 418, top, 418, bottom - top));
        }
        int pose = action == CompanionActionId.QuietReading ? 2 :
            action == CompanionActionId.HeadphoneDance ? (int)(t / 1.28f) % 2 : 3;
        return (WhalePoses.Value, SKRect.Create(pose % 2 * 627 + 12, pose / 2 * 627 + 2, 603, 623));
    }

    internal static System.Windows.Media.Imaging.BitmapImage? Thumbnail(CompanionActionId action)
    {
        var (art, source) = PoseFrame(action, 0);
        if (art == null) return null;
        using var bitmap = new SKBitmap(96, 96);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.DrawImage(art, source, SKRect.Create(96, 96), new SKSamplingOptions(SKFilterMode.Linear));
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = data.AsStream();
        var image = new System.Windows.Media.Imaging.BitmapImage();
        image.BeginInit();
        image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    internal bool PreviewDance { get; set; }
    internal CompanionActionId PreviewAction { get; set; }
    public bool MusicPlaying { get; set; }
    internal static byte[] DefaultWhalePng()
    {
        var (atlas, source) = PoseFrame(CompanionActionId.None, 0);
        if (atlas == null) throw new InvalidDataException("缺少鲸鲸动作图。");
        using var bitmap = new SKBitmap((int)source.Width, (int)source.Height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.DrawImage(atlas, source, SKRect.Create(source.Width, source.Height), new SKSamplingOptions(SKFilterMode.Linear));
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    internal static bool HasWhalePoses => WhalePoses.Value != null;

    private bool DrawSea(SKCanvas c, SKBitmap body, SpiritAsset asset)
    {
        var whale = asset.ArchetypeId == "tide";
        if (!whale && asset.ArchetypeId != "fish") return false;
        var moving = _motion != PetMotionCue.None && _expression != PetExpression.Serious;
        float t = moving ? _elapsed : 0;
        var gesture = _motion == PetMotionCue.Play && t < 3.6f && moving;
        var reading = _motion is PetMotionCue.Settle or PetMotionCue.Rest or PetMotionCue.SeriousSit;
        var action = whale && _expression != PetExpression.Serious
            ? moving ? ResolveWhaleAction(t, reading, gesture) : PreviewAction
            : CompanionActionId.None;
        var dance = !whale && moving && (MusicPlaying || PreviewDance) && !reading && !gesture;
        var beat = MathF.PI * t / .64f;
        var w = _manifest.CanvasWidth;
        var h = _manifest.CanvasHeight;
        c.Save();
        c.Translate(w * .5f, h * .51f);
        using var image = SKImage.FromBitmap(body);
        var art = image;
        SKRect source = new(0, 0, art.Width, art.Height);
        float scale = 1;
        if (whale)
        {
            var frame = PoseFrame(action, t);
            if (frame.Art != null && (action != CompanionActionId.None || moving && t % 24 is > 7 and < 18))
            {
                art = frame.Art;
                source = frame.Source;
            }
            if (moving) switch (action)
            {
                case CompanionActionId.HeadphoneDance:
                {
                    c.Translate(10 * MathF.Sin(beat), -14 * MathF.Pow(MathF.Sin(beat), 2));
                    c.RotateDegrees(3 * MathF.Sin(beat));
                    Notes(c, t);
                    break;
                }
                case CompanionActionId.LanternGreeting:
                {
                    var jump = Math.Clamp(t / .65f, 0, 1);
                    c.Translate(0, -88 * jump * (1 - jump));
                    c.RotateDegrees(5 * MathF.Sin(t * 5) * MathF.Exp(-t * .75f));
                    Stars(c, t, 128, -70);
                    break;
                }
                case CompanionActionId.StarlightCheer:
                {
                    var bounce = MathF.Max(0, MathF.Sin(t * 6));
                    c.Translate(0, 9 - 30 * bounce);
                    c.RotateDegrees(7 * MathF.Sin(t * 3));
                    Hearts(c, t);
                    Stars(c, t, 132, -82);
                    break;
                }
                case CompanionActionId.QuietReading:
                {
                    scale = .92f;
                    c.Translate(0, 28 + 2 * MathF.Sin(t * 1.8f));
                    Stars(c, t * .4f, -135, 83);
                    break;
                }
                case CompanionActionId.NightPatrol:
                {
                    c.Translate(24 * MathF.Sin(t * .85f), -6 + 4 * MathF.Sin(t * 2.2f));
                    c.RotateDegrees(2.4f * MathF.Sin(t * .85f));
                    WarmWake(c, t);
                    Ripple(c, t, 132, 104);
                    break;
                }
                case CompanionActionId.BubbleWish:
                {
                    c.Translate(0, -8 + 4 * MathF.Sin(t * 1.7f));
                    Ripple(c, t, 126, 98);
                    Bubbles(c, t);
                    break;
                }
                case CompanionActionId.SeaBreeze:
                {
                    c.Translate(15 * MathF.Sin(t * 1.2f), -10 * MathF.Abs(MathF.Sin(t * 1.2f)));
                    c.RotateDegrees(4.5f * MathF.Sin(t * 1.2f));
                    Breeze(c, t);
                    break;
                }
                case CompanionActionId.LuckyTide:
                {
                    c.Translate(0, -12 * MathF.Abs(MathF.Sin(t * 1.9f)));
                    c.RotateDegrees(2 * MathF.Sin(t * 2.4f));
                    Ripple(c, t, 128, 112);
                    LuckySparks(c, t);
                    break;
                }
                case CompanionActionId.Goodnight:
                {
                    scale = .9f;
                    c.Translate(0, 22 + 3 * MathF.Sin(t * 1.25f));
                    MoonGlow(c, t);
                    SleepMarks(c, t);
                    break;
                }
                case CompanionActionId.Daydream:
                {
                    scale = .92f;
                    c.Translate(8 * MathF.Sin(t * .8f), 25 + 3 * MathF.Sin(t * 1.5f));
                    c.RotateDegrees(1.5f * MathF.Sin(t * .8f));
                    Daydreams(c, t);
                    break;
                }
                default:
                    var breath = MathF.Sin(t * 2);
                    c.Translate(0, breath * 3 + (_speaking ? 2 * MathF.Sin(t * 13) : 0));
                    c.RotateDegrees((_speaking ? 3 : 1.3f) * MathF.Sin(t * (_speaking ? 4 : 1.1f)), 0, 110);
                    break;
            }
        }
        else
        {
            bool dive = _motion is PetMotionCue.Rest or PetMotionCue.Settle;
            float phase = Math.Clamp(t / 2.1f, 0, 1);
            float leap = gesture ? 4 * phase * (1 - phase) : 0;
            float drift = moving ? MathF.Sin(t * (dive ? .7f : 1.5f)) : 0;
            scale = dive ? .74f : .86f;
            if (dance) Notes(c, t);
            if (gesture || dive) Ripple(c, t, 155, gesture ? 125 : 88);
            if (moving && (dive || _motion == PetMotionCue.Observe || dance))
            {
                using var ring = new SKPaint { Color = SKColors.SkyBlue, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 4 };
                for (int i = 0; i < 6; i++)
                {
                    float f = (t * .42f + i / 6f) % 1;
                    c.DrawCircle(-155 + 16 * MathF.Sin(f * 9), 24 - 230 * f, 5 + 10 * f, ring);
                }
            }
            c.Translate(dive ? drift * 52 : drift * 16, dive ? 50 + drift * 22 :
                gesture ? 14 - leap * 75 : dance ? -22 * MathF.Abs(MathF.Sin(beat)) : drift * 12);
            c.RotateDegrees(gesture ? 20 * MathF.Sin(phase * 2 * MathF.PI) : dance ? 9 * MathF.Sin(beat) : drift * 5);
        }
        var factor = Math.Min(.9f * w / source.Width, .87f * h / source.Height) * scale;
        var target = SKRect.Create(-source.Width * factor / 2, -source.Height * factor / 2, source.Width * factor, source.Height * factor);
        c.DrawImage(art, source, target, new SKSamplingOptions(SKFilterMode.Linear));
        c.Restore();
        return true;
    }

    private CompanionActionId ResolveWhaleAction(float time, bool reading, bool gesture)
    {
        if (PreviewAction != CompanionActionId.None) return PreviewAction;
        if (MusicPlaying || PreviewDance) return CompanionActionId.HeadphoneDance;
        if (reading) return CompanionActionId.QuietReading;
        if (gesture) return CompanionActionId.LanternGreeting;
        return CompanionActionId.None;
    }

    private static void Stars(SKCanvas c, float t, float x, float y)
    {
        using var glow = new SKPaint { Color = new SKColor(255, 186, 64), IsAntialias = true, StrokeWidth = 5, StrokeCap = SKStrokeCap.Round };
        for (int i = 0; i < 4; i++)
        {
            float f = (t * .6f + i * .25f) % 1, px = x + MathF.Sin(i * 14) * 44, py = y - 140 * f;
            float r = MathF.Sin(MathF.PI * f) * 10;
            c.DrawLine(px - r, py, px + r, py, glow);
            c.DrawLine(px, py - r, px, py + r, glow);
        }
    }

    private static void Ripple(SKCanvas c, float t, float y, float radius)
    {
        using var p = new SKPaint { IsAntialias = true, StrokeWidth = 5, Style = SKPaintStyle.Stroke };
        for (int i = 0; i < 3; i++)
        {
            var f = (t * .6f + i / 3f) % 1;
            p.Color = new SKColor(77, 187, 255, (byte)(220 * (1 - f)));
            c.DrawOval(0, y, radius * (1 + f), 15 + 35 * f, p);
        }
    }

    private static void Notes(SKCanvas c, float t)
    {
        using var p = new SKPaint { IsAntialias = true, StrokeWidth = 6, StrokeCap = SKStrokeCap.Round };
        for (int i = 0; i < 4; i++)
        {
            float f = (t * .52f + i / 4f) % 1;
            float x = (i % 2 == 0 ? 185 : -190) + 12 * MathF.Sin(6 * f), y = 12 - 190 * f;
            p.Color = (i % 2 == 0 ? SKColors.Coral : SKColors.CornflowerBlue).WithAlpha((byte)(255 * MathF.Sin(f * MathF.PI)));
            c.DrawOval(x, y, 10, 7, p);
            c.DrawLine(x + 8, y, x + 8, y - 30, p);
            c.DrawLine(x + 8, y - 30, x + 21, y - 23, p);
        }
    }

    private static void WarmWake(SKCanvas c, float t)
    {
        using var glow = new SKPaint { IsAntialias = true };
        for (var i = 0; i < 5; i++)
        {
            var f = (t * .28f + i / 5f) % 1;
            glow.Color = new SKColor(255, 190, 87, (byte)(150 * MathF.Sin(f * MathF.PI)));
            c.DrawCircle(-132 + i * 12, 106 - 205 * f, 3 + 5 * (1 - f), glow);
        }
    }

    private static void Bubbles(SKCanvas c, float t)
    {
        using var stroke = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke };
        using var shine = new SKPaint { IsAntialias = true };
        for (var i = 0; i < 9; i++)
        {
            var f = (t * .24f + i * .137f) % 1;
            var side = i % 2 == 0 ? -1 : 1;
            var x = side * (58 + i % 3 * 22) + 12 * MathF.Sin(t * 1.5f + i);
            var y = 112 - 238 * f;
            var r = 5 + (i % 3) * 3 + 7 * f;
            var alpha = (byte)(210 * MathF.Sin(f * MathF.PI));
            stroke.Color = new SKColor(87, 181, 224, alpha);
            stroke.StrokeWidth = 3;
            c.DrawCircle(x, y, r, stroke);
            shine.Color = new SKColor(255, 255, 255, (byte)(alpha * .8f));
            c.DrawCircle(x - r * .28f, y - r * .28f, Math.Max(1.5f, r * .18f), shine);
        }
    }

    private static void Breeze(SKCanvas c, float t)
    {
        using var p = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 4,
            StrokeCap = SKStrokeCap.Round,
            Color = new SKColor(91, 194, 173, 165)
        };
        for (var i = 0; i < 5; i++)
        {
            var side = i % 2 == 0 ? -1 : 1;
            var x = side * (102 + i * 5) + 18 * MathF.Sin(t * 1.3f + i);
            var y = -118 + i * 48 + 9 * MathF.Sin(t * 1.1f + i * 2);
            using var path = new SKPath();
            path.MoveTo(x, y + 22);
            path.CubicTo(x + side * 26, y + 12, x - side * 12, y - 10, x + side * 16, y - 24);
            c.DrawPath(path, p);
        }
    }

    private static void Hearts(SKCanvas c, float t)
    {
        using var p = new SKPaint { IsAntialias = true, Color = new SKColor(239, 126, 158) };
        for (var i = 0; i < 5; i++)
        {
            var f = (t * .3f + i * .2f) % 1;
            var x = (i % 2 == 0 ? -1 : 1) * (112 + i % 3 * 10) + 10 * MathF.Sin(t * 2 + i);
            var y = 36 - 155 * f;
            var size = 6 + i % 2 * 2;
            p.Color = new SKColor(239, 126, 158, (byte)(220 * MathF.Sin(f * MathF.PI)));
            using var heart = new SKPath();
            heart.MoveTo(x, y + size);
            heart.CubicTo(x - size * 2.2f, y - size * .4f, x - size, y - size * 2, x, y - size * .7f);
            heart.CubicTo(x + size, y - size * 2, x + size * 2.2f, y - size * .4f, x, y + size);
            c.DrawPath(heart, p);
        }
    }

    private static void LuckySparks(SKCanvas c, float t)
    {
        using var p = new SKPaint
        {
            IsAntialias = true,
            StrokeWidth = 4,
            StrokeCap = SKStrokeCap.Round,
            Color = new SKColor(244, 166, 84)
        };
        for (var i = 0; i < 6; i++)
        {
            var f = (t * .36f + i / 6f) % 1;
            var x = -145 + i * 58 + 8 * MathF.Sin(i * 3.1f);
            var y = 58 - 150 * f;
            var r = MathF.Sin(f * MathF.PI) * (5 + i % 2 * 3);
            p.Color = new SKColor(244, 166, 84, (byte)(230 * MathF.Sin(f * MathF.PI)));
            c.DrawLine(x - r, y, x + r, y, p);
            c.DrawLine(x, y - r, x, y + r, p);
            c.DrawCircle(x, y, Math.Max(1.5f, r * .24f), p);
        }
    }

    private static void MoonGlow(SKCanvas c, float t)
    {
        using var halo = new SKPaint { IsAntialias = true, Color = new SKColor(255, 224, 154, 42) };
        using var moon = new SKPaint { IsAntialias = true, Color = new SKColor(255, 234, 180, 224) };
        var drift = 5 * MathF.Sin(t * .7f);
        c.DrawCircle(-122 + drift, -104, 48, halo);
        c.DrawCircle(-122 + drift, -104, 25, halo);
        c.DrawCircle(-122 + drift, -104, 21, moon);
        moon.Color = new SKColor(255, 246, 215, 180);
        c.DrawCircle(-130 + drift, -110, 5, moon);
        c.DrawCircle(-116 + drift, -96, 3, moon);
    }

    private static void SleepMarks(SKCanvas c, float t)
    {
        using var p = new SKPaint
        {
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 4,
            StrokeCap = SKStrokeCap.Round,
            Color = new SKColor(129, 147, 211)
        };
        for (var i = 0; i < 3; i++)
        {
            var f = (t * .19f + i / 3f) % 1;
            var x = 76 + i * 20 + 8 * MathF.Sin(t + i);
            var y = -8 - 102 * f;
            var r = 7 + i * 2;
            p.Color = new SKColor(129, 147, 211, (byte)(210 * MathF.Sin(f * MathF.PI)));
            c.DrawLine(x - r, y - r, x + r, y - r, p);
            c.DrawLine(x + r, y - r, x - r, y + r, p);
            c.DrawLine(x - r, y + r, x + r, y + r, p);
        }
    }

    private static void Daydreams(SKCanvas c, float t)
    {
        using var cloud = new SKPaint { IsAntialias = true, Color = new SKColor(124, 170, 204, 130) };
        using var shine = new SKPaint { IsAntialias = true, Color = new SKColor(255, 255, 255, 210) };
        for (var i = 0; i < 4; i++)
        {
            var f = (t * .16f + i * .25f) % 1;
            var x = 78 + i * 15 + 7 * MathF.Sin(t + i);
            var y = -38 - 74 * f;
            var r = 6 + i * 3;
            cloud.Color = new SKColor(124, 170, 204, (byte)(145 * MathF.Sin(f * MathF.PI)));
            c.DrawCircle(x, y, r, cloud);
            c.DrawCircle(x + r * 1.2f, y - r * .15f, r * .68f, cloud);
            shine.Color = new SKColor(255, 255, 255, (byte)(170 * MathF.Sin(f * MathF.PI)));
            c.DrawCircle(x - r * .28f, y - r * .3f, Math.Max(1.3f, r * .14f), shine);
        }
    }
}
