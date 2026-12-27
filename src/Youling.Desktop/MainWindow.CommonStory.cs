using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;
using System.Windows;
using Youling.Application.CommonStories;
using Youling.Application.Expressions;
using Youling.Contracts.CommonStories;
using Youling.Desktop.Integration;
using Youling.Infrastructure.Windows.Cloud;

namespace Youling.Desktop;

public partial class MainWindow
{
    private readonly CommonStoryCompanion _commonStoryCompanion = new();
    private readonly SemaphoreSlim _commonStoryModelGate = new(1, 1);
    private readonly Queue<CommonStorySnapshot> _commonStoryEarlier = new();
    private CancellationTokenSource? _commonStory;
    private CommonGameBrowser? _commonStoryBrowser;
    private CommonStorySnapshot? _commonStorySnapshot;
    private CommonStoryCompanionReply? _commonStoryLastReply;
    private string _commonStoryStatus = "";

    private bool CommonStoryActive => _commonStory != null;

    private async Task<bool> TryHandleCommonStoryAsync(string message, int current, bool live)
    {
        var text = message.Trim();
        if (!CommonStoryActive)
        {
            if (!CommonStoryIntent.IsStart(text)) return false;
            BeginCommonStory();
            return true;
        }
        if (CommonStoryIntent.IsStop(text))
        {
            var stopped = _commonStorySnapshot?.Surface == CommonStorySurface.Ending
                ? "事务所的灯关好了。我回到你的桌面啦。刚才说的那件旧东西，你想从哪儿讲起？"
                : "登记簿合上啦。我在桌面陪着你，想回事务所时再叫我。";
            StopCommonStory();
            ShowReply(_preferences.Name, stopped);
            SpeakCompanionReply(stopped, live);
            return true;
        }
        if (CommonStoryIntent.IsDelegation(text))
        {
            await DelegateCommonStoryChoiceAsync(message, current, live);
            return true;
        }
        if (CommonStoryIntent.IsOpinionRequest(text))
        {
            await AnswerCommonStoryQuestionAsync(message, current, live);
            return true;
        }
        return false;
    }

    private void BeginCommonStory()
    {
        if (_commonStory != null || Frozen) return;
        if (!CloudReady)
        {
            ShowReply(_preferences.Name, "共同故事要用到已经配置好的云端理解。请先启用云端服务，再来叫我一起看。", false);
            return;
        }
        var options = CommonGameBrowserOptions.FromEnvironment();
        if (options == null)
        {
            ShowReply(_preferences.Name,
                "还没有连接游戏窗口。请先退出桌宠，再双击「01 一起开店.cmd」。源码版请运行 Start-CommonStory.ps1。",
                false);
            return;
        }
        var consent = System.Windows.MessageBox.Show(this,
            "你是万物告白事务所的主理人，鲸鲸是陪你倾听旧物的小助手：\n\n"
            + "• 只读取指定游戏页面此刻已经显示的文字、说话人、动作指示和选项，不截图、不读存档、不看未来分支或隐藏结局。\n"
            + "• 每段只在本机确认文字稳定后处理；有选项时优先理解，普通对白约十八秒最多理解一次，每小时最多二十四次。\n"
            + "• 当前和最近几段已读的文字会交给 DeepSeek，按现有云端额度计费；原始页面内容不写入桌宠日志。\n"
            + "• 若开启共同记忆，已读章节、讨论和确认的选择会写入本机记忆册。\n"
            + "• 它会在值得时接一句或提出建议，不会自行选择。你说“你来选”后仍会看到具体选项和二次确认，确认后它才会点击唯一匹配的选项。\n"
            + "• 随时说“结束共同故事”、点桌宠右键入口或按 Esc 停止。停止后不再读取游戏页面。",
            "和鲸鲸一起进入共同故事？", MessageBoxButton.OKCancel, MessageBoxImage.Information);
        if (consent != MessageBoxResult.OK || _closed) return;

        StopScene();
        StopLive();
        var session = new CancellationTokenSource();
        var browser = new CommonGameBrowser(options);
        _commonStory = session;
        _commonStoryBrowser = browser;
        _commonStorySnapshot = null;
        _commonStoryLastReply = null;
        _commonStoryEarlier.Clear();
        _commonStoryStatus = "正在寻找已打开的故事页面";
        ShowReply(_preferences.Name, "主理人，登记簿摊好了。今晚我陪你听旧物说话。拿不定主意时，问我「你怎么看」就好。", false);
        Pose(PetExpression.Caring, PetMotionCue.Settle);
        _ = RunCommonStoryAsync(browser, session);
    }

