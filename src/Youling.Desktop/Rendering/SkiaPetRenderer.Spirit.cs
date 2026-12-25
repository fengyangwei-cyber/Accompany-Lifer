using SkiaSharp;
using Youling.Application.Expressions;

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
}
