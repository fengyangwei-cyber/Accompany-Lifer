using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Youling.Application.Control;
using Youling.Application.Expressions;
using Youling.Application.Life;
using Youling.Desktop.Integration;
using Youling.Infrastructure.Windows.Cloud;
using Youling.Infrastructure.Windows.Ipc;
using WpfColor = System.Windows.Media.Color;
using Brush = System.Windows.Media.SolidColorBrush;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Youling.Desktop;

public partial class MainWindow
{
    private readonly CompanionSchedule _schedule = new(new SystemClock());
    private readonly DialogueClient? _dialogue = DialogueClient.FromEnvironment(new DpapiConversationContextStore());
    private readonly CompanionIntentPlanner _intentPlanner = new();
    private string _plannerLastUser = "";
    private string _plannerLastMode = "unknown";
    private CompanionPreferences _preferences = CompanionPreferences.Load();
    private readonly DispatcherTimer _frames = new(DispatcherPriority.Background)
        { Interval = TimeSpan.FromMilliseconds(80) };
    private long _poseStart;
    private long _lastAction;
    private long _dismissAt;
    private CancellationTokenSource? _operation;
    private bool _safety;
    private bool _hasReply;
    private bool _ticking;
    private int _turnId;
    private bool Frozen => _quiet || _paused || _safety || _schedule.FocusRemaining != null;

    private void InitializeCompanion()
    {
        _cloud = Youling.Gateway.Protocol.CloudPreferences.Load();
        LoadSpirit();
        _portrait!.Coat = _preferences.Coat;
        PetName.Text = _preferences.Name;
        _frames.Tick += (_, _) =>
        {
            _ = ResolveRecentExternalWindow();
            AdvancePhrase();
            if (IsVisible && WindowState != WindowState.Minimized && (!Frozen || _prompt != null))
                _portrait.Render((Environment.TickCount64 - _poseStart) / 1000f);
        };
        _frames.Start();
        UpdateHint();
    }

    private void UpdateHint()
    {
        Feedback.Text = _globalHotKey?.VoiceRegistered == true
            ? "按住 Ctrl + Alt + V 听写   ·   Esc 停止对话与采集"
            : "回车发送   ·   Esc 停止   ·   重要片段会自然进入记忆与日记";
    }

    private void UpdateActions()
    {
        var active = _operation != null;
        SendButton.Content = active ? "停止" : "发送";
        MicButton.IsEnabled = !_paused && VoiceAvailable && _preferences.AllowDictation;
        MicButton.Content = _dictating ? "说完了" : "说话";
        MicButton.ToolTip = !VoiceAvailable ? "请从启动脚本启动感知服务" :
            "点击后开启麦克风，最多 10 秒。再次点击结束并转写。";
        Message.IsReadOnly = _dictating;
        ReadButton.IsEnabled = !_paused && !_dictating && (!active || _prompt != null);
        ReadButton.Content = _prompt == null ? "朗读" : "停止朗读";
        Thinking.Visibility = CloudReady ? Visibility.Visible : Visibility.Collapsed;
        LookButton.IsEnabled = CloudReady && !_paused && VoiceAvailable && !active;
        SceneButton.IsEnabled = _watch != null || _preview != null || (VoiceAvailable && !Frozen && !active);
        LiveButton.IsEnabled = WakeButton.IsEnabled = MicButton.IsEnabled && !_quiet && !_safety;
        ChatStatus.Text = _dictating ? "正在听…" : active ? "正在思考…" :
            _safety ? "本地支持" : CloudReady ? "在线" : "云端未连接";
        if (CloudReady && !_dictating && !active && !_safety)
        {
            try
            {
                var usage = new Youling.Gateway.Protocol.CloudUsageLedger(
                    Youling.Gateway.Protocol.CloudPreferences.UsageFile).Read(DateTime.Now);
                var remaining = Math.Min(_cloud.DailyLimit - usage.Today, _cloud.MonthlyLimit - usage.Month);
                if (remaining <= 20)
                    ChatStatus.Text = remaining <= 0 ? "调用已达上限" : $"剩余 {remaining} 次";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        }
        FocusButton.IsEnabled = !_paused;
        UpdateFocus();
    }

    private void UpdateFocus()
    {
        var remaining = _schedule.FocusRemaining;
        FocusButton.Content = remaining is { } left
            ? $"结束专注   ·   {Math.Max(0, (int)left.TotalMinutes):00}:{Math.Max(0, left.Seconds):00}"
            : "专注陪伴   ·   25 分钟";
    }

    private void Message_Changed(object sender, TextChangedEventArgs e)
    {
        Hint.Visibility = Message.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        _lastAction = Environment.TickCount64;
    }

    private void AddLine(string text, bool user)
    {
        History.Children.Add(new Border
        {
            Background = new Brush(user ? WpfColor.FromRgb(226, 234, 255) : WpfColor.FromRgb(244, 246, 252)),
            CornerRadius = user ? new CornerRadius(14, 14, 3, 14) : new CornerRadius(14, 14, 14, 3),
            HorizontalAlignment = user ? System.Windows.HorizontalAlignment.Right : System.Windows.HorizontalAlignment.Left,
            Padding = new Thickness(13, 8, 13, 8), Margin = new Thickness(0, 0, 0, 8), MaxWidth = 345,
            Child = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 22 }
        });
        while (History.Children.Count > 11) History.Children.RemoveAt(0);
    }

