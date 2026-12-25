using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Youling.Application.Control;
using Youling.Application.Expressions;
using Youling.Desktop.Integration;
using Youling.Infrastructure.Windows.Cloud;
using Youling.Infrastructure.Windows.Ipc;

namespace Youling.Desktop;

public partial class MainWindow
{
    private object? _prompt;
    private MediaPlayer? _player;
    private CancellationTokenSource? _speechJob;
    private string? _speechFile;
    private int _speechSerial;
    private TaskCompletionSource? _finish;
    private bool _dictating;
    private readonly DispatcherTimer _hold = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private static bool VoiceAvailable => DictationClient.Pipe != null;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    private void HoldTick(object? sender, EventArgs e)
    {
        if ((GetAsyncKeyState(0x56) & 0x8000) != 0) return;
        _hold.Stop();
        _finish?.TrySetResult();
    }

    private void Listen_Click(object sender, RoutedEventArgs e)
    {
        if (_dictating) _finish?.TrySetResult();
        else StartDictation(false);
    }

    private async void StartDictation(bool hold)
    {
        if (!_ready || _closed || _paused || _dictating || !IsEnabled) return;
        StopLive();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (!_preferences.AllowDictation || DictationClient.Pipe is not { } pipe)
        {
            Feedback.Text = "语音输入未启用，请检查伙伴设置或使用启动脚本。";
            return;
        }
        if (!CloudSpeechReady)
        {
            Feedback.Text = "请先在 DeepSeek 设置中启用云端语音识别。";
            return;
        }
        StopReading();
        if (!string.IsNullOrWhiteSpace(Message.Text))
        {
            Feedback.Text = "先发送或清空输入框中的文字，避免覆盖草稿。";
            return;
        }
        Interrupt();
        _dismissAt = 0;
        Later.Visibility = Visibility.Collapsed;
        _petProbe?.ShowNote(null);
        using var operation = new CancellationTokenSource();
        _operation = operation;
        _dictating = true;
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _finish = finish;
        if (hold)
        {
            _hold.Tick -= HoldTick;
            _hold.Tick += HoldTick;
            _hold.Start();
        }
        UpdateActions();
        Feedback.Text = "正在连接本机麦克风…";
        try
        {
            var result = DictationClient.ListenAsync(pipe, finish.Task, () =>
            {
                if (_operation != operation) return;
                Feedback.Text = "正在听 · 最多 10 秒，点击「说完了」结束，Esc 取消。";
                _ = RefreshPrivacyAsync();
                if (!_safety) Pose(PetExpression.Curious, PetMotionCue.Observe);
            }, operation.Token);
            if (await Task.WhenAny(result, finish.Task, Task.Delay(10500, operation.Token)) != result &&
                _operation == operation)
                Feedback.Text = "正在交给 DeepSeek 转写…";
            var text = await result;
            if (_closed || operation != _operation) return;
            if (text.Length == 0) { Feedback.Text = "没听清，试试再说一遍或打字。"; return; }
            if (SpokenControl.Parse(text) is SpokenAction.Mute or SpokenAction.StopMic or SpokenAction.Quiet
                or SpokenAction.QuietBriefly or SpokenAction.PauseHour or SpokenAction.StopScreen ||
                LocalReply.Respond(text).Motion == PetMotionCue.SeriousSit)
            {
                _dictating = false;
                Respond(text);
                return;
            }
            Message.Text = text;
            Message.CaretIndex = text.Length;
            Message.Focus();
            Feedback.Text = "已转写，请核对文字，回车发送。";
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException
            or UnauthorizedAccessException)
        {
            if (operation == _operation) Feedback.Text = "听写未完成，请检查麦克风权限和感知服务。";
        }
        catch (DictationCloudException ex)
        {
            if (operation == _operation) Feedback.Text = CloudSpeechMessage(ex.Code);
        }
        finally
        {
            if (_operation == operation)
            {
                _operation = null;
                _finish = null;
                _dictating = false;
                _hold.Stop();
                UpdateActions();
                ShowMode();
                _ = RefreshPrivacyAsync();
            }
        }
    }

    private string[] ListVoices()
    {
        return NeuralVoiceCatalog.Names;
    }

    private void Read_Click(object sender, RoutedEventArgs e)
    {
        if (_prompt != null) StopReading();
        else if (_live == null) ReadAnswer();
    }

