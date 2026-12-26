using System.IO;
using SkiaSharp;
using Youling.Contracts.Sensing;
using Youling.Desktop;
using Youling.Desktop.Integration;

internal static class ScreenPolicyChecks
{
    public static int Run()
    {
        var video = ScreenObservationPolicy.For(SceneKind.WatchingVideo);
        var document = ScreenObservationPolicy.For(SceneKind.WritingDocument);
        if (video.Interval != TimeSpan.FromSeconds(14) || video.MaximumSends != 12 ||
            document.Interval != TimeSpan.FromSeconds(75) || document.MaximumSends != 4 ||
            video.ChangePercent >= document.ChangePercent)
            throw new InvalidDataException("Adaptive screen cadence is not differentiated.");

        var black = Image(change: false);
        var smallChange = Image(change: true);
        var videoWindow = new SharedWindow(1, 0);
        if (!videoWindow.Accept(1, black, 1_000, SceneKind.WatchingVideo) ||
            !videoWindow.Accept(1, smallChange, 100_000, SceneKind.WatchingVideo))
            throw new InvalidDataException("Video did not accept a small meaningful frame change.");
        var documentWindow = new SharedWindow(1, 0);
        if (!documentWindow.Accept(1, black, 1_000, SceneKind.WritingDocument) ||
            documentWindow.Accept(1, smallChange, 100_000, SceneKind.WritingDocument))
            throw new InvalidDataException("Document mode uploaded a small visual change.");

        var dynamic = new SharedWindow(1, 0);
        dynamic.ObserveScene(SceneKind.WritingDocument, 0);
        if (!dynamic.Accept(1, black, 1_000, SceneKind.WritingDocument) ||
            dynamic.Due(1_000 + 74_000))
            throw new InvalidDataException("Document scene did not remain low-frequency.");
        dynamic.ObserveScene(SceneKind.WatchingVideo, 75_000);
        if (!dynamic.Due(75_000 + 14_000) || dynamic.Due(75_000 + 13_000))
            throw new InvalidDataException("Switching from document to video did not accelerate observation.");

        var stable = Image(change: false);
        var visuallyChanged = Image(change: true);
        var observationPrompt = AutonomousObservationPrompt.Build(new string('旧', 100));
        if (observationPrompt.Length > AutonomousObservationPrompt.MaximumCharacters ||
            observationPrompt.Length < 260 ||
            !observationPrompt.Contains("\"scene\":\"video|document", StringComparison.Ordinal) ||
            !observationPrompt.Contains("\"summary\":", StringComparison.Ordinal) ||
            !observationPrompt.Contains("即使 speak=false 也必须填写", StringComparison.Ordinal) ||
            observationPrompt.Contains(new string('旧', 61), StringComparison.Ordinal) ||
            !observationPrompt.Contains("上次你说：", StringComparison.Ordinal))
            throw new InvalidDataException("Autonomous observation prompt exceeded its local multimodal contract.");
        var autonomous = new AutonomousScreenSession(started: 1_000);
        if (autonomous.FrameDue(1_000) || !autonomous.FrameDue(2_200) ||
            autonomous.Evaluate(7, stable, 2_200, SceneKind.WatchingVideo) != AutonomousFrameDecision.Ready)
            throw new InvalidDataException("Autonomous observation did not start after the initial local settle.");
        if (autonomous.FrameDue(2_900) ||
            autonomous.Evaluate(7, stable, 16_200, SceneKind.WatchingVideo) != AutonomousFrameDecision.Unchanged ||
            autonomous.FrameDue(30_000) ||
            autonomous.Evaluate(7, visuallyChanged, 30_200, SceneKind.WatchingVideo) != AutonomousFrameDecision.Ready)
            throw new InvalidDataException("Autonomous observation did not respect scene cadence or visual change.");
        if (autonomous.Evaluate(8, visuallyChanged, 44_200, SceneKind.WatchingVideo) !=
            AutonomousFrameDecision.Ready)
            throw new InvalidDataException("Autonomous observation did not follow a switched ordinary window.");
        if (!autonomous.CanSpeak(60_000, SceneKind.WatchingVideo))
            throw new InvalidDataException("An eligible autonomous comment was blocked by its cooldown.");
        autonomous.MarkSpoke(60_000, "这一段挺有意思。");
        if (autonomous.CanSpeak(70_000, SceneKind.WatchingVideo) ||
            !autonomous.CanSpeak(80_000, SceneKind.WatchingVideo))
            throw new InvalidDataException("Autonomous comments did not honor their speaking cooldown.");

        var switched = new AutonomousScreenSession(started: 1_000);
        switched.ObserveForeground(new nint(101), 2_200);
        if (switched.Evaluate(101, stable, 2_200, SceneKind.WritingDocument) != AutonomousFrameDecision.Ready ||
            switched.FrameDue(4_199))
            throw new InvalidDataException("Autonomous observation did not prepare its first document cadence.");
        switched.ObserveForeground(new nint(202), 3_000);
        if (!switched.FrameDue(5_000))
            throw new InvalidDataException("Switching ordinary windows did not shorten the next local check.");

        switched.ObserveForeground(new nint(303), 4_900);
        switched.ObserveScene(SceneKind.Programming, 5_100);
        if (switched.FrameDue(6_899) || !switched.FrameDue(6_900) ||
            switched.Evaluate(303, stable, 6_900, SceneKind.Programming) != AutonomousFrameDecision.Ready)
            throw new InvalidDataException("快速切窗后未按最后一次切换稳定两秒");
        switched.AnalysisFailed(7_000);
        if (switched.FrameDue(21_999) ||
            switched.Evaluate(303, stable, 22_000, SceneKind.Programming) != AutonomousFrameDecision.Ready)
            throw new InvalidDataException("分析失败后未重试");
        switched.AnalysisFailed(23_000);
        if (switched.Evaluate(303, stable, 38_000, SceneKind.Programming) != AutonomousFrameDecision.Unchanged)
            throw new InvalidDataException("同一画面重复重试");
        var deferred = new AutonomousScreenSession(started: 1_000);
        deferred.Defer(2_200, SceneReadIssue.ProtectedContent);
        if (deferred.FrameDue(8_100) || !deferred.FrameDue(8_200))
            throw new InvalidDataException("Protected windows were not skipped quietly with a bounded retry.");

        var hourly = new AutonomousScreenSession(started: 1_000);
        var quotaClock = 2_200L;
        for (var index = 0; index < AutonomousScreenSession.HourlyObservationLimit; index++)
        {
            var frame = index % 2 == 0 ? stable : visuallyChanged;
            if (hourly.Evaluate(9, frame, quotaClock, SceneKind.WatchingVideo) != AutonomousFrameDecision.Ready)
                throw new InvalidDataException("Autonomous observation stopped before reaching its hourly quota.");
            quotaClock += 14_000;
        }
        if (hourly.FrameDue(quotaClock + 3_600_000) is false)
            throw new InvalidDataException("Autonomous observation did not recover after the rolling quota window.");

        var messages = new[]
        {
            ScreenReadMessages.For(SceneReadIssue.FrameTooLarge),
            ScreenReadMessages.For(SceneReadIssue.ProtectedContent),
            ScreenReadMessages.For(SceneReadIssue.VerificationUnavailable),
            ScreenReadMessages.For(SceneReadIssue.Timeout),
            ScreenReadMessages.For(SceneReadIssue.WindowChanged)
        };
        if (messages.Distinct().Count() != messages.Length ||
            messages.Any(message => !message.Contains("未上传", StringComparison.Ordinal)) ||
            ScreenReadMessages.For(SceneReadIssue.None, forcedWindowChange: true) !=
            ScreenReadMessages.For(SceneReadIssue.WindowChanged))
            throw new InvalidDataException("Window read failures do not explain their specific reason.");
        Console.WriteLine("Adaptive video/document screen cadence checks passed.");
        return 0;
    }

    private static byte[] Image(bool change)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(480, 320, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Black);
        if (change)
        {
            using var paint = new SKPaint { Color = SKColors.White };
            canvas.DrawRect(0, 0, 480, 24, paint);
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, 95);
        return encoded.ToArray();
    }
}
