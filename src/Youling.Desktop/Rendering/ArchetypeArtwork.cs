using SkiaSharp;
using Youling.Desktop.Integration;

namespace Youling.Desktop.Rendering;

internal static class ArchetypeArtwork
{
    public static byte[] Render(ArchetypeProfile profile)
    {
        using var bitmap = new SKBitmap(360, 360);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        using var shadow = new SKPaint { Color = new SKColor(35, 43, 39, 38), IsAntialias = true };
        canvas.DrawOval(180, 306, 103, 15, shadow);
        using var body = Fill(profile.Body);
        using var accent = Fill(profile.Accent);
        using var detail = Stroke(profile.Detail, 5);
        using var soft = Stroke(profile.Detail.WithAlpha(115), 3);
        switch (profile.Id)
        {
            case "fish": DrawFish(canvas, body, accent, detail, soft); break;
            case "dragon": DrawDragon(canvas, body, accent, detail, soft); break;
            case "abyss": DrawAbyss(canvas, body, accent, detail, soft); break;
            case "cultivator": DrawCultivator(canvas, body, accent, detail, soft); break;
            case "flame": DrawFlame(canvas, body, accent, detail, soft); break;
            case "fox": DrawFox(canvas, body, accent, detail, soft); break;
            case "robot": DrawRobot(canvas, body, accent, detail, soft); break;
            default: DrawSpirit(canvas, body, accent, detail, soft); break;
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static void DrawFish(SKCanvas c, SKPaint b, SKPaint a, SKPaint l, SKPaint s)
    {
        using var tail = Path("M78 188 Q32 145 46 215 Q58 245 92 215 Z");
        c.DrawPath(tail, a); c.DrawPath(tail, l);
        using var fin = Path("M135 245 Q190 280 235 244 Q188 264 135 245 Z");
        c.DrawPath(fin, a); c.DrawPath(fin, l);
        c.DrawOval(180, 180, 108, 118, b); c.DrawOval(180, 180, 108, 118, l);
        c.DrawOval(180, 210, 78, 66, a);
        for (var i = 0; i < 4; i++)
            c.DrawArc(new SKRect(70 + i * 13, 135 + i * 14, 104 + i * 13, 169 + i * 14), 210, 100, false, s);
        c.DrawCircle(70, 96, 10, a); c.DrawCircle(97, 72, 6, s);
    }

    private static void DrawDragon(SKCanvas c, SKPaint b, SKPaint a, SKPaint l, SKPaint s)
    {
        using var wing = Path("M100 190 Q32 110 52 222 Q72 192 112 222 Z");
        c.DrawPath(wing, a); c.DrawPath(wing, l);
        using var tail = Path("M248 215 Q310 196 308 250 Q290 226 258 238");
        c.DrawPath(tail, l);
        c.DrawOval(180, 190, 98, 106, b); c.DrawOval(180, 190, 98, 106, l);
        using var horn = Path("M125 111 Q102 58 146 92 Q142 72 163 105 Z M235 111 Q258 58 214 92 Q218 72 197 105 Z");
        c.DrawPath(horn, a); c.DrawPath(horn, l);
        for (var i = 0; i < 3; i++)
            c.DrawArc(new SKRect(132 + i * 20, 235, 154 + i * 20, 257), 215, 100, false, s);
        c.DrawCircle(272, 112, 7, a); c.DrawCircle(290, 92, 4, s);
    }

    private static void DrawAbyss(SKCanvas c, SKPaint b, SKPaint a, SKPaint l, SKPaint s)
    {
        for (var i = 0; i < 5; i++)
        {
            var x = 105 + i * 37;
            using var tentacle = Path($"M{x} 220 Q{x-18} 260 {x+8} 289 Q{x+29} 306 {x+23} 276");
            c.DrawPath(tentacle, l);
            c.DrawCircle(x + 20, 276, 5, a);
        }
        using var dome = Path("M82 214 Q86 98 180 96 Q274 98 278 214 Q238 250 180 250 Q122 250 82 214 Z");
        c.DrawPath(dome, b); c.DrawPath(dome, l);
        c.DrawOval(180, 212, 57, 24, a);
        c.DrawCircle(82, 92, 7, a); c.DrawCircle(286, 79, 5, a); c.DrawCircle(255, 57, 4, a);
        c.DrawLine(104, 111, 110, 111, s); c.DrawLine(252, 112, 258, 112, s);
    }

    private static void DrawCultivator(SKCanvas c, SKPaint b, SKPaint a, SKPaint l, SKPaint s)
    {
        using var robe = Path("M125 145 Q180 122 235 145 L271 279 Q180 311 89 279 Z");
        c.DrawPath(robe, b); c.DrawPath(robe, l);
        using var sleeve = Path("M112 176 Q62 202 77 251 Q112 266 132 220 Z M248 176 Q298 202 283 251 Q248 266 228 220 Z");
        c.DrawPath(sleeve, a); c.DrawPath(sleeve, l);
        using var hair = Path("M129 133 Q115 77 180 74 Q245 77 231 133 Z");
        c.DrawPath(hair, l);
        c.DrawOval(180, 86, 20, 20, b); c.DrawOval(180, 86, 20, 20, l);
        c.DrawLine(146, 80, 214, 80, a);
        c.DrawLine(159, 170, 180, 227, l); c.DrawLine(201, 170, 180, 227, l);
        c.DrawCircle(180, 253, 12, a); c.DrawCircle(180, 253, 12, l);
        c.DrawArc(new SKRect(84, 155, 122, 179), 160, 175, false, s);
        c.DrawArc(new SKRect(239, 155, 277, 179), 200, 175, false, s);
    }

    private static void DrawFlame(SKCanvas c, SKPaint b, SKPaint a, SKPaint l, SKPaint s)
    {
        using var cloak = Path("M116 196 Q68 236 87 283 Q180 315 273 283 Q292 236 244 196 Z");
        c.DrawPath(cloak, a); c.DrawPath(cloak, l);
        c.DrawOval(180, 187, 95, 105, b); c.DrawOval(180, 187, 95, 105, l);
        using var hair = Path("M94 151 L108 75 L140 112 L164 54 L190 105 L218 58 L238 114 L270 82 L262 160 Q180 121 94 151 Z");
        c.DrawPath(hair, l); c.DrawPath(hair, a);
        c.DrawRoundRect(new SKRect(151, 251, 209, 270), 9, 9, a);
        c.DrawCircle(65, 120, 7, a); c.DrawCircle(299, 144, 5, a); c.DrawCircle(287, 104, 4, s);
    }

    private static void DrawFox(SKCanvas c, SKPaint b, SKPaint a, SKPaint l, SKPaint s)
    {
        using var tail = Path("M243 223 Q328 150 307 247 Q283 287 238 271 Q273 247 243 223 Z");
        c.DrawPath(tail, a); c.DrawPath(tail, l);
        using var ears = Path("M101 132 L93 52 L150 102 Z M219 101 L268 48 L262 139 Z");
        c.DrawPath(ears, b); c.DrawPath(ears, l);
        using var inner = Path("M108 107 L104 76 L132 102 Z M238 102 L259 77 L254 114 Z");
        c.DrawPath(inner, a);
        c.DrawOval(180, 190, 95, 106, b); c.DrawOval(180, 190, 95, 106, l);
        c.DrawOval(180, 274, 43, 22, a);
        c.DrawOval(73, 253, 25, 30, a); c.DrawOval(287, 253, 25, 30, a);
        c.DrawCircle(58, 104, 6, a); c.DrawCircle(305, 93, 4, s);
    }

    private static void DrawRobot(SKCanvas c, SKPaint b, SKPaint a, SKPaint l, SKPaint s)
    {
        c.DrawLine(180, 98, 180, 50, l); c.DrawCircle(180, 47, 11, a); c.DrawCircle(180, 47, 11, l);
        c.DrawRoundRect(new SKRect(103, 115, 257, 196), 24, 24, b);
        c.DrawRoundRect(new SKRect(103, 115, 257, 196), 24, 24, l);
        c.DrawRoundRect(new SKRect(100, 186, 260, 286), 36, 36, b);
        c.DrawRoundRect(new SKRect(100, 186, 260, 286), 36, 36, l);
        c.DrawRoundRect(new SKRect(128, 225, 232, 253), 12, 12, a);
        c.DrawCircle(116, 143, 7, a); c.DrawCircle(244, 143, 7, a);
        c.DrawLine(70, 218, 96, 218, s); c.DrawLine(264, 218, 290, 218, s);
        c.DrawCircle(74, 218, 8, a); c.DrawCircle(286, 218, 8, a);
    }

    private static void DrawSpirit(SKCanvas c, SKPaint b, SKPaint a, SKPaint l, SKPaint s)
    {
        using var cloud = Path("M110 230 Q68 230 79 188 Q59 126 128 122 Q153 67 211 108 Q271 82 284 148 Q327 176 286 218 Q277 252 229 237 Z");
        c.DrawPath(cloud, b); c.DrawPath(cloud, l);
        c.DrawOval(180, 267, 68, 21, a);
        c.DrawCircle(82, 93, 7, a); c.DrawCircle(287, 106, 5, a); c.DrawCircle(246, 55, 4, s);
    }

    private static SKPaint Fill(SKColor color) => new()
    {
        Color = color, IsAntialias = true,
        Shader = SKShader.CreateLinearGradient(new SKPoint(90, 70), new SKPoint(270, 290),
            [color, color.WithAlpha(220)], SKShaderTileMode.Clamp)
    };
    private static SKPaint Stroke(SKColor color, float width) => new()
    {
        Color = color, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width,
        StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round
    };
    private static SKPath Path(string data) => SKPath.ParseSvgPathData(data);
}
