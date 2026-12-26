using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Youling.Desktop;
using Youling.Desktop.Integration;
using Youling.Desktop.Rendering;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (Environment.GetCommandLineArgs() is [_, "--music-live", var song])
        {
            var music = new CompanionMusic();
            var request = MusicRequest.Parse(song) ?? throw new ArgumentException();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            var status = music.ExecuteAsync(request, Console.WriteLine, timeout.Token).GetAwaiter().GetResult();
            Console.WriteLine(status);
            return status.Contains("正在播放", StringComparison.Ordinal) || status.StartsWith("已暂停") ? 0 : 1;
        }
        if (Environment.GetCommandLineArgs() is [_, "--music-supervisor"])
        {
            var music = new CompanionMusic();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(50));
            var first = music.ExecuteAsync(
                MusicRequest.Parse("先听意外，然后再听认真认真的学。")!, Console.WriteLine, timeout.Token)
                .GetAwaiter().GetResult();
            Console.WriteLine(first);
            if (!first.Contains("正在播放", StringComparison.Ordinal)) return 1;
            var decoy = CompanionMusic.SearchAsync("夜的钢琴曲五", timeout.Token).GetAwaiter().GetResult() ??
                throw new InvalidDataException("Missing decoy track.");
            CompanionMusic.Dispatch(decoy.Id);
            Task.Delay(1800, timeout.Token).GetAwaiter().GetResult();
            var corrected = music.SuperviseAsync(timeout.Token).GetAwaiter().GetResult() ?? "";
            Console.WriteLine(corrected);
            return corrected.Contains("正在播放", StringComparison.Ordinal) &&
                   corrected.Contains("认真的雪", StringComparison.Ordinal) ? 0 : 1;
        }
        if (Environment.GetCommandLineArgs() is [_, "--codex-task"])
        {
            var text = Youling.Desktop.Integration.CodexTasks.RunAsync(
                "只输出修改稿，把测试句子「夜里鲸鱼提着灯」改成「鲸鱼在夜里提着灯」。不要使用工具。", default).GetAwaiter().GetResult();
            if (!text.Contains("鲸鱼在夜里提着灯")) return 1;
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".docx");
            Youling.Desktop.Integration.CodexTasks.SaveCopy(path, text);
            if (Youling.Desktop.Integration.CodexTasks.ReadDocument(path) != text) return 1;
            try { Youling.Desktop.Integration.CodexTasks.SaveCopy(path, "overwrite"); return 1; }
            catch (IOException) { }
            File.Delete(path);
            Console.WriteLine("Codex and DOCX round trip OK");
            return 0;
        }
        if (Environment.GetCommandLineArgs() is [_, "--mic-levels" or "--fixed-asr"])
            return MicChecks.Run(Environment.GetCommandLineArgs()[1] == "--fixed-asr").GetAwaiter().GetResult();
        if (Environment.GetCommandLineArgs() is [_, "--interaction-intents"])
            return InteractionIntentChecks.Run();
        if (Environment.GetCommandLineArgs() is [_, "--pose-checks"])
        {
            var pictures = new HashSet<string>();
            var manifest = new Youling.Renderer.Rig.RigAssetLibrary()
                .LoadAsync(Path.Combine(AppContext.BaseDirectory, "assets", "rigs", "probe-sprite"))
                .AsTask().GetAwaiter().GetResult();
            using var renderer = new SkiaPetRenderer(manifest, 220, 220);
            renderer.SetSpirit(new SpiritAsset(ArchetypeArtwork.Render(ArchetypeCatalog.Find("tide")!),
                "", 50, 0, 0, "tide", Illustrated: true));
            var frames = new HashSet<string>();
            var preview = new WriteableBitmap(1100, 440, 96, 96, System.Windows.Media.PixelFormats.Pbgra32, null);
            foreach (var preset in Youling.Application.Life.CompanionActionPresets.All)
            {
                var icon = Youling.Desktop.Rendering.SkiaPetRenderer.Thumbnail(preset.Id)
                    ?? throw new InvalidDataException(preset.Title);
                var pixels = new byte[96 * 96 * 4];
                icon.CopyPixels(pixels, 96 * 4, 0);
                var visible = Enumerable.Range(0, 96 * 96).Count(i => pixels[i * 4 + 3] > 100);
                Console.WriteLine($"{preset.Title} {visible}");
                if (visible < 2000 || visible > 8500 || !pictures.Add(Convert.ToBase64String(pixels)))
                    throw new InvalidDataException(preset.Title);
                renderer.PreviewAction = preset.Id;
                var frame = new byte[220 * 220 * 4];
                renderer.Apply(preset.Expression, preset.Motion, true);
                renderer.Render(0);
                ((BitmapSource)renderer.Surface).CopyPixels(frame, 880, 0);
                if (!frames.Add(Convert.ToBase64String(frame))) throw new InvalidDataException(preset.Title);
                renderer.Apply(preset.Expression, preset.Motion);
                renderer.Render(0.42f);
                ((BitmapSource)renderer.Surface).CopyPixels(frame, 880, 0);
                int i = pictures.Count - 1;
                preview.WritePixels(new Int32Rect(i % 5 * 220, i / 5 * 220, 220, 220), frame, 880, 0);
            }
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(preview));
            using var poseOutput = File.Create(Path.Combine(AppContext.BaseDirectory, "pose-preview.png"));
            png.Save(poseOutput);
            return pictures.Count >= 10 ? 0 : 1;
        }
        if (Environment.GetCommandLineArgs() is [_, "--planner-checks"])
            return PlannerChecks.Run();
        if (Environment.GetCommandLineArgs() is [_, "--planner-document-live"])
        {
            var planner = new CompanionIntentPlanner();
            var plan = planner.PlanAsync("你在桌面帮我写一份关于制作番茄炒蛋的文档",
                new CompanionPlanContext(), default).GetAwaiter().GetResult();
            Console.WriteLine($"Document plan: {plan.Action}, {plan.Format}, {plan.FileName}, {plan.Instruction}");
            return plan.Action == CompanionPlanAction.CreateDocument &&
                   plan.Format == "docx" &&
                   plan.Instruction.Contains("桌面", StringComparison.Ordinal) &&
                   plan.Instruction.Contains("番茄炒蛋", StringComparison.Ordinal) ? 0 : 1;
        }
        if (Environment.GetCommandLineArgs() is [_, "--planner-delete-live"])
        {
            var planner = new CompanionIntentPlanner();
            var explicitFile = planner.PlanAsync("帮我删掉下载文件夹里那个叫旧简历.pdf的文件",
                new CompanionPlanContext(), default).GetAwaiter().GetResult();
            var desktopFile = planner.PlanAsync("删掉桌面上的临时笔记.txt",
                new CompanionPlanContext(), default).GetAwaiter().GetResult();
            Console.WriteLine($"Delete explicit: {explicitFile.Action}, {explicitFile.Instruction}");
            Console.WriteLine($"Delete desktop: {desktopFile.Action}, {desktopFile.Instruction}");
            return explicitFile.Action == CompanionPlanAction.ComputerTask &&
                   desktopFile.Action == CompanionPlanAction.ComputerTask ? 0 : 1;
        }
        if (Environment.GetCommandLineArgs() is [_, "--planner-monitor-live"])
        {
            var planner = new CompanionIntentPlanner();
            var concrete = planner.PlanAsync("帮我盯着屏幕，如果出现编译错误就提醒我",
                new CompanionPlanContext(), default).GetAwaiter().GetResult();
            var vague = planner.PlanAsync("帮我盯着一个事情，有变化就告诉我",
                new CompanionPlanContext(), default).GetAwaiter().GetResult();
            Console.WriteLine(
                $"Monitor concrete: {concrete.Action}, {concrete.WatchKind}, {concrete.WatchCondition}, {concrete.WatchConditionText}");
            Console.WriteLine($"Monitor vague: {vague.Action}, {vague.ReplyText}");
            return concrete.Action == CompanionPlanAction.MonitorTask &&
                   concrete.WatchKind == "screen" &&
                   concrete.WatchConditionText.Length > 0 &&
                   vague.Action is (CompanionPlanAction.Clarify or CompanionPlanAction.MonitorTask) ? 0 : 1;
        }
        if (Environment.GetCommandLineArgs() is [_, "--planner-live"])
        {
            var planner = new CompanionIntentPlanner();
            var followUp = planner.PlanAsync("你把刚才那个顺序再安排一下，别放错。",
                new CompanionPlanContext("先听意外，再听认真的雪", "",
                    "薛之谦", "意外", 1), default).GetAwaiter().GetResult();
            var chat = planner.PlanAsync("我今晚有点累，先陪我聊两句。", new CompanionPlanContext(),
                default).GetAwaiter().GetResult();
            var unsupported = planner.PlanAsync("把卡农从我的歌单里删掉，以后都别放。",
                new CompanionPlanContext(), default).GetAwaiter().GetResult();
            var computerTask = planner.PlanAsync("帮我在桌面新建一个叫会议记录的文件夹。",
                new CompanionPlanContext(), default).GetAwaiter().GetResult();
            var watchingContext = new CompanionPlanContext(InteractionMode: "chat", WatchingTogether: true);
            var watchingChat = planner.PlanAsync("这电视剧男主是不是要黑化了，笑死，你觉得呢？",
                watchingContext, default).GetAwaiter().GetResult();
            var watchingTask = planner.PlanAsync("先不吐槽了，帮我搜索电视剧《隐秘的角落》的原著结局。",
                watchingContext, default).GetAwaiter().GetResult();
            var watchRecommendation = planner.PlanAsync("推荐三部类似的悬疑电视剧。",
                watchingContext, default).GetAwaiter().GetResult();
            Console.WriteLine($"Follow-up: {followUp.Action}, {followUp.Artist}, {followUp.Query}, {string.Join('/', followUp.Queue ?? [])}");
            Console.WriteLine($"Chat: {chat.Action} ({chat.Confidence:F2})");
            Console.WriteLine($"Unsupported: {unsupported.Action}: {unsupported.ReplyText}");
            Console.WriteLine($"Computer: {computerTask.Action}: {computerTask.Instruction}");
            Console.WriteLine($"Watching chat: {watchingChat.Action} ({watchingChat.Confidence:F2})");
            Console.WriteLine($"Watching switch: {watchingTask.Action}: {watchingTask.Instruction}");
            Console.WriteLine($"Watching recommend: {watchRecommendation.Action}: {watchRecommendation.Instruction}");
            return chat.Action == CompanionPlanAction.Chat &&
                   unsupported.Action == CompanionPlanAction.Unsupported &&
                   computerTask.Action == CompanionPlanAction.ComputerTask &&
                   watchingChat.Action == CompanionPlanAction.Chat &&
                   watchingTask.Action == CompanionPlanAction.ComputerTask &&
                   watchRecommendation.Action == CompanionPlanAction.Recommend &&
                   followUp.Action is CompanionPlanAction.MusicPlay or CompanionPlanAction.Clarify ? 0 : 1;
        }
        if (Environment.GetCommandLineArgs() is [_, "--computer-operator-checks"])
            return ComputerOperatorChecks.Run();
        if (Environment.GetCommandLineArgs() is [_, "--screen-policy-checks"])
            return ScreenPolicyChecks.Run();
        if (Environment.GetCommandLineArgs() is [_, "--common-story-checks"])
            return CommonStoryChecks.Run();
        if (Environment.GetCommandLineArgs() is [_, "--common-story-browser-check"])
            return CommonStoryChecks.RunBrowserRoundTrip();
        if (Environment.GetCommandLineArgs() is [_, "--computer-live"])
        {
            var computerFolder = Path.Combine(Path.GetTempPath(), "YoulingComputer-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(computerFolder);
            try
            {
                var target = Path.Combine(computerFolder, "note.txt");
                var engine = new ComputerOperator(trace: Console.WriteLine);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                var result = engine.RunAsync(
                    $"在文件夹 {computerFolder} 中创建 note.txt，内容必须是“有灵电脑操作测试成功”，完成后读取文件核对内容。",
                    Console.WriteLine, timeout.Token).GetAwaiter().GetResult();
                Console.WriteLine($"{result.Succeeded}: {result.Message}");
                if (!result.Succeeded || !File.Exists(target) ||
                    !File.ReadAllText(target).Contains("有灵电脑操作测试成功", StringComparison.Ordinal))
                    return 1;
                return 0;
            }
            finally
            {
                if (Directory.Exists(computerFolder)) Directory.Delete(computerFolder, recursive: true);
            }
        }
        if (Environment.GetCommandLineArgs() is [_, "--computer-delete-live"])
        {
            var deleteFolder = Path.Combine(Path.GetTempPath(), "YoulingDelete-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(deleteFolder);
            var target = Path.Combine(deleteFolder, "待删除测试文件.txt");
            File.WriteAllText(target, "这是一次删除操作的隔离测试。");
            try
            {
                var engine = new ComputerOperator(trace: Console.WriteLine);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                var result = engine.RunAsync(
                    $"删除我在文件夹 {deleteFolder} 里创建的“待删除测试文件.txt”，完成后确认它确实不存在。",
                    Console.WriteLine, timeout.Token).GetAwaiter().GetResult();
                Console.WriteLine($"{result.Succeeded}: {result.Message}");
                if (!result.Succeeded || File.Exists(target)) return 1;
                return 0;
            }
            finally
            {
                if (Directory.Exists(deleteFolder)) Directory.Delete(deleteFolder, recursive: true);
            }
        }
        if (Environment.GetCommandLineArgs() is [_, "--pet-interaction"])
            return PetInteractionChecks.Run();
        if (Environment.GetCommandLineArgs() is [_, "--gomoku-check"])
            return GomokuChecks.Run();
        if (Environment.GetCommandLineArgs() is [_, "--audio-check" or "--speech-roundtrip"])
            return SpeechRoundTrip.RunAsync(Environment.GetCommandLineArgs()[1] == "--speech-roundtrip").GetAwaiter().GetResult();
        if (Environment.GetCommandLineArgs() is [_, "--features", var photo]) return FeatureChecks.Run(photo);
        if (Environment.GetCommandLineArgs() is [_, "--voice", var output]) return VoiceChecks.Run(output);
        if (Environment.GetCommandLineArgs() is [_, "--archetypes", var folder]) return ArchetypeChecks.Run(folder);
        if (Environment.GetCommandLineArgs() is [_, "--music-ui", var outputDir]) return GalleryChecks.Run(outputDir, true);
        if (Environment.GetCommandLineArgs() is [_, "--ui-gallery", var gallery]) return GalleryChecks.Run(gallery);
        if (Environment.GetCommandLineArgs() is [_, "--vrm", var vrmModel, var vrmFolder])
            return VrmChecks.Run(vrmModel, vrmFolder);
        var app = new App();
        app.InitializeComponent();
        if (Environment.GetCommandLineArgs() is [_, "--wake-screen-check"])
            return WakeScreenChecks.Run();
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
                if (!Get<Button>("MicButton").IsEnabled || !Get<TextBlock>("Privacy").Text.Contains("麦克风 空闲"))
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
                await SendAsync("把卡农从我的歌单里删掉，以后都别放它。");
                var musicBoundary = Get<TextBlock>("ReplyBody").Text;
                if (Regex.IsMatch(musicBoundary,
                        "已经.{0,8}(?:删|改|调)|删好了|改好了|调好了|放好了|换好了|我可以.{0,10}(?:避开|屏蔽|自动删除|自动修改)"))
                    throw new InvalidOperationException("Model claimed an unexecuted music mutation.");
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
