using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Youling.Contracts.CommonStories;

namespace Youling.Desktop.Integration;

internal sealed record CommonGameBrowserOptions(Uri DebugEndpoint, string AllowedOrigin)
{
    public static CommonGameBrowserOptions? FromEnvironment()
    {
        var endpointText = Environment.GetEnvironmentVariable("YOULING_COMMON_GAME_CDP");
        var gameText = Environment.GetEnvironmentVariable("YOULING_COMMON_GAME_URL");
        if (string.IsNullOrWhiteSpace(endpointText) || string.IsNullOrWhiteSpace(gameText)) return null;
        if (!Uri.TryCreate(endpointText, UriKind.Absolute, out var endpoint) ||
            !Uri.TryCreate(gameText, UriKind.Absolute, out var game) ||
            endpoint.Scheme != "http" || !IsLoopback(endpoint.Host) ||
            game.Scheme is not ("http" or "https") || !IsLoopback(game.Host))
            return null;
        return new(endpoint, game.GetLeftPart(UriPartial.Authority));
    }

    private static bool IsLoopback(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
        System.Net.IPAddress.TryParse(host, out var address) && System.Net.IPAddress.IsLoopback(address);
}

/// <summary>
/// 通过浏览器调试协议读取桌宠自己启动的游戏页。它只读取玩家眼前已经呈现的可见文字与选项，
/// 不读取隐藏 Vue 状态、剧本未来节点或 localStorage；点击也限定为当前唯一匹配的文字选项。
/// </summary>
internal sealed class CommonGameBrowser : IAsyncDisposable
{
    private readonly HttpClient _http;
    private readonly CommonGameBrowserOptions _options;
    private ClientWebSocket? _socket;
    private int _nextId;

    public CommonGameBrowser(CommonGameBrowserOptions options, HttpMessageHandler? handler = null)
    {
        _options = options;
        var endpoint = new Uri(options.DebugEndpoint.GetLeftPart(UriPartial.Authority) + "/");
        _http = new HttpClient(handler ?? new HttpClientHandler { UseProxy = false })
        {
            BaseAddress = endpoint,
            Timeout = TimeSpan.FromSeconds(4)
        };
    }

    // 轮询、主动询问和确认点击共用一个 CDP 连接，每次只允许一组请求与响应。
    private readonly SemaphoreSlim _io = new(1, 1);

    public async Task<CommonStorySnapshot?> ReadAsync(CancellationToken token)
    {
        await _io.WaitAsync(token);
        try { return await ReadCoreAsync(token); }
        finally { _io.Release(); }
    }

    private async Task<CommonStorySnapshot?> ReadCoreAsync(CancellationToken token)
    {
        if (!await EnsureSocketAsync(token)) return null;
        var result = await EvaluateAsync(ProjectionScript, token);
        return result.ValueKind == JsonValueKind.Null
            ? null
            : CommonGamePageProjection.Parse(result.GetRawText());
    }

    /// <summary>
    /// 只点击当前界面中文字完全一致且唯一的选项。文字变了、重复了或选项已消失时拒绝。
    /// </summary>
    public async Task<bool> SelectAsync(CommonStorySnapshot snapshot, string choiceId, CancellationToken token)
    {
        await _io.WaitAsync(token);
        try { return await SelectCoreAsync(snapshot, choiceId, token); }
        finally { _io.Release(); }
    }

    private async Task<bool> SelectCoreAsync(CommonStorySnapshot snapshot, string choiceId, CancellationToken token)
    {
        var choice = snapshot.Choices.FirstOrDefault(item => item.Id == choiceId);
        if (choice == null || string.IsNullOrWhiteSpace(choice.Text) || !await EnsureSocketAsync(token)) return false;
        var expected = JsonSerializer.Serialize(new
        {
            route = snapshot.Route,
            chapter = snapshot.Chapter,
            prompt = snapshot.Prompt,
            labels = snapshot.Choices.Select(item => item.Text).ToArray(),
            choice = choice.Text
        });
        var script = $$"""
            (() => {
              const clean = value => (value ?? '').replace(/\s+/g, ' ').trim();
              const expected = {{expected}};
              const player = document.querySelector('.scene-player');
              if (!player || player.dataset.readingPaused === 'true' || document.querySelector('[aria-modal="true"]')) return false;
              const buttons = Array.from(document.querySelectorAll('.choice-option'));
              const labels = buttons.map(button =>
                clean(button.querySelector('.choice-option__text')?.innerText));
              const route = location.pathname;
              const chapter = clean(player?.querySelector('.scene-player__title')?.innerText);
              const prompt = clean(player?.querySelector('.choice-list__prompt')?.innerText);
              if (route !== expected.route || chapter !== expected.chapter || prompt !== expected.prompt ||
                  labels.length !== expected.labels.length ||
                  labels.some((label, index) => label !== clean(expected.labels[index]))) return false;
              const index = expected.labels.findIndex(label => clean(label) === clean(expected.choice));
              if (index < 0 || labels[index] !== clean(expected.choice) || buttons[index].disabled ||
                  !buttons[index].getClientRects().length || labels.filter(label => label === labels[index]).length !== 1) return false;
              buttons[index].click();
              return true;
            })()
            """;
        var result = await EvaluateAsync(script, token);
        return result.ValueKind == JsonValueKind.True;
    }

