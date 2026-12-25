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
        var status = _live == null ? _sceneText :
            $"{_liveText} · {Math.Max(0, (int)(_liveEnd - DateTimeOffset.UtcNow).TotalSeconds)} 秒";
        LiveState.Text = status.Length == 0 ? (_quiet ? "退出安静模式可开启连续语音和场景陪伴" : "语音和场景感知按需开启") : status;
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
        if (!CloudReady || !_cloud.AllowVoice)
        {
            Feedback.Text = "请启用 DeepSeek 并允许发送连续对话的文字转写。";
            return;
        }
        var keyword = "你好" + _preferences.Name;
        var lead = wait ? $"先说「{keyword}」，看到正在听再提问。等候期间仅在本机匹配唤醒词。" : "";
        var network = CloudReady ? "唤醒后的转写会自动发送给 DeepSeek 并计费。" : "仅本机处理。";
        if (System.Windows.MessageBox.Show(this, lead + "本次最多 5 分钟，间歇使用麦克风，自动发送并朗读回复。" +
            network + "请先确认周围的人同意。Esc 或点击结束对话可随时退出。", "开始语音陪伴？",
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
                var result = await DictationClient.ListenAsync(pipe, Task.Delay(Timeout.Infinite, session.Token), () =>
                {
                    if (_live != session) return;
                    _liveText = wait ? "等候「" + keyword + "」" : "正在听";
                    UpdateLiveStatus();
                    Feedback.Text = wait ? "只在本机匹配唤醒词，未匹配的语音直接丢弃。" : "说「结束对话」退出，按 Esc 立即停止。";
                    Pose(PetExpression.Curious, PetMotionCue.Observe);
                    _ = RefreshPrivacyAsync();
                }, session.Token, wait ? keyword : null);
                if (_live != session || session.IsCancellationRequested) break;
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
                await WaitForPlaybackAsync(pipe, session.Token);
                await Task.Delay(350, session.Token);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException or TimeoutException)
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

    private async Task WaitForPlaybackAsync(string pipe, CancellationToken token)
    {
        if (_prompt == null) return;
        _liveText = "朗读中 · 说停一下";
        UpdateLiveStatus();
        // 播放时仅允许本机短语识别，不将回声作为下一轮发给模型。
        while (_prompt != null)
        {
            using var barge = CancellationTokenSource.CreateLinkedTokenSource(token);
            var match = DictationClient.ListenAsync(pipe, Task.Delay(Timeout.Infinite, barge.Token),
                () => { }, barge.Token, "停一下");
            while (_prompt != null && !match.IsCompleted) await Task.Delay(75, token);
            if (_prompt == null) barge.Cancel();
            try
            {
                if (await match == "停一下") StopReading();
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        }
    }
}
