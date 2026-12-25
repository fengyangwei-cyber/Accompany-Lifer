using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Youling.Desktop.Rendering;
using Youling.Infrastructure.Windows.Screen;
using Youling.Renderer.Rig;

internal static class FeatureChecks
{
    public static int Run(string photo)
    {
        var app = new Application();
        var target = new Window { Title = "有灵 · 测试色块", Background = Brushes.OrangeRed,
            Width = 360, Height = 260, ResizeMode = ResizeMode.NoResize };
        target.Loaded += async (_, _) =>
        {
            try
            {
                // Capture only this fixture by HWND. Never sample the foreground or contact the gateway.
                await Task.Delay(500);
                var handle = new WindowInteropHelper(target).Handle;
                var result = await Task.Run(async () => await WindowsGraphicsCaptureFrameGrabber.CaptureAsync(handle)).WaitAsync(TimeSpan.FromSeconds(8));
                using (var frame = result.Frame)
                {
                    if (frame == null) throw new InvalidDataException(result.Status.ToString());
                    var offset = frame.Height / 2 * frame.RowPitch + frame.Width / 2 * 4;
                    if (frame.Pixels.Span[offset + 2] < 230 || frame.Pixels.Span[offset] > 25)
                        throw new InvalidDataException("Unexpected test window pixel.");
                    Console.WriteLine($"WGC OK {frame.Width}x{frame.Height}");
                }
                var subject = await Task.Run(() => PhotoSubject.Open(photo));
                if (subject.Mask == null || subject.Mask.Max() - subject.Mask.Min() < .4f)
                    throw new InvalidDataException("No usable subject mask.");
                var manifest = await new RigAssetLibrary().LoadAsync(Path.Combine(AppContext.BaseDirectory,
                    "assets", "rigs", "probe-sprite"));
                using var renderer = new SkiaPetRenderer(manifest, 440, 440);
                renderer.SetSpirit(new SpiritAsset(subject.Cut(42), "", 50, 0, 0));
                renderer.Render(.3f);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create((BitmapSource)renderer.Surface));
                using var output = File.Create(Path.Combine(Path.GetTempPath(), "Youling-Photo.png"));
                encoder.Save(output);
                Console.WriteLine("Photo OK");
                app.Shutdown(0);
            }
            catch (Exception e) { Console.Error.WriteLine(e); app.Shutdown(1); }
        };
        return app.Run(target);
    }
}
