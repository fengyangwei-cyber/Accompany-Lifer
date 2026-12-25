using System.IO;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Youling.Desktop.Integration;

internal sealed record VrmRenderState(string Emotion, string Motion, bool Speaking, string Effect);

internal sealed class VrmWebViewHost : IDisposable
{
    private readonly WebView2 _view;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource<bool>? _load;
    public string? LastError { get; private set; }
    private bool _disposed;

    public event Action<int, int>? DragRequested;
    public event Action? PatRequested;
    public event Action<int, int>? MenuRequested;

    private VrmWebViewHost(WebView2 view) => _view = view;

    public static async Task<VrmWebViewHost> CreateAsync(WebView2 view)
    {
        var webRoot = Path.Combine(AppContext.BaseDirectory, "Assets", "vrm");
        if (!File.Exists(Path.Combine(webRoot, "viewer.html")))
            throw new FileNotFoundException("VRM 渲染页面缺失。", Path.Combine(webRoot, "viewer.html"));
        Directory.CreateDirectory(VrmModelStore.ModelsDirectory);
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Youling", "WebView2");
        Directory.CreateDirectory(data);
        var environment = await CoreWebView2Environment.CreateAsync(null, data);
        await view.EnsureCoreWebView2Async(environment);
        view.DefaultBackgroundColor = System.Drawing.Color.Transparent;
        view.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
        view.CoreWebView2.Settings.AreDevToolsEnabled = false;
        view.CoreWebView2.Settings.IsStatusBarEnabled = false;
        view.CoreWebView2.SetVirtualHostNameToFolderMapping("youling.vrm", webRoot,
            CoreWebView2HostResourceAccessKind.Allow);
        view.CoreWebView2.SetVirtualHostNameToFolderMapping("youling.models", VrmModelStore.ModelsDirectory,
            CoreWebView2HostResourceAccessKind.Allow);
        var host = new VrmWebViewHost(view);
        view.CoreWebView2.WebMessageReceived += host.OnMessage;
        view.Source = new Uri("https://youling.vrm/viewer.html");
        await host._ready.Task.WaitAsync(TimeSpan.FromSeconds(15));
        return host;
    }

    public async Task<bool> LoadModelAsync(string storedFile, CancellationToken token)
    {
        _load = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var url = "https://youling.models/" + Uri.EscapeDataString(storedFile);
        await _view.ExecuteScriptAsync($"window.youlingVrm.load({JsonSerializer.Serialize(url)})");
        return await _load.Task.WaitAsync(TimeSpan.FromSeconds(20), token);
    }

    public Task SetStateAsync(VrmRenderState state)
    {
        var json = JsonSerializer.Serialize(new
        {
            emotion = state.Emotion, motion = state.Motion, speaking = state.Speaking, effect = state.Effect
        });
        return _view.ExecuteScriptAsync($"window.youlingVrm.setState({json})");
    }

    public Task ExecuteAsync(string script) => _view.ExecuteScriptAsync(script);

    public async Task<byte[]> CapturePngAsync()
    {
        var result = await _view.ExecuteScriptAsync("window.youlingVrm.capture()");
        var dataUrl = JsonSerializer.Deserialize<string>(result) ?? "";
        const string prefix = "data:image/png;base64,";
        if (!dataUrl.StartsWith(prefix, StringComparison.Ordinal)) throw new InvalidDataException("没有取得模型预览。");
        return Convert.FromBase64String(dataUrl[prefix.Length..]);
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var document = JsonDocument.Parse(e.WebMessageAsJson);
            var root = document.RootElement;
            var type = root.TryGetProperty("type", out var kind) ? kind.GetString() : null;
            switch (type)
            {
                case "ready": _ready.TrySetResult(); break;
                case "loaded":
                    LastError = root.TryGetProperty("error", out var error) ? error.GetString() : null;
                    _load?.TrySetResult(root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True);
                    break;
                case "drag":
                    DragRequested?.Invoke(Number(root, "dx"), Number(root, "dy"));
                    break;
                case "pat": PatRequested?.Invoke(); break;
                case "menu": MenuRequested?.Invoke(Number(root, "x"), Number(root, "y")); break;
            }
        }
        catch (JsonException) { }
    }

    private static int Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : 0;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_view.CoreWebView2 != null)
        {
            _view.CoreWebView2.WebMessageReceived -= OnMessage;
            _view.Dispose();
        }
    }
}
