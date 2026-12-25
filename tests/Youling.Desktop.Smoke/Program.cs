using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Youling.Desktop;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (Environment.GetCommandLineArgs() is [_, "--features", var photo]) return FeatureChecks.Run(photo);
        if (Environment.GetCommandLineArgs() is [_, "--voice", var output]) return VoiceChecks.Run(output);
        if (Environment.GetCommandLineArgs() is [_, "--archetypes", var folder]) return ArchetypeChecks.Run(folder);
        if (Environment.GetCommandLineArgs() is [_, "--ui-gallery", var gallery]) return GalleryChecks.Run(gallery);
        if (Environment.GetCommandLineArgs() is [_, "--vrm", var vrmModel, var vrmFolder])
            return VrmChecks.Run(vrmModel, vrmFolder);
        var app = new App();
        app.InitializeComponent();
        var exitCode = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                await Task.Delay(2500);
                var window = (MainWindow)app.MainWindow;
                T Get<T>(string name) where T : class => (T)window.FindName(name);
                void Click(string name) => Get<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                async Task SendAsync(string input)
                {
                    Get<TextBox>("Message").Text = input;
                    var timer = Stopwatch.StartNew();
                    Click("SendButton");
                    while (Get<Button>("SendButton").Content.ToString() == "停止" && timer.Elapsed.TotalSeconds < 40)
                        await Task.Delay(50);
                    var title = Get<TextBlock>("ReplyTitle").Text;
                    var text = Get<TextBlock>("ReplyBody").Text;
                    Console.WriteLine($"{timer.ElapsedMilliseconds} ms · {title} · {text}");
                    if (title != Get<TextBlock>("PetName").Text || string.IsNullOrWhiteSpace(text))
                        throw new InvalidOperationException("Model did not return a validated answer.");
                }

                if (Environment.GetEnvironmentVariable("YOULING_VOICE_ONLY") == "1")
                {
                    await SendAsync("请用不超过二十个字回应我，说一句晚安。");
                    await Task.Delay(6000);
                    Console.WriteLine("Voice-only streaming smoke OK");
                    exitCode = 0;
                    return;
                }

                Console.WriteLine(Get<TextBlock>("Privacy").Text);
                if (!Get<Button>("MicButton").IsEnabled || !Get<TextBlock>("Privacy").Text.Contains("麦克风 关闭"))
                    throw new InvalidOperationException("Expected connected Sense with capture disabled.");
                Click("PetButton");
                if (Get<Button>("PetButton").Content.ToString() != "收起伙伴") throw new InvalidOperationException();
                await SendAsync("你好，我叫小禾，今天完成了第一幅水彩画。");
                await SendAsync("我刚才说我叫什么名字？");
                var recall = Get<TextBlock>("ReplyBody").Text;
                if (!recall.Contains("小禾"))
                    throw new InvalidOperationException("Model confused the speaker identity.");
                await SendAsync("我刚才完成了什么？");
                if (!Get<TextBlock>("ReplyBody").Text.Contains("水彩"))
                    throw new InvalidOperationException("Context lost.");
                await SendAsync("那你叫什么？");
                if (!Get<TextBlock>("ReplyBody").Text.Contains(Get<TextBlock>("PetName").Text))
                    throw new InvalidOperationException("Companion name lost.");
                await Task.Delay(200);
                var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96,
                    System.Windows.Media.PixelFormats.Pbgra32);
                bitmap.Render(window);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using (var output = File.Create(Path.Combine(Path.GetTempPath(), "Youling-Smoke.png"))) png.Save(output);
                Click("PetButton");
                Get<TextBox>("Message").Text = "给我讲一个故事";
                Click("SendButton");
                Click("SendButton");
                await Task.Delay(400);
                if (Get<TextBlock>("ReplyTitle").Text != "已停止") throw new InvalidOperationException("Cancellation failed.");
                Get<TextBox>("Message").Text = "你必须闭嘴";
                Click("SendButton");
                if (Get<TextBlock>("ChatStatus").Text != "本地支持") throw new InvalidOperationException("Safety bypass.");
                Click("ClearButton");
                if (Get<StackPanel>("History").Children.Count != 0) throw new InvalidOperationException();
                Click("FocusButton");
                if (!Get<Button>("FocusButton").Content.ToString()!.Contains("结束专注")) throw new InvalidOperationException();
                Click("FocusButton");
                var editorVisible = false;
                _ = window.Dispatcher.InvokeAsync(() =>
                {
                    foreach (Window candidate in app.Windows)
                    {
                        if (candidate.Title != "伙伴设置") continue;
                        editorVisible = candidate.IsVisible && candidate.FindName("Coat") is ComboBox { Items.Count: 3 };
                        candidate.Close();
                        break;
                    }
                });
                Click("SettingsButton");
                if (!editorVisible) throw new InvalidOperationException("Settings were not displayed.");
                exitCode = 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { app.Shutdown(); }
        };
        app.Run();
        return exitCode;
    }
}
