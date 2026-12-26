using SkiaSharp;
using Youling.Application.Expressions;
using Youling.Desktop.Integration;

namespace Youling.Desktop.Rendering;

public sealed partial class SkiaPetRenderer
{
    private SpiritAsset? _asset;
    private SKBitmap? _subject;

    public void SetSpirit(SpiritAsset? asset)
    {
        _asset = asset;
        _subject?.Dispose();
        _subject = asset != null ? SKBitmap.Decode(asset.Png) : null;
    }

    private void DrawSpirit(SKCanvas c, SKBitmap body, SpiritAsset asset)
    {
        var w = _manifest.CanvasWidth;
        var h = _manifest.CanvasHeight;
        if (!string.IsNullOrEmpty(asset.ModelFile))
        {
            DrawExternalModel(c, body, asset);
            return;
        }
        if (asset.Illustrated && DrawSea(c, body, asset)) return;
        var size = Math.Min(w,h);
        var scale = Math.Min(.78f*w/body.Width,.68f*h/body.Height);
        var dx = body.Width*scale/2;
        var dy = body.Height*scale/2;
        var radius = Math.Min(size*.026f, Math.Min(dx,dy)*.19f);
        using var line = Outline();
        using var ink = Solid(0xff3b3535);
        using var milk = Solid(0xfffff6e8);
        using var accent = Solid(asset.Style switch { 1 => 0xffa8e5cd, 2 => 0xffffafbb, _ => 0xffffcb76 });
        var time = _elapsed * (asset.Temperament switch { 1 => 1.45f, 2 => .7f, _ => 1f });
        var moving = _motion != PetMotionCue.None && _expression != PetExpression.Serious;
        var bob = moving ? MathF.Sin(time*2) * 5 : 0;
        var happy = _expression == PetExpression.Happy;
        c.Save();
        c.Translate(w*.5f,h*.52f+bob);
        if (happy && moving) c.RotateDegrees(4*MathF.Sin(time*6));
        DrawArchetypeAccents(c, asset.ArchetypeId, time, dx, dy, accent, ink);
        // Illustrated companions already have a complete face and silhouette.
        if (asset.Illustrated)
        {
            var factor = Math.Min(w * .9f / body.Width, h * .88f / body.Height);
            var x = body.Width * factor / 2;
            var y = body.Height * factor / 2;
            using var image = SKImage.FromBitmap(body);
            c.DrawImage(image, new SKRect(-x, -y, x, y), new SKSamplingOptions(SKFilterMode.Linear));
            c.Restore();
            return;
        }
        foreach (var side in new[]{-1,1})
        {
            var foot = new SKRect(side*dx*.44f-24,dy-12,side*dx*.44f+24,dy+21);
            c.DrawRoundRect(foot,16,16,accent);
            c.DrawRoundRect(foot,16,16,line);
            var y = happy ? -dy*.24f+bob*3 : dy*.28f;
            c.DrawLine(side*dx*.68f,dy*.12f,side*(dx+17),y,line);
            c.DrawCircle(side*(dx+17),y,17,milk);
            c.DrawCircle(side*(dx+17),y,17,line);
        }
        var rect = new SKRect(-dx,-dy,dx,dy);
        using var outline = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(SKColors.White, SKBlendMode.SrcIn) };
        foreach (var (x,y) in new[]{(-5,0),(5,0),(0,-5),(0,5)})
            c.DrawBitmap(body,new SKRect(-dx+x,-dy+y,dx+x,dy+y),outline);
        c.DrawBitmap(body,rect);
        c.Translate(0, dy*(asset.FaceY/50f-1));
        using var shield = Solid(0xdffff9ea);
        c.DrawRoundRect(new SKRect(-radius*4.7f,-radius*2.2f,radius*4.7f,radius*2.7f),radius*2.1f,radius*2.1f,shield);
        foreach (var side in new[]{-1,1})
        {
            var x = side*radius*2.2f;
            var blink = _expression == PetExpression.Sleepy || moving && time%4.2f>4.05f;
            c.DrawOval(x,-radius*.25f,radius*.62f,blink ? 2 : radius*.9f,ink);
            if (!blink) c.DrawCircle(x-2,-radius*.5f,radius*.2f,milk);
            if (_expression != PetExpression.Serious) c.DrawOval(x*1.38f,radius*1.05f,radius*.64f,4,accent);
        }
        if (_speaking) c.DrawOval(0,radius,radius*.65f,3+Math.Abs(MathF.Sin(time*11))*6,ink);
        else
        {
            using var mouth = new SKPath();
            mouth.MoveTo(-radius*.8f,radius*.8f);
            mouth.QuadTo(0, radius*(_expression == PetExpression.Serious ? .8f : happy ? 2.35f : 1.75f),radius*.8f,radius*.8f);
            line.Color=ink.Color; line.StrokeWidth=4; line.StrokeCap=SKStrokeCap.Round;
            c.DrawPath(mouth,line);
        }
        c.Restore();
    }

    private void DrawExternalModel(SKCanvas canvas, SKBitmap body, SpiritAsset asset)
    {
        var width = _manifest.CanvasWidth;
        var height = _manifest.CanvasHeight;
        var scale = Math.Min(width * .94f / body.Width, height * .9f / body.Height);
        var drawWidth = body.Width * scale;
        var drawHeight = body.Height * scale;
        var time = _elapsed * (asset.Temperament switch { 1 => 1.45f, 2 => .7f, _ => 1f });
        var moving = _motion != PetMotionCue.None && _expression != PetExpression.Serious;
        var bob = moving ? MathF.Sin(time * 2) * 5 : 0;
        canvas.Save();
        canvas.Translate(width * .5f, height * .52f + bob);
        if (_expression == PetExpression.Happy && moving) canvas.RotateDegrees(3 * MathF.Sin(time * 6));
        canvas.DrawBitmap(body, new SKRect(-drawWidth / 2, -drawHeight / 2, drawWidth / 2, drawHeight / 2));
        canvas.Restore();
    }

    private static void DrawArchetypeAccents(SKCanvas canvas, string archetypeId, float time,
        float dx, float dy, SKPaint accent, SKPaint ink)
    {
        if (string.IsNullOrEmpty(archetypeId)) return;
        using var soft = new SKPaint
        {
            Color = accent.Color.WithAlpha(165), IsAntialias = true, Style = SKPaintStyle.Stroke,
            StrokeWidth = 3, StrokeCap = SKStrokeCap.Round
        };
        using var glow = new SKPaint { Color = accent.Color.WithAlpha(180), IsAntialias = true };
        switch (archetypeId)
        {
            case "tide": case "fish":
                for (var index = 0; index < 4; index++)
                {
                    var rise = (time * 18 + index * 24) % 92;
                    canvas.DrawCircle(-dx - 28 + index * 8, -dy + 72 - rise, 4 + index % 2, soft);
                }
                break;
            case "ivory": case "dragon":
                for (var index = 0; index < 3; index++)
                {
                    var angle = time * .9f + index * 2.1f;
                    var x = MathF.Cos(angle) * (dx + 28);
                    var y = -dy * .65f + MathF.Sin(angle) * 24;
                    canvas.DrawCircle(x, y, 5, glow);
                    canvas.DrawLine(x - 9, y, x + 9, y, soft);
                    canvas.DrawLine(x, y - 9, x, y + 9, soft);
                }
                break;
            case "astro": case "abyss":
                for (var index = 0; index < 5; index++)
                {
                    var angle = time * .55f + index * 1.26f;
                    var radiusX = dx + 36;
                    var radiusY = dy * .62f;
                    canvas.DrawCircle(MathF.Cos(angle) * radiusX, MathF.Sin(angle) * radiusY,
                        4 + index % 2, glow);
                }
                break;
            case "cultivator":
                var drift = MathF.Sin(time * .8f) * 9;
                canvas.DrawArc(new SKRect(-dx - 56 + drift, -dy * .5f, -dx - 8 + drift, -dy * .5f + 28),
                    180, 210, false, soft);
                canvas.DrawArc(new SKRect(dx + 10 - drift, dy * .28f, dx + 56 - drift, dy * .28f + 26),
                    160, 200, false, soft);
                canvas.DrawRoundRect(new SKRect(dx - 20, -dy - 8, dx + 18, -dy + 32), 4, 4, soft);
                canvas.DrawLine(dx - 1, -dy + 2, dx - 1, -dy + 22, glow);
                break;
            case "flame":
                for (var index = 0; index < 5; index++)
                {
                    var rise = (time * 28 + index * 19) % 95;
                    var x = -dx + index * 26 + MathF.Sin(time * 2 + index) * 7;
                    canvas.DrawCircle(x, dy - 12 - rise, 3 + index % 2, glow);
                }
                break;
            case "maple": case "fox":
                for (var index = 0; index < 4; index++)
                {
                    var angle = time * (index % 2 == 0 ? .7f : -.55f) + index;
                    var x = MathF.Cos(angle) * (dx + 20);
                    var y = MathF.Sin(angle * 1.3f) * dy * .52f;
                    canvas.DrawOval(x, y, 6, 3, glow);
                }
                break;
            case "robot":
                var scan = MathF.Sin(time * 1.4f) * dx * .55f;
                canvas.DrawRoundRect(new SKRect(-dx - 20, -dy * .35f + scan, -dx - 9, -dy * .35f + scan + 26),
                    4, 4, glow);
                canvas.DrawRoundRect(new SKRect(dx + 9, dy * .15f - scan, dx + 20, dy * .15f - scan + 26),
                    4, 4, glow);
                canvas.DrawLine(-dx - 42, -dy * .82f, -dx - 18, -dy * .82f, soft);
                canvas.DrawLine(dx + 18, dy * .68f, dx + 42, dy * .68f, soft);
                break;
            default:
                for (var index = 0; index < 4; index++)
                {
                    var angle = time * .6f + index * 1.57f;
                    canvas.DrawCircle(MathF.Cos(angle) * (dx + 25), MathF.Sin(angle) * dy * .6f, 4, glow);
                }
                break;
        }
    }
}
