using System.IO;
using System.Windows;
using Youling.Infrastructure.Windows.Ipc;
using Youling.Application.Expressions;

namespace Youling.Desktop;

public partial class MainWindow
{
    private CancellationTokenSource? _live;
    private DateTimeOffset _liveEnd;
    private string _liveText = "";
    private bool _waitingForWake;

    private VoiceSessionMode VoiceMode => _live == null ? VoiceSessionMode.Off :
        _waitingForWake ? VoiceSessionMode.Standby : VoiceSessionMode.Conversation;

    private void UpdateLiveStatus()
    {
        if (_closed) return;
        var screen = _preview != null ? "预览中" : _watch == null ? "" :
            _shared != null ? "限定共看" : _autonomous != null ? "自主看屏" : "本机跟随";
        var voice = VoiceMode;
        var badge = voice switch
        {
            VoiceSessionMode.Standby => "本机聆听",
            VoiceSessionMode.Conversation => "语音对话",
            _ => ""
        };
        if (_petProbe is PetWindow pet)
            pet.ShowScene(badge.Length == 0 ? screen.Length == 0 ? "" : _sceneText :
                screen.Length == 0 ? badge + (_waitingForWake ? " · 在吗鲸鲸" : " · " + _liveText) :
                badge + "  ·  " + screen);

        LiveState.Text = voice switch
        {
            VoiceSessionMode.Standby => "本机待命 · 在吗鲸鲸",
            VoiceSessionMode.Conversation => $"{_liveText} · {Math.Max(0, (int)(_liveEnd - DateTimeOffset.UtcNow).TotalSeconds)} 秒",
            _ => _quiet ? "安静模式" : "说「在吗鲸鲸」唤醒"
        };
        ScreenState.Text = _monitorStatus.Length > 0 ? _monitorStatus :
            _preview != null ? "正在预览窗口" : screen.Length == 0 ? "选择要一起看的窗口" :
            _sceneText.Length == 0 ? screen : _sceneText;
        LiveState.ToolTip = LiveState.Text;
        ScreenState.ToolTip = ScreenState.Text;
        VoiceDot.Fill = (System.Windows.Media.Brush)FindResource(voice == VoiceSessionMode.Off ? "IdleDot" : "OnDot");
        ScreenDot.Fill = (System.Windows.Media.Brush)FindResource(screen.Length == 0 ? "IdleDot" : "OnDot");
        LiveButton.Content = voice == VoiceSessionMode.Conversation ? "结束对话" : "连续对话";
        LiveButton.Visibility = _waitingForWake ? Visibility.Collapsed : Visibility.Visible;
        WakeButton.Content = _waitingForWake ? "关闭唤醒" : "离线唤醒";
        WakeButton.Visibility = voice == VoiceSessionMode.Conversation ? Visibility.Collapsed : Visibility.Visible;
    }

    private void StopLive()
    {
        if (_live == null) return;
        _live.Cancel();
        _live = null;
        _waitingForWake = false;
        _petProbe?.ShowNote(null);
        UpdateLiveStatus();
        if (!_closed) _ = RefreshAfterStopAsync();
    }

    private void Live_Click(object sender, RoutedEventArgs e)
    {
        if (_live != null) { StopLive(); Interrupt(); ShowMode(); }
        else BeginLive(false);
    }

    private void Wake_Click(object sender, RoutedEventArgs e) => ToggleWake();

    private void ToggleWake()
    {
        if (_live != null)
        {
            var talking = !_waitingForWake;
            StopLive();
            if (talking) { Interrupt(); ShowMode(); }
            return;
        }
        if (_paused || _quiet || _safety || !_preferences.AllowDictation || DictationClient.Pipe == null ||
            !CloudReady || !_cloud.AllowVoice || !CloudSpeechReady || _dictating || _operation != null)
        {
            Feedback.Text = _paused || _quiet || _safety ? "请先退出暂停、安静或安全模式。" :
                _dictating || _operation != null ? "请等当前任务结束后再开启唤醒。" :
                "请检查听写权限、感知服务和云端语音对话设置。";
            _petProbe?.ShowNote(Feedback.Text);
            _dismissAt = Environment.TickCount64 + 6000;
            return;
        }
        BeginLive(true);
    }

