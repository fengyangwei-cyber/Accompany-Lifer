using SkiaSharp;
using Youling.Desktop.Integration;

namespace Youling.Desktop.Rendering;

internal static class ArchetypeArtwork
{
    private static readonly string[] Keys = ["fish", "dragon", "abyss", "cultivator", "flame", "fox", "robot", "spirit", "tide", "ivory", "maple", "astro"];
    private static readonly Lazy<Dictionary<string, byte[]>> Images = new(Load);
    public static byte[] Render(ArchetypeProfile profile) => Images.Value[profile.Id];

    private static Dictionary<string, byte[]> Load()
    {
        Dictionary<string, byte[]> result = new();
        foreach (var first in new[] { 0, 4, 8 })
        {
            var file = first == 0 ? "gallery.png" : first == 4 ? "gallery2.png" : "gallery3.png";
            using var stream = typeof(ArchetypeArtwork).Assembly.GetManifestResourceStream("Youling.Desktop.Assets." + file);
            using var atlas = SKBitmap.Decode(stream);
            for (int i = 0; i < 4; i++)
            {
                if (Keys[first + i] == "tide") continue; // 鲸鲸只使用和游戏共用的动作图。
                var split = first switch { 0 => 618, 4 => 634, _ => atlas.Height / 2 };
                int left = i % 2 * (atlas.Width / 2), top = i < 2 ? 0 : split;
                int bottom = i >= 2 ? atlas.Height : split;
                int inset = first == 8 ? 38 : 0;
                using var tile = new SKBitmap();
                if (!atlas.ExtractSubset(tile, new SKRectI(left + inset, top + inset, left + atlas.Width / 2 - inset, bottom - inset)))
                    throw new System.IO.InvalidDataException(file);
                using var data = tile.Encode(SKEncodedImageFormat.Png, 100);
                result.Add(Keys[first + i], data.ToArray());
            }
        }
        result["tide"] = SkiaPetRenderer.DefaultWhalePng();
        return result;
    }
}
