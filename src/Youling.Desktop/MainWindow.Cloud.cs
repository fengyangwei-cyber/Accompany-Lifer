using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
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
        if (_preferences.ReadAloud)
            VoiceLeadCache.WarmInBackground(NeuralVoiceCatalog.Resolve(_preferences.Voice));
        Feedback.Text = CloudReady ? "已选择 DeepSeek，发送新消息时会连接云端。" : "云端未启用，请检查密钥和 AI 对话设置。";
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
        if (!_cloud.AllowMemory || Environment.GetEnvironmentVariable("YOULING_VERIFY") == "1") return identity;
        var path = Path.Combine(CloudPreferences.DirectoryPath, "memories.db");
        if (!File.Exists(path)) return identity;
        try
        {
            var service = new CompanionMemoryService(new SqliteMemoryStore(path));
            var records = await service.ListForUserAsync(MemoryJournalWindow.LocalPetId, token);
            var matches = MemoryPromptSelector.Select(records, message, now: DateTimeOffset.UtcNow);
            return string.Join(" / ", matches.Prepend(identity).Where(s => !string.IsNullOrWhiteSpace(s)));
        }
        catch (Exception e) when (e is IOException or Microsoft.Data.Sqlite.SqliteException or UnauthorizedAccessException)
        { return null; }
    }

    private async Task RememberInteractionAsync(string message, CancellationToken token)
    {
        if (!CloudReady || !_cloud.AllowMemory || Environment.GetEnvironmentVariable("YOULING_VERIFY") == "1")
            return;
        try
        {
            var path = Path.Combine(CloudPreferences.DirectoryPath, "memories.db");
            var service = new CompanionMemoryService(new SqliteMemoryStore(path));
            await service.InitializeAsync(token);
            await service.RememberInteractionAsync(MemoryJournalWindow.LocalPetId, message,
                DateTimeOffset.UtcNow, token);
        }
        catch (Exception e) when (e is IOException or Microsoft.Data.Sqlite.SqliteException
            or UnauthorizedAccessException or OperationCanceledException) { }
    }

    private void Scene_Click(object sender, RoutedEventArgs e)
    {
        if (_watch != null) { StopScene(); return; }
        if (WpfMessageBox.Show(this, "本次运行中，每隔约 6 秒在本机检查前台应用、窗口标题提示和操作节奏。不会截图或发送到云端。按 Esc 或再次点击可关闭。", "开启跨应用陪伴？",
            MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        if (_paused || _quiet || _closed) return;
        _watch = new();
        _nextSample = 0;
        SceneButton.Content = "关闭感知";
        _sceneText = "本机识别中";
        PollScene();
    }

    private void StopScene()
    {
        var session = _watch;
        _watch = null;
        session?.Cancel();
        session?.Dispose();
        _preview?.Cancel();
        _confirmation?.Close();
        _sceneBusy = false;
        _scene = SceneKind.Unknown;
        _sceneText = "";
        SceneButton.Content = "跨应用陪伴";
        UpdateLiveStatus();
    }

    private async void PollScene()
    {
        if (_watch is not { } watch || _polling || _preview != null || Environment.TickCount64 < _nextSample) return;
        _polling = true;
        _nextSample = Environment.TickCount64 + 6000;
        try
        {
            var sample = await SceneClient.ReadAsync(false, watch.Token);
            if (watch != _watch || _closed) return;
            var previous = _scene;
            _scene = sample.Scene;
            _sceneBusy = sample.Blocked || sample.Busy || _scene == SceneKind.WatchingVideo;
            _sceneText = sample.Blocked ? "本机 · 已避让" : _scene switch
            {
                SceneKind.WritingDocument => "写作 · 安静陪伴",
                SceneKind.Programming => "编程 · 专注陪伴",
                SceneKind.SolvingAlgorithm => "解题 · 等待提问",
                SceneKind.WatchingVideo => "观影 · 不插话",
                SceneKind.CasualConversation => "交流 · 轻声陪伴",
                SceneKind.FocusedWork => "工作 · 专注陪伴",
                _ => "本机 · 观察中"
            };
            if (previous != _scene && !Frozen && _operation == null && _prompt == null && _live == null)
            {
                if (_scene is SceneKind.WritingDocument or SceneKind.Programming or SceneKind.SolvingAlgorithm
                    or SceneKind.WatchingVideo or SceneKind.FocusedWork)
                    Pose(Youling.Application.Expressions.PetExpression.Focused, Youling.Application.Expressions.PetMotionCue.Settle);
                else ShowMode();
            }
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or InvalidDataException
            or UnauthorizedAccessException or JsonException)
        {
            if (watch == _watch) { _sceneBusy = true; _sceneText = "感知暂不可用"; }
        }
        finally { _polling = false; UpdateLiveStatus(); }
    }

    private async void Look_Click(object sender, RoutedEventArgs e)
    {
        if (!CloudReady || _paused || _dialogue == null || _preview != null) return;
        StopLive();
        StopScene();
        Interrupt();
        using var source = new CancellationTokenSource();
        _preview = source;
        byte[]? jpeg = null;
        try
        {
            for (var i = 3; i > 0; i--)
            {
                Feedback.Text = $"请切换到目标窗口，{i} 秒后截取单帧，预览确认后才发送。Esc 取消。";
                await Task.Delay(1000, source.Token);
            }
            var sample = await SceneClient.ReadAsync(true, source.Token);
            jpeg = sample.Preview;
            source.Token.ThrowIfCancellationRequested();
            if (jpeg == null) { Feedback.Text = "窗口受保护、尺寸过大或无法读取，未上传。"; return; }
            var preview = new BitmapImage();
            using (var input = new MemoryStream(jpeg))
            {
                preview.BeginInit();
                preview.CacheOption = BitmapCacheOption.OnLoad;
                preview.StreamSource = input;
                preview.EndInit();
                preview.Freeze();
            }
            var confirm = new Window { Title = "确认发送这一张窗口图给 DeepSeek", Width = 740, Height = 575,
                Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            _confirmation = confirm;
            var root = new DockPanel { Margin = new Thickness(20) };
            var bar = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
            var send = new WpfButton { Content = "发送给 DeepSeek", Margin = new Thickness(8, 0, 0, 0) };
            var cancel = new WpfButton { Content = "取消", IsCancel = true };
            var inputBox = new System.Windows.Controls.TextBox { Text = "请说明这个窗口的内容和我可以关注的地方。", MaxLength = 450, Padding = new Thickness(6) };
            DockPanel.SetDock(bar, Dock.Bottom);
            DockPanel.SetDock(send, Dock.Right);
            DockPanel.SetDock(cancel, Dock.Right);
            bar.Children.Add(send);
            bar.Children.Add(cancel);
            bar.Children.Add(inputBox);
            root.Children.Add(bar);
            root.Children.Add(new System.Windows.Controls.Image { Source = preview });
            send.Click += (_, _) => confirm.DialogResult = true;
            confirm.Content = root;
            Activate();
            if (confirm.ShowDialog() != true) { Feedback.Text = "已取消，未发送图片。"; return; }
            _confirmation = null;
            source.Token.ThrowIfCancellationRequested();
            _operation = source;
            UpdateActions();
            ShowReply("单帧理解", "正在分析你确认的画面…", false);
            source.CancelAfter(TimeSpan.FromSeconds(45));
            var answer = await _dialogue.AskAsync(inputBox.Text, source.Token, _preferences.Name, jpeg: Convert.ToBase64String(jpeg));
            if (!source.IsCancellationRequested) ShowReply(_preferences.Name, answer);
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
            _preview = null;
            if (_operation == source) _operation = null;
            if (!_closed) UpdateActions();
        }
    }
}
