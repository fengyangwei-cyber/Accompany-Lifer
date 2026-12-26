using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using State = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace Youling.Desktop.Integration;

internal enum MusicAction { Play, Pause, Resume, Next, Status }
internal record Song(long Id, string Title, string Artist, bool Paid = false)
{
    public override string ToString() => $"《{Title}》 · {Artist}";
}
internal sealed record MusicContext(string Artist = "", bool HasQueue = false, string LastQuery = "");
internal record MusicRequest(MusicAction Action, string Query = "", string Mood = "",
    string Artist = "", string[]? Queue = null)
{
    internal static MusicRequest? Parse(string input, MusicContext? context = null)
    {
        if (TryParseComplex(input, context, out var complex)) return complex;
        var s = Regex.Replace(input, @"[\s，。！？!?、～~]+", "").TrimEnd('吧', '呀', '嘛', '啦');
        var explicitMusic = s.Contains("QQ音乐", StringComparison.OrdinalIgnoreCase);
        var wantsSong = s.Contains("想听") && !Regex.IsMatch(s, "想听(听?你|故事|小说|笑话|建议|解释|意见)");
        s = Regex.Replace(s, "(好不好|可以吗|行吗|好吗|可以么|吗)$", "");
        s = Regex.Replace(s, @"^(?:可以|能不能|能|请你?|麻烦你?|帮忙|帮我|给我|我想|你|用|在|打开|让|QQ音乐)+", "", RegexOptions.IgnoreCase);
        if (Regex.IsMatch(s, "^(暂停音乐|暂停播放|停一下音乐|停歌|关掉音乐|关音乐|停止播放|停止音乐|别放了|把音乐停了)$")) return new(MusicAction.Pause);
        if (Regex.IsMatch(s, "^(继续播放|恢复播放|继续放歌|继续音乐|恢复音乐)$")) return new(MusicAction.Resume);
        if (Regex.IsMatch(s, "^(下一首|切歌|换一首|换首歌|换一首歌|换个歌)$")) return new(MusicAction.Next);
        if (Regex.IsMatch(s, "^(正在放什么|这是什么歌|放什么歌|现在播放什么歌|现在是什么歌|告诉我这是什么歌|现在放的是什么歌|在放什么歌|什么歌|歌名|正在播放什么)$")) return new(MusicAction.Status);
        if (s is "放点音乐听听" or "选首歌" or "挑首歌" or "推荐一首歌并播放") return new(MusicAction.Play);
        if (explicitMusic && s.Length == 0) return new(MusicAction.Play);
        if (explicitMusic && s.StartsWith('：')) s = "播放" + s[1..];
        if (wantsSong && s.StartsWith("想听", StringComparison.Ordinal)) s = s[1..];
        if (s.StartsWith("听") && !wantsSong && !explicitMusic) return null;
        if (Regex.IsMatch(s, "^(放个|放一下|听)(故事|笑话|电影|电视剧|视频|录音|你|建议|意见|感受|想法)")) return null;
        var m = Regex.Match(s, @"^(?:(?:随机|随便|自动|挑|选|找|推荐)?(?:播放|放一首|放首|放点|放个|放一下|听一首|听点|来一首|来首|来点|听听|听|放歌|放)|(?:找|推荐)(?:一首|首|点|几首|歌)|点一首|点首|点歌|有没有(?:一首|首|点)?歌?)(.*)$");
        if (!m.Success || s.StartsWith("放弃") || s.StartsWith("放下") || s.StartsWith("放假") || s.StartsWith("听说") || s.StartsWith("听我")) return null;
        var q = m.Groups[1].Value.Trim('：', ':', ' ', '，', ',');
        if (s.StartsWith("放") && !Regex.IsMatch(s, "^(播放|放一首|放首|放点|放个|放一下|放歌|放音乐|放歌曲|放《)") && !explicitMusic) return null;
        if (s.StartsWith("来点") && !(q.EndsWith("歌") || q.EndsWith("音乐") || TryParseDiscovery(q, out _))) return null;
        q = Regex.Replace(q, "^(一首|首|一些|点|个|一下|一段)", "");
        q = Regex.Replace(q, @"(?:并)?(?:播放|放一下|放出来|放|听听)$", "");
        q = Regex.Replace(q, "(音乐|歌)(听听|听一下)$", "$1");
        if (q is "" or "歌" or "音乐" or "歌曲" or "背景音乐" or "你喜欢的歌" or "随便什么歌") return new(MusicAction.Play);
        var explicitTitle = TryExtractExplicitTitle(q);
        if (explicitTitle != null) return new(MusicAction.Play, NormalizeAlias(explicitTitle));
        if (TryParseDiscovery(q, out var discoveryMood))
            return new(MusicAction.Play, "", discoveryMood);
        var mood = Regex.Match(q, @"^(?:适合)?(轻松|安静|助眠|睡觉|舒缓|钢琴|轻音乐|工作|学习|专注|写代码|编程|纯音乐|开心|欢快|运动|动感|提神|摇滚|流行)(?:一点|一些)?(?:听)?的?(?:轻音乐|音乐|歌曲|歌|曲)?$");
        if (mood.Success) return new(MusicAction.Play, "", mood.Groups[1].Value);
        if (Regex.IsMatch(q, "^(视频|电影|电视剧|动漫|小说|录音|一下视频|音乐视频)")) return null;
        if (q.Length > 50 || q.Contains("密码") || q.Contains("验证码") || q.Contains("://")) return null;
        return new(MusicAction.Play, q.Replace("的《", " ").Replace("《", "").TrimEnd('》'));
    }

    internal static MusicRequest NormalizePlanned(string query, string mood, string artist, string[]? queue)
    {
        if (string.IsNullOrEmpty(artist) && (queue is null || queue.Length == 0) &&
            TryParseDiscovery(query, out var discoveryMood))
            return new(MusicAction.Play, "", string.IsNullOrWhiteSpace(mood) ? discoveryMood : mood);
        return new(MusicAction.Play, query, mood, artist, queue);
    }

    private static string? TryExtractExplicitTitle(string query)
    {
        var quoted = Regex.Match(query, @"[《“""'](?<title>[^》”""']+)[》”""']");
        if (quoted.Success)
        {
            var title = quoted.Groups["title"].Value.Trim();
            var prefix = query[..quoted.Index].Trim().TrimEnd('的', ' ');
            if (prefix.Length == 0 || IsDecorationOnly(prefix) || IsTitleLead(prefix))
                return title;
            return prefix + " " + title;
        }
        var named = Regex.Match(query,
            @"^(?:歌名(?:是|叫|为)?|名字(?:是|叫|为)?|名叫|叫做|叫)(?<title>.+?)(?:的)?(?:歌曲|歌|音乐)?$");
        return named.Success && named.Groups["title"].Value.Length > 0
            ? named.Groups["title"].Value.Trim()
            : null;
    }

    private static bool IsTitleLead(string value) => Regex.IsMatch(value,
        @"^(?:(?:这首|那首)?(?:歌曲?|音乐)?(?:的)?(?:名字|歌名)?(?:是|叫|为|名叫|叫做)?)$");

    private static bool TryParseDiscovery(string query, out string mood)
    {
        mood = "";
        if (query.Length == 0 || IsDecorationOnly(query) is false) return false;
        if (!(query.EndsWith("歌", StringComparison.Ordinal) ||
              query.EndsWith("曲", StringComparison.Ordinal) ||
              query.EndsWith("音乐", StringComparison.Ordinal) ||
              query.Contains("好听", StringComparison.Ordinal) ||
              query.Contains("热门", StringComparison.Ordinal) ||
              query.Contains("流行", StringComparison.Ordinal)))
            return false;
        mood = query switch
        {
            _ when query.Contains("流行", StringComparison.Ordinal) => "流行",
            _ when query.Contains("摇滚", StringComparison.Ordinal) => "摇滚",
            _ when query.Contains("民谣", StringComparison.Ordinal) => "民谣",
            _ when query.Contains("说唱", StringComparison.Ordinal) ||
                   query.Contains("嘻哈", StringComparison.Ordinal) => "说唱",
            _ when query.Contains("古风", StringComparison.Ordinal) => "古风",
            _ when query.Contains("电子", StringComparison.Ordinal) ||
                   query.Contains("舞曲", StringComparison.Ordinal) => "电子",
            _ when query.Contains("粤语", StringComparison.Ordinal) => "粤语",
            _ when query.Contains("英文", StringComparison.Ordinal) ||
                   query.Contains("欧美", StringComparison.Ordinal) => "英文",
            _ when query.Contains("日系", StringComparison.Ordinal) ||
                   query.Contains("日文", StringComparison.Ordinal) => "日系",
            _ when query.Contains("跑步", StringComparison.Ordinal) ||
                   query.Contains("运动", StringComparison.Ordinal) ||
                   query.Contains("健身", StringComparison.Ordinal) => "运动",
            _ when query.Contains("治愈", StringComparison.Ordinal) => "治愈",
            _ when query.Contains("怀旧", StringComparison.Ordinal) ||
                   query.Contains("经典", StringComparison.Ordinal) ||
                   query.Contains("老歌", StringComparison.Ordinal) => "经典",
            _ when query.Contains("欢快", StringComparison.Ordinal) ||
                   query.Contains("轻快", StringComparison.Ordinal) => "欢快",
            _ when query.Contains("抒情", StringComparison.Ordinal) ||
                   query.Contains("伤感", StringComparison.Ordinal) => "抒情",
            _ when query.Contains("安静", StringComparison.Ordinal) ||
                   query.Contains("舒缓", StringComparison.Ordinal) ||
                   query.Contains("放松", StringComparison.Ordinal) => "舒缓",
            _ when query.Contains("轻音乐", StringComparison.Ordinal) ||
                   query.Contains("纯音乐", StringComparison.Ordinal) ||
                   query.Contains("钢琴", StringComparison.Ordinal) => "轻音乐",
            _ when query.Contains("编程", StringComparison.Ordinal) ||
                   query.Contains("写代码", StringComparison.Ordinal) => "编程",
            _ when query.Contains("学习", StringComparison.Ordinal) => "学习",
            _ when query.Contains("工作", StringComparison.Ordinal) => "工作",
            _ when query.Contains("热门", StringComparison.Ordinal) ||
                   query.Contains("抖音", StringComparison.Ordinal) => "热门",
            _ => ""
        };
        return true;
    }

    private static bool IsDecorationOnly(string value)
    {
        const string decoration =
            @"(?:好听|动听|热门|流行|很火|火|最新|新|经典|怀旧|舒缓|治愈系?|轻快|欢快|动感|伤感|抒情|安静|轻松|适合[^歌音乐曲]{0,12}(?:听|时听)?|华语|中文|国语|粤语|英文|欧美|日系|日文|韩系|古风|民谣|摇滚|爵士|说唱|嘻哈|电子|舞曲|纯音乐|轻音乐|钢琴|背景|抖音|网络|伤感|情歌|老歌|流行热歌|歌曲|歌|音乐|曲子?|的|一点|一些|点|几首|一首|首)";
        return Regex.Replace(value, decoration, "").Length == 0;
    }

    private static bool TryParseComplex(string input, MusicContext? context, out MusicRequest request)
    {
        request = null!;
        var raw = input.Trim();
        var compact = Regex.Replace(raw, @"[\s，,。！？!?、～~]+", "");
        if (compact.Length == 0) return false;
        var address = Regex.Match(raw,
            @"^[\p{L}\p{N}]{1,10}[，,、]\s*(?=(?:嗯|好|那|我要|我想|请你|请|你|能不能|可以|先|给我|帮我|播放|放|听|一直))");
        var addressed = address.Success ? raw[address.Length..].TrimStart() : raw;

        // 明确给出播放顺序时保留顺序，例如“先听《意外》，然后再听《认真的雪》”。
        var ordered = Regex.Match(addressed,
            @"^(?:嗯[，,\s]*|好[，,\s]*|那[，,\s]*)?(?:我要|我想|麻烦|请|你)?(?:先|先给我|先帮我)?(?:听|放|播放)(?<first>[^，,。；;]+?)[，,。；;\s]+(?:(?:然后|接着|完了|再))*?(?:听|放|播放)(?<rest>.+)$");
        if (ordered.Success)
        {
            var first = CleanQuery(ordered.Groups["first"].Value);
            var rest = ordered.Groups["rest"].Value;
            var queue = Regex.Split(rest, @"[，,\s]*(?:然后|接着|完了|再)*[，,\s]*(?:听|放|播放)")
                .Select(CleanQuery).Where(value => value.Length > 0).ToArray();
            if (first.Length > 0)
            {
                request = new(MusicAction.Play, first, Queue: queue);
                return true;
            }
        }

        var preference = Regex.Match(compact,
            @"(?:一直(?:给我|帮我)?(?:放|播放|听)|持续(?:给我|帮我)?(?:放|播放|听)|歌单(?:都|全部)?(?:调成|改成|换成|设成)|只(?:放|听)|多听几首|想多听几首)(?<artist>[\p{L}\p{N}]{1,12})的(?=歌|音乐|歌曲|我想|多听|比如|$|呀|嘛)");
        var loosePreference = !preference.Success && Regex.IsMatch(compact, "歌单|一直|多听几首")
            ? Regex.Match(compact, @"(?:调成|换成|改成|设成|听|放)(?<artist>[\p{L}\p{N}]{1,12})的(?=歌|音乐|我想|多听|比如|$)")
            : Match.Empty;
        if (loosePreference.Success) preference = loosePreference;
        if (preference.Success)
        {
            var artist = preference.Groups["artist"].Value
                .Replace("我的", "", StringComparison.Ordinal).Replace("给我", "", StringComparison.Ordinal);
            if (artist.Length is >= 2 and <= 12 && !artist.Contains("什么", StringComparison.Ordinal))
            {
                var example = Regex.Match(compact,
                    @"(?:比如|例如|像)(?:那个什么|那个|那首|什么|一首|首)?(?<song>[\p{L}\p{N}]{2,12})$");
                request = new(MusicAction.Play,
                    example.Success ? NormalizeAlias(example.Groups["song"].Value) : "", Artist: artist);
                return true;
            }
        }

        if (context is { Artist.Length: > 0 } &&
            Regex.IsMatch(compact, @"^(?:多听几首|再放几首|再来几首|继续放|换着放|放几首|还有别的吗|再来点)$"))
        {
            request = new(MusicAction.Play, "", Artist: context.Artist);
            return true;
        }
        if (Regex.IsMatch(compact, @"^(?:那)?下一首(?:吧|啊|呀|快放|放啊|你+倒是放啊)*$"))
        {
            request = new(MusicAction.Next);
            return true;
        }
        if (context is { HasQueue: true } && Regex.IsMatch(compact,
                @"^(?:放啊|快放|放吧|赶紧放|你倒是放|怎么还不放|继续放|继续吧|接着放)$"))
        {
            request = new(MusicAction.Next);
            return true;
        }
        var retry = Regex.Match(compact,
            @"^(?:你)?(?:不能|没法|可不可以|能不能|能)?(?:帮我)?把(?<song>[\p{L}\p{N}]{1,16})放(?:出来|一下|上|起来)(?:吗|呀|啊)?$");
        if (retry.Success)
        {
            request = new(MusicAction.Play, NormalizeAlias(retry.Groups["song"].Value));
            return true;
        }
        return false;
    }

    private static string CleanQuery(string value)
    {
        var query = value.Trim().Trim('《', '》', '“', '”', '"', '\'', ' ', '，', ',', '。', '！', '!', '？', '?', '：', ':');
        query = Regex.Replace(query, "^(?:那个什么|那个|那首|一首|首|一下|给我|帮我)", "");
        return NormalizeAlias(query);
    }

    private static string NormalizeAlias(string value)
    {
        var query = value.Trim().Trim('《', '》', '“', '”', '"', '\'', ' ', '，', ',', '。');
        if (Regex.IsMatch(query, @"^(?:认真)+的学+$")) return "认真的雪";
        if (Regex.IsMatch(query, @"^违+背的青春$")) return "违背的青春";
        return query;
    }
}

