using System.IO;
using System.Runtime.InteropServices;
using System.Speech.Synthesis;
using System.Windows;
using System.Windows.Threading;
using Youling.Application.Control;
using Youling.Application.Expressions;
using Youling.Infrastructure.Windows.Ipc;

namespace Youling.Desktop;

public partial class MainWindow
{
    private SpeechSynthesizer? _speaker;
    private Prompt? _prompt;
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
                Feedback.Text = "正在本机转写…";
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
            if (operation == _operation) Feedback.Text = "听写未完成，请检查麦克风权限、中文语音包或感知服务。";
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
        try
        {
            if (_speaker == null)
            {
                _speaker = new SpeechSynthesizer();
                _speaker.SpeakCompleted += (_, e) => Dispatcher.InvokeAsync(() =>
                {
                    if (_closed || _prompt != e.Prompt) return;
                    _prompt = null;
                    SetMouth(false);
                    UpdateActions();
                    if (e.Error != null) Feedback.Text = "未能播放，仍可阅读文字。";
                });
            }
            return _speaker.GetInstalledVoices().Where(v => v.Enabled && v.VoiceInfo.Culture.Name.StartsWith("zh"))
                .Select(v => v.VoiceInfo.Name).ToArray();
        }
        catch (Exception e) when (IsVoiceError(e)) { return []; }
    }

    private static bool IsVoiceError(Exception e) => e is InvalidOperationException or COMException
        or IOException or ArgumentException or PlatformNotSupportedException or UnauthorizedAccessException;

    private void Read_Click(object sender, RoutedEventArgs e)
    {
        if (_prompt != null) StopReading();
        else if (_live == null) ReadAnswer();
    }

    private void ReadAnswer()
    {
        if (_paused || _operation != null || _closed) return;
        try
        {
            var names = ListVoices();
            if (names.Length == 0) { Feedback.Text = "请安装 Windows 中文语音包。"; return; }
            _speaker!.SelectVoice(names.Contains(_preferences.Voice) ? _preferences.Voice : names[0]);
            _speaker.Volume = _preferences.Volume;
            _speaker.Rate = _preferences.Rate;
            _prompt = _speaker.SpeakAsync(ReplyBody.Text);
            SetMouth(true);
            UpdateActions();
        }
        catch (Exception e) when (IsVoiceError(e)) { Feedback.Text = "朗读不可用，请检查声音设备。"; }
    }

    private void StopReading()
    {
        if (_prompt == null) return;
        _prompt = null;
        try { _speaker?.SpeakAsyncCancelAll(); }
        catch (Exception e) when (IsVoiceError(e)) { Feedback.Text = "无法确认播放是否停止。"; }
        SetMouth(false);
        if (!_closed) UpdateActions();
    }

    private void SetMouth(bool speaking)
    {
        _portrait?.SetSpeaking(speaking);
        _petProbe?.SetSpeaking(speaking);
        if (!speaking) _portrait?.Render(.35f);
    }
}