    private void StopCommonStory(string? status = null)
    {
        var session = _commonStory;
        _commonStory = null;
        _commonStoryBrowser = null;
        _commonStorySnapshot = null;
        _commonStoryLastReply = null;
        _commonStoryEarlier.Clear();
        _commonStoryStatus = "";
        session?.Cancel();
        if (!_closed && status != null)
        {
            Feedback.Text = status;
            ControlStatusText.Text = status;
            Later.Visibility = Visibility.Visible;
            _dismissAt = Environment.TickCount64 + 8000;
        }
    }

    private async Task RunCommonStoryAsync(CommonGameBrowser browser, CancellationTokenSource session)
    {
        var stabilizer = new CommonStoryStabilizer();
        var pacer = new CommonStoryPacer();
        long lastUnavailable = long.MinValue / 2;
        try
        {
            while (!session.IsCancellationRequested && _commonStory == session && !_closed)
            {
                try
                {
                    var raw = await browser.ReadAsync(session.Token);
                    var now = Environment.TickCount64;
                    var stable = stabilizer.Observe(raw, now);
                    if (stable == null)
                    {
                        if (raw == null && now - lastUnavailable >= 12_000)
                        {
                            lastUnavailable = now;
                            UpdateCommonStoryStatus("共同故事 · 等待指定的游戏页面");
                        }
                        await Task.Delay(raw == null ? 900 : 300, session.Token);
                        continue;
                    }
                    if (_commonStorySnapshot?.StableKey != stable.StableKey)
                        _commonStoryLastReply = null;
                    _commonStorySnapshot = stable;
                    RememberVisibleBeat(stable);
                    if (stable.Speaker == "鲸鲸" || stable.Direction == "尾声放映中")
                    {
                        await Task.Delay(350, session.Token);
                        continue;
                    }
                    var cadence = pacer.Consider(stable, now, requestedByUser: false);
                    if (cadence == CommonStoryCadenceDecision.Evaluate)
                        await ConsiderCommonStoryAsync(stable, "", userRequested: false, session);
                    else if (cadence == CommonStoryCadenceDecision.Throttled)
                        UpdateCommonStoryStatus("共同故事 · 本小时理解次数已满，仍在本机看着");
                    await Task.Delay(350, session.Token);
                }
                catch (OperationCanceledException) when (session.IsCancellationRequested)
                {
                    break;
                }
                catch (DeepSeekTextException ex)
                {
                    if (session.IsCancellationRequested) break;
                    UpdateCommonStoryStatus(ex.Code == "quota"
                        ? "共同故事 · 云端额度暂歇，本机仍记着这一页"
                        : "共同故事 · 这次没有形成可靠的感受，我稍后再听");
                    await Task.Delay(ex.Code == "quota" ? 45_000 : 12_000, session.Token);
                }
                catch (Exception ex) when (ex is IOException or HttpRequestException or WebSocketException
                    or SocketException or JsonException or InvalidDataException or TimeoutException)
                {
                    if (session.IsCancellationRequested) break;
                    var now = Environment.TickCount64;
                    if (now - lastUnavailable >= 12_000)
                    {
                        lastUnavailable = now;
                        UpdateCommonStoryStatus("共同故事 · 游戏窗口暂时不可读，正在重连");
                    }
                    await Task.Delay(1400, session.Token);
                }
            }
        }
        finally
        {
            await browser.DisposeAsync();
            if (_commonStory == session)
            {
                _commonStory = null;
                _commonStoryBrowser = null;
                _commonStorySnapshot = null;
            }
            session.Dispose();
        }
    }

    private async Task ConsiderCommonStoryAsync(CommonStorySnapshot snapshot, string userRequest,
        bool userRequested, CancellationTokenSource session)
    {
        await _commonStoryModelGate.WaitAsync(session.Token);
        try
        {
            if (session.IsCancellationRequested || _commonStory != session) return;
            var reply = await _commonStoryCompanion.ConsiderAsync(
                snapshot, _commonStoryEarlier.ToArray(), userRequest, _preferences.Name, session.Token);
            if (session.IsCancellationRequested || _commonStory != session) return;
            if (_commonStoryBrowser == null ||
                (await _commonStoryBrowser.ReadAsync(session.Token))?.StableKey != snapshot.StableKey) return;
            _commonStoryLastReply = reply;
            RememberVisibleBeat(snapshot);
            var surface = snapshot.Surface switch
            {
                CommonStorySurface.Decision => "正在等你拿主意",
                CommonStorySurface.Puzzle => "正在还原线索",
                CommonStorySurface.Dialogue => "正在听这一句",
                _ => "正在陪你往下看"
            };
            UpdateCommonStoryStatus("共同故事 · " + surface);
            if (!userRequested && reply.SpeakNow && reply.Text.Length > 0 && CanComment)
            {
                ShowSceneNote(reply.Text, null, _preferences.ReadAloud);
                _ = RememberSharedMomentAsync("一起读故事", snapshot.Chapter + "，鲸鲸说：" + reply.Text, "story:comment");
                Pose(reply.PreferredChoiceId.Length > 0 ? PetExpression.Curious : PetExpression.Caring,
                    PetMotionCue.Observe);
            }
        }
        finally
        {
            _commonStoryModelGate.Release();
        }
    }

