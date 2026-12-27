using System.IO;
using System.Windows;
using Youling.Application.Expressions;
using Youling.Desktop.Integration;
using Youling.Infrastructure.Windows.Cloud;
using Youling.Infrastructure.Windows.Ipc;


namespace Youling.Desktop;

public enum PetCommand { Tasks, Local, Share, Autonomous, Stop, Play, Gomoku, LookNow, CommonStory, Music, Next, Pause, Resume, Status, OfflineWake }

public partial class MainWindow
{
    private TaskDesk? _tasks;
    private int _guessSecret;
    private int _guessAttempts;
    private ConversationTaskKind? _lastTaskKind;
    private string _lastTaskAnswer = "";
    private readonly RecentForegroundTracker _recentForegrounds = new();
    private void Tasks_Click(object sender, RoutedEventArgs e) => OpenTasks();

    private Task RememberDocumentAsync(CreatedDocument result)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var location = profile.Length > 0 && result.Path.StartsWith(profile + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? "%USERPROFILE%" + result.Path[profile.Length..] : result.Path;
        return RememberSharedMomentAsync("和鲸鲸一起完成文档",
            $"已回读确认《{Path.GetFileName(result.Path)}》，共 {result.Characters} 字。保存位置：{location}", "create-document");
    }

    private void OpenTasks(string draft = "", bool game = false)
    {
        if (_tasks == null)
        {
            _tasks = new TaskDesk { MusicHandler = PlayMusicAsync, DocumentSaved = RememberDocumentAsync };
            _tasks.GomokuRequested += () =>
            {
                _tasks?.Close();
                OpenGomoku();
            };
            _tasks.Closed += (_, _) => _tasks = null;
            _tasks.Show();
        }
        _tasks.WindowState = WindowState.Normal;
        _tasks.Activate();
        _tasks.Prepare(draft, game);
    }

    private async void OnPetCommand(PetCommand command)
    {
        if (_closed || _petProbe == null) return;
        if (command == PetCommand.OfflineWake)
        {
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
            if (!_closed && _petProbe != null) ToggleWake();
            return;
        }
        if (command == PetCommand.Gomoku)
        {
            OpenGomoku();
            return;
        }
        if (command == PetCommand.LookNow)
        {
            if (_operation != null || _preview != null || VoiceMode == VoiceSessionMode.Conversation)
            {
                _petProbe.ShowNote("我还在忙，稍后再点一次。连续对话中可以直接说“快看这里”。");
                _dismissAt = Environment.TickCount64 + 6000;
                return;
            }
            // Wait for the popup to close before asking Windows for the foreground frame.
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
            if (_closed || _petProbe == null || _operation != null || _preview != null || VoiceMode == VoiceSessionMode.Conversation) return;
            var target = ResolveRecentExternalWindow();
            if (target == 0 || _shared != null && target.ToInt64() != _shared.Target)
            {
                _petProbe.ShowNote("我先记住了这个窗口，关掉的通知或切换的窗口请先重新打开，再点一次“看一眼当前窗口”。");
                _dismissAt = Environment.TickCount64 + 6000;
                return;
            }
            await RestoreLookTargetAsync(target);
            if (_closed || _petProbe == null) return;
            Interrupt();
            if (_hasReply) AddLine(ReplyBody.Text, false);
            const string request = "看一眼当前窗口，告诉我你注意到了什么。";
            AddLine(request, true);
            _plannerLastUser = request;
            _plannerLastMode = "action";
            _pendingLook = null;
            await LookNowAsync(request, ++_turnId, false, false, null, target.ToInt64());
            return;
        }
        if (command is PetCommand.Music or PetCommand.Next or PetCommand.Pause or PetCommand.Resume or PetCommand.Status)
        {
            await PlayMusicAsync(new(command switch
            {
                PetCommand.Pause => MusicAction.Pause, PetCommand.Resume => MusicAction.Resume,
                PetCommand.Next => MusicAction.Next, PetCommand.Status => MusicAction.Status, _ => MusicAction.Play
            }));
            return;
        }
        if (command == PetCommand.Stop)
        {
            var talking = VoiceMode == VoiceSessionMode.Conversation;
            StopLive();
            if (talking) Interrupt();
            StopMonitorTask();
            StopCommonStory();
            StopScene(revokeAutonomous: true);
            _petProbe?.ShowNote("已停止语音、共同故事、看屏与持续监控。");
            _dismissAt = Environment.TickCount64 + 3000;
            return;
        }
        if (command == PetCommand.CommonStory)
        {
            if (CommonStoryActive)
            {
                StopCommonStory("共同故事已结束；游戏页面没有被关闭，也没有继续读取。");
                _petProbe?.ShowNote("共同故事先收在这里，游戏还留着。");
                _dismissAt = Environment.TickCount64 + 5000;
            }
            else Respond("和我一起玩正在打开的故事");
            return;
        }
        if (command == PetCommand.Autonomous)
        {
            if (_autonomous != null)
            {
                StopScene(revokeAutonomous: true);
                _petProbe?.ShowNote("自主看屏已关闭，并撤销了下次自动开启。");
                _dismissAt = Environment.TickCount64 + 5000;
            }
            else
            {
                StopScene();
                BeginAutonomousCompanion(fromUser: true);
            }
            return;
        }
        if (command == PetCommand.Tasks || command == PetCommand.Play)
        {
            if (command == PetCommand.Tasks)
            {
                _petProbe.ShowNote("直接对我说想做什么就好。");
                _dismissAt = Environment.TickCount64 + 5000;
            }
            else Respond("陪我玩猜数字");
            return;
        }
        if (Frozen || SceneClient.Pipe == null || _operation != null || _preview != null ||
            command == PetCommand.Share && !CloudReady)
        {
            _petProbe.ShowNote(Frozen ? "请先退出安静、专注或暂停模式。" :
                !CloudReady && command == PetCommand.Share ? "请先启用云端服务。" : "正在忙或感知服务未连接。");
            _dismissAt = Environment.TickCount64 + 5000;
            return;
        }
        StopScene();
        if (command == PetCommand.Local) BeginLocalScene();
        else await PreviewWindowAsync(true);
    }