    private async Task<JsonElement> EvaluateAsync(string expression, CancellationToken token)
    {
        if (_socket is not { State: WebSocketState.Open } socket) throw new IOException("游戏页面连接已关闭。");
        // 同一标签页可能已经跳往其他站点。每次读取、点击都在页面内再次核对来源。
        expression = $"location.origin === {JsonSerializer.Serialize(_options.AllowedOrigin)} ? ({expression}) : null";
        var id = Interlocked.Increment(ref _nextId);
        var request = JsonSerializer.SerializeToUtf8Bytes(new
        {
            id,
            method = "Runtime.evaluate",
            @params = new { expression, returnByValue = true, awaitPromise = true }
        });
        await socket.SendAsync(request, WebSocketMessageType.Text, true, token);
        using var message = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            var received = await socket.ReceiveAsync(buffer, token);
            if (received.MessageType == WebSocketMessageType.Close) throw new IOException("游戏页面连接已关闭。");
            message.Write(buffer, 0, received.Count);
            if (received.EndOfMessage) break;
            if (message.Length > 262_144) throw new InvalidDataException("游戏页面返回了过大的消息。");
        }
        using var response = JsonDocument.Parse(message.ToArray());
        var root = response.RootElement;
        if (root.TryGetProperty("error", out var error))
            throw new IOException("游戏页面读取失败：" + (error.TryGetProperty("message", out var text) ? text.GetString() : ""));
        if (!root.TryGetProperty("result", out var result) ||
            !result.TryGetProperty("result", out var remote) ||
            !remote.TryGetProperty("value", out var value))
            throw new InvalidDataException("游戏页面没有返回可读取的界面。");
        return value.Clone();
    }

    private async Task<bool> EnsureSocketAsync(CancellationToken token)
    {
        if (_socket is { State: WebSocketState.Open }) return true;
        await ResetSocketAsync();
        var json = await _http.GetStringAsync("json/list", token);
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array) return false;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (!Text(item, "type").Equals("page", StringComparison.OrdinalIgnoreCase) ||
                !Uri.TryCreate(Text(item, "url"), UriKind.Absolute, out var page) ||
                !page.GetLeftPart(UriPartial.Authority).Equals(_options.AllowedOrigin, StringComparison.OrdinalIgnoreCase) ||
                !Uri.TryCreate(Text(item, "webSocketDebuggerUrl"), UriKind.Absolute, out var socketUri))
                continue;
            var socket = new ClientWebSocket();
            socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
            try
            {
                await socket.ConnectAsync(socketUri, token);
                _socket = socket;
                return true;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
        return false;
    }