    private async Task AnswerCommonStoryQuestionAsync(string message, int current, bool live)
    {
        var session = _commonStory;
        var browser = _commonStoryBrowser;
        if (session == null || browser == null) return;
        if (!CheckBudget())
        {
            ShowReply(_preferences.Name, LimitMessage() ?? "云端额度正在休息。", false);
            return;
        }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
        stop.CancelAfter(TimeSpan.FromSeconds(30));
        _operation = stop;
        UpdateActions();
        Pose(PetExpression.Curious, PetMotionCue.Observe);
        try
        {
            var snapshot = await ReadSettledCommonStoryAsync(browser, stop.Token);
            if (snapshot == null)
            {
                ShowReply(_preferences.Name, "我还没有读到当前这一页。先让游戏窗口保持在共同故事浏览器里，再问我一次。", false);
                return;
            }
            await _commonStoryModelGate.WaitAsync(stop.Token);
            CommonStoryCompanionReply reply;
            try
            {
                _commonStorySnapshot = snapshot;
                reply = await _commonStoryCompanion.ConsiderAsync(
                    snapshot, _commonStoryEarlier.ToArray(), message, _preferences.Name, stop.Token);
                if ((await browser.ReadAsync(stop.Token))?.StableKey != snapshot.StableKey)
                {
                    ShowReply(_preferences.Name, "刚才那一页已经翻过去了。要一起看现在这页吗？", false);
                    return;
                }
                _commonStoryLastReply = reply;
                RememberVisibleBeat(snapshot);
            }
            finally { _commonStoryModelGate.Release(); }
            if (_closed || current != _turnId || stop.IsCancellationRequested) return;
            var answer = reply.Text.Length > 0 ? reply.Text : "我还想再听一会儿，不想替这一刻抢答。";
            ShowReply(_preferences.Name, answer);
            Pose(PetExpression.Caring, PetMotionCue.Settle);
            SpeakCompanionReply(answer, live);
            await RememberInteractionAsync(message, CancellationToken.None, answer, "一起商量故事", "story:talk");
        }
        catch (OperationCanceledException)
        {
            if (!_closed && current == _turnId) ShowReply("共同故事", "刚才没等到这一页的回应，我没有操作任何选项。", false);
        }
        catch (DeepSeekTextException ex)
        {
            if (!_closed && current == _turnId)
                ShowReply("共同故事", ex.Code == "quota" ? LimitMessage() ?? ex.Message
                    : "这次没有读懂当前页，我先不乱猜，也没有操作任何选项。", false);
        }
        finally
        {
            if (_operation == stop)
            {
                _operation = null;
                if (!_closed) UpdateActions();
            }
        }
    }

