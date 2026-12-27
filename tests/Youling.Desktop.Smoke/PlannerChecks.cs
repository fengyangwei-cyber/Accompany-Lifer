using System.IO;
using System.Text.RegularExpressions;
using Youling.Desktop.Integration;

internal static class PlannerChecks
{
    public static int Run()
    {
        var midnight = new DateTimeOffset(2026, 12, 31, 23, 55, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 31)));
        if (EverydayContext.Answer("鲸鲸，现在几点了？", "鲸鲸", midnight) != "现在是23:55。" ||
            EverydayContext.Answer("明天星期几", "鲸鲸", midnight) != "明天是2027年1月1日，星期五。" ||
            EverydayContext.Answer("10分钟后是几点", "鲸鲸", midnight)?.Contains("00:05") != true ||
            EverydayContext.Answer("明天几点提醒我", "鲸鲸", midnight) != null ||
            EverydayContext.Answer("纽约现在几点", "鲸鲸", midnight) != null)
            throw new InvalidDataException("日常时间问题的识别或跨日推算有误");
        var lines = ConversationPhrases.Split("他说：“等我一下！”好呀。气温是3.5度。");
        if (lines.Count != 3 || lines[0] != "他说：“等我一下！”" || lines[2] != "气温是3.5度。" ||
            ConversationPhrases.Split("先别急。我看", false).Count != 1)
            throw new InvalidDataException("流式对话分句有误");
        var longText = new string('鲸', 57) + "👩‍💻" + new string('鲸', 260);
        var phrases = ConversationPhrases.Split(longText);
        if (!phrases[0].EndsWith("👩‍💻", StringComparison.Ordinal) || string.Concat(phrases) != longText)
            throw new InvalidDataException("长句截断或拆开了组合字符");
        if (Youling.Desktop.MainWindow.SplitLookReply("看到了。\r\n摘要：正在编程") != ("看到了。", "正在编程") ||
            Youling.Desktop.MainWindow.SplitLookReply("画面有点模糊。") != ("画面有点模糊。", ""))
            throw new InvalidDataException("即时看屏的语音内容应与记忆摘要分开");
        var paper = Youling.Desktop.MainWindow.LimitLookAnswer(
            "### 整体分析\n**首先**，画面左侧呈现了项目目录。\n**其次**，中间区域展示了正在编辑的源代码。\n**最后**，右侧还有终端输出。\n综上，这是一次软件开发活动。",
            Youling.Desktop.MainWindow.DirectLookQuestion);
        if (paper.Length > 90 || Regex.Matches(paper, "[。！？!?]").Count > 2 ||
            paper.Contains("###") || paper.Contains("**") || paper.Contains("综上"))
            throw new InvalidDataException("单次看屏应压成自然的一两句话");
        var help = Youling.Desktop.MainWindow.LimitLookAnswer(
            "这是依赖缺失导致的报错。先运行安装命令补齐依赖。然后重新启动项目。最后检查日志里是否还有红色错误。再逐项核对环境变量。",
            "帮我看下这个报错，怎么解决？");
        if (help.Length > 150 || Regex.Matches(help, "[。！？!?]").Count > 3 || help.Contains("最后检查"))
            throw new InvalidDataException("明确求助报错时应保留关键原因和一个下一步");
        if (DocumentCreationService.ResolveOutputDirectory("放在桌面", "保存到下载目录") !=
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory))
            throw new InvalidDataException("保存位置应优先使用用户原话");
        var calls = 0;
        var planner = new CompanionIntentPlanner((_, _, _) =>
        {
            calls++;
            return Task.FromResult(calls == 1
                ? """{"action":"music_play","confidence":0.91,"query":"意外","artist":"薛之谦","queue":["认真的雪"]}"""
                : """{"action":"music_play","confidence":0.98,"query":"意外","artist":"薛之谦","queue":["认真的雪","违背的青春"]}""");
        });
        var plan = planner.PlanAsync("听完这首再按顺序放后面两首", new CompanionPlanContext(), default).GetAwaiter().GetResult();
        if (calls != 2 || plan.Action != CompanionPlanAction.MusicPlay || plan.Queue?.Count != 2 ||
            plan.Artist != "薛之谦")
            throw new InvalidDataException("The second independent plan review was not applied.");

        var chatCalls = 0;
        var chatPlanner = new CompanionIntentPlanner((_, _, _) =>
        {
            chatCalls++;
            return Task.FromResult("""{"action":"chat","confidence":0.96,"reply":""}""");
        });
        var chat = chatPlanner.PlanAsync("今天有点累", new CompanionPlanContext(), default).GetAwaiter().GetResult();
        if (chatCalls != 1 || chat.Action != CompanionPlanAction.Chat)
            throw new InvalidDataException("Ordinary chat should not receive an action.");

        var unsafePlanner = new CompanionIntentPlanner((_, _, _) => Task.FromResult(
            """{"action":"unsupported","confidence":0.99,"reply":"已经帮你删掉卡农，换好了。"}"""));
        var refused = unsafePlanner.PlanAsync("把卡农从歌单删掉", new CompanionPlanContext(), default)
            .GetAwaiter().GetResult();
        if (refused.Action != CompanionPlanAction.Unsupported ||
            !refused.ReplyText.Contains("没法直接操作", StringComparison.Ordinal) ||
            refused.ReplyText.Contains("已经帮你", StringComparison.Ordinal))
            throw new InvalidDataException("Unsupported action allowed a false completion claim.");
        var computerPlanner = new CompanionIntentPlanner((_, _, _) => Task.FromResult(
            """{"action":"computer_task","confidence":0.97,"instruction":"整理下载目录里的三份报告"}"""));
        var computer = computerPlanner.PlanAsync("帮我整理一下下载目录里的三份报告",
            new CompanionPlanContext(), default).GetAwaiter().GetResult();
        if (computer.Action != CompanionPlanAction.ComputerTask ||
            !computer.Instruction.Contains("三份报告", StringComparison.Ordinal))
            throw new InvalidDataException("Explicit computer task was not routed to the controlled executor.");
        var documentCalls = 0;
        var documentPlanner = new CompanionIntentPlanner((_, _, _) =>
        {
            documentCalls++;
            return Task.FromResult(
                """{"action":"create_document","confidence":0.97,"instruction":"生成一份季度项目总结","format":"docx","filename":"季度项目总结","reply":""}""");
        });
        var documentPlan = documentPlanner.PlanAsync("帮我生成一个 Word 文档，写季度项目总结",
            new CompanionPlanContext(), default).GetAwaiter().GetResult();
        if (documentCalls != 2 || documentPlan.Action != CompanionPlanAction.CreateDocument ||
            documentPlan.Format != "docx" || documentPlan.FileName != "季度项目总结")
            throw new InvalidDataException("Word document request did not produce a verified structured plan.");

        var output = Path.Combine(Path.GetTempPath(), "youling-doc-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (DocumentCreationService.ResolveOutputDirectory("你在桌面帮我写一份关于番茄炒蛋的文档") !=
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) ||
                DocumentCreationService.ResolveOutputDirectory("帮我写一份文档") !=
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "有灵生成"))
                throw new InvalidDataException("Document destination was not resolved from the explicit user location.");
            foreach (var ext in new[] { "txt", "md", "docx" })
            {
                var command = $"帮我在桌面创建 心愿.{ext}，内容：今天辛苦了。";
                if (!DocumentCreationService.TryParseLiteral(command, out var filePlan, out var body) ||
                    filePlan.FileName != "心愿." + ext || body != "今天辛苦了。")
                    throw new InvalidDataException("文件要求识别出错");
                var saved = DocumentCreationService.CreateAsync(command, filePlan.Format, filePlan.FileName,
                    DateTimeOffset.Now, default, outputDirectory: output, literal: body).GetAwaiter().GetResult();
                if (CodexTasks.ReadDocument(saved.Path) != body) throw new InvalidDataException("本机正文不一致");
            }
            if (!DocumentCreationService.TryParseLiteral("在桌面创建一个叫想念的文件", out var plain, out var empty) ||
                plain.FileName != "想念.txt" || empty.Length != 0 ||
                DocumentCreationService.TryParseLiteral("还记得昨天创建的文件吗", out _, out _) ||
                DocumentCreationService.TryParseLiteral("创建 ../别处.txt", out _, out _))
                throw new InvalidDataException("本机创建指令边界出错");
            var blank = DocumentCreationService.CreateAsync("创建空白文件", plain.Format, plain.FileName,
                DateTimeOffset.Now, default, outputDirectory: output, literal: empty).GetAwaiter().GetResult();
            if (new FileInfo(blank.Path).Length != 0) throw new InvalidDataException("空白文件不正确");
            var created = DocumentCreationService.CreateAsync(
                "写一份季度项目总结", "docx", "季度项目总结", DateTimeOffset.Now,
                default, (_, _) => Task.FromResult("季度项目总结\n第一段\n第二段"), output)
                .GetAwaiter().GetResult();
            var duplicate = DocumentCreationService.CreateAsync(
                "写一份季度项目总结", "docx", "季度项目总结", DateTimeOffset.Now,
                default, (_, _) => Task.FromResult("第二份正文"), output)
                .GetAwaiter().GetResult();
            if (!File.Exists(created.Path) || !File.Exists(duplicate.Path) ||
                created.Path == duplicate.Path ||
                !CodexTasks.ReadDocument(created.Path).Contains("第一段", StringComparison.Ordinal) ||
                !CodexTasks.ReadDocument(duplicate.Path).Contains("第二份正文", StringComparison.Ordinal))
                throw new InvalidDataException("Structured document plan did not create verified, non-overwriting files.");
        }
        finally
        {
            if (Directory.Exists(output)) Directory.Delete(output, recursive: true);
        }
        var monitorJson =
            """{"action":"monitor_task","confidence":0.97,"instruction":"帮我盯着报告更新后告诉我","watch_kind":"file","watch_target":"C:\\Users\\Admin1\\Documents\\report.txt","watch_condition":"changed","interval_seconds":3,"duration_minutes":10,"watch_notify":"报告更新了，快来看看。","reply":""}""";
        var monitorPlanner = new CompanionIntentPlanner((_, _, _) => Task.FromResult(monitorJson));
        var monitorPlan = monitorPlanner.PlanAsync("帮我盯着报告，更新后告诉我",
            new CompanionPlanContext(), default).GetAwaiter().GetResult();
        if (monitorPlan.Action != CompanionPlanAction.MonitorTask ||
            monitorPlan.WatchKind != "file" || monitorPlan.WatchCondition != "changed" ||
            monitorPlan.WatchIntervalSeconds != 5 || monitorPlan.WatchDurationMinutes != 10 ||
            !monitorPlan.WatchNotify.Contains("报告更新", StringComparison.Ordinal))
            throw new InvalidDataException(
                $"Continuous watch plan mismatch: {monitorPlan.Action}, {monitorPlan.WatchKind}, {monitorPlan.WatchCondition}, {monitorPlan.WatchIntervalSeconds}, {monitorPlan.WatchDurationMinutes}");
        var clarifyMonitor = new CompanionIntentPlanner((_, _, _) => Task.FromResult(
            """{"action":"monitor_task","confidence":0.95,"instruction":"帮我盯着屏幕","watch_kind":"screen","watch_condition":"screen","reply":""}"""))
            .PlanAsync("帮我盯着屏幕", new CompanionPlanContext(), default).GetAwaiter().GetResult();
        if (clarifyMonitor.Action != CompanionPlanAction.Clarify)
            throw new InvalidDataException("A monitor without an observable condition was not clarified.");

        var watchDirectory = Directory.CreateTempSubdirectory("youling-watch-check-");
        try
        {
            var watchedFile = Path.Combine(watchDirectory.FullName, "report.txt");
            File.WriteAllText(watchedFile, "第一版");
            var spec = new WatchTaskSpec("file", watchedFile, "changed", "", 5, 10, "报告更新了", "盯着报告");
            var evaluator = new WatchTaskEvaluator(spec);
            if (evaluator.CheckAsync(default).GetAwaiter().GetResult().State != WatchProbeState.Pending ||
                evaluator.CheckAsync(default).GetAwaiter().GetResult().State != WatchProbeState.Pending)
                throw new InvalidDataException("File monitor did not establish a stable baseline.");
            File.WriteAllText(watchedFile, "第二版，已经增加了一段内容");
            if (evaluator.CheckAsync(default).GetAwaiter().GetResult().State != WatchProbeState.Triggered)
                throw new InvalidDataException("File monitor missed a real modification.");
            var contains = new WatchTaskEvaluator(
                new WatchTaskSpec("file", watchedFile, "contains", "增加了一段", 5, 10, "出现了", "等文字"));
            if (contains.CheckAsync(default).GetAwaiter().GetResult().State != WatchProbeState.Triggered)
                throw new InvalidDataException("File text monitor did not detect its condition.");
            var self = new WatchTaskEvaluator(
                new WatchTaskSpec("process", System.Diagnostics.Process.GetCurrentProcess().ProcessName,
                    "exists", "", 5, 10, "已运行", "等程序"));
            if (self.CheckAsync(default).GetAwaiter().GetResult().State != WatchProbeState.Triggered)
                throw new InvalidDataException("Process monitor did not see the running process.");
            var privateWeb = new WatchTaskEvaluator(
                new WatchTaskSpec("web", "http://127.0.0.1/private", "changed", "", 30, 10, "变了", "盯网页"));
            if (privateWeb.CheckAsync(default).GetAwaiter().GetResult().State != WatchProbeState.Fatal)
                throw new InvalidDataException("Web monitor allowed a loopback target.");
        }
        finally
        {
            Directory.Delete(watchDirectory.FullName, recursive: true);
        }
        if (!new CompanionIntentPlanner().ShouldPlan("你再帮我弄一下那个") ||
            new CompanionIntentPlanner().ShouldPlan("今天的云很好看") ||
            !new CompanionIntentPlanner().ShouldPlan("生成一个Word文档") ||
            !new CompanionIntentPlanner().ShouldPlan("删掉下载文件夹里的旧简历") ||
            !new CompanionIntentPlanner().ShouldPlan("把桌面的临时笔记移除"))
            throw new InvalidDataException("Planner activation boundary is incorrect.");
        Console.WriteLine("Semantic planner review and honesty checks passed.");
        return 0;
    }
}
