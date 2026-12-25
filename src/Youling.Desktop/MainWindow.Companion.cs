using System.IO;
using System.Net.Http;
using System.Speech.Synthesis;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Youling.Application.Control;
using Youling.Application.Expressions;
using Youling.Application.Life;
using Youling.Desktop.Integration;
using Youling.Infrastructure.Windows.Ipc;
using WpfColor = System.Windows.Media.Color;
using Brush = System.Windows.Media.SolidColorBrush;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Youling.Desktop;

public partial class MainWindow
{
    private readonly CompanionSchedule _schedule = new(new SystemClock());
    private readonly DialogueClient? _dialogue = DialogueClient.FromEnvironment();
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
        _portrait!.Coat = _preferences.Coat;
        PetName.Text = _preferences.Name;
        _frames.Tick += (_, _) =>
        {
            if (IsVisible && WindowState != WindowState.Minimized && (!Frozen || _prompt != null))
                _portrait.Render((Environment.TickCount64 - _poseStart) / 1000f);
        };
        _frames.Start();
        UpdateHint();
    }

    private void UpdateHint()
    {
        Feedback.Text = _globalHotKey?.VoiceRegistered == true
            ? "按住 Ctrl + Alt + V 说话，松开转写   ·   Esc 停止"
            : "回车发送   ·   Esc 停止   ·   对话不写入日记";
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
        ReadButton.IsEnabled = !_paused && !_dictating && !active;
        ReadButton.Content = _prompt == null ? "朗读" : "停止朗读";
        ChatStatus.Text = _dictating ? "本机听写" : active ? "正在思考…" :
            _safety ? "本地支持" : _dialogue != null && _preferences.UseModel ? "本机 AI · 不保存" : "简短回应 · 不保存";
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
            Background = new Brush(user ? WpfColor.FromRgb(216, 238, 226) : WpfColor.FromRgb(243, 246, 241)),
            CornerRadius = user ? new CornerRadius(14, 14, 3, 14) : new CornerRadius(14, 14, 14, 3),
            HorizontalAlignment = user ? System.Windows.HorizontalAlignment.Right : System.Windows.HorizontalAlignment.Left,
            Padding = new Thickness(13, 8, 13, 8), Margin = new Thickness(0, 0, 0, 8), MaxWidth = 345,
            Child = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 22 }
        });
        while (History.Children.Count > 11) History.Children.RemoveAt(0);
    }

    private void ShowReply(string title, string text, bool completed = true)
    {
        ReplyTitle.Text = title;
        ReplyBody.Text = text;
        _hasReply = completed;
        ReplyCard.Background = new Brush(_safety ? WpfColor.FromRgb(255, 240, 217) : WpfColor.FromRgb(243, 246, 241));
        Conversation.UpdateLayout();
        if (_safety) Conversation.ScrollToVerticalOffset(History.ActualHeight);
        else Conversation.ScrollToEnd();
    }

    private void OnPreviewKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            Interrupt();
            e.Handled = true;
        }
    }

    private void Interrupt()
    {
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
        Interrupt();
        _turnId++;
        _dialogue?.Clear();
        History.Children.Clear();
        Message.Clear();
        _safety = false;
        ShowReply("重新开始", "本次聊天和模型上下文已清空。", false);
        UpdateControlStatus();
        Message.Focus();
    }

    private async void Respond(string message)
    {
        if (_dictating) return;
        var local = LocalReply.Respond(message);
        var safety = local.Motion == PetMotionCue.SeriousSit;
        var action = SpokenControl.Parse(message);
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
            ShowReply(local.Title, local.Body);
            return;
        }
        if (action != SpokenAction.None)
        {
            await ApplyCommandAsync(action, current);
            return;
        }
        if (_paused)
        {
            ShowReply("还在休息中", "结束暂停就可以继续聊天。这句话没有发给模型。");
            return;
        }

        var isPat = message is "摸摸" or "摸摸耳朵";
        if (_dialogue != null && _preferences.UseModel && !isPat)
        {
            using var operation = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            _operation = operation;
            UpdateActions();
            Pose(PetExpression.Curious, PetMotionCue.Observe);
            ShowReply(_preferences.Name, "让我想想…", false);
            try
            {
                var answer = await _dialogue.AskAsync(message, operation.Token, _preferences.Name);
                if (operation != _operation || _closed) return;
                local = local with { Title = _preferences.Name, Body = answer };
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidDataException
                or JsonException or HttpRequestException or ArgumentException)
            {
                if (operation != _operation || _closed) return;
                Feedback.Text = "本机 AI 暂时没有回应，已切换到简短回应。";
                local = local with { Title = "离线回应" };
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
        if (_closed || current != _turnId) return;
        ShowReply(local.Title, local.Body);
        Pose(local.Face, local.Motion);
        if (_preferences.ReadAloud && !Frozen && !isPat) ReadAnswer();
    }

    private async Task ApplyCommandAsync(SpokenAction action, int current)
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
        if (!_closed && current == _turnId && !_safety && _operation == null) ShowReply("陪伴设置", response);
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
        Interrupt();
        _schedule.Focus(TimeSpan.FromMinutes(25));
        UpdateControlStatus();
    }

    private void Later_Click(object sender, RoutedEventArgs e)
    {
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
            if (_dismissAt > 0 && Environment.TickCount64 >= _dismissAt)
            {
                _dismissAt = 0;
                UpdateControlStatus();
            }
            var busy = _safety || _operation != null || _prompt != null || !IsEnabled ||
                Message.Text.Length > 0 || Environment.TickCount64 - _lastAction < 10000;
            var focused = _schedule.FocusRemaining != null;
            var moment = await _schedule.TickAsync(_controls.State, busy, _preferences.Interval);
            if (_closed) return;
            if (focused && _schedule.FocusRemaining == null) UpdateControlStatus();
            if (moment == null || Frozen || busy) return;
            Pose(moment.Face, moment.Motion);
            _dismissAt = Environment.TickCount64 + 14000;
            if (moment.Message != null)
            {
                ControlStatusText.Text = moment.Message;
                Later.Visibility = Visibility.Visible;
                _petProbe?.ShowNote(moment.Message);
            }
        }
        finally { _ticking = false; }
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        Interrupt();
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
        _frames.Stop();
        _dialogue?.Dispose();
        _speaker?.Dispose();
    }
}
