using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Youling.Contracts.CommonStories;
using Youling.Desktop.Integration;

internal static class CommonStoryChecks
{
    public static int Run()
    {
        var raw = JsonSerializer.Serialize(new
        {
            route = "/office",
            surface = "decision",
            chapter = "序章 雨夜旧物",
            location = "周五，18:32 · 事务所",
            layer = "reality",
            speaker = "",
            direction = "",
            text = "熄灯前，再听一会儿？",
            prompt = "熄灯前，再听一会儿？",
            hint = "有些旧物还有一句话没说完。",
            choices = new[]
            {
                new { id = "choice_01", text = "听听只老挂钟", note = "它多留了一分钟", status = "", completed = false },
                new { id = "choice_02", text = "先准备关灯", note = "客人会找来", status = "听过", completed = true }
            }
        });
        var snapshot = CommonGamePageProjection.Parse(raw);
        if (snapshot.Surface != CommonStorySurface.Decision || snapshot.Choices.Count != 2 ||
            snapshot.Choices[1] is not { Completed: true, Status: "听过" } ||
            snapshot.Source != CommonStorySource.AccessibleDocument ||
            snapshot.Route != "/office")
            throw new InvalidDataException("Visible game DOM was not projected into a decision snapshot.");

        var reply = CommonStoryCompanion.Parse(
            "说明文字：{\"reaction\":\"那只钟像是在替人留门。\",\"suggestion\":\"先听听它也没关系。\"," +
            "\"preferred_choice_id\":\"2\",\"speak_now\":true}");
        if (reply.PreferredChoiceId != "2" ||
            CommonStoryCompanion.ResolveChoice(reply.PreferredChoiceId, snapshot.Choices) != "choice_02" ||
            CommonStoryCompanion.ResolveChoice("不存在的选项", snapshot.Choices) != "")
            throw new InvalidDataException("Companion choice suggestion was not limited to visible choices.");

        string? sentPrompt = null;
        var companion = new CommonStoryCompanion((system, prompt, token) =>
        {
            sentPrompt = prompt;
            return Task.FromResult(
                "{\"reaction\":\"这一刻不用急着下结论。\",\"suggestion\":\"我更想再听一会儿。\"," +
                "\"preferred_choice_id\":\"choice_01\",\"speak_now\":false}");
        });
        var considered = companion.ConsiderAsync(snapshot, [], "如果我让你选呢？", "鲸鲸", default)
            .GetAwaiter().GetResult();
        if (!considered.SpeakNow || considered.PreferredChoiceId != "choice_01" ||
            sentPrompt == null || !sentPrompt.Contains("如果我让你选呢", StringComparison.Ordinal) ||
            sentPrompt.Contains("future_reveal", StringComparison.Ordinal))
            throw new InvalidDataException("Companion response ignored the explicit question or crossed the visible-story boundary.");

        var options = new CommonGameBrowserOptions(new Uri("http://127.0.0.1:9333/"),
            "http://127.0.0.1:5173");
        if (options.AllowedOrigin != "http://127.0.0.1:5173")
            throw new InvalidDataException("Browser adapter lost its game-origin boundary.");
        if (!CommonStoryIntent.IsStart("和我一起玩正在打开的故事") ||
            !CommonStoryIntent.IsOpinionRequest("鲸鲸，你选哪个？") ||
            CommonStoryIntent.IsDelegation("你选哪个？") ||
            !CommonStoryIntent.IsDelegation("鲸鲸，这次你来选吧！") ||
            CommonStoryIntent.IsDelegation("你来选？") ||
            CommonStoryIntent.IsDelegation("不要你来选。") ||
            !CommonStoryIntent.IsDelegation("你来选吧") ||
            !CommonStoryIntent.IsDelegation("这一项交给你决定") ||
            !CommonStoryIntent.IsStop("结束共同故事吧"))
            throw new InvalidDataException("Story intent routing confused asking for advice with delegating a click.");
        Console.WriteLine("Common story visibility, pacing and suggestion checks passed.");
        return 0;
    }

    public static int RunBrowserRoundTrip()
    {
        var edgeCandidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft", "Edge", "Application", "msedge.exe")
        };
        var edge = edgeCandidates.FirstOrDefault(File.Exists);
        if (edge == null)
        {
            Console.WriteLine("Edge is unavailable; common story browser round trip skipped.");
            return 0;
        }

