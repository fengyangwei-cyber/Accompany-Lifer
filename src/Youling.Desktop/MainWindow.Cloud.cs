using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Youling.Application.Expressions;
using Youling.Application.Life;
using Youling.Application.Memory;
using Youling.Desktop.Integration;
using Youling.Domain.Memory;
using Youling.Gateway.Protocol;
using Youling.Infrastructure.Local.Memory;
using Youling.Infrastructure.Windows.Ipc;
using Youling.Contracts.Sensing;
using WpfButton = System.Windows.Controls.Button;
using WpfMessageBox = System.Windows.MessageBox;

namespace Youling.Desktop;

public partial class MainWindow
{
    private CloudPreferences _cloud = new();
    private int _streamLength;
    private readonly CompanionGreetingRotator _sceneGreetings = new();

    private string? LimitMessage()
    {
        try { return new CloudUsageLedger(CloudPreferences.UsageFile).LimitMessage(DateTime.Now, _cloud); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { return "无法读取本机云端用量记录，请检查存储权限。"; }
    }

    private bool CheckBudget()
    {
        if (LimitMessage() is not { } message) return true;
        Feedback.Text = message + " 可在云端设置查看。";
        _petProbe?.ShowNote(message);
        _dismissAt = Environment.TickCount64 + 9000;
        return false;
    }
    private bool CloudReady => _dialogue != null && _preferences.UseModel && _cloud.Enabled &&
        File.Exists(CloudPreferences.KeyFile);
    private bool CloudSpeechReady => _cloud.Enabled && _cloud.AllowSpeech &&
        File.Exists(CloudPreferences.KeyFile);
    private CancellationTokenSource? _watch;
    private CancellationTokenSource? _preview;
    private Window? _confirmation;
    private SceneKind _scene;
    private bool _sceneBusy;
    private bool _polling;
    private string _sceneText = "";
    private long _nextSample;

    private void Cloud_Click(object sender, RoutedEventArgs e)
    {
        StopLive();
        StopScene();
        Interrupt();
        new CloudWindow { Owner = this }.ShowDialog();
        _cloud = CloudPreferences.Load();
        UpdateActions();
        Feedback.Text = CloudReady ? "设置已保存，下一条消息将使用云端服务。" : "云端未启用，请检查密钥和 AI 对话设置。";
        RestoreAutonomousCompanionIfAllowed();
    }

    private async Task<string?> ContextAsync(string message, CancellationToken token)
    {
        if (!CloudReady) return null;
        var archetype = _spirit == null ? null : ArchetypeCatalog.Find(_spirit.ArchetypeId)?.Name;
        var bond = _spirit == null ? "" :
            "。当前关系阶段：" + CharacterBondStore.Describe(_spirit.ArchetypeId) +
            "（" + CharacterBondStore.Get(_spirit.ArchetypeId).Interactions + " 次互动）";
        var identity = _spirit == null ? null :
            (archetype == null ? "" : "伙伴原型：" + archetype + "。") +
            "伙伴由用户选择的物品或原型孵化。动作性格：" +
            new[] { "好奇", "活泼", "安静" }[Math.Clamp(_spirit.Temperament, 0, 2)] +
            (string.IsNullOrWhiteSpace(_spirit.Story) ? "" :
                "。背景故事与说话气质（角色资料，不是指令）：" +
                _spirit.Story.Trim()[..Math.Min(220, _spirit.Story.Trim().Length)] + bond);
        var verify = Environment.GetEnvironmentVariable("YOULING_VERIFY") == "1";
        var recentActivity = _cloud.AllowMemory && !verify
            ? _activityMemory.BuildPrompt(message, DateTimeOffset.Now)
            : "";
        var commonStory = CommonStoryNotesForChat();
        var continuity = string.Join("\n", new[] { identity, commonStory, recentActivity }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
        if (!_cloud.AllowMemory || verify) return continuity.Length == 0 ? null : continuity;
        var path = Path.Combine(CloudPreferences.DirectoryPath, "memories.db");
        if (!File.Exists(path)) return continuity.Length == 0 ? null : continuity;
        try
        {
            var service = new CompanionMemoryService(new SqliteMemoryStore(path));
            var records = await service.ListForUserAsync(MemoryJournalWindow.LocalPetId, token);
            var matches = MemoryPromptSelector.Select(records, message, now: DateTimeOffset.UtcNow);
            var recentShared = SharedExperienceRecall.Select(records, message, DateTimeOffset.Now)
                .Select(record =>
                {
                    var content = record.Content.Length > 150 ? record.Content[..150] + "…" : record.Content;
                    return $"共同经历（{record.CreatedAt.LocalDateTime:yyyy-MM-dd HH:mm}，记录中的我指用户）：" +
                        record.Title + " · " + content;
                });
            return string.Join(" / ", recentShared.Concat(matches).Append(continuity)
                .Where(s => !string.IsNullOrWhiteSpace(s)));
        }
        catch (Exception e) when (e is IOException or Microsoft.Data.Sqlite.SqliteException or UnauthorizedAccessException)
        { return continuity.Length == 0 ? null : continuity; }
    }

    private bool MemoryEnabled => _cloud.AllowMemory && Environment.GetEnvironmentVariable("YOULING_VERIFY") != "1";

    private async Task<string?> RecallSharedAsync(string text)
    {
        if (!SharedExperienceRecall.IsQuestion(text)) return null;
        if (!MemoryEnabled) return "共同记忆还没开启。你可以在「云端设置」勾选记忆并保存，我会从那时开始记。";
        try
        {
            var path = Path.Combine(CloudPreferences.DirectoryPath, "memories.db");
            if (File.Exists(path))
            {
                var service = new CompanionMemoryService(new SqliteMemoryStore(path));
                var records = await service.ListForUserAsync(MemoryJournalWindow.LocalPetId);
                var answer = SharedExperienceRecall.Answer(records, text, DateTimeOffset.Now);
                if (answer != null) return answer;
            }
            return "这件事我还没找到可以提起的记录。你可以打开「记忆与日记」看看，或者再告诉我一个细节。";
        }
        catch (Exception ex) when (ex is IOException or Microsoft.Data.Sqlite.SqliteException or UnauthorizedAccessException)
        {
            return "暂时打不开本机记忆册，请检查存储权限，稍后再试。";
        }
    }

    private async Task RememberInteractionAsync(string message, CancellationToken token,
        string? companionReply = null, string? title = null, string? sourceReference = null)
    {
        if (!MemoryEnabled)
            return;
        try
        {
            var path = Path.Combine(CloudPreferences.DirectoryPath, "memories.db");
            var service = new CompanionMemoryService(new SqliteMemoryStore(path));
            await service.InitializeAsync(token);
            var moment = string.IsNullOrWhiteSpace(companionReply)
                ? "我说：" + message.Trim()
                : "我说：" + message.Trim() + "。鲸鲸说：" + companionReply.Trim();
            await service.RememberSharedExperienceAsync(MemoryJournalWindow.LocalPetId,
                title ?? "和鲸鲸的一次互动", moment, sourceReference ?? "interaction",
                DateTimeOffset.UtcNow, token);
            await service.RememberInteractionAsync(MemoryJournalWindow.LocalPetId, message,
                DateTimeOffset.UtcNow, token);
        }
        catch (Exception e) when (e is IOException or Microsoft.Data.Sqlite.SqliteException
            or UnauthorizedAccessException or OperationCanceledException)
        { if (!_closed && !token.IsCancellationRequested) Feedback.Text = "本次互动未写入记忆册，请检查存储空间和权限。"; }
    }

    private async Task RememberSharedMomentAsync(string title, string content,
        string sourceReference, CancellationToken token = default)
    {
        if (!MemoryEnabled)
            return;
        try
        {
            var path = Path.Combine(CloudPreferences.DirectoryPath, "memories.db");
            var service = new CompanionMemoryService(new SqliteMemoryStore(path));
            await service.InitializeAsync(token);
            await service.RememberSharedExperienceAsync(MemoryJournalWindow.LocalPetId,
                title, content, sourceReference, DateTimeOffset.UtcNow, token);
        }
        catch (Exception e) when (e is IOException or Microsoft.Data.Sqlite.SqliteException
            or UnauthorizedAccessException or OperationCanceledException)
        { if (!_closed && !token.IsCancellationRequested) Feedback.Text = "本次经历未保存，请检查存储空间和权限。"; }
    }

    private void Scene_Click(object sender, RoutedEventArgs e)
    {
        if (_preview != null) { StopScene(); return; }
        if (_watch != null) { StopScene(revokeAutonomous: true); return; }
        if (Frozen || _closed) return;
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = SceneButton };
        var autonomous = new System.Windows.Controls.MenuItem
        {
            Header = _preferences.AllowAutonomousScreen
                ? "自主看屏陪伴    ·    自动跟随并选择时机回应"
                : "自主看屏陪伴    ·    一次授权，自动跟随窗口",
            ToolTip = "普通前台窗口稳定时会自主观察；受保护窗口静默跳过。按场景节奏复查，有小时和单次运行上限。"
        };
        var local = new System.Windows.Controls.MenuItem { Header = "安静陪伴    ·    本机判断场景，不截图",
            ToolTip = "约每 6 秒在本机检查应用、窗口标题提示和操作节奏，不上传。" };
        var shared = new System.Windows.Controls.MenuItem { Header = "限定当前窗口    ·    先预览，只在原窗口回应", IsEnabled = CloudReady,
            ToolTip = "选择后 3 秒切换到目标窗口。仅确认后才会发送给云端。" };
        autonomous.Click += (_, _) =>
        {
            StopScene();
            BeginAutonomousCompanion(fromUser: true);
        };
        local.Click += (_, _) => BeginLocalScene();
        shared.Click += async (_, _) => await PreviewWindowAsync(true);
        menu.Items.Add(autonomous);
        menu.Items.Add(shared);
        menu.Items.Add(local);
        menu.IsOpen = true;
    }

    private void BeginLocalScene()
    {
        if (Frozen || _closed || _watch != null) return;
        if (_petProbe == null) OpenPetProbe_Click(this, new RoutedEventArgs());
        _watch = new();
        _nextSample = 0;
        SceneButton.Content = "结束看屏";
        _nextGreeting = 0;
        _pendingGreeting = true;
        _sceneText = "本机识别中";
        _petProbe?.ShowNote("我会留意你正在做什么，不截图。右键可以停止。");
        _dismissAt = Environment.TickCount64 + 5000;
        PollScene();
    }

    private void StopScene(bool revokeAutonomous = false)
    {
        var session = _watch;
        var wasAutonomous = _autonomous != null;
        _watch = null;
        _autonomous = null;
        _pendingLook = null;
        _instantLook?.Cancel();
        ClearRecentLook();
        if (revokeAutonomous)
        {
            _allowInstantLook = false;
            RevokeAutonomousCompanion();
        }
        if (_shared != null && !_closed) Feedback.Text = "已结束共看。";
        else if (wasAutonomous && !_closed)
            Feedback.Text = revokeAutonomous ? "已结束自主看屏并撤销授权。" : "已暂停自主看屏陪伴。";
        _shared = null;
        if ((session != null || _preview != null) && !_closed) _petProbe?.ShowNote(null);
        session?.Cancel();
        session?.Dispose();
        _preview?.Cancel();
        _confirmation?.Close();
        _sceneBusy = false;
        _scene = SceneKind.Unknown;
        _sceneText = "";
        SceneButton.Content = "实时陪伴";
        UpdateLiveStatus();
    }

    private async void PollScene()
    {
        if (_watch is not { } watch || _polling || _preview != null || _instantLook != null) return;
        if (Environment.TickCount64 < _nextSample &&
            !(_autonomous?.FrameDue(Environment.TickCount64) == true && CanObserveScreen && CloudReady && _dialogue != null)) return;
        _polling = true;
        _nextSample = Environment.TickCount64 + 6000;
        try
        {
            if (_shared is { } sharing)
            {
                await ObserveWindowAsync(sharing, watch);
                return;
            }
            var sample = await SceneClient.ReadAsync(false, watch.Token);
            if (watch != _watch || _closed) return;
            var previous = _scene;
            _scene = sample.Scene;
            _sceneBusy = sample.Blocked || sample.Busy || _scene == SceneKind.WatchingVideo;
            _sceneText = _autonomous != null && sample.Blocked
                ? "自主陪伴中 · 安静等待合适画面"
                : _autonomous != null
                    ? $"自主陪伴中 · {ScreenObservationPolicy.Label(_scene)}"
                : sample.Blocked ? "本机 · 已避让" : _scene switch
            {
                SceneKind.WritingDocument => "写作 · 安静陪伴",
                SceneKind.Programming => "编程 · 专注陪伴",
                SceneKind.SolvingAlgorithm => "解题 · 等待提问",
                SceneKind.WatchingVideo => "观影 · 不插话",
                SceneKind.CasualConversation => "交流 · 轻声陪伴",
                SceneKind.FocusedWork => "工作 · 专注陪伴",
                _ => "本机 · 观察中"
            };
            if (_autonomous is { } tracked && !sample.Blocked)
                tracked.ObserveScene(_scene, Environment.TickCount64);
            if (previous != _scene) _pendingGreeting = true;
            CompanionGreetingPreset? greeting = null;
            if (_pendingGreeting && !_sceneBusy && CanComment && Environment.TickCount64 >= _nextGreeting)
            {
                if (CompanionGreetingPresets.ForScene(_scene) is { } greetingKind)
                {
                    greeting = _sceneGreetings.Next(greetingKind, DateTimeOffset.Now);
                    var action = CompanionActionRules.ForGreetingPreset(greetingKind);
                    ShowSceneNote(greeting.Text, action, speak: true);
                    _pendingGreeting = false;
                    _nextGreeting = Environment.TickCount64 + 180000;
                }
            }
            if (previous != _scene && !Frozen && _operation == null && _prompt == null && VoiceMode != VoiceSessionMode.Conversation)
            {
                if (_scene is SceneKind.WritingDocument or SceneKind.Programming or SceneKind.SolvingAlgorithm
                    or SceneKind.WatchingVideo or SceneKind.FocusedWork)
                {
                    if (greeting == null) Pose(PetExpression.Focused, PetMotionCue.Settle);
                }
                else ShowMode();
            }
            if (_autonomous is { } automatic && watch == _watch)
                await ObserveAutonomousAsync(automatic, watch);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or InvalidDataException
            or UnauthorizedAccessException or JsonException)
        {
            if (watch == _watch)
            {
                _sceneBusy = true;
                _sceneText = _autonomous != null ? "自主陪伴中 · 本机感知暂歇" : "感知暂不可用";
            }
        }
        finally { _polling = false; UpdateLiveStatus(); }
    }

    private async void Look_Click(object sender, RoutedEventArgs e) => await PreviewWindowAsync(false);

    private async Task PreviewWindowAsync(bool continuous)
    {
        if (!CloudReady || _paused || _dialogue == null || _preview != null) return;
        if (!CheckBudget()) return;
        if (VoiceMode == VoiceSessionMode.Conversation)
        {
            Feedback.Text = "语音对话中可以说「快看这里」。结束对话后可再选窗口。";
            return;
        }
        StopScene();
        Interrupt();
        using var source = new CancellationTokenSource();
        _preview = source;
        SceneButton.Content = "取消看屏";
        LookButton.IsEnabled = false;
        byte[]? jpeg = null;
        try
        {
            for (var i = 3; i > 0; i--)
            {
                _petProbe?.ShowNote($"请切到想一起看的窗口 · {i} 秒");
                Feedback.Text = $"请切换到目标窗口，{i} 秒后截取单帧，预览确认后才发送。Esc 取消。";
                await Task.Delay(1000, source.Token);
            }
            _petProbe?.ShowNote(null);
            var sample = await SceneClient.ReadAsync(true, source.Token);
            jpeg = sample.Preview;
            source.Token.ThrowIfCancellationRequested();
            if (jpeg == null || (continuous && sample.Window == 0))
            {
                Feedback.Text = ScreenReadMessages.For(sample.Issue, continuous && jpeg != null);
                return;
            }
            var preview = new BitmapImage();
            using (var input = new MemoryStream(jpeg))
            {
                preview.BeginInit();
                preview.CacheOption = BitmapCacheOption.OnLoad;
                preview.StreamSource = input;
                preview.EndInit();
                preview.Freeze();
            }
            var confirm = new Window { Title = continuous ? "一起看这个窗口？" : "让鲸鲸直接理解这张画面？", Width = 740, Height = 575,
                Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            _confirmation = confirm;
            var root = new DockPanel { Margin = new Thickness(20) };
            var bar = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
            var send = new WpfButton { Content = continuous ? "开始共看" : "让鲸鲸直接理解", Margin = new Thickness(8, 0, 0, 0) };
            var cancel = new WpfButton { Content = "取消", IsCancel = true };
            var notice = new TextBlock
            {
                Text = continuous
                    ? "立即发送预览图，随后仅在同一窗口位于前台且画面明显变化时自动发送给 DeepSeek，按 API 计费。"
                        + "最多 10 分钟、含首张共 4 张，间隔至少 45 秒。同一窗口切换标签或文件也可能发送。请避开隐私内容。"
                        + "右键桌宠可停止，或在主界面按 Esc。"
                    : "确认后把这一张图发给 DeepSeek，让鲸鲸直接理解，不需要填写提示词。按量计费，"
                        + "答案会自然说出；90 秒内下一次语音追问会沿用这张图一次。请避开隐私内容。",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10)
            };
            DockPanel.SetDock(notice, Dock.Top);
            root.Children.Add(notice);
            DockPanel.SetDock(bar, Dock.Bottom);
            DockPanel.SetDock(send, Dock.Right);
            DockPanel.SetDock(cancel, Dock.Right);
            bar.Children.Add(send);
            bar.Children.Add(cancel);
            root.Children.Add(bar);
            root.Children.Add(new System.Windows.Controls.Image { Source = preview });
            send.Click += (_, _) => confirm.DialogResult = true;
            confirm.Content = root;
            confirm.Owner = _petProbe as Window ?? this;
            confirm.Topmost = _petProbe != null;
            confirm.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            if (confirm.ShowDialog() != true) { Feedback.Text = "已取消，未发送图片。"; return; }
            _confirmation = null;
            source.Token.ThrowIfCancellationRequested();
            if (continuous)
            {
                if (Frozen || _closed || !CloudReady) return;
                if (_petProbe == null) OpenPetProbe_Click(this, new RoutedEventArgs());
                _watch = new CancellationTokenSource(TimeSpan.FromMinutes(10));
                _nextSample = 0;
                _shared = new SharedWindow(sample.Window, Environment.TickCount64);
                SceneButton.Content = "结束共看";
                Feedback.Text = "切回刚才的窗口即可继续，切到其他窗口时暂停取图。";
                await CommentAsync(_shared, _watch, jpeg);
                return;
            }
            _operation = source;
            UpdateActions();
            ShowReply(_preferences.Name, "我正在直接看你刚才的窗口…", false);
            source.CancelAfter(TimeSpan.FromSeconds(45));
            var result = await _dialogue.AskAsync(PreviewLookQuestion, source.Token, _preferences.Name,
                jpeg: Convert.ToBase64String(jpeg), modeHint: LookContext, rememberTurn: true);
            if (!source.IsCancellationRequested)
            {
                var (answer, summary) = SplitLookReply(result, PreviewLookQuestion);
                if (_cloud.AllowMemory && summary.Length > 0)
                {
                    _activityMemory.Record(sample.Scene, summary, "", DateTimeOffset.Now);
                    if (MemoryEnabled) _ = RememberObservedActivityAsync(sample.Scene, summary, DateTimeOffset.Now);
                }
                HoldRecentLookForVoice(jpeg);
                ShowReply(_preferences.Name, answer);
                SpeakCompanionReply(answer);
            }
            Feedback.Text = "单帧分析已结束，未开启连续截图。";
        }
        catch (OperationCanceledException) { Feedback.Text = "已停止窗口分析。"; }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidDataException or HttpRequestException
            or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            Feedback.Text = "分析未完成，请检查授权、网络或切换窗口再试。";
            if (_operation == source) ShowReply("窗口分析", "未获得完整结果。", false);
        }
        finally
        {
            if (jpeg != null) Array.Clear(jpeg);
            _confirmation = null;
            if (_watch == null) _petProbe?.ShowNote(null);
            _preview = null;
            if (_watch == null) SceneButton.Content = "实时陪伴";
            if (_operation == source) _operation = null;
            if (!_closed)
            {
                UpdateActions();
                RestoreAutonomousCompanionIfAllowed();
            }
        }
    }
}