internal sealed class CompanionMusic
{
    private static readonly HttpClient Catalog = new() { Timeout = TimeSpan.FromSeconds(9), MaxResponseContentBufferSize = 2000000 };
    private static readonly string[] Suggestions = ["夜的钢琴曲五", "卡农", "天空之城", "菊次郎的夏天", "梦中的婚礼"];
    private int _index;
    private string _last = "";
    private string _mood = "";
    private string _artist = "";
    private string _activeTitle = "";
    private readonly Queue<string> _queue = new();
    private bool _manualPaused;
    private bool _supervise;

    internal string PlanningArtist => _artist;
    internal string PlanningTitle => _activeTitle;
    internal int PlanningPending => _queue.Count;
    internal MusicRequest? Parse(string input) =>
        MusicRequest.Parse(input, new(_artist, _queue.Count > 0, _last));

    internal static async Task<Song?> SearchAsync(string query, CancellationToken token)
    {
        return Choose(query, await SearchCandidatesAsync(query, token));
    }

    private static async Task<List<Song>> SearchCandidatesAsync(string query, CancellationToken token)
    {
        Exception? primaryError = null;
        try
        {
            var primary = await SearchPrimaryAsync(query, token);
            if (primary.Count > 0) return primary;
        }
        catch (Exception ex) when (IsCatalogTransient(ex, token))
        {
            primaryError = ex;
        }

        try
        {
            var fallback = await SearchSmartBoxAsync(query, token);
            if (fallback.Count > 0) return fallback;
        }
        catch (Exception ex) when (IsCatalogTransient(ex, token))
        {
            primaryError ??= ex;
        }

        await Task.Delay(280, token);
        try { return await SearchPrimaryAsync(query, token); }
        catch (Exception ex) when (primaryError is not null && IsCatalogTransient(ex, token))
        {
            throw new HttpRequestException("QQ 音乐曲库暂时不可用。", ex);
        }
    }

