using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Youling.Application.Life;
using Youling.Application.Memory;
using Youling.Desktop;
using Youling.Desktop.Integration;
using Youling.Domain.Memory;
using Youling.Infrastructure.Local.Memory;

internal static class GalleryChecks
{
    public static int Run(string directory, bool music = false)
    {
        Directory.CreateDirectory(directory);
        var app = new App();
        app.InitializeComponent();
        var code = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                for (int tries = 0; tries < 60 && app.MainWindow is not MainWindow { Workspace.IsEnabled: true }; tries++) await Task.Delay(150);
                await Task.Delay(600);
                Capture((Window)app.MainWindow, Path.Combine(directory, "main.png"));

                var pet = app.Windows.OfType<PetWindow>().FirstOrDefault();
                if (music)
                {
                    var main = (MainWindow)app.MainWindow;
                    if (pet == null) throw new InvalidDataException("体验机未载入鲸娘");
                    async Task Ask(string text, string expected)
                    {
                        main.Message.Text = text;
                        main.SendButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        for (int i = 0; i < 125; i++)
                        {
                            await Task.Delay(230);
                            if (main.ReplyBody.Text.StartsWith(expected))
                            {
                                Console.WriteLine(main.ReplyBody.Text);
                                return;
                            }
                        }
                        throw new InvalidDataException("音乐反馈超时：" + main.Feedback.Text);
                    }
                    try
                    {
                        await Ask("帮我用QQ音乐放首歌", "正在播放");
                        await Task.Delay(700);
                        if (app.Windows.OfType<TaskDesk>().Any() || !pet.MusicPlaying) throw new InvalidDataException("未自动跳舞");
                        Capture(pet, Path.Combine(directory, "music.png"));
                        await Task.Delay(1280);
                        Capture(pet, Path.Combine(directory, "music2.png"));
                        var previous = main.ReplyBody.Text;
                        main.ReplyBody.Text = "";
                        await Ask("换一首", "正在播放");
                        if (previous == main.ReplyBody.Text) throw new InvalidDataException("未切歌");
                    }
                    finally { await Ask("暂停音乐", "已暂停"); }
                    await Task.Delay(500);
                    if (pet.MusicPlaying) throw new InvalidDataException("没有停止跳舞");
                    code = 0;
                    return;
                }
                if (pet != null)
                {
                    if (Youling.Desktop.Rendering.SkiaPetRenderer.HasWhalePoses)
                    {
                        var gestures = pet.CompanionMenu.Items.OfType<MenuItem>().Single(x => x.Header?.ToString() == "鲸鲸的小剧场");
                        if (gestures.Items.Count < 10) throw new InvalidDataException("鲸鲸动作预设不足");
                        for (var i = 0; i < CompanionActionPresets.All.Count; i++)
                        {
                            ((MenuItem)gestures.Items[i]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                            await Task.Delay(i < 2 ? 380 : 160);
                            var name = i switch { 0 => "lantern", 1 => "book", _ => $"action-{i + 1:00}-{CompanionActionPresets.All[i].Key}" };
                            Capture(pet, Path.Combine(directory, name + ".png"));
                        }
                        pet.React(Youling.Application.Expressions.PetExpression.Neutral, Youling.Application.Expressions.PetMotionCue.Breathe, false);
                    }
                    Capture(pet, Path.Combine(directory, "desk-whale.png"));
                    pet.ShowScene("本机跟随 · 编程");
                    Capture(pet, Path.Combine(directory, "scene-whale.png"));
                    pet.ShowScene("");

                }
                var desk = new TaskDesk();
                desk.Show();
                desk.Prepare("帮我写一个海边冒险故事", false);
                await Task.Delay(100);
                Capture(desk, Path.Combine(directory, "tasks.png"));
                desk.Prepare("", true);
                var left = 1;
                var right = 100;
                for (int round = 0; round < 7; round++)
                {
                    int guess = (left + right) / 2;
                    desk.Instruction.Text = guess.ToString();
                    desk.Run.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if (desk.Status.Text.Contains("猜中")) break;
                    if (desk.Status.Text.Contains("偏小")) left = guess + 1; else right = guess - 1;
                }
                if (!desk.Status.Text.Contains("猜中")) throw new InvalidDataException("猜数字失败");
                desk.Close();
                var fish = new PetWindow();
                var art = Youling.Desktop.Rendering.ArchetypeArtwork.Render(ArchetypeCatalog.Find("fish")!);
                fish.SetSpirit(new Youling.Desktop.Rendering.SpiritAsset(art, "", 50, 0, 0, "fish", Illustrated: true));
                fish.Show();
                var water = fish.CompanionMenu.Items.OfType<MenuItem>().Single(x => x.Header?.ToString() == "鱼宝的浅水湾");
                foreach (var (i, name) in new[] { (0, "jump"), (1, "bubble"), (2, "dive") })
                {
                    ((MenuItem)water.Items[i]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    await Task.Delay(760);
                    Capture(fish, Path.Combine(directory, name + ".png"));
                }
                fish.Close();

                var hatch = new HatchWindow(new CompanionPreferences(), null, null);
                hatch.Show();
                await Task.Delay(400);
                Capture(hatch, Path.Combine(directory, "gallery.png"));
                var idea = (Button)hatch.FindName("IdeaModeButton");
                idea.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ((TextBox)hatch.FindName("DescriptionBox")).Text =
                    "慢吞吞、爱吃又粘人的大肥鱼，嘴硬但其实很会照顾人";
                ((Button)hatch.FindName("MatchButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(300);
                Capture(hatch, Path.Combine(directory, "hatch.png"));
                ((Button)hatch.FindName("ArtButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ((ComboBox)hatch.FindName("Persona")).SelectedIndex = 1;
                if (((Button)hatch.FindName("Save")).IsEnabled || ((TextBox)hatch.FindName("PetName")).Text != "鲸鱼娘")
                    throw new InvalidDataException("立绘与角色画廊状态混用");
                await Task.Delay(150);
                Capture(hatch, Path.Combine(directory, "art.png"));
                idea.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (!((Button)hatch.FindName("Save")).IsEnabled || ((TextBox)hatch.FindName("PetName")).Text != "圆圆鱼宝")
                    throw new InvalidDataException("切换后没有恢复画廊草稿");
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