    private void ReadAnswer()
    {
        if (_paused || _operation != null || _closed) return;
        if (!CloudSpeechReady)
        {
            Feedback.Text = "请先在 DeepSeek 设置中启用云端语音朗读。";
            return;
        }
        StopReading();
        var serial = ++_speechSerial;
        _prompt = new object();
        var job = new CancellationTokenSource(TimeSpan.FromSeconds(52));
        _speechJob = job;
        SetMouth(true);
        UpdateActions();
        Feedback.Text = "正在生成自然语音…";
        _ = SpeakNeuralAsync(ReplyBody.Text, serial, job.Token);
    }

    private async Task SpeakNeuralAsync(string text, int serial, CancellationToken token)
    {
        string? path = null;
        try
        {
            var directory = Path.Combine(Path.GetTempPath(), "Youling", "voice");
            Directory.CreateDirectory(directory);
            path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".wav");
            await NeuralVoiceService.SynthesizeAsync(text, _preferences, path, token);
            token.ThrowIfCancellationRequested();
            if (_closed || serial != _speechSerial || _prompt == null)
            {
                TryDelete(path);
                return;
            }
            _speechFile = path;
            path = null;
            var player = new MediaPlayer { Volume = _preferences.Volume / 100d };
            _player = player;
            player.MediaEnded += (_, _) => Dispatcher.InvokeAsync(() => FinishSpeech(serial));
            player.MediaFailed += (_, _) => Dispatcher.InvokeAsync(() =>
            {
                if (!_closed) Feedback.Text = "DeepSeek 返回的语音无法播放，请检查声音设备后重试。";
                FinishSpeech(serial);
            });
            player.Open(new Uri(_speechFile));
            player.Play();
            Feedback.Text = "正在使用 DeepSeek 自然语音朗读";
        }
        catch (OperationCanceledException) { if (path != null) TryDelete(path); }
        catch (DeepSeekSpeechException ex)
        {
            if (path != null) TryDelete(path);
            if (!_closed && serial == _speechSerial && _prompt != null)
            {
                Feedback.Text = CloudSpeechMessage(ex.Code);
                FinishSpeech(serial);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or UriFormatException or COMException)
        {
            if (path != null) TryDelete(path);
            if (!_closed && serial == _speechSerial && _prompt != null)
            {
                Feedback.Text = "朗读未完成，仍可阅读文字。";
                FinishSpeech(serial);
            }
        }
    }

    private static string CloudSpeechMessage(string code) => code switch
    {
        "not_configured" => "请先启用 DeepSeek 并保存 API Key。",
        "permission" => "请先在 DeepSeek 设置中勾选允许使用云端语音。",
        "quota" => "今日或本月 DeepSeek 次数已用完，请在设置中调整上限。",
        "auth" => "DeepSeek 密钥无效或没有语音工具权限。",
        "busy" => "DeepSeek 语音请求较多，请稍后重试。",
        "timeout" or "network" => "连接 DeepSeek 语音超时，请检查网络后重试。",
        "too_large" => "这段录音超过了 DeepSeek 的长度上限。",
        "bad_request" => "DeepSeek 未能处理这段声音或文字。",
        _ => "DeepSeek 语音暂时不可用，请稍后重试。"
    };

    private void StopReading()
    {
        if (_prompt == null) return;
        _speechSerial++;
        _prompt = null;
        _speechJob?.Cancel();
        _speechJob?.Dispose();
        _speechJob = null;
        CleanupPlayer();
        SetMouth(false);
        if (!_closed) UpdateActions();
    }

    private void FinishSpeech(int serial)
    {
        if (serial != _speechSerial || _prompt == null) return;
        _prompt = null;
        _speechJob?.Dispose();
        _speechJob = null;
        CleanupPlayer();
        SetMouth(false);
        if (!_closed)
        {
            Feedback.Text = "已朗读。";
            UpdateActions();
        }
    }

    private void CleanupPlayer()
    {
        var player = _player;
        _player = null;
        if (player != null)
        {
            try { player.Stop(); player.Close(); }
            catch (Exception ex) when (ex is InvalidOperationException or COMException) { }
        }
        var file = _speechFile;
        _speechFile = null;
        if (file != null) TryDelete(file);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private void SetMouth(bool speaking)
    {
        _portrait?.SetSpeaking(speaking);
        _petProbe?.SetSpeaking(speaking);
        if (!speaking) _portrait?.Render(.35f);
    }
}