    private void ShowReply(string title, string text, bool completed = true, bool streaming = false)
    {
        ReplyTitle.Text = title;
        ReplyBody.Text = text;
        _hasReply = completed;
        PresentReply(text, completed, streaming);
        ReplyCard.Background = new Brush(_safety ? WpfColor.FromRgb(255, 240, 217) : WpfColor.FromRgb(244, 246, 252));
        Conversation.UpdateLayout();
        if (_safety) Conversation.ScrollToVerticalOffset(History.ActualHeight);
        else Conversation.ScrollToEnd();
    }

    private void OnPreviewKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            StopLive();
            StopMonitorTask();
            StopCommonStory();
            StopScene(revokeAutonomous: true);
            _musicStop?.Cancel();
            Interrupt();
            e.Handled = true;
        }
    }

    private void Interrupt()
    {
        ResetPhrases();
        var operation = _operation;
        if (_dictating && !_closed) _ = RefreshAfterStopAsync();
        _operation = null;
        operation?.Cancel();
        if (!_closed && operation != null && !_dictating && !_hasReply)
            ShowReply("已停止", "等你想继续的时候再聊。", false);
        _dictating = false;
        _finish = null;
        _hold.Stop();
        StopReading();
        if (!_closed)
        {
            if (operation != null) ShowMode();
            UpdateActions();
            UpdateHint();
        }
    }

    private async Task RefreshAfterStopAsync()
    {
        await Task.Delay(350);
        if (!_closed) await RefreshPrivacyAsync();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        StopLive();
        StopScene();
        Interrupt();
        _turnId++;
        _musicStop?.Cancel();
        _dialogue?.Clear();
        ClearRecentLook();
        _activityMemory.Clear();
        _dictatedDraft = false;
        _lastTaskKind = null;
        _lastTaskAnswer = "";
        History.Children.Clear();
        Message.Clear();
        _safety = false;
        ShowReply("重新开始", "当前聊天、工作记忆和本机加密保存的对话要点已清空。长期记忆册不受影响。", false);
        UpdateControlStatus();
        Message.Focus();
    }

    private async void Respond(string message)
    {
        StopLive();
        _preview?.Cancel();
        await RespondAsync(message);
    }

    private async void RespondFromVoice(string message)
    {
        StopLive();
        _preview?.Cancel();
        await RespondAsync(message, live: true);
    }

    private async Task RespondAsync(string message, bool live = false)
    {
        if (_dictating) return;
        var previousUser = _plannerLastUser;
        var previousAssistant = ReplyBody.Text;
        _plannerLastUser = message;
        var local = LocalReply.Respond(message);
        var safety = local.Motion == PetMotionCue.SeriousSit;
        var action = SpokenControl.Parse(message, _preferences.Name);
        var pendingLook = _pendingLook;
        _pendingLook = null;
        if (_safety && !safety && message.StartsWith("摸摸", StringComparison.Ordinal)) return;
        Interrupt();
        var current = ++_turnId;
        if (_hasReply) AddLine(ReplyBody.Text, false);
        AddLine(message, true);
        _schedule.Interacted(message.StartsWith("摸摸", StringComparison.Ordinal));
        Later.Visibility = Visibility.Collapsed;
        _safety = safety;
        UpdateControlStatus();
        if (safety)
        {
            StopLive();
            StopScene();
            ShowReply(local.Title, local.Body);
            return;
        }
        if (!_paused && DocumentCreationService.TryParseLiteral(message, out var document, out var literalBody))
        {
            StopLive();
            await RunCreateDocumentAsync(document, message, current, live, literalBody);
            return;
        }
        if (!_paused && await RecallSharedAsync(message) is { } recall)
        {
            if (_closed || current != _turnId) return;
            _plannerLastMode = "chat";
            ShowReply(_preferences.Name, recall);
            Pose(PetExpression.Caring, PetMotionCue.Settle);
            SpeakCompanionReply(recall, live);
            return;
        }
        if (_closed || current != _turnId) return;
        if (action is SpokenAction.LookNow or SpokenAction.ConfirmLook)
        {
            _plannerLastMode = "action";
            await LookNowAsync(message, current, live, action == SpokenAction.ConfirmLook, pendingLook);
            return;
        }
        if (!_paused && EverydayContext.Answer(message, _preferences.Name, DateTimeOffset.Now) is { } fact)
        {
            _plannerLastMode = "chat";
            Pose(PetExpression.Happy, PetMotionCue.Breathe);
            ShowReply(_preferences.Name, fact);
            SpeakCompanionReply(fact, live);
            await RememberInteractionAsync(message, CancellationToken.None, fact, "日常问答", "daily");
            return;
        }
        if (_music.Parse(message) is { } request)
        {
            _plannerLastMode = "action";
            StopLive();
            var result = await PlayMusicAsync(request);
            if (!_closed && current == _turnId)
            {
                ShowReply(_preferences.Name, result);
                SpeakCompanionReply(result, live);
            }
            return;
        }
        if (action != SpokenAction.None)
        {
            _plannerLastMode = "action";
            StopLive();
            await ApplyCommandAsync(action, current, live);
            return;
        }
        if (_paused)
        {
            ShowReply("还在休息中", "结束暂停就可以继续聊天。这句话没有发给模型。");
            return;
        }

        if (TryStopMonitorIntent(message, live)) return;
        if (await TryHandleCommonStoryAsync(message, current, live)) return;
        if (await TryRespondGomokuAsync(message, current, live)) return;
        if (TryRespondTheaterIntent(message, live)) return;
        if (await TryRespondGame(message, current, live))
        {
            _plannerLastMode = "action";
            return;
        }
        if (await TryApplyPlannerAsync(message, previousUser, previousAssistant, current, live))
            return;
        if (ConversationTaskIntent.TryRecognize(message, out var taskKind, _lastTaskKind))
        {
            _plannerLastMode = "action";
            StopLive();
            await RunConversationTaskAsync(message, taskKind, current, live);
            return;
        }
        _plannerLastMode = "chat";
        var isPat = message is "摸摸" or "摸摸耳朵";
        SpeechStreamSession? voiceStream = null;
        var interactionCompleted = isPat;
        if (_dialogue != null && CloudReady && !isPat)
        {
            if (!CheckBudget())
            {
                StopLive();
                ShowReply("云端调用受限", Feedback.Text, false);
                return;
            }
            using var operation = new CancellationTokenSource(TimeSpan.FromSeconds(80));
            using var liveStop = live && _live != null ? _live.Token.Register(operation.Cancel) : default;
            _operation = operation;
            UpdateActions();
            Pose(PetExpression.Curious, PetMotionCue.Observe);
            _streamLength = 0;
            ShowReply(_preferences.Name, "让我想想…", false);
            var recentLook = live ? TakeRecentLookForVoice() : null;
            try
            {
                var notes = await ContextAsync(message, operation.Token);
                var modeNote = _plannerLastMode == "chat"
                    ? _watch != null
                        ? "当前互动模式：用户正在和你一起看窗口，也在一句句聊天。通常是在评论剧情、分享感受或吐槽。先用自然的一句接住具体内容并给出你的看法，不要主动启动任务、不要要求用户重新下达明确指令，也不要声称操作了画面或电脑。只有用户明确要求代做时才切换为行动。"
                        : "当前互动模式：用户是在和你自然聊天或倾诉，希望先得到接话、看法和陪伴。直接回应具体内容，不要主动转成任务清单或要求用户下达明确指令。"
                    : "";
                modeNote += EverydayContext.Clock(DateTimeOffset.Now) +
                    "。相对日期、时间差、日常计算和简单换算可以直接推算。聊天时留一点说话的停顿，留意对方分享的具体细节，愿意多聊时可以展开，不要为了简短省掉关心或解释。";
                modeNote += "本轮仅聊天，没有执行任何操作。不得声称已生成文件、保存、发送或开始监控，也不得虚构路径。";
                if (recentLook != null)
                    modeNote += "用户刚让你看过这张窗口图，现在正接着追问同一画面。请结合图片直接回答这个问题，不要从头复述整个窗口，也不要说又截了一张新图。";
                var shouldSpeak = (live || _preferences.ReadAloud) && !Frozen && CloudSpeechReady;
                var thinking = !live && CloudReady && Thinking.IsChecked == true;
                // Wait for actual text before opening a billable speech connection.
                var answer = await _dialogue.AskAsync(message, operation.Token, _preferences.Name,
                    thinking, jpeg: recentLook, notes: notes, rememberTurn: recentLook != null, progress: partial =>
                    {
                        if (_closed || operation != _operation) return;
                        if (shouldSpeak && voiceStream == null && !string.IsNullOrWhiteSpace(partial))
                        {
                            voiceStream = BeginSpeechStream();
                            shouldSpeak = false;
                        }
                        if (partial.Length > _streamLength && !string.IsNullOrWhiteSpace(partial) &&
                            (_streamLength == 0 || voiceStream != null || partial.Length - _streamLength >= 8))
                        {
                            _streamLength = partial.Length;
                            ShowReply(_preferences.Name + " · 正在回复", partial, false, streaming: true);
                        }
                        if (voiceStream != null) FeedSpeechStream(voiceStream, partial);
                    }, modeHint: modeNote);
                if (operation != _operation || _closed)
                {
                    voiceStream?.Cancel();
                    return;
                }
                local = local with { Title = _preferences.Name, Body = answer };
                if (shouldSpeak) voiceStream = BeginSpeechStream();
                if (voiceStream != null)
                {
                    // Short replies may arrive without a progress callback.
                    ShowReply(_preferences.Name, answer, streaming: true);
                    CompleteSpeechStream(voiceStream, answer);
                }
                interactionCompleted = true;
                await RememberInteractionAsync(message, operation.Token, answer,
                    "和鲸鲸聊天", "chat");
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidDataException
                or JsonException or HttpRequestException or ArgumentException)
            {
                voiceStream?.Cancel();
                if (operation != _operation || _closed) return;
                StopReading();
                if (live) StopLive();
                var problem = LimitMessage() ?? (ex switch
                {
                    OperationCanceledException => "对话等待超时，请稍后再试。",
                    ArgumentException => "消息格式不符合要求，请缩短或修改后重试。",
                    DialogueGatewayException { Code: "provider_quota_reached" or "quota_exceeded" } =>
                        "云端额度已到当前上限，请在云端设置调整额度或等待额度恢复。",
                    DialogueGatewayException { Code: "provider_timeout" } =>
                        "这次等待云端回复超时了，请稍后再试。",
                    DialogueGatewayException { Code: "provider_circuit_open" } =>
                        "云端连接正在恢复，请稍等片刻再试。",
                    DialogueGatewayException { Code: "provider_output_invalid" or "provider_stream_mismatch" } =>
                        "这次云端回复没有通过校验，请再试一次。",
                    DialogueGatewayException { Code: "gateway_not_configured" } =>
                        "云端服务配置没有完成，请在云端设置中检查并重新保存。",
                    DialogueGatewayException =>
                        "云端暂时没有完成这次回复，请稍后再试。",
                    HttpRequestException { StatusCode: null } => "无法连接本机对话网关，请重启有灵。",
                    HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests } => "请求太频繁，请稍等再试。",
                    _ => "未收到完整回复，请检查云端设置或稍后重试。"
                });
                Feedback.Text = problem;
                var body = _streamLength > 0 ? ReplyBody.Text + "\n\n" + problem : problem;
                local = new("对话未完成", body, PetExpression.Caring, PetMotionCue.Breathe);
            }
            finally
            {
                if (_operation == operation)
                {
                    _operation = null;
                    UpdateActions();
                }
            }
        }
        if (!CloudReady && !isPat)
            local = new("云端未启用", "当前是本机模式。请在右上角「云端设置」填写 DeepSeek API Key 并勾选启用。语音还需单独授权。", PetExpression.Caring, PetMotionCue.Breathe);
        if (_closed || current != _turnId) return;
        if (interactionCompleted) CharacterBondStore.Record(_spirit?.ArchetypeId);
        if (isPat)
            _ = RememberInteractionAsync("我摸了摸鲸鲸", CancellationToken.None, local.Body,
                "和鲸鲸贴贴", "pat");
        if (!interactionCompleted || isPat || voiceStream == null)
            ShowReply(local.Title, local.Body, streaming: interactionCompleted && !isPat);
        if (isPat)
            PlayCompanionAction(CompanionActionPresets.Get(CompanionActionId.LanternGreeting), local.Body);
        else
            Pose(local.Face, local.Motion);

    }

    private async Task ApplyCommandAsync(SpokenAction action, int current, bool live = false)
    {
        var response = "陪伴设置已更新。";
        switch (action)
        {
            case SpokenAction.QuietBriefly:
                await ApplyControlChangeAsync(t => _controls.SetQuietAsync(true, TimeSpan.FromMinutes(15), t).AsTask());
                response = "我会安静 15 分钟。";
                break;
            case SpokenAction.Quiet:
            case SpokenAction.Watch:
                await ApplyControlChangeAsync(t => _controls.SetQuietAsync(true, null, t).AsTask());
                response = action == SpokenAction.Watch ? "我会安静陪你看，不读取屏幕。" : "我在旁边安静待着。";
                break;
            case SpokenAction.PauseHour:
                await ApplyControlChangeAsync(t => _controls.PauseAsync(TimeSpan.FromHours(1), t).AsTask());
                response = "已暂停一小时。";
                break;
            case SpokenAction.Resume:
                _schedule.Focus(null);
                await ApplyControlChangeAsync(async t =>
                {
                    await _controls.ResumeAsync(t);
                    await _controls.SetQuietAsync(false, null, t);
                });
                response = "已恢复陪伴，麦克风和屏幕权限保持不变。";
                break;
            case SpokenAction.Focus:
                if (!_paused) BeginFocus();
                response = _paused ? "先结束暂停，再开始专注。" : "开始 25 分钟专注陪伴。";
                break;
            case SpokenAction.StopScreen:
                StopMonitorTask();
                StopScene(revokeAutonomous: true);
                response = await SenseStatusClient.StopAsync(Contracts.Capabilities.CapabilityKind.ScreenUnderstanding)
                    ? "已确认屏幕采集关闭。" : "无法确认屏幕状态，请检查感知服务。";
                await RefreshPrivacyAsync();
                break;
            case SpokenAction.Mute:
            case SpokenAction.StopMic:
                _preferences = action == SpokenAction.Mute
                    ? _preferences with { ReadAloud = false } : _preferences with { AllowDictation = false };
                try { _preferences.Save(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { Feedback.Text = "本次生效，未能保存到本机。"; }
                RebindVoice();
                response = action == SpokenAction.Mute ? "已关闭自动朗读。" : "已禁用语音输入。";
                if (action == SpokenAction.StopMic)
                {
                    if (!await SenseStatusClient.StopAsync(Contracts.Capabilities.CapabilityKind.Microphone))
                        response = "已禁用语音输入，无法确认感知服务的麦克风状态。";
                    await RefreshPrivacyAsync();
                }
                break;
        }
        if (!_closed && current == _turnId && !_safety && _operation == null)
        {
            ShowReply("陪伴设置", response);
            SpeakCompanionReply(response, live);
            await RememberSharedMomentAsync("调整陪伴方式", response, "control");
        }
    }

    private void Focus_Click(object sender, RoutedEventArgs e)
    {
        if (_schedule.FocusRemaining != null)
        {
            _schedule.Focus(null);
            UpdateControlStatus();
        }
        else BeginFocus();
    }

    private void BeginFocus()
    {
        StopScene();
        StopLive();
        Interrupt();
        _schedule.Focus(TimeSpan.FromMinutes(25));
        UpdateControlStatus();
    }

    private void Later_Click(object sender, RoutedEventArgs e)
    {
        StopScene();
        _schedule.Decline();
        UpdateControlStatus();
    }

    private async void CompanionTick()
    {
        if (_ticking || _closed) return;
        _ticking = true;
        try
        {
            UpdateFocus();
            CheckMusic();
            StepIdleTheater();
            if (_dismissAt > 0 && Environment.TickCount64 >= _dismissAt)
            {
                _dismissAt = 0;
                if (_prompt == null && _operation == null && _dictating == false)
                    _petProbe?.ShowNote(null);
                UpdateControlStatus();
            }
            UpdateLiveStatus();
            if (_autonomous is { } foregroundTracked)
                foregroundTracked.ObserveForeground(
                    Youling.Infrastructure.Windows.UiAutomation.WindowsForegroundWindowAccessor.GetForegroundWindowHandle(),
                    Environment.TickCount64);
            PollScene();
            var busy = CommonStoryActive || _shared != null || _dismissAt > 0 || _safety || _live != null || _sceneBusy || _preview != null || _operation != null || _prompt != null || !IsEnabled ||
                Message.Text.Length > 0 || Environment.TickCount64 - _lastAction < 10000;
            var focused = _schedule.FocusRemaining != null;
            var moment = await _schedule.TickAsync(_controls.State, busy, _preferences.Interval, _scene);
            if (_closed) return;
            if (focused && _schedule.FocusRemaining == null) UpdateControlStatus();
            if (moment == null || Frozen || busy) return;
            _dismissAt = Environment.TickCount64 + 14000;
            var action = CompanionActionPresets.Find(moment.Action);
            if (action != null)
            {
                ShowSceneNote(moment.Message ?? action.Tagline, action, speak: true);
            }
            else
            {
                Pose(moment.Face, moment.Motion);
                if (moment.Message != null)
                {
                    ControlStatusText.Text = moment.Message;
                    Later.Visibility = Visibility.Visible;
                    _petProbe?.ShowNote(moment.Message);
                }
            }
        }
        finally { _ticking = false; }
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        Interrupt();
        StopLive();
        StopMonitorTask();
        StopScene();
        var editor = new PreferencesWindow(_preferences, ListVoices()) { Owner = this };
        if (editor.ShowDialog() != true) return;
        if (_preferences.UseModel != editor.Preferences.UseModel || _preferences.Name != editor.Preferences.Name)
            _dialogue?.Clear();
        _preferences = editor.Preferences;
        PetName.Text = _preferences.Name;
        _portrait!.Coat = _preferences.Coat;
        _petProbe?.SetCoat(_preferences.Coat);
        RebindVoice();
        UpdateControlStatus();
    }

    private void RebindVoice()
    {
        _globalHotKey?.Dispose();
        _globalHotKey = new GlobalHotKeyService(this, () => _ = ToggleQuietAsync(),
            _preferences.AllowDictation && VoiceAvailable ? () => StartDictation(true) : null);
        UpdateActions();
        UpdateHint();
    }

    private void ShutdownCompanion()
    {
        Interrupt();
        StopLive();
        StopScene();
        _musicStop?.Cancel();
        _frames.Stop();
        _dialogue?.Dispose();
        StopReading();
    }
}
