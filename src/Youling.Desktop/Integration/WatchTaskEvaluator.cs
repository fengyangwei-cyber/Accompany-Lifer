using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Youling.Desktop.Integration;

internal enum WatchProbeState
{
    Pending,
    Triggered,
    RetryableFailure,
    Fatal
}

internal sealed record WatchProbeResult(WatchProbeState State, string Detail = "");

internal sealed record WatchTaskSpec(
    string Kind,
    string Target,
    string Condition,
    string ConditionText,
    int IntervalSeconds,
    int DurationMinutes,
    string NotifyMessage,
    string Instruction)
{
    public string SourceLabel => Kind switch
    {
        "screen" => "当前屏幕",
        "web" => "网页",
        "file" => "文件",
        "process" => "程序",
        _ => "目标"
    };

    public static WatchTaskSpec FromPlan(CompanionActionPlan plan) => new(
        plan.WatchKind, plan.WatchTarget.Trim(), plan.WatchCondition,
        plan.WatchConditionText.Trim(), plan.WatchIntervalSeconds,
        plan.WatchDurationMinutes, plan.WatchNotify.Trim(), plan.Instruction.Trim());
}

/// <summary>
/// 文件、进程和公开网页的只读监控探针。它只观察明确目标，不执行写入命令，也不跟随网络跳转。
/// </summary>
internal sealed class WatchTaskEvaluator
{
    private static readonly HttpClient Web = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    })
    { Timeout = TimeSpan.FromSeconds(12) };
    private readonly WatchTaskSpec _spec;
    private readonly Func<string, CancellationToken, Task<WatchProbeResult>>? _checkOverride;
    private string? _baseline;

    public WatchTaskEvaluator(WatchTaskSpec spec,
        Func<string, CancellationToken, Task<WatchProbeResult>>? checkOverride = null)
    {
        _spec = spec;
        _checkOverride = checkOverride;
    }

    public Task<WatchProbeResult> CheckAsync(CancellationToken token) =>
        _checkOverride != null ? _checkOverride(_spec.Kind, token) : _spec.Kind switch
        {
            "file" => Task.FromResult(CheckFile()),
            "process" => Task.FromResult(CheckProcess()),
            "web" => CheckWebAsync(token),
            _ => Task.FromResult(new WatchProbeResult(WatchProbeState.Fatal, "屏幕条件需要由桌宠主窗口判断。"))
        };

    private WatchProbeResult CheckFile()
    {
        var raw = Environment.ExpandEnvironmentVariables(_spec.Target.Trim().Trim('"'));
        if (!Path.IsPathFullyQualified(raw))
            return new(WatchProbeState.Fatal, "文件路径必须是完整路径。");
        string path;
        try { path = Path.GetFullPath(raw); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        { return new(WatchProbeState.Fatal, "文件路径格式无效。"); }
        if (!AllowedFilePath(path))
            return new(WatchProbeState.Fatal, "不能监控系统目录或程序目录里的文件。");

        var file = File.Exists(path);
        var directory = Directory.Exists(path);
        if (_spec.Condition == "exists")
            return file || directory
                ? new(WatchProbeState.Triggered, "目标已经存在。")
                : new(WatchProbeState.Pending);
        if (_spec.Condition == "not_exists")
            return !file && !directory
                ? new(WatchProbeState.Triggered, "目标已经不存在。")
                : new(WatchProbeState.Pending);
        if (_spec.Condition is "contains" or "not_contains")
        {
            if (!file) return new(WatchProbeState.Pending);
            var info = new FileInfo(path);
            if (info.Length > 2_000_000) return new(WatchProbeState.Fatal, "文件超过 2MB，不适合按文字内容监控。");
            try
            {
                var text = File.ReadAllText(path);
                var contains = text.Contains(_spec.ConditionText, StringComparison.OrdinalIgnoreCase);
                return (_spec.Condition == "contains" ? contains : !contains)
                    ? new(WatchProbeState.Triggered, "文件里的文字条件已经满足。")
                    : new(WatchProbeState.Pending);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                or DecoderFallbackException or NotSupportedException)
            { return new(WatchProbeState.RetryableFailure, "暂时无法读取目标文件。"); }
        }

        var snapshot = FileSnapshot(path, file, directory);
        if (_baseline == null)
        {
            _baseline = snapshot;
            return new(WatchProbeState.Pending);
        }
        if (!string.Equals(_baseline, snapshot, StringComparison.Ordinal))
            return new(WatchProbeState.Triggered, "文件或文件夹发生了变化。");
        return new(WatchProbeState.Pending);
    }

    private WatchProbeResult CheckProcess()
    {
        var processName = NormalizeProcessName(_spec.Target);
        if (processName.Length == 0 || processName.Any(character =>
                !char.IsLetterOrDigit(character) && character is not '_' and not '.'))
            return new(WatchProbeState.Fatal, "程序名无效。");
        var running = Process.GetProcessesByName(processName).Length > 0;
        if (_spec.Condition == "exists")
            return running
                ? new(WatchProbeState.Triggered, $"程序 {processName} 已经打开。")
                : new(WatchProbeState.Pending);
        return !running
            ? new(WatchProbeState.Triggered, $"程序 {processName} 已经关闭。")
            : new(WatchProbeState.Pending);
    }

    private async Task<WatchProbeResult> CheckWebAsync(CancellationToken token)
    {
        if (!Uri.TryCreate(_spec.Target, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || !await IsPublicHostAsync(uri, token))
            return new(WatchProbeState.Fatal, "网页地址无效，或指向本机、局域网的私有地址。");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("YoulingCompanion/1.0");
            using var response = await Web.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if ((int)response.StatusCode is >= 300 and < 400)
                return new(WatchProbeState.RetryableFailure, "网页发生跳转，未自动跟随。");
            if (!response.IsSuccessStatusCode)
                return new(WatchProbeState.RetryableFailure, "网页暂时没有正常返回。");
            if (response.Content.Headers.ContentLength is > 1_000_000)
                return new(WatchProbeState.Fatal, "网页内容超过 1MB，无法稳定监控。");
            await using var stream = await response.Content.ReadAsStreamAsync(token);
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            while (true)
            {
                var read = await stream.ReadAsync(chunk, token);
                if (read == 0) break;
                if (buffer.Length + read > 1_000_000)
                    return new(WatchProbeState.Fatal, "网页内容超过 1MB，无法稳定监控。");
                buffer.Write(chunk, 0, read);
            }
            var html = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, checked((int)buffer.Length));
            var text = NormalizedWebText(html);
            if (_spec.Condition == "contains")
                return text.Contains(_spec.ConditionText, StringComparison.OrdinalIgnoreCase)
                    ? new(WatchProbeState.Triggered, "网页里出现了指定文字。")
                    : new(WatchProbeState.Pending);
            if (_spec.Condition == "not_contains")
                return !text.Contains(_spec.ConditionText, StringComparison.OrdinalIgnoreCase)
                    ? new(WatchProbeState.Triggered, "网页里的指定文字已经消失。")
                    : new(WatchProbeState.Pending);

            var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
            if (_baseline == null)
            {
                _baseline = fingerprint;
                return new(WatchProbeState.Pending);
            }
            return _baseline == fingerprint
                ? new(WatchProbeState.Pending)
                : new(WatchProbeState.Triggered, "网页正文内容发生了变化。");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TimeoutException
            or OperationCanceledException or NotSupportedException)
        { return new(WatchProbeState.RetryableFailure, "网页暂时无法访问。"); }
    }

    private static async Task<bool> IsPublicHostAsync(Uri uri, CancellationToken token)
    {
        if (uri.IsLoopback || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase))
            return false;
        if (IPAddress.TryParse(uri.Host, out var literal)) return IsPublicAddress(literal);
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(uri.DnsSafeHost, token);
            return addresses.Length > 0 && addresses.All(IsPublicAddress);
        }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or OperationCanceledException)
        { return false; }
    }

    private static bool IsPublicAddress(IPAddress address)
    {
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
            return false;
        if (address.IsIPv4MappedToIPv6) return IsPublicAddress(address.MapToIPv4());
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            return !(bytes[0] == 0 || bytes[0] == 10 ||
                     bytes[0] == 100 && bytes[1] is >= 64 and <= 127 ||
                     bytes[0] == 127 ||
                     bytes[0] == 169 && bytes[1] == 254 ||
                     bytes[0] == 172 && bytes[1] is >= 16 and <= 31 ||
                     bytes[0] == 192 && bytes[1] == 168);
        }
        var v6 = address.GetAddressBytes();
        return !address.IsIPv6LinkLocal && !address.IsIPv6SiteLocal && !address.IsIPv6Multicast &&
               (v6[0] & 0xFE) != 0xFC;
    }

    private static string FileSnapshot(string path, bool file, bool directory)
    {
        if (file)
        {
            var info = new FileInfo(path);
            return $"f|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        }
        if (directory)
        {
            var info = new DirectoryInfo(path);
            var children = info.EnumerateFileSystemInfos().Take(500)
                .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .Select(item => $"{item.Name}|{item.LastWriteTimeUtc.Ticks}|{(item is FileInfo child ? child.Length : -1)}");
            return "d|" + info.LastWriteTimeUtc.Ticks + "|" + string.Join("|", children);
        }
        return "missing";
    }

    private static bool AllowedFilePath(string path)
    {
        var profile = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))
            .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (path.StartsWith(profile, StringComparison.OrdinalIgnoreCase)) return true;
        var systemRoot = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        var targetRoot = Path.GetPathRoot(path);
        return !string.Equals(systemRoot, targetRoot, StringComparison.OrdinalIgnoreCase) &&
               !path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                   .Any(part => part is "Windows" or "Program Files" or "Program Files (x86)" or "ProgramData");
    }

    private static string NormalizeProcessName(string target)
    {
        var value = Path.GetFileName(target.Trim().Trim('"'));
        value = value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? value[..^4] : value;
        return value.ToLowerInvariant() switch
        {
            "微信" or "wechat" or "weixin" => "Weixin",
            "企业微信" or "wxwork" => "WXWork",
            "钉钉" or "dingtalk" => "DingTalk",
            "qq" or "腾讯qq" => "QQ",
            "浏览器" or "edge" or "microsoftedge" => "msedge",
            "chrome" or "谷歌浏览器" => "chrome",
            _ => value
        };
    }

    private static string NormalizedWebText(string html)
    {
        var clean = Regex.Replace(html, @"<(script|style|noscript)[^>]*>[\s\S]*?</\1>",
            " ", RegexOptions.IgnoreCase);
        clean = Regex.Replace(clean, @"<[^>]+>", " ");
        clean = WebUtility.HtmlDecode(clean);
        return Regex.Replace(clean, @"\s+", " ").Trim();
    }
}
