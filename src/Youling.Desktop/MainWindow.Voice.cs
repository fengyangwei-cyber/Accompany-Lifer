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
    private bool _dictateForPet;
    private bool _dictatedDraft;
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

    private void DictationMessage(string text)
    {
        Feedback.Text = text;
        if (_dictateForPet && _petProbe != null)
        {
            _petProbe.ShowNote(text);
            _dismissAt = Environment.TickCount64 + 7000;
        }
    }

    private async void StartDictation(bool hold, bool fromPet = false)
    {
        _dictateForPet = fromPet;
        _dictatedDraft = false;
        if (!_ready || _closed || _paused || _dictating || !IsEnabled) return;
        StopLive();
        if (!fromPet)
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }
        if (!_preferences.AllowDictation || DictationClient.Pipe is not { } pipe)
        {
            DictationMessage("语音输入未启用，请检查伙伴设置或使用启动脚本。");
            return;
        }
        if (!CloudSpeechReady)
        {
            DictationMessage("请先在 云端设置中启用云端语音识别。");
            return;
        }
        if (!CheckBudget()) return;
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
        var partialShown = "";
        try
        {
            var result = DictationClient.ListenAsync(pipe, finish.Task, () =>
            {
                if (_operation != operation) return;
                Feedback.Text = "正在听 · 最多 10 秒，点击「说完了」结束，Esc 取消。";
                _ = RefreshPrivacyAsync();
                if (!_safety) Pose(PetExpression.Curious, PetMotionCue.Observe);
            }, operation.Token, progress: partial =>
            {
                void ApplyPartial()
                {
                    if (_closed || operation != _operation || string.IsNullOrWhiteSpace(partial)) return;
                    partialShown = partial;
                    if (_dictateForPet)
                    {
                        _petProbe?.SetInput(partial);
                        _petProbe?.ShowNote(partial);
                    }
                    else
                    {
                        Message.Text = partial;
                        Message.CaretIndex = partial.Length;
                    }
                    Feedback.Text = "正在边说边转写…说完会自动校正。";
                }
                if (Dispatcher.CheckAccess()) ApplyPartial();
                else _ = Dispatcher.InvokeAsync(ApplyPartial);
            });
            if (await Task.WhenAny(result, finish.Task, Task.Delay(10500, operation.Token)) != result &&
                _operation == operation)
                Feedback.Text = "正在听写…";
            var text = await result;
            if (_closed || operation != _operation) return;
            if (text.Length == 0) { DictationMessage("没听清，试试再说一遍或打字。"); return; }
            if (SpokenControl.Parse(text, _preferences.Name) is SpokenAction.LookNow or SpokenAction.ConfirmLook
                or SpokenAction.Mute or SpokenAction.StopMic or SpokenAction.Quiet
                or SpokenAction.QuietBriefly or SpokenAction.PauseHour or SpokenAction.StopScreen ||
                EverydayContext.Answer(text, _preferences.Name, DateTimeOffset.Now) != null ||
                LocalReply.Respond(text).Motion == PetMotionCue.SeriousSit)
            {
                _dictateForPet = false;
                _dictating = false;
                RespondFromVoice(text);
                return;
            }
            if (_music.Parse(text) != null)
            {
                _dictating = false;
                RespondFromVoice(text);
                return;
            }
            if (_dictateForPet)
            {
                _dictateForPet = false;
                _dictating = false;
                _petProbe?.SetInput("");
                RespondFromVoice(text);
                return;
            }
            Message.Text = text;
            Message.CaretIndex = text.Length;
            _dictatedDraft = true;
            Message.Focus();
            Feedback.Text = "已转写，请核对文字，回车发送。";
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException
            or InvalidDataException or UnauthorizedAccessException)
        {
            if (operation == _operation)
            {
                if (partialShown.Length > 0 && !_dictateForPet)
                {
                    Message.Text = partialShown;
                    Message.CaretIndex = partialShown.Length;
                    _dictatedDraft = true;
                    DictationMessage("识别没有完整结束，已保留刚才实时出现的文字，请核对后使用。");
                }
                else DictationMessage("听写未完成，请检查麦克风权限和感知服务。");
            }
        }
        catch (DictationCloudException ex)
        {
            if (operation == _operation)
            {
                if (partialShown.Length > 0 && !_dictateForPet)
                {
                    Message.Text = partialShown;
                    Message.CaretIndex = partialShown.Length;
                    _dictatedDraft = true;
                }
                DictationMessage(CloudSpeechMessage(ex.Code));
            }
        }
        finally
        {
            if (_operation == operation)
            {
                _operation = null;
                _finish = null;
                _dictating = false;
                _dictateForPet = false;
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
        if (_prompt != null) { ResetPhrases(); StopReading(); }
        else if (_live == null) ReadAnswer();
    }

    private void ReadAnswer()
    {
        if (_paused || _operation != null || _closed) return;
        if (!CloudSpeechReady)
        {
            Feedback.Text = "请先在 云端设置中启用云端语音朗读。";
            return;
        }
        var session = BeginSpeechStream();
        if (session != null)
        {
            PresentReply(ReplyBody.Text, true, false);
            CompleteSpeechStream(session, ReplyBody.Text);
        }
    }

    private bool SpeakCompanionReply(string text, bool live = false)
    {
        if (string.IsNullOrWhiteSpace(text) || _closed || Frozen ||
            (!live && !_preferences.ReadAloud) || !CloudSpeechReady)
            return false;
        var spoken = text.Trim();
        if (spoken.Length > 1200) spoken = spoken[..1200] + "……";
        var session = BeginSpeechStream();
        if (session == null) return false;
        CompleteSpeechStream(session, spoken);
        return true;
    }

    private SpeechStreamSession? BeginSpeechStream()
    {
        if (!CloudSpeechReady || !CheckBudget()) return null;
        StopReading();
        _speechStartedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        _audioPlayCount = 0;
        var serial = ++_speechSerial;
        _prompt = new object();
        var job = new CancellationTokenSource(TimeSpan.FromSeconds(95));
        _speechJob = job;
        var session = new SpeechStreamSession(serial, job);
        _speechStream = session;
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
    }

    private void CompleteSpeechStream(SpeechStreamSession session, string answer)
    {
        if (session.Job.IsCancellationRequested) return;
        FeedSpeechStream(session, answer);
        session.Final.TrySetResult(answer);
        session.NativeText.Writer.TryComplete();
    }

    private async Task RunSpeechStreamAsync(SpeechStreamSession session)
    {
        var token = session.Job.Token;
        string? error = null;
        var profile = VoiceProfile();
        int volume = _preferences.Volume;
        try
        {
            try
            {
                await Task.Run(async () =>
                {
                    using var client = new DeepSeekSpeechClient();
                    await using var pcm = await client.OpenPcmStreamAsync(profile.ApiVoice, token);
                    using var player = new PcmStreamPlayer(volume, () =>
                    {
                        session.NativePlaybackStarted = true;
                        _ = Dispatcher.InvokeAsync(() =>
                        {
                            if (_closed || session.Serial != _speechSerial) return;
                            ReportAudioStarted();
                            SetMouth(true);
                            Feedback.Text = "正在朗读…";
                        });
                    });
                    using var transfer = CancellationTokenSource.CreateLinkedTokenSource(token);
                    var send = SendPcmTextAsync(session, pcm, transfer.Token);
                    var receive = ReceivePcmAndPlayAsync(pcm, player, transfer.Token);
                    var first = await Task.WhenAny(send, receive);
                    if (!first.IsCompletedSuccessfully) transfer.Cancel();
                    await Task.WhenAll(send, receive);
                    await player.CompleteAsync(token);
                }, token);
            }
            catch (Exception ex) when (!token.IsCancellationRequested &&
                (ex is DeepSeekSpeechException { Code: "network" or "timeout" or "stream_error" } ||
                 ex is System.Net.WebSockets.WebSocketException or IOException or OperationCanceledException))
            {
                // 完整录音合成不依赖长连接；首包失败可直接接上，中途断流则重读整段，
                // 保证不会在句中被截断。正常完成的长连接不会进入这里。
                var answer = await session.Final.Task.WaitAsync(token);
                if (!CheckBudget()) { error = Feedback.Text; return; }
                if (session.NativePlaybackStarted) Feedback.Text = "朗读连接中断，正在从头接上…";
                var path = Path.Combine(Path.GetTempPath(), $"youling-{Guid.NewGuid():N}.wav");
                try
                {
                    await NeuralVoiceService.SynthesizeAsync(answer, _preferences, path, token);
                    token.ThrowIfCancellationRequested();
                    SetMouth(true);
                    await PlayAndWaitAsync(path, token);
                }
                finally { TryDelete(path); }
            }
        }
        catch (OperationCanceledException) { error = "朗读超时或已停止。"; }
        catch (DeepSeekSpeechException ex) { error = CloudSpeechMessage(ex.Code); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
            or InvalidOperationException or ArgumentException or UriFormatException or COMException
            or System.Text.Json.JsonException or System.Net.WebSockets.WebSocketException
            or System.Net.Http.HttpRequestException or NotSupportedException)
        { error = "朗读未完成，仍可阅读文字。"; }
        finally
        {
            if (!_closed && session.Serial == _speechSerial) FinishSpeech(session.Serial, error);
        }
    }

    private static async Task SendPcmTextAsync(SpeechStreamSession session, DeepSeekPcmSession pcm,
        CancellationToken token)
    {
        await foreach (var delta in session.NativeText.Reader.ReadAllAsync(token)) pcm.EnqueueText(delta);
        pcm.CompleteText();
    }

    private static async Task ReceivePcmAndPlayAsync(DeepSeekPcmSession pcm, PcmStreamPlayer player,
        CancellationToken token)
    {
        while (await pcm.ReceivePcmAsync(token) is { } chunk)
        {
            await player.WaitForSpaceAsync(chunk.Length, token);
            player.AddPcm(chunk);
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

    private async Task PlayAndWaitAsync(string path, CancellationToken token, bool temporary = true)
    {
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        MediaPlayer? player = null;
        await Dispatcher.InvokeAsync(() =>
        {
            token.ThrowIfCancellationRequested();
            ReportAudioStarted();
            player = new MediaPlayer { Volume = _preferences.Volume / 100d };
            _player = player;
            _speechFile = temporary ? path : null;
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

    private sealed class SpeechStreamSession(int serial, CancellationTokenSource job)
    {
        private int _cancelled;
        public int Serial { get; } = serial;
        public CancellationTokenSource Job { get; } = job;
        public TaskCompletionSource<string> Final { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Channel<string> NativeText { get; } = Channel.CreateUnbounded<string>();
        public int RawFedLength { get; set; }
        public bool NativePlaybackStarted { get; set; }
        public Task Run { get; set; } = Task.CompletedTask;
        public void Cancel()
        {
            if (Interlocked.Exchange(ref _cancelled, 1) != 0) return;
            Final.TrySetCanceled();
            NativeText.Writer.TryComplete();
            try { Job.Cancel(); }
            catch (ObjectDisposedException) { }
        }
    }

    private string CloudSpeechMessage(string code) => code switch
    {
        "not_configured" => "请先启用 DeepSeek 并保存 API Key。",
        "permission" => "请先在 云端设置中勾选允许使用云端语音。",
        "quota" => LimitMessage() ?? "云端调用次数已用完。",
        "auth" => "DeepSeek 密钥无效或没有语音工具权限。",
        "busy" => "DeepSeek 语音请求较多，请稍后重试。",
        "timeout" => "等待 DeepSeek 语音响应超时，请再试一次。",
        "network" => "这条语音没有完整传到 DeepSeek，请检查网络后再试。",
        "unavailable" => "DeepSeek 语音服务正忙，刚才的录音已释放，请稍后重试。",
        "stream_error" => "流式朗读连接中断，完整朗读也未能接上，请点朗读重试。",
        "invalid_result" => "这次没有听清，请靠近一点再说一遍。",
        "incomplete_audio" => "朗读音频没有完整返回，请点朗读重试。",
        "key_store" => "无法读取已保存的语音密钥，请到云端设置重新保存。",
        "too_large" => "这段录音超过了 DeepSeek 的长度上限。",
        "bad_request" => "DeepSeek 未能处理这段声音或文字。",
        _ => "这次语音没有完成，录音和麦克风都已释放，可以再试一次。"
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

    private void FinishSpeech(int serial, string? error)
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
            Feedback.Text = error ?? "已朗读。";
            if (error != null && _live != null) StopLive();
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
        _speakingNow = speaking;
        if (speaking && _shown == 1 && _phrases.Count > 0)
            _nextPhrase = Environment.TickCount64 + PhraseDuration(_phrases[0], true);
        _portrait?.SetSpeaking(speaking);
        _petProbe?.SetSpeaking(speaking);
        if (!speaking) _portrait?.Render(.35f);
    }
}