    private static bool IsCatalogTransient(Exception ex, CancellationToken token) =>
        (token.IsCancellationRequested ? ex is OperationCanceledException :
            ex is HttpRequestException or IOException or JsonException or KeyNotFoundException
                or InvalidOperationException or OperationCanceledException or FormatException);

    private static async Task<List<Song>> SearchPrimaryAsync(string query, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            "https://c.y.qq.com/soso/fcgi-bin/client_search_cp?format=json&p=1&n=5&w=" + Uri.EscapeDataString(query));
        request.Headers.Referrer = new Uri("https://y.qq.com/");
        using var response = await Catalog.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
        var songs = new List<Song>();
        foreach (var item in json.RootElement.GetProperty("data").GetProperty("song").GetProperty("list").EnumerateArray())
        {
            if (!item.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.Number ||
                !type.TryGetInt32(out var kind) || kind != 0 ||
                !item.TryGetProperty("songid", out var songId) || !songId.TryGetInt64(out var id) || id < 1 ||
                !item.TryGetProperty("songname", out var name) || name.ValueKind != JsonValueKind.String) continue;
            var title = name.GetString();
            var artist = item.TryGetProperty("singer", out var singers) && singers.ValueKind == JsonValueKind.Array
                ? string.Join("、", singers.EnumerateArray()
                    .Select(a => a.TryGetProperty("name", out var singer) && singer.ValueKind == JsonValueKind.String
                        ? singer.GetString() ?? "" : "").Where(value => value.Length > 0))
                : "";
            var paid = item.TryGetProperty("pay", out var pay) && pay.ValueKind == JsonValueKind.Object &&
                pay.TryGetProperty("payplay", out var flag) && flag.ValueKind == JsonValueKind.Number &&
                flag.TryGetInt32(out var payplay) && payplay == 1;
            if (!string.IsNullOrWhiteSpace(title)) songs.Add(new(id, title, artist, paid));
        }
        return songs;
    }

    private static async Task<List<Song>> SearchSmartBoxAsync(string query, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            "https://c.y.qq.com/splcloud/fcgi-bin/smartbox_new.fcg?format=json&inCharset=utf-8&outCharset=utf-8&key=" +
            Uri.EscapeDataString(query));
        request.Headers.Referrer = new Uri("https://y.qq.com/");
        using var response = await Catalog.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
        var songs = new List<Song>();
        if (!json.RootElement.TryGetProperty("data", out var data) ||
            !data.TryGetProperty("song", out var song) ||
            !song.TryGetProperty("itemlist", out var items) || items.ValueKind != JsonValueKind.Array)
            return songs;
        foreach (var item in items.EnumerateArray())
        {
            var idText = item.TryGetProperty("id", out var idValue) && idValue.ValueKind == JsonValueKind.String
                ? idValue.GetString() : null;
            var title = item.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
                ? name.GetString() : null;
            var artist = item.TryGetProperty("singer", out var singer) && singer.ValueKind == JsonValueKind.String
                ? singer.GetString() ?? "" : "";
            if (!long.TryParse(idText, out var id) || id < 1 || string.IsNullOrWhiteSpace(title)) continue;
            songs.Add(new(id, title, artist));
        }
        return songs;
    }

    internal static string Key(string value) => Regex.Replace(value.ToLowerInvariant(), @"[^\p{L}\p{N}]", "");
    internal static Song? Choose(string query, IEnumerable<Song> songs)
    {
        var key = Key(query);
        return songs.Select(s =>
        {
            var title = Key(s.Title);
            var artist = Key(s.Artist);
            int score = key == artist + title || key == artist + "的" + title || key == title + artist ? 100 :
                key == title ? 80 : key == artist || key == artist + "的歌" ? 65 :
                key.Length > 1 && title.StartsWith(key, StringComparison.Ordinal) ? 40 : 0;
            return (song: s, score);
        }).Where(x => x.score > 0).OrderByDescending(x => x.score).ThenBy(x => x.song.Paid)
            .Select(x => x.song).FirstOrDefault();
    }

    internal static Session? Find(GlobalSystemMediaTransportControlsSessionManager manager) =>
        manager.GetSessions().FirstOrDefault(x => x.SourceAppUserModelId.Equals("QQMusic.exe", StringComparison.OrdinalIgnoreCase)
            || x.SourceAppUserModelId.EndsWith(@"\QQMusic.exe", StringComparison.OrdinalIgnoreCase));

    internal static async Task<(State Status, Song Song)?> ReadAsync(Session? session)
    {
        if (session == null) return null;
        var properties = await session.TryGetMediaPropertiesAsync();
        var state = session.GetPlaybackInfo()?.PlaybackStatus;
        if (state == null || string.IsNullOrWhiteSpace(properties?.Title)) return null;
        return (state.Value, new Song(0, properties.Title, properties.Artist ?? ""));
    }

    internal static string ClientPath() =>
        new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }
            .Select(f => Path.Combine(Environment.GetFolderPath(f), "Tencent", "QQMusic", "QQMusic.exe"))
            .FirstOrDefault(File.Exists) ?? throw new FileNotFoundException("未找到 QQ 音乐客户端。");

    internal static void Dispatch(long id)
    {
        if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
        var start = new ProcessStartInfo(ClientPath()) { UseShellExecute = true };
        start.ArgumentList.Add("/playbysongid");
        start.ArgumentList.Add($"cmd_count==1&&id_0=={id}&&songtype_0==0");
        using var process = Process.Start(start);
    }

    internal string Suggest(string mood)
    {
        string[] list = mood switch
        {
            "开心" or "欢快" or "运动" or "动感" or "提神" or "摇滚" => ["倔强", "奔跑", "逆战", "海阔天空"],
            "助眠" or "舒缓" or "安静" or "睡觉" => ["月光", "梦中的婚礼", "夜的钢琴曲五"],
            "流行" or "热门" => ["稻香", "晴天", "小幸运", "告白气球", "夜曲", "演员"],
            "治愈" => ["小幸运", "宁夏", "暖暖", "稻香"],
            "抒情" => ["后来", "可惜不是你", "安静", "说好的幸福呢"],
            "经典" => ["海阔天空", "童年", "月亮代表我的心", "光辉岁月"],
            "民谣" => ["成都", "南山南", "理想三旬", "平凡之路"],
            "说唱" => ["双截棍", "稻香", "以父之名", "本草纲目"],
            "古风" => ["青花瓷", "发如雪", "兰亭序", "东风破"],
            "电子" => ["Faded", "Counting Stars", "Wake Me Up", "Something Just Like This"],
            "粤语" => ["海阔天空", "光辉岁月", "富士山下", "红日"],
            "英文" => ["Yesterday Once More", "Take Me Home Country Roads", "Shape of You", "Someone Like You"],
            "日系" => ["Lemon", "打上花火", "前前前世", "夜に駆ける"],
            "钢琴" or "轻音乐" => ["夜的钢琴曲五", "卡农", "天空之城", "梦中的婚礼"],
            "编程" or "专注" or "工作" or "学习" => ["卡农", "夜的钢琴曲五", "River Flows in You", "Experience"],
            _ => Suggestions
        };
        string pick;
        do { pick = list[_index++ % list.Length]; } while (pick == _last);
        return _last = pick;
    }

    internal async Task<string> ExecuteAsync(MusicRequest command, Action<string> progress, CancellationToken token)
    {
        var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(token);
        var session = Find(manager);
        var before = await ReadAsync(session);
        var action = command.Action;
        if (action == MusicAction.Status)
        {
            var status = before == null ? "还没有读到 QQ 音乐的曲目。" :
                (before.Value.Status == State.Playing ? "正在播放 " : "当前曲目 ") + before.Value.Song;
            if (_artist.Length > 0) status += $" · 偏好：{_artist}，待播 {_queue.Count} 首";
            return status;
        }
        if (action == MusicAction.Pause) _manualPaused = true;

        Song? target = null;
        Song? requested = null;
        Song? freeAlternative = null;
        List<Song> candidates = [];
        var fromQueue = false;
        var pausedExisting = false;
        async Task RestorePausedAsync()
        {
            if (!pausedExisting || session == null) return;
            try { await session.TryPlayAsync().AsTask(CancellationToken.None); }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { }
        }

        if (action is MusicAction.Play or MusicAction.Next)
        {
            if (session != null && before?.Status == State.Playing)
            {
                progress("正在切走当前曲目…");
                await session.TryPauseAsync().AsTask(token);
                pausedExisting = true;
            }
            if (action == MusicAction.Play)
            {
                _mood = command.Mood;
                if (command.Artist.Length > 0)
                {
                    if (!Key(_artist).Equals(Key(command.Artist), StringComparison.Ordinal)) _queue.Clear();
                    _artist = command.Artist;
                }
                else if (command.Queue is null)
                {
                    _artist = "";
                    _queue.Clear();
                }
                else
                {
                    _artist = "";
                    _queue.Clear();
                }
                if (command.Queue is { Length: > 0 })
                    foreach (var next in command.Queue) _queue.Enqueue(next);
            }

            string query;
            if (command.Query.Length > 0) query = command.Query;
            else if (_queue.Count > 0)
            {
                query = _queue.Peek();
                fromQueue = true;
            }
            else if (_artist.Length > 0) query = "";
            else query = Suggest(_mood);
            if (action == MusicAction.Play && command.Query.Length == 0 && command.Artist.Length == 0 &&
                command.Queue is null && query.Length > 0 && _artist.Length == 0 &&
                before?.Song.Title.StartsWith(query, StringComparison.Ordinal) == true)
                query = Suggest(_mood);

            try
            {
                if (query.Length > 0)
                {
                    progress(_artist.Length > 0 ? $"正在为你在 {_artist} 的歌里找《{query}》…" : $"正在为你点播《{query}》…");
                    candidates = await SearchCandidatesAsync(query, token);
                    target = Choose(query, candidates);
                    if (target == null && query.Contains('的'))
                    {
                        var parts = query.Split('的', 2);
                        if (parts.All(p => p.Length > 0))
                        {
                            candidates.AddRange(await SearchCandidatesAsync(string.Join(" ", parts), token));
                            target = Choose(string.Join(" ", parts), candidates);
                        }
                    }
                    if (target == null && query.EndsWith("的歌", StringComparison.Ordinal) && query.Length > 2)
                    {
                        var fallbackQuery = query[..^2];
                        candidates.AddRange(await SearchCandidatesAsync(fallbackQuery, token));
                        target = Choose(fallbackQuery, candidates);
                    }
                }
                else
                {
                    progress($"正在从 {_artist} 的歌里挑选下一首…");
                    candidates = await SearchCandidatesAsync(_artist, token);
                    var wantedArtist = Key(_artist);
                    target = candidates
                        .Where(song => song.Id > 0 && song.Title.Length > 0 &&
                            (Key(song.Title) != Key(_activeTitle)) &&
                            (Key(song.Artist).Contains(wantedArtist, StringComparison.Ordinal) ||
                             wantedArtist.Contains(Key(song.Artist), StringComparison.Ordinal)))
                        .OrderBy(song => Key(song.Artist) == wantedArtist ? 0 : 1)
                        .ThenBy(song => song.Paid).FirstOrDefault();
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException
                or KeyNotFoundException or FormatException or JsonException
                or System.Runtime.InteropServices.COMException)
            {
                await RestorePausedAsync();
                throw;
            }
            if (target == null)
            {
                if (pausedExisting)
                {
                    await RestorePausedAsync();
                    return $"没有匹配到“{query}”，已恢复正在播放的上一首。";
                }
                return query.Length > 0 ? $"没有匹配到“{query}”，没有改动当前播放。" :
                    $"没有找到可以播放的 {_artist} 歌曲，当前曲目没有改动。";
            }
            requested = target;
            if (target.Paid)
            {
                var wanted = Key(target.Title);
                freeAlternative = candidates
                    .Where(song => !song.Paid && song.Id != target.Id &&
                        (string.IsNullOrEmpty(target.Artist) || string.IsNullOrEmpty(song.Artist) ||
                         Key(song.Artist).Contains(Key(target.Artist), StringComparison.Ordinal) ||
                         Key(target.Artist).Contains(Key(song.Artist), StringComparison.Ordinal)) &&
                        (Key(song.Title).StartsWith(wanted, StringComparison.Ordinal) ||
                         wanted.StartsWith(Key(song.Title), StringComparison.Ordinal)))
                    .OrderBy(song => Math.Abs(Key(song.Title).Length - wanted.Length))
                    .FirstOrDefault();
            }
            token.ThrowIfCancellationRequested();
            try { Dispatch(target.Id); }
            catch
            {
                await RestorePausedAsync();
                throw;
            }
            progress($"正在确认 {target}");
        }
        else
        {
            if (session == null) return "QQ 音乐还没有可控制的播放会话。";
            if (action == MusicAction.Pause)
            {
                await session.TryPauseAsync().AsTask(token);
                _manualPaused = true;
            }
            else
            {
                await session.TryPlayAsync().AsTask(token);
                _manualPaused = false;
            }
        }

        async Task<(State Status, Song Song)?> ConfirmAsync(int polls)
        {
            for (var i = 0; i < polls; i++)
            {
                await Task.Delay(400, token);
                var current = await ReadAsync(Find(manager));
                if (current is not { } now) continue;
                if (action == MusicAction.Pause && now.Status == State.Paused) return now;
                if (action != MusicAction.Pause && now.Status == State.Playing &&
                    (target == null || Key(now.Song.Title) == Key(target.Title) &&
                    (string.IsNullOrEmpty(now.Song.Artist) || Key(target.Artist).Contains(Key(now.Song.Artist)))))
                    return now;
            }
            return null;
        }

        async Task FinishPlaybackAsync(Song played)
        {
            _activeTitle = played.Title;
            _last = played.Title;
            _manualPaused = false;
            if (fromQueue && _queue.Count > 0) _queue.Dequeue();
            if (_artist.Length > 0)
            {
                AppendArtistQueue(candidates, _artist, played.Title);
                if (_queue.Count == 0)
                {
                    try
                    {
                        var more = await SearchCandidatesAsync(_artist, token);
                        AppendArtistQueue(more, _artist, played.Title);
                    }
                    catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException
                        or KeyNotFoundException or InvalidOperationException) { }
                }
            }
            _supervise = _queue.Count > 0;
        }

        var confirmed = await ConfirmAsync(requested?.Paid == true ? 13 : 32);
        if (confirmed is { } confirmedNow)
        {
            if (action == MusicAction.Pause)
            {
                _manualPaused = true;
                return $"已暂停 {confirmedNow.Song}";
            }
            await FinishPlaybackAsync(confirmedNow.Song);
            return _queue.Count > 0
                ? $"正在播放 {confirmedNow.Song} · 后面还有 {_queue.Count} 首"
                : $"正在播放 {confirmedNow.Song}";
        }
        if (requested?.Paid == true && freeAlternative is { } alternative)
        {
            progress($"原版《{requested.Title}》需要会员或受版权限制，为你改放《{alternative.Title}》");
            target = alternative;
            Dispatch(alternative.Id);
            var fallback = await ConfirmAsync(24);
            if (fallback is { } played)
            {
                await FinishPlaybackAsync(played.Song);
                return $"原版需要会员或受版权限制，正在播放可用的 {played.Song}";
            }
        }
        if (pausedExisting && session != null && before is { } old)
        {
            var current = await ReadAsync(Find(manager));
            if (current is { } currentNow && currentNow.Status != State.Playing &&
                Key(currentNow.Song.Title) == Key(old.Song.Title))
                await RestorePausedAsync();
        }
        return requested != null
            ? $"已请求点播 {requested}，但 QQ 音乐没有开始播放。可能需要会员、歌曲受版权限制，或客户端尚未登录。"
            : "QQ 音乐尚未确认状态变化。";
    }

    private void AppendArtistQueue(IEnumerable<Song> songs, string artist, string exclude)
    {
        var wanted = Key(artist);
        foreach (var song in songs
                     .Where(song => song.Id > 0 && !song.Paid && song.Title.Length > 0 &&
                         Key(song.Title) != Key(exclude) &&
                         (Key(song.Artist).Contains(wanted, StringComparison.Ordinal) ||
                          wanted.Contains(Key(song.Artist), StringComparison.Ordinal)))
                     .OrderBy(song => Key(song.Artist) == wanted ? 0 : 1)
                     .DistinctBy(song => song.Id))
        {
            if (_queue.Count >= 5 ||
                _queue.Any(value => string.Equals(value, song.Title, StringComparison.OrdinalIgnoreCase))) continue;
            _queue.Enqueue(song.Title);
        }
    }

    /// <summary>
    /// QQ 音乐在曲目结束时会自动推荐下一首。连续播放偏好或显式歌单开启后，
    /// 一旦检测到客户端切到别的歌曲，立刻用我们确认过的队列接管。
    /// </summary>
    internal async Task<string?> SuperviseAsync(CancellationToken token)
    {
        if (!_supervise || _manualPaused) return null;
        var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(token);
        var session = Find(manager);
        var current = await ReadAsync(session);
        if (current == null || current.Value.Status != State.Playing) return null;
        if (_activeTitle.Length > 0 && Key(current.Value.Song.Title) == Key(_activeTitle)) return null;
        if (_queue.Count == 0 && _artist.Length == 0) { _supervise = false; return null; }
        return await ExecuteAsync(new(MusicAction.Next), _ => { }, token);
    }
}