        var pagePort = FreePort();
        var debugPort = FreePort();
        var profile = Path.Combine(Path.GetTempPath(), "Youling-CommonStory-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(profile);
        using var server = new FixtureServer(pagePort, FixtureHtml);
        server.Start();
        Process? browserProcess = null;
        try
        {
            var start = new ProcessStartInfo(edge)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var argument in new[]
                     {
                         "--headless=new", "--disable-gpu", "--disable-extensions", "--no-proxy-server",
                         "--no-first-run", "--no-default-browser-check",
                         $"--remote-debugging-port={debugPort}", $"--user-data-dir={profile}",
                         $"http://127.0.0.1:{pagePort}/"
                     })
                start.ArgumentList.Add(argument);
            browserProcess = Process.Start(start) ?? throw new IOException("Could not start Edge.");
            var options = new CommonGameBrowserOptions(
                new Uri($"http://127.0.0.1:{debugPort}/"),
                $"http://127.0.0.1:{pagePort}");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var browser = new CommonGameBrowser(options);
            CommonStorySnapshot? snapshot = null;
            Exception? lastReadError = null;
            try
            {
                while (!timeout.IsCancellationRequested && snapshot == null)
                {
                    try { snapshot = browser.ReadAsync(timeout.Token).GetAwaiter().GetResult(); }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        lastReadError = ex;
                        Thread.Sleep(200);
                    }
                }
                if (snapshot is not { Surface: CommonStorySurface.Decision, Choices.Count: 2 })
                    throw new InvalidDataException(
                        $"The browser adapter did not read the rendered decision surface: " +
                        $"{snapshot?.Surface}, route={snapshot?.Route}, choices={snapshot?.Choices.Count}, text={snapshot?.Text}; " +
                        $"last={lastReadError?.GetType().Name}: {lastReadError?.Message}", lastReadError);
                if (!browser.SelectAsync(snapshot, "choice_01", timeout.Token).GetAwaiter().GetResult())
                    throw new InvalidDataException("The browser adapter refused a unique visible choice.");
                CommonStorySnapshot? next = null;
                while (!timeout.IsCancellationRequested && next?.Surface != CommonStorySurface.Dialogue)
                {
                    next = browser.ReadAsync(timeout.Token).GetAwaiter().GetResult();
                    if (next?.Surface != CommonStorySurface.Dialogue) Thread.Sleep(120);
                }
                if (next is not { Surface: CommonStorySurface.Dialogue } ||
                    !next.Text.Contains("你听见钟摆慢了一拍", StringComparison.Ordinal))
                    throw new InvalidDataException("The confirmed browser click did not advance the visible story.");
                Console.WriteLine("Common story real browser read-and-confirm-click round trip passed.");
                return 0;
            }
            finally
            {
                browser.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }
        finally
        {
            try
            {
                if (browserProcess is { HasExited: false }) browserProcess.Kill(entireProcessTree: true);
            }
            catch { }
            browserProcess?.Dispose();
            if (Directory.Exists(profile)) Directory.Delete(profile, recursive: true);
        }
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
        finally { listener.Stop(); }
    }

    private sealed class FixtureServer(int port, string html) : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, port);
        private readonly CancellationTokenSource _stop = new();
        private Task? _loop;

        public void Start()
        {
            _listener.Start();
            _loop = Task.Run(LoopAsync);
        }

        private async Task LoopAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
                catch (OperationCanceledException) { break; }
                catch (SocketException) when (_stop.IsCancellationRequested) { break; }
                _ = Task.Run(() => RespondAsync(client));
            }
        }

        private async Task RespondAsync(TcpClient client)
        {
            using (client)
            {
                var stream = client.GetStream();
                var request = new byte[4096];
                _ = await stream.ReadAsync(request, _stop.Token);
                var body = Encoding.UTF8.GetBytes(html);
                var header = Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(header, _stop.Token);
                await stream.WriteAsync(body, _stop.Token);
            }
        }

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
            try { _loop?.Wait(1000); } catch { }
            _stop.Dispose();
        }
    }

    private const string FixtureHtml = """
        <!doctype html><html><head><meta charset="utf-8"><title>共同故事测试页</title></head><body>
        <div class="scene-player" data-scene="test" data-layer="memory">
          <p class="scene-player__eyebrow">周五，18:32 · 修复店</p>
          <h1 class="scene-player__title">序章 雨夜旧物</h1>
          <div id="stage">
            <section class="choice-list">
              <p class="choice-list__prompt">熄灯前，再听一会儿？</p>
              <p class="choice-list__hint">有些旧物还有一句话没说完。</p>
              <button class="choice-option"><span class="choice-option__text">听听那只突然慢下来的老挂钟</span><span class="choice-option__note">它多留了一分钟</span></button>
              <button class="choice-option"><span class="choice-option__text">先准备关灯</span><span class="choice-option__note">客人会自己找来</span></button>
            </section>
          </div>
        </div>
        <script>
          document.querySelectorAll('.choice-option').forEach((button, index) => button.addEventListener('click', () => {
            document.querySelector('#stage').innerHTML =
              '<div class="dialogue-box"><p class="dialogue-box__speaker">老挂钟</p>' +
              '<p class="dialogue-box__direction">钟摆停了一下</p>' +
              '<p class="dialogue-box__text">' +
              (index === 0 ? '你听见钟摆慢了一拍。' : '灯绳落进了安静的雨声里。') +
              '</p></div>';
          }));
        </script></body></html>
        """;
}