    private async Task<bool> TryRespondGame(string message, int current, bool live = false)
    {
        var text = message.Trim();
        if (_guessSecret == 0)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(text,
                @"^(?:想不想)?(?:陪我|我们|一起|来)?(?:玩|来玩)?(?:一个|一局)?猜数字(?:游戏)?$"))
                return false;
            _guessSecret = Random.Shared.Next(1, 101);
            _guessAttempts = 0;
            const string start = "好呀，我心里想了一个 1 到 100 的数。直接说数字来猜，七次以内猜中就算你厉害。";
            ShowReply(_preferences.Name, start);
            Pose(PetExpression.Curious, PetMotionCue.Observe);
            SpeakCompanionReply(start, live);
            await RememberInteractionAsync("我和鲸鲸开始玩猜数字", CancellationToken.None, start,
                "和鲸鲸玩猜数字", "game:guess:start");
            return true;
        }
        if (System.Text.RegularExpressions.Regex.IsMatch(text, @"^(?:不玩了|结束游戏|退出游戏|不猜了)$"))
        {
            var answer = _guessSecret;
            _guessSecret = 0;
            var stopped = $"好，那这局先收起来。刚才的答案是 {answer}，想玩时再叫我。";
            ShowReply(_preferences.Name, stopped);
            Pose(PetExpression.Happy, PetMotionCue.Settle);
            SpeakCompanionReply(stopped, live);
            await RememberInteractionAsync("这局猜数字先不玩了", CancellationToken.None, stopped,
                "和鲸鲸玩猜数字", "game:guess:stop");
            return true;
        }
        if (text == "提示")
        {
            var hint = $"这个数{(_guessSecret % 2 == 0 ? "是偶数" : "是奇数")}，而且比 {(_guessSecret > 50 ? "50 大" : "50 小或等于 50")}。";
            ShowReply(_preferences.Name, hint);
            Pose(PetExpression.Curious, PetMotionCue.Observe);
            SpeakCompanionReply(hint, live);
            await RememberInteractionAsync("我向鲸鲸要了一个猜数字提示", CancellationToken.None, hint,
                "和鲸鲸玩猜数字", "game:guess:hint");
            return true;
        }
        if (!int.TryParse(text, out var number) || number is < 1 or > 100) return false;
        _guessAttempts++;
        var won = number == _guessSecret;
        var exhausted = _guessAttempts >= 7;
        var teasing = won ? "这局算你厉害，别得意，下局我可不会放水。"
            : exhausted ? "七次都没摸到边，今天数字跟你的默契还有提升空间呀。"
            : (_guessAttempts switch
            {
                1 => "开局先探路？行，我允许你热身。",
                2 => "还差一点，不过“一点”可能有点大。",
                3 => "你这是在排雷，还是在给我表演盲猜？",
                4 => "冷静，数字不会因为盯得久就自己招供。",
                5 => "就剩两次机会了，要不要认真听我一句？",
                _ => "最后一次，深呼吸，别把答案气跑了。"
            });
        var reply = won ? $"猜中了！答案就是 {_guessSecret}，你用了 {_guessAttempts} 次。{teasing}"
            : exhausted ? $"七次用完啦，答案是 {_guessSecret}。再来一局我重新想一个数。"
            : $"{number} {(number < _guessSecret ? "偏小" : "偏大")}，还能猜 {7 - _guessAttempts} 次。{teasing}";
        if (won || exhausted) _guessSecret = 0;
        ShowReply(_preferences.Name, reply);
        Pose(won ? PetExpression.Happy : PetExpression.Curious,
            won ? PetMotionCue.Play : PetMotionCue.Observe);
        SpeakCompanionReply(reply, live);
        await RememberInteractionAsync($"我猜了数字 {number}", CancellationToken.None, reply,
            won ? "和鲸鲸玩猜数字 · 我猜中了" : "和鲸鲸玩猜数字", "game:guess:turn");
        return true;
    }

    private async Task RunConversationTaskAsync(string message, ConversationTaskKind kind,
        int current, bool live)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        _operation = stop;
        UpdateActions();
        ShowReply(_preferences.Name,
            kind == ConversationTaskKind.Recommendation ? "我去挑几部合适的，马上告诉你。" :
            kind == ConversationTaskKind.Document ? "我来看怎么改，先帮你把修改思路理清。" :
            "好，我来写，整理好后直接放在这里。", false);
        Pose(PetExpression.Focused, PetMotionCue.Settle);
        try
        {
            var previous = _lastTaskKind == kind && ConversationTaskIntent.IsFollowUp(message)
                ? _lastTaskAnswer : null;
            var answer = await CodexTasks.RunAsync(
                ConversationTaskIntent.BuildPrompt(message, kind, previous), stop.Token);
            if (_closed || current != _turnId || stop.IsCancellationRequested) return;
            _lastTaskKind = kind;
            _lastTaskAnswer = answer;
            ShowReply(_preferences.Name, answer);
            Pose(PetExpression.Happy, PetMotionCue.Play);
            _lastAction = Environment.TickCount64;
            if ((live || _preferences.ReadAloud) && !Frozen && CloudSpeechReady)
            {
                var spoken = answer.Length > 1200 ? answer[..1200] + "……" : answer;
                var stream = BeginSpeechStream();
                if (stream != null) CompleteSpeechStream(stream, spoken);
            }
            await RememberInteractionAsync(message, stop.Token, answer,
                kind == ConversationTaskKind.Recommendation ? "鲸鲸陪我挑内容" : "鲸鲸陪我写东西",
                "conversation-task:" + kind);
        }
        catch (OperationCanceledException)
        {
            if (!_closed && current == _turnId)
                ShowReply("已停止", "这件事先放下，已经整理出的内容不受影响。", false);
        }
        catch (DeepSeekTextException ex)
        {
            if (!_closed && current == _turnId)
            {
                ShowReply("这次没写成", ex.Message, false);
                Pose(PetExpression.Caring, PetMotionCue.Breathe);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
            or InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException)
        {
            if (!_closed && current == _turnId)
            {
                ShowReply("这次没写成", "内容没有完整生成，你可以稍后再对我说一次。", false);
                Pose(PetExpression.Caring, PetMotionCue.Breathe);
            }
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

    private async Task RunCreateDocumentAsync(
        CompanionActionPlan plan,
        string originalMessage,
        int current,
        bool live,
        string? literal = null)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        _operation = stop;
        UpdateActions();
        var format = plan.Format is "md" or "txt" ? plan.Format : "docx";
        var label = format == "docx" ? "Word 文档" : format.ToUpperInvariant() + " 文档";
        ShowReply(_preferences.Name, $"好，我来生成这份{label}，写好后会回读确认。", false);
        Pose(PetExpression.Focused, PetMotionCue.Settle);
        try
        {
            var instruction = plan.Instruction.Length > 0 ? plan.Instruction : originalMessage;
            var result = await DocumentCreationService.CreateAsync(
                instruction, format, plan.FileName, DateTimeOffset.Now, stop.Token,
                outputDirectory: DocumentCreationService.ResolveOutputDirectory(literal == null ? originalMessage : instruction, instruction),
                literal: literal);
            await RememberDocumentAsync(result);
            if (_closed || current != _turnId || stop.IsCancellationRequested) return;
            var response = $"已经生成 {result.Format.ToUpperInvariant()} 文档《{result.Title}》，共 {result.Characters} 字，并已回读确认。\n\n保存位置：{result.Path}";
            ShowReply(_preferences.Name, response);
            Pose(PetExpression.Happy, PetMotionCue.Play);
            _lastAction = Environment.TickCount64;
            SpeakCompanionReply("已经生成文档，保存位置发给你了。", live);

        }
        catch (OperationCanceledException)
        {
            if (!_closed && current == _turnId)
                ShowReply("已停止", "文档生成已停止，没有留下半成品文件。", false);
        }
        catch (DeepSeekTextException ex)
        {
            if (!_closed && current == _turnId)
            {
                ShowReply("文档没有生成", ex.Message, false);
                Pose(PetExpression.Caring, PetMotionCue.Breathe);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
            or InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException or System.Net.Http.HttpRequestException)
        {
            if (!_closed && current == _turnId)
            {
                ShowReply("文档没有生成", ex switch
                {
                    UnauthorizedAccessException => "无法写入该目录，请换到有权限的桌面或文档目录。",
                    System.Net.Http.HttpRequestException => "没有连上生成服务。检查网络和 API 额度，或试试“在桌面创建 心愿.txt，内容：今天辛苦了”。",
                    _ => "未能完成写入和回读。请检查文件名、可用空间与云端设置，或指定 TXT、MD、DOCX 文件名及正文。"
                }, false);
                Pose(PetExpression.Caring, PetMotionCue.Breathe);
            }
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
}
