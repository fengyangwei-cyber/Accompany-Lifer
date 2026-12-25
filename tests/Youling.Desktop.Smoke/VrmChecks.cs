using System.IO;
using System.Windows;
using Microsoft.Web.WebView2.Wpf;
using SkiaSharp;
using Youling.Desktop.Integration;

internal static class VrmChecks
{
    public static int Run(string modelPath, string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);
        var app = new Application();
        var view = new WebView2();
        var window = new Window
        {
            Title = "Youling VRM Check", Width = 420, Height = 520,
            Content = view, Background = System.Windows.Media.Brushes.Transparent,
            AllowsTransparency = true, WindowStyle = WindowStyle.None
        };
        var code = 1;
        window.Loaded += async (_, _) =>
        {
            VrmWebViewHost? host = null;
            try
            {
                var info = VrmModelStore.Import(modelPath);
                host = await VrmWebViewHost.CreateAsync(view);
                if (!await host.LoadModelAsync(info.StoredFile, CancellationToken.None))
                    throw new InvalidDataException("VRM 未能加载：" + host.LastError);
                await host.SetStateAsync(new VrmRenderState("happy", "play", true, ""));
                await Task.Delay(900);
                var png = await host.CapturePngAsync();
                var path = Path.Combine(outputDirectory, "vrm-preview.png");
                File.WriteAllBytes(path, png);
                using var bitmap = SKBitmap.Decode(png) ?? throw new InvalidDataException("预览不是有效图片。");
                var visible = bitmap.Pixels.Count(pixel => pixel.Alpha > 80);
                if (visible < 5_000) throw new InvalidDataException("VRM 预览没有足够可见像素。");
                Console.WriteLine($"VRM OK: {info.DisplayName}; authors={string.Join(',', info.Authors)}; " +
                    $"license={info.LicenseUrl}; commercial={info.CommercialUsage}; redistribution={info.Redistribution}");
                Console.WriteLine($"Preview: {png.Length} bytes, {visible} visible pixels -> {path}");
                host.Dispose();
                host = null;
                var pet = new Youling.Desktop.VrmPetWindow { Left = 120, Top = 120 };
                pet.SetSpirit(new Youling.Desktop.Rendering.SpiritAsset(png, "VRM test", 50, 0, 0,
                    ModelFile: info.StoredFile));
                pet.Show();
                await Task.Delay(1_200);
                if (!pet.IsReady) throw new InvalidDataException("独立 VRM 桌面窗口未能加载模型。");
                pet.Close();
                Console.WriteLine("VRM desktop window OK");
                code = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally
            {
                host?.Dispose();
                window.Close();
                app.Shutdown(code);
            }
        };
        app.Run(window);
        return code;
    }
}
