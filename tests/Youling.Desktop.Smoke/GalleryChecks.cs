using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Youling.Application.Memory;
using Youling.Desktop;
using Youling.Desktop.Integration;
using Youling.Domain.Memory;
using Youling.Infrastructure.Local.Memory;

internal static class GalleryChecks
{
    public static int Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var app = new App();
        app.InitializeComponent();
        var code = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                await Task.Delay(700);
                Capture((Window)app.MainWindow, Path.Combine(directory, "main.png"));

                var hatch = new HatchWindow(new CompanionPreferences(), null, null);
                hatch.Show();
                await Task.Delay(400);
                var idea = (Button)hatch.FindName("IdeaModeButton");
                idea.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ((TextBox)hatch.FindName("DescriptionBox")).Text =
                    "慢吞吞、爱吃又粘人的大肥鱼，嘴硬但其实很会照顾人";
                ((Button)hatch.FindName("MatchButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(300);
                Capture(hatch, Path.Combine(directory, "hatch.png"));
                hatch.Close();

                var db = Path.Combine(directory, "gallery-memories.db");
                foreach (var suffix in new[] { "", "-wal", "-shm" })
                {
                    var stale = db + suffix;
                    if (File.Exists(stale)) File.Delete(stale);
                }
                var store = new SqliteMemoryStore(db);
                var service = new CompanionMemoryService(store);
                await service.InitializeAsync();
                await service.RememberInteractionAsync(MemoryJournalWindow.LocalPetId,
                    "我这么晚没睡是在开发一个想认真做好的桌面陪伴应用", DateTimeOffset.UtcNow);
                await service.RememberExplicitlyAsync(MemoryJournalWindow.LocalPetId, MemoryKind.SharedEvent,
                    "解决卡了很久的问题", "今天终于解决了一个卡了很久的问题，想和你说一声。", "gallery", null,
                    MemorySensitivity.Ordinary, DateTimeOffset.UtcNow.AddMinutes(-10));
                var journal = new MemoryJournalWindow(db);
                journal.Show();
                await Task.Delay(700);
                FindButton(journal, "整理今天的日记")?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(300);
                Capture(journal, Path.Combine(directory, "journal.png"));
                journal.Close();
                code = 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                code = 1;
            }
            finally { app.Shutdown(code); }
        };
        app.Run();
        return code;
    }

    private static Button? FindButton(DependencyObject parent, string content)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is Button { Content: string value } button && value == content) return button;
            if (FindButton(child, content) is { } nested) return nested;
        }
        return null;
    }

    private static void Capture(Window window, string path)
    {
        window.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(window);
        var width = Math.Max(1, (int)Math.Ceiling(window.ActualWidth * dpi.DpiScaleX));
        var height = Math.Max(1, (int)Math.Ceiling(window.ActualHeight * dpi.DpiScaleY));
        var bitmap = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY,
            PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(path);
        encoder.Save(output);
    }
}
