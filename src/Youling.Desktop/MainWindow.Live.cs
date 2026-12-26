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

    private void UpdateLiveStatus()
    {
        if (_closed) return;
        if (_petProbe is PetWindow pet)
            pet.ShowScene(_watch == null ? "" :
                _shared != null || _autonomous != null ? _sceneText : "本机跟随 · " + _sceneText);
        var status = _monitorStatus.Length > 0 ? _monitorStatus :
            _live == null ? _sceneText :
                $"{_liveText} · {Math.Max(0, (int)(_liveEnd - DateTimeOffset.UtcNow).TotalSeconds)} 秒";
        LiveState.Text = status.Length == 0 ? (_quiet
            ? "退出安静模式可开启自主看屏、连续语音和场景陪伴"
            : "开启自主看屏、限定共看或安静陪伴") : status;
        LiveState.ToolTip = LiveState.Text;
        LiveButton.Content = _live == null ? "连续对话" : "结束对话";
        WakeButton.Visibility = _live == null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void StopLive()
    {
        if (_live == null) return;
        _live.Cancel();
        _live = null;
        _petProbe?.ShowNote(null);
        UpdateLiveStatus();
        if (!_closed) _ = RefreshAfterStopAsync();
    }

    private void Live_Click(object sender, RoutedEventArgs e)
    {
        if (_live != null) { StopLive(); Interrupt(); ShowMode(); }
        else BeginLive(false);
    }

    private void Wake_Click(object sender, RoutedEventArgs e) => BeginLive(true);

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
        var keyword = "你好" + _preferences.Name;
        var lead = wait ? $"先说「{keyword}」，看到已唤醒再提问。等候唤醒时的短语音也会上传 DeepSeek 转写，用于在本机核对唤醒词。" : "";
        var network = "短语音会发送给 DeepSeek 识别并按语音时长计费。" +
            (string.IsNullOrEmpty(_cloud.ChatModel) ? "" : "转写文字将发给 OpenRouter 及下游模型服务商。");
        if (System.Windows.MessageBox.Show(this, lead + "本次最多 5 分钟，间歇使用麦克风，自动发送并朗读回复。" +
            network + "请先确认周围的人同意。Esc 或点击结束对话可随时退出。朗读时点击停止或按 Esc 可打断。", "开始语音陪伴？",
            MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;
        if (_paused || _quiet || _closed) return;
        Interrupt();
        _schedule.Focus(null);
        _dismissAt = 0;
        using var session = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        _live = session;
        _liveEnd = DateTimeOffset.UtcNow.AddMinutes(5);
        _liveText = "连接语音";
        UpdateLiveStatus();
        var misses = 0;
        try
        {
            while (!session.IsCancellationRequested && _live == session && !_closed)
            {
                if (!CheckBudget()) break;
                var result = await DictationClient.ListenAsync(pipe, Task.Delay(Timeout.Infinite, session.Token), () =>
                {
                    if (_live != session) return;
                    _liveText = wait ? "等候「" + keyword + "」" : "正在听";
                    UpdateLiveStatus();
                    Feedback.Text = wait ? "语音转写后只在本机核对唤醒词，未匹配内容不进入对话。" : "说「快看这里」看当前窗口，说「结束对话」退出，按 Esc 立即停止。";
                    Pose(PetExpression.Curious, PetMotionCue.Observe);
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
                _petProbe?.ShowNote(null);
                if (wait)
                {
                    if (result == keyword)
                    {
                        wait = false;
                        _liveText = "已唤醒";
                        _petProbe?.ShowNote("我在听");
                        UpdateLiveStatus();
                    }
                    continue;
                }
                if (result.Length == 0)
                {
                    if (++misses >= 2) { Feedback.Text = "没有听到新内容，连续对话已结束。"; break; }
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
            if (_live == session) Feedback.Text = CloudSpeechMessage(ex.Code);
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
