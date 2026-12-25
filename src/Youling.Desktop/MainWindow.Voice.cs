using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Channels;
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
    private SpeechStreamSession? _speechStream;
    private long _speechStartedAt;
    private int _audioPlayCount;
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
        VoiceLeadCache.WarmInBackground(NeuralVoiceCatalog.Resolve(_preferences.Voice));
        var session = BeginSpeechStream(VoiceLeadCache.SelectKindForReply(ReplyBody.Text));
        if (session != null) CompleteSpeechStream(session, ReplyBody.Text);
    }

    private SpeechStreamSession? BeginSpeechStream(VoiceLeadKind leadKind)
    {
        if (!CloudSpeechReady) return null;
        StopReading();
        _speechStartedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        _audioPlayCount = 0;
        var serial = ++_speechSerial;
        _prompt = new object();
        var job = new CancellationTokenSource(TimeSpan.FromSeconds(95));
        _speechJob = job;
        var session = new SpeechStreamSession(serial, job, leadKind);
        _speechStream = session;
        SetMouth(true);
        UpdateActions();
        Feedback.Text = "我在想，也在准备开口…";
        session.Run = RunSpeechStreamAsync(session);
        return session;
    }

    private void FeedSpeechStream(SpeechStreamSession session, string cumulative)
    {
        if (session.Job.IsCancellationRequested) return;
        if (cumulative.Length > session.RawFedLength)
        {
            session.NativeText.Writer.TryWrite(cumulative[session.RawFedLength..]);
            session.RawFedLength = cumulative.Length;
        }
        foreach (var chunk in session.Chunker.Feed(cumulative)) session.Text.Writer.TryWrite(chunk);
    }

    private void CompleteSpeechStream(SpeechStreamSession session, string answer)
    {
        if (session.Job.IsCancellationRequested) return;
        foreach (var chunk in session.Chunker.Complete(answer)) session.Text.Writer.TryWrite(chunk);
        session.Text.Writer.TryComplete();
        session.NativeText.Writer.TryComplete();
    }

    private async Task RunSpeechStreamAsync(SpeechStreamSession session)
    {
        var token = session.Job.Token;
        var finishedByFallback = false;
        string? leadFile = null;
        Task? leadPlayback = null;
        try
        {
            var profile = VoiceProfile();
            var directory = Path.Combine(Path.GetTempPath(), "Youling", "voice");
            Directory.CreateDirectory(directory);
            if (VoiceLeadCache.TryCopyLead(profile, session.LeadKind, directory, out var copiedLead))
            {
                leadFile = copiedLead;
                session.LeadAlreadyPlayed = true;
                leadPlayback = PlayAndWaitAsync(leadFile, token);
            }
            using var client = new DeepSeekSpeechClient();
            await using var pcm = await client.OpenPcmStreamAsync(profile.ApiVoice, token);
            using var player = new PcmStreamPlayer(profile, _preferences.Volume, () =>
            {
                session.NativePlaybackStarted = true;
                ReportAudioStarted();
                Feedback.Text = "正在用 DeepSeek 实时语音回应…";
            }, deferStart: leadPlayback != null);
            var send = SendPcmTextAsync(session, pcm, token);
            var receive = ReceivePcmAndPlayAsync(pcm, player, token);
            if (leadPlayback != null)
            {
                await leadPlayback;
                leadPlayback = null;
                if (leadFile != null) TryDelete(leadFile);
                leadFile = null;
                player.Start();
            }
            var first = await Task.WhenAny(send, receive);
            if (first.IsFaulted) session.Job.Cancel();
            await Task.WhenAll(send, receive);
            await player.CompleteAsync(token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (IsStreamFallbackError(ex) && !session.NativePlaybackStarted &&
            !token.IsCancellationRequested)
        {
            // 连接或首包失败时退回短句 WAV 播放；已经开始出声后不重播，避免重复说话。
            if (Environment.GetEnvironmentVariable("YOULING_VERIFY") == "1")
                Console.WriteLine($"Native PCM fallback: {ex.GetType().Name}: {ex.Message}");
            if (leadPlayback != null)
            {
                try { await leadPlayback; }
                catch (Exception leadError) when (leadError is OperationCanceledException or IOException
                    or InvalidOperationException or COMException) { }
                leadPlayback = null;
            }
            if (leadFile != null)
            {
                TryDelete(leadFile);
                leadFile = null;
            }
            await RunFallbackSpeechStreamAsync(session);
            finishedByFallback = true;
        }
        catch (DeepSeekSpeechException ex)
        {
            if (!_closed && session.Serial == _speechSerial)
                Feedback.Text = CloudSpeechMessage(ex.Code);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or UriFormatException or COMException or System.Net.WebSockets.WebSocketException)
        {
            if (!_closed && session.Serial == _speechSerial)
                Feedback.Text = "朗读未完成，仍可阅读文字。";
        }
        finally
        {
            if (leadFile != null) TryDelete(leadFile);
            if (!finishedByFallback && !_closed && session.Serial == _speechSerial)
                _ = Dispatcher.InvokeAsync(() => FinishSpeech(session.Serial));
        }
    }

    private async Task SendPcmTextAsync(SpeechStreamSession session, DeepSeekPcmSession pcm,
        CancellationToken token)
    {
        await foreach (var delta in session.NativeText.Reader.ReadAllAsync(token)) pcm.EnqueueText(delta);
        pcm.CompleteText();
    }

    private static async Task ReceivePcmAndPlayAsync(DeepSeekPcmSession pcm, PcmStreamPlayer player,
        CancellationToken token)
    {
        while (await pcm.ReceivePcmAsync(token) is { } chunk) player.AddPcm(chunk);
    }

    private static bool IsStreamFallbackError(Exception ex) =>
        ex is DeepSeekSpeechException or System.Net.WebSockets.WebSocketException or IOException
            or InvalidOperationException or COMException;

    private async Task RunFallbackSpeechStreamAsync(SpeechStreamSession session)
    {
        var token = session.Job.Token;
        string? currentFile = null;
        try
        {
            var produce = ProduceSpeechFilesAsync(session, token);
            var consume = ConsumeSpeechFilesAsync(session, token, async file =>
            {
                currentFile = file;
                await PlayAndWaitAsync(file, token);
                currentFile = null;
            });
            var first = await Task.WhenAny(produce, consume);
            if (first.IsFaulted) session.Job.Cancel();
            await Task.WhenAll(produce, consume);
        }
        catch (OperationCanceledException) { }
        catch (DeepSeekSpeechException ex)
        {
            if (!_closed && session.Serial == _speechSerial)
                Feedback.Text = CloudSpeechMessage(ex.Code);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or UriFormatException or COMException)
        {
            if (!_closed && session.Serial == _speechSerial)
                Feedback.Text = "朗读未完成，仍可阅读文字。";
        }
        finally
        {
            while (session.Audio.Reader.TryRead(out var pending)) TryDelete(pending);
            if (currentFile != null) TryDelete(currentFile);
            if (!_closed && session.Serial == _speechSerial)
                _ = Dispatcher.InvokeAsync(() => FinishSpeech(session.Serial));
        }
    }

    private void ReportAudioStarted()
    {
        _audioPlayCount++;
        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(_speechStartedAt).TotalMilliseconds;
        if (Environment.GetEnvironmentVariable("YOULING_VERIFY") == "1")
        {
            Console.WriteLine(_audioPlayCount == 1
                ? $"Voice first audio: {elapsed:F0} ms"
                : $"Voice audio #{_audioPlayCount}: {elapsed:F0} ms");
        }
    }

    private async Task ProduceSpeechFilesAsync(SpeechStreamSession session, CancellationToken token)
    {
        var directory = Path.Combine(Path.GetTempPath(), "Youling", "voice");
        Directory.CreateDirectory(directory);
        try
        {
            if (!session.LeadAlreadyPlayed &&
                VoiceLeadCache.TryCopyLead(VoiceProfile(), session.LeadKind, directory, out var lead))
            {
                await session.Audio.Writer.WriteAsync(lead, token);
                Feedback.Text = "我在听，也在整理回答…";
            }
            await foreach (var chunk in session.Text.Reader.ReadAllAsync(token))
            {
                var path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".wav");
                try
                {
                    await NeuralVoiceService.SynthesizeAsync(chunk, _preferences, path, token);
                    token.ThrowIfCancellationRequested();
                    await session.Audio.Writer.WriteAsync(path, token);
                    if (session.Serial == _speechSerial && !_closed)
                        _ = Dispatcher.InvokeAsync(() => Feedback.Text = "正在用自然语音回应…");
                }
                catch
                {
                    TryDelete(path);
                    throw;
                }
            }
            session.Audio.Writer.TryComplete();
        }
        catch (Exception ex)
        {
            session.Audio.Writer.TryComplete(ex);
            throw;
        }
    }

    private async Task ConsumeSpeechFilesAsync(SpeechStreamSession session, CancellationToken token,
        Func<string, Task> played)
    {
        try
        {
            await foreach (var path in session.Audio.Reader.ReadAllAsync(token))
            {
                try { await played(path); }
                finally { TryDelete(path); }
            }
        }
        catch (Exception ex)
        {
            if (ex is not OperationCanceledException) throw;
        }
    }

    private async Task PlayAndWaitAsync(string path, CancellationToken token)
    {
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        MediaPlayer? player = null;
        await Dispatcher.InvokeAsync(() =>
        {
            ReportAudioStarted();
            player = new MediaPlayer { Volume = _preferences.Volume / 100d, SpeedRatio = VoiceProfile().Speed };
            _player = player;
            _speechFile = path;
            player.MediaEnded += (_, _) => finished.TrySetResult();
            player.MediaFailed += (_, _) => finished.TrySetException(
                new InvalidOperationException("语音无法播放。"));
            player.Open(new Uri(path));
            player.Play();
        });
        try { await finished.Task.WaitAsync(token); }
        finally
        {
            if (player != null)
            {
                try { player.Stop(); player.Close(); }
                catch (Exception ex) when (ex is InvalidOperationException or COMException) { }
                if (ReferenceEquals(_player, player)) _player = null;
            }
            if (ReferenceEquals(_speechFile, path)) _speechFile = null;
        }
    }

    private NeuralVoiceProfile VoiceProfile() => NeuralVoiceCatalog.Resolve(_preferences.Voice);

    private sealed class SpeechStreamSession(int serial, CancellationTokenSource job, VoiceLeadKind leadKind)
    {
        private int _cancelled;
        public int Serial { get; } = serial;
        public VoiceLeadKind LeadKind { get; } = leadKind;
        public CancellationTokenSource Job { get; } = job;
        public StreamingTextChunker Chunker { get; } = new();
        public Channel<string> NativeText { get; } = Channel.CreateUnbounded<string>();
        public int RawFedLength { get; set; }
        public bool NativePlaybackStarted { get; set; }
        public bool LeadAlreadyPlayed { get; set; }
        public Channel<string> Text { get; } = Channel.CreateUnbounded<string>();
        public Channel<string> Audio { get; } = Channel.CreateUnbounded<string>();
        public Task Run { get; set; } = Task.CompletedTask;
        public void Cancel()
        {
            if (Interlocked.Exchange(ref _cancelled, 1) != 0) return;
            Text.Writer.TryComplete();
            NativeText.Writer.TryComplete();
            try { Job.Cancel(); }
            catch (ObjectDisposedException) { }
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
        _speechStream?.Cancel();
        _speechStream = null;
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
        _speechStream = null;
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
