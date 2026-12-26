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
        // A user-supplied local skin stays outside the distributed application.
        var local = System.IO.Path.Combine(Youling.Gateway.Protocol.CloudPreferences.DirectoryPath, "fisharchive-q.png");
        try
        {
            if (System.IO.File.Exists(local) && new System.IO.FileInfo(local).Length < 4000000)
            {
                using var picture = SKBitmap.Decode(local);
                if (picture is { Width: 373, Height: 452 })
                {
                    // Only key out black connected to the outside of this sticker's white contour.
                    var pixels = picture.Pixels;
                    Queue<int> edge = new();
                    void Visit(int index)
                    {
                        var p = pixels[index];
                        if (p.Alpha == 0 || Math.Max(p.Red, Math.Max(p.Green, p.Blue)) > 95) return;
                        pixels[index] = SKColors.Transparent;
                        edge.Enqueue(index);
                    }
                    Visit(0);
                    while (edge.TryDequeue(out var index))
                    {
                        if (index % picture.Width > 0) Visit(index - 1);
                        if (index % picture.Width < picture.Width - 1) Visit(index + 1);
                        if (index >= picture.Width) Visit(index - picture.Width);
                        if (index + picture.Width < pixels.Length) Visit(index + picture.Width);
                    }
                    using var surface = new SKBitmap(picture.Width, picture.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                    surface.Pixels = pixels;
                    using var png = surface.Encode(SKEncodedImageFormat.Png, 100);
                    result["tide"] = png.ToArray();
                }
            }
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException) { }
        return result;
    }
}
