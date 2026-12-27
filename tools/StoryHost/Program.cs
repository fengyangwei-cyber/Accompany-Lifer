using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;

var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
var children = new Stack<Process>();
const string url = "http://127.0.0.1:5187";
const string debug = "http://127.0.0.1:9347";
string Key() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
Process Run(string name, string arguments, Dictionary<string, string> settings)
{
    var path = Path.Combine(root, name);
    var info = new ProcessStartInfo(Path.Combine(path, $"Youling.{name}.exe"), arguments)
    { WorkingDirectory = path, UseShellExecute = false, CreateNoWindow = true };
    foreach (var key in new[] { "DEEPSEEK_API_KEY", "YOULING_DEVICE_SECRET", "YOULING_LOCAL_GATEWAY", "YOULING_VOICE_SESSION", "YOULING_COMMON_GAME_URL", "YOULING_COMMON_GAME_CDP" })
        info.Environment.Remove(key);
    foreach (var item in settings) info.Environment[item.Key] = item.Value;
    var p = Process.Start(info)!;
    children.Push(p);
    return p;
}
try
{
    bool check = args.Contains("check");
    if (!check && !args.Contains("game") && Process.GetProcessesByName("Youling.Desktop").Length > 0)
        throw new Exception("请先退出已运行的鲸鲸桌宠，再重新启动。");
    var desktop = new Dictionary<string, string>();
    if (Directory.Exists(Path.Combine(root, "Models")))
        desktop["YOULING_MODELS"] = Path.Combine(root, "Models");
    if (args.Contains("cloud"))
    {
        var settings = Run("Desktop", "--setup-cloud", desktop);
        await settings.WaitForExitAsync();
        Environment.ExitCode = settings.ExitCode;
        return;
    }
    if (!args.Contains("pet"))
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory, WebRootPath = "wwwroot" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(url);
        var app = builder.Build();
        app.UseDefaultFiles();
        app.UseStaticFiles();
        app.MapFallbackToFile("index.html");
        await app.StartAsync();
        if (check)
        {
            using var http = new HttpClient();
            if (!(await http.GetStringAsync(url)).Contains("jingjing-present")) throw new Exception("游戏资源不完整");
        }
        else
        {
            if (args.Contains("game"))
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                Console.WriteLine("游戏进行中请保留本窗口，结束后按回车。");
                Console.ReadLine();
                return;
            }
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var browser = (from dir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), local }
                           from exe in new[] { @"Microsoft\Edge\Application\msedge.exe", @"Google\Chrome\Application\chrome.exe" }
                           select Path.Combine(dir, exe)).FirstOrDefault(File.Exists)
                         ?? throw new Exception("请安装 Edge 或 Chrome，或单独启动桌宠。");
            using (var probe = new TcpListener(IPAddress.Loopback, 9347)) probe.Start();
            var info = new ProcessStartInfo(browser);
            foreach (var flag in new[] { "--remote-debugging-port=9347", "--user-data-dir=" + Path.Combine(local, "Youling", "DemoBrowser"), "--no-first-run", "--no-default-browser-check", url }) info.ArgumentList.Add(flag);
            Process.Start(info);
            desktop["YOULING_COMMON_GAME_URL"] = url;
            desktop["YOULING_COMMON_GAME_CDP"] = debug;
        }
    }
    var session = Guid.NewGuid().ToString("N");
    desktop["YOULING_VOICE_SESSION"] = session;
    var sense = Run("Sense", "", new() { ["YOULING_VOICE_SESSION"] = session });
    Run("Guard", "--supervise-pid " + sense.Id, new());
    int port;
    using (var probe = new TcpListener(IPAddress.Loopback, 0)) { probe.Start(); port = ((IPEndPoint)probe.LocalEndpoint).Port; }
    desktop["YOULING_LOCAL_GATEWAY"] = "http://127.0.0.1:" + port;
    desktop["YOULING_DEVICE_SECRET"] = Key();
    var config = new Dictionary<string, string>
    {
        ["ASPNETCORE_URLS"] = desktop["YOULING_LOCAL_GATEWAY"],
        ["Gateway__Runtime__MaximumAttempts"] = "1",
        ["Gateway__Runtime__RequestTimeoutMilliseconds"] = "75000",
        ["Gateway__Security__TokenSigningKey"] = Key(),
        ["Gateway__Security__Devices__desktop__Secret"] = desktop["YOULING_DEVICE_SECRET"],
        ["Gateway__Security__Devices__desktop__Scopes__0"] = "tasks.execute"
    };
    for (int i = 0; i < 3; i++)
    {
        var prefix = $"Gateway__Runtime__Routes__{i}__";
        config[prefix + "Route"] = new[] { "companion", "reason", "vision" }[i];
        config[prefix + "AdapterId"] = "deepseek";
        config[prefix + "ModelId"] = "deepseek-flash";
        config[prefix + "ModelVersion"] = "v4.1";
        config[prefix + "PromptId"] = "companion";
        config[prefix + "PromptVersion"] = "2";
        config[prefix + "Tasks__0"] = i == 2 ? "Multimodal" : "Dialogue";
    }
    Run("Gateway", "", config);
    Console.WriteLine("鲸鲸在场  /  使用期间请保留本窗口。退出桌宠后服务自动结束。");
    var pet = Run("Desktop", check ? "--pet-probe --check-whale --auto-close-seconds 4" : "", desktop);
    await pet.WaitForExitAsync();
    if (check && children.Any(p => p != pet && p.HasExited)) throw new Exception("后台服务意外退出");
    if (pet.ExitCode != 0) throw new Exception("桌宠异常退出 " + pet.ExitCode);
}
catch (Exception e)
{
    Console.Error.WriteLine(e.Message);
    Environment.ExitCode = 1;
}
finally
{
    foreach (var p in children) try { if (!p.HasExited) p.Kill(); } catch (InvalidOperationException) { }
}