    private async void BeginLive(bool wait)
    {
        if (_paused || _quiet || _safety || _live != null || !_preferences.AllowDictation ||
            DictationClient.Pipe is not { } pipe) return;
        if (!CloudReady || !_cloud.AllowVoice || !CloudSpeechReady)
        {
            Feedback.Text = "请启用云端服务，并允许云端语音和连续对话文字转写。";
            return;
        }
        if (!CheckBudget()) return;
        const string keyword = DictationClient.OfflinePhrase;
        var rearm = wait;
        var owner = wait && _petProbe is Window { IsVisible: true } pet && WindowState == WindowState.Minimized ? pet : this;
        var lead = wait ? $"本次开启后，麦克风会持续待命，直到手动关闭或退出。待机音频仅在本机内存中判断，不上传、不保存。\n\n请连贯说「{keyword}」，听到回应再提问。误唤醒也可能开启云端对话。连续两轮没有说话会回到本机待机。\n\n唤醒后" : "";
        var network = "短语音会发送给 DeepSeek 识别并按语音时长计费。" +
            (string.IsNullOrEmpty(_cloud.ChatModel) ? "" : "转写文字将发给 OpenRouter 及下游模型服务商。");
        if (System.Windows.MessageBox.Show(owner, lead + "每次对话最多 5 分钟，自动发送并朗读回复。" +
            network + "请先确认周围的人同意。在主窗口按 Esc 或点击关闭唤醒、结束对话可退出。", "开始语音陪伴？",
            MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;
        if (_paused || _quiet || _closed || _live != null || _safety) return;
        Interrupt();
        _schedule.Focus(null);
        _dismissAt = 0;
        using var session = new CancellationTokenSource();
        if (!wait) session.CancelAfter(TimeSpan.FromMinutes(5));
        _waitingForWake = wait;
        _live = session;
        _liveEnd = DateTimeOffset.UtcNow.AddMinutes(5);
        _liveText = "连接语音";
        UpdateLiveStatus();
        var misses = 0;
        var untilStopped = Task.Delay(Timeout.Infinite, session.Token);
        try
        {
            while (!session.IsCancellationRequested && _live == session && !_closed)
            {
                if (!wait && !CheckBudget()) break;
                var result = await DictationClient.ListenAsync(pipe, untilStopped, () =>
                {
                    if (_live != session) return;
                    _liveText = wait ? "本机待命 · 说「" + keyword + "」" : "正在听";
                    UpdateLiveStatus();
                    Feedback.Text = wait ? "麦克风已开启，待机音频只在本机处理。听到鲸鲸回应后再提问。" : "说「快看这里」看当前窗口，说「结束对话」退出，按 Esc 立即停止。";
                    if (!wait) Pose(PetExpression.Curious, PetMotionCue.Observe);
                    _ = RefreshPrivacyAsync();
                }, session.Token, wait ? keyword : null, partial =>
                {
                    void ApplyPartial()
                    {
                        if (_closed || _live != session || wait || string.IsNullOrWhiteSpace(partial)) return;
                        var visible = partial.Length > 26 ? "…" + partial[^26..] : partial;
                        _liveText = "正在听：" + visible;
                        UpdateLiveStatus();
                        _petProbe?.ShowNote(partial);
                    }
                    if (Dispatcher.CheckAccess()) ApplyPartial();
                    else _ = Dispatcher.InvokeAsync(ApplyPartial);
                });
                if (_live != session || session.IsCancellationRequested) break;
                if (wait)
                {
                    if (result == keyword && _prompt == null && _preview == null && _operation == null && IsEnabled)
                    {
                        _waitingForWake = wait = false;
                        _liveEnd = DateTimeOffset.UtcNow.AddMinutes(5);
                        session.CancelAfter(TimeSpan.FromMinutes(5));
                        _liveText = "已唤醒";
                        Pose(PetExpression.Happy, PetMotionCue.Observe);
                        _petProbe?.ShowNote("我在呢。");
                        UpdateLiveStatus();
                        if (!SpeakCompanionReply("我在呢。", live: true)) break;
                        await WaitForPlaybackAsync(session.Token);
                        await Task.Delay(350, session.Token);
                        _petProbe?.ShowNote(null);
                    }
                    continue;
                }
                _petProbe?.ShowNote(null);
                if (result.Length == 0)
                {
                    if (++misses >= 2)
                    {
                        if (!rearm) { Feedback.Text = "没有听到新内容，连续对话已结束。"; break; }
                        misses = 0;
                        session.CancelAfter(Timeout.InfiniteTimeSpan);
                        _waitingForWake = wait = true;
                        _liveText = "回到本机待命";
                        UpdateLiveStatus();
                    }
                    continue;
                }
                misses = 0;
                if (result.TrimEnd('。', '！', '.', '!') is "结束对话" or "停止对话" or "退出语音") break;
                _liveText = "正在回应";
                UpdateLiveStatus();
                _ = RefreshPrivacyAsync();
                await RespondAsync(result, true);
                if (_live != session || _closed) break;
                await WaitForPlaybackAsync(session.Token);
                await Task.Delay(350, session.Token);
            }
        }
        catch (DictationCloudException ex)
        {
            if (_live == session) Feedback.Text = ex.Code == "offline_unavailable"
                ? "无法启动本地唤醒，请安装 Windows 简体中文语音识别包并重启鲸鲸。未切换到云端监听。"
                : CloudSpeechMessage(ex.Code);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException or TimeoutException)
        {
            if (_live == session) Feedback.Text = session.IsCancellationRequested
                ? "连续对话已结束。" : "语音连接已断开，请检查感知服务、设备和语音包。";
        }
        finally
        {
            if (_live == session)
            {
                StopLive();
                StopReading();
                if (!_closed) ShowMode();
            }
        }
    }

    private async Task WaitForPlaybackAsync(CancellationToken token)
    {
        if (_prompt == null) return;
        _liveText = "朗读中 · 按 Esc 可停止";
        UpdateLiveStatus();
        // 播放期间不持续上传麦克风声音，避免把朗读回声当成下一轮或产生额外识别费用。
        while (_prompt != null) await Task.Delay(75, token);
    }
}