    private async Task DelegateCommonStoryChoiceAsync(string message, int current, bool live)
    {
        var session = _commonStory;
        var browser = _commonStoryBrowser;
        if (session == null || browser == null) return;
        if (!CheckBudget())
        {
            ShowReply(_preferences.Name, LimitMessage() ?? "云端额度正在休息。", false);
            return;
        }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
        stop.CancelAfter(TimeSpan.FromSeconds(38));
        _operation = stop;
        UpdateActions();
        Pose(PetExpression.Focused, PetMotionCue.Settle);
        try
        {
            var snapshot = await ReadSettledCommonStoryAsync(browser, stop.Token);
            if (snapshot is not { Surface: CommonStorySurface.Decision, Choices.Count: > 0 })
            {
                ShowReply(_preferences.Name, "现在眼前没有可以选择的分支，这句我先记下，等选项出现再让我拿主意。", false);
                return;
            }
            CommonStoryCompanionReply reply;
            await _commonStoryModelGate.WaitAsync(stop.Token);
            try
            {
                if (_commonStoryLastReply is { PreferredChoiceId.Length: > 0 } previous &&
                    _commonStorySnapshot?.StableKey == snapshot.StableKey &&
                    snapshot.Choices.Any(choice => choice.Id == previous.PreferredChoiceId))
                    reply = previous;
                else
                {
                    reply = await _commonStoryCompanion.ConsiderAsync(
                        snapshot, _commonStoryEarlier.ToArray(), message, _preferences.Name, stop.Token);
                    _commonStoryLastReply = reply;
                }
                RememberVisibleBeat(snapshot);
            }
            finally { _commonStoryModelGate.Release(); }
            var preferred = snapshot.Choices.FirstOrDefault(choice => choice.Id == reply.PreferredChoiceId);
            if (preferred == null)
            {
                if (_closed || current != _turnId) return;
                ShowReply(_preferences.Name, "这些选项我心里还没有形成足够清楚的偏向，不想随便替你点。你可以再问我更看重哪一种心意。", false);
                return;
            }
            if (_closed || current != _turnId || stop.IsCancellationRequested) return;
            var thought = reply.Text.Length > 0 ? reply.Text : "我更倾向这个。";
            var owner = _petProbe as Window ?? this;
            var confirmation = System.Windows.MessageBox.Show(owner,
                $"鲸鲸想选：\n\n「{preferred.Text}」\n\n{thought}\n\n"
                + "确认后，桌宠会核对当前页面和全部选项仍与刚才一致，只点击文字唯一匹配的这一项。",
                "确认让鲸鲸按下这个选项？", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (confirmation != MessageBoxResult.OK || _closed || current != _turnId ||
                stop.IsCancellationRequested || _commonStory != session) return;
            var clicked = await browser.SelectAsync(snapshot, preferred.Id, stop.Token);
            if (!clicked)
            {
                ShowReply(_preferences.Name, "页面在我确认后有了变化，所以我没有点。等下一幕稳定下来，再让我重新选一次。", false);
                return;
            }
            RememberVisibleBeat(snapshot);
            var done = $"好，我按下了「{preferred.Text}」。这一步是我们一起决定的，接下来我继续陪你往下看。";
            ShowReply(_preferences.Name, done);
            Pose(PetExpression.Happy, PetMotionCue.Play);
            SpeakCompanionReply(done, live);
            await RememberSharedMomentAsync("共同故事 · 我们的选择", "一起选择了「" + preferred.Text + "」。", "story:choice");
        }
        catch (OperationCanceledException)
        {
            if (!_closed && current == _turnId) ShowReply("共同故事", "这次没有点下去；页面与选项已经留给你自己选择。", false);
        }
        catch (DeepSeekTextException ex)
        {
            if (!_closed && current == _turnId)
                ShowReply("共同故事", ex.Code == "quota" ? LimitMessage() ?? ex.Message
                    : "我还没想清楚，所以没有替你点下任何选项。", false);
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or WebSocketException
            or SocketException or JsonException or InvalidDataException or TimeoutException)
        {
            if (!_closed && current == _turnId)
                ShowReply("共同故事", "和游戏页面的连接刚刚断开，我没有点任何选项。", false);
        }
        finally
        {
            if (_operation == stop)
            {
                _operation = null;
                if (!_closed) UpdateActions();
            }
        }
    }

    private static async Task<CommonStorySnapshot?> ReadSettledCommonStoryAsync(
        CommonGameBrowser browser, CancellationToken token)
    {
        var stabilizer = new CommonStoryStabilizer();
        var started = Environment.TickCount64;
        while (!token.IsCancellationRequested && Environment.TickCount64 - started < 5000)
        {
            var raw = await browser.ReadAsync(token);
            var stable = stabilizer.Observe(raw, Environment.TickCount64);
            if (stable != null) return stable;
            await Task.Delay(raw == null ? 500 : 240, token);
        }
        return null;
    }

    private void RememberVisibleBeat(CommonStorySnapshot snapshot)
    {
        if (_commonStoryEarlier.Any(item => item.StableKey == snapshot.StableKey)) return;
        if (_commonStoryEarlier.LastOrDefault()?.Chapter != snapshot.Chapter && !string.IsNullOrWhiteSpace(snapshot.Chapter))
            _ = RememberSharedMomentAsync("和鲸鲸一起开店", "一起读到了《万物告白事务所》" + snapshot.Chapter, "story:chapter");
        _commonStoryEarlier.Enqueue(snapshot);
        while (_commonStoryEarlier.Count > 6) _commonStoryEarlier.Dequeue();
    }

    private string CommonStoryNotesForChat()
    {
        if (!CommonStoryActive) return "";
        return CommonStoryPrompt.BuildChatContext(
            _commonStorySnapshot, _commonStoryLastReply, _commonStoryEarlier.ToArray());
    }

    private void UpdateCommonStoryStatus(string status)
    {
        if (_closed) return;
        _commonStoryStatus = status;
        Feedback.Text = status;
        ControlStatusText.Text = status;
        Later.Visibility = Visibility.Visible;
        _dismissAt = Environment.TickCount64 + 18_000;
    }

}