    private async Task ResetSocketAsync()
    {
        var socket = _socket;
        _socket = null;
        if (socket == null) return;
        try
        {
            if (socket.State == WebSocketState.Open)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token);
            }
        }
        catch { }
        finally
        {
            try { socket.Abort(); } catch { }
            socket.Dispose();
        }
    }

    private static string Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    public async ValueTask DisposeAsync()
    {
        await _io.WaitAsync();
        try
        {
            await ResetSocketAsync();
            _http.Dispose();
        }
        finally { _io.Release(); }
    }

    private const string ProjectionScript = """
        (() => {
          const clean = value => (value ?? '').replace(/\s+/g, ' ').trim();
          const text = (root, selector) => clean(root?.querySelector(selector)?.innerText);
          const player = document.querySelector('.scene-player');
          if (player?.dataset.readingPaused === 'true' || document.querySelector('[aria-modal="true"], .dialogue-box[data-typing="true"]')) return null;
          const film = document.querySelector('.film');
          if (film) return {
            route: location.pathname, surface: 'Ending',
            chapter: text(film, 'h1') || '偏向你的伞 · 尾声',
            location: '', layer: '', speaker: text(film, '.speaker'),
            text: text(film, '.line'), direction: '尾声放映中',
            prompt: '', hint: text(film, '.action'), choices: []
          };
          const ending = document.querySelector('.ending-card');
          if (ending) return {
            route: location.pathname, surface: 'Ending', chapter: text(ending, '.ending-card__title'),
            location: '', layer: '', speaker: '', direction: '',
            text: [text(ending, '.ending-card__closing'), text(ending, '.ending-card__text')].join(' '),
            prompt: '', hint: text(ending, '.desk-note'), choices: []
          };
          const titlePage = document.querySelector('.title-page, .title-screen');
          if (!player) {
            if (!titlePage) return null;
            return {
              route: location.pathname, surface: 'Title',
              chapter: clean(titlePage.querySelector('h1')?.innerText) || clean(document.title),
              location: '', layer: '', speaker: '', direction: '', text: '', prompt: '', hint: '',
              choices: []
            };
          }
          const surfaceRoot = player.querySelector(
            '.dialogue-box, .stage-narration, .choice-list, .clue-card, .restore-board, ' +
            '.message-composer, .truth-rehear, .checkpoint-card, .finish-card');
          let surface = 'Other';
          if (surfaceRoot?.classList.contains('choice-list')) surface = 'Decision';
          else if (surfaceRoot?.classList.contains('dialogue-box') ||
                   surfaceRoot?.classList.contains('stage-narration')) surface = 'Dialogue';
          else if (surfaceRoot?.classList.contains('restore-board') ||
                   surfaceRoot?.classList.contains('message-composer') ||
                   surfaceRoot?.classList.contains('truth-rehear')) surface = 'Puzzle';
          else if (surfaceRoot?.classList.contains('finish-card')) surface = 'Ending';
          else if (surfaceRoot?.classList.contains('checkpoint-card')) surface = 'Checkpoint';
          const choices = surface === 'Decision'
            ? Array.from(player.querySelectorAll('.choice-option')).map((button, index) => ({
                id: 'choice_' + String(index + 1).padStart(2, '0'),
                text: text(button, '.choice-option__text'),
                note: text(button, '.choice-option__note'),
                status: text(button, '.choice-option__status'),
                completed: Boolean(button.querySelector('.choice-option__status--done'))
              }))
            : [];
          let main = '';
          if (surface === 'Decision') main = text(player, '.choice-list__prompt');
          else if (surface === 'Dialogue') {
            main = text(player, '.dialogue-box__text') || text(player, '.stage-narration__text');
          } else {
            main = clean(surfaceRoot?.innerText);
          }
          return {
            route: location.pathname,
            surface,
            chapter: text(player, '.scene-player__title'),
            location: text(player, '.scene-player__eyebrow'),
            layer: player.dataset.layer || '',
            speaker: text(player, '.dialogue-box__speaker'),
            direction: text(player, '.dialogue-box__direction'),
            text: main,
            prompt: surface === 'Decision' ? main : '',
            hint: text(player, '.choice-list__hint'),
            choices
          };
        })()
        """;
}

internal static class CommonGamePageProjection
{
    public const string GameId = "wanwu-confession-agency";

    public static CommonStorySnapshot Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        string Text(string name) => root.TryGetProperty(name, out var value) &&
            value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
        var surface = Text("surface").Trim().ToLowerInvariant() switch
        {
            "title" => CommonStorySurface.Title,
            "dialogue" => CommonStorySurface.Dialogue,
            "decision" => CommonStorySurface.Decision,
            "puzzle" => CommonStorySurface.Puzzle,
            "ending" => CommonStorySurface.Ending,
            "checkpoint" => CommonStorySurface.Checkpoint,
            _ => CommonStorySurface.Other
        };
        var choices = new List<CommonStoryChoice>();
        if (root.TryGetProperty("choices", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in items.EnumerateArray().Take(8))
            {
                string Value(string name) => item.TryGetProperty(name, out var value) &&
                    value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
                choices.Add(new CommonStoryChoice(
                    Clip(Value("id"), 24), Clip(Value("text"), 220), Clip(Value("note"), 260),
                    Clip(Value("status"), 40),
                    item.TryGetProperty("completed", out var completed) && completed.ValueKind == JsonValueKind.True));
            }
        }
        return new(
            GameId,
            "万物告白事务所",
            Clip(Text("route"), 120),
            Clip(Text("chapter"), 120),
            Clip(Text("location"), 180),
            Clip(Text("layer"), 30),
            surface,
            Clip(Text("speaker"), 60),
            Clip(Text("direction"), 300),
            Clip(Text("text"), 1800),
            Clip(Text("prompt"), 500),
            Clip(Text("hint"), 360),
            choices,
            DateTimeOffset.Now,
            CommonStorySource.AccessibleDocument);
    }

    private static string Clip(string value, int maximum)
    {
        var clean = string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return clean.Length <= maximum ? clean : clean[..maximum] + "…";
    }
}
