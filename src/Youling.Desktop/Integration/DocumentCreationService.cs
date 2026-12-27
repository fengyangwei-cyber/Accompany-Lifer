using System.IO;
using System.Text.RegularExpressions;

namespace Youling.Desktop.Integration;

internal sealed record CreatedDocument(string Format, string Title, string Path, int Characters);

/// <summary>
/// 云端语义计划确定“生成哪种文档”后，由这里统一生成正文、写入新文件并回读验证。
/// 只创建新文件，不覆盖已有文档。
/// </summary>
internal static class DocumentCreationService
{
    // Explicitly named local files never need a planner or a remote text generator.
    internal static bool TryParseLiteral(string text, out CompanionActionPlan plan, out string content)
    {
        plan = new(CompanionPlanAction.Chat, 0);
        content = "";
        if (text.Length > 40000) return false;
        var input = Regex.Replace(text.Trim(),
            @"^([^，,。！!：:\r\n]{0,24}?(?:创建|新建|建立)(?:一个|个|一份)?(?:名为|叫做|叫))([\p{L}\p{N}_-]{1,40})的(?:文本)?文件(?=[，,。！!]|$)",
            "$1$2.txt", RegexOptions.None, TimeSpan.FromMilliseconds(150));
        var match = Regex.Match(input,
            @"^(?:鲸鲸[，, ]*)?(?:请你?|麻烦你)?(?:帮我|给我)?(?:在(?:我的)?(?:桌面|下载|文档)(?:上|文件夹|目录|里)?(?:帮我|给我)?)?" +
            @"(?:新建|创建|建立)(?:一个|一份|个)?(?:空白|空)?(?:文本文件|文件|文档)?[，, ]*(?:名称为|名字叫|名为|叫做|叫|文件名为)?[「《“""]?" +
            @"(?<name>[\p{L}\p{N}_\-· ][\p{L}\p{N}_\-· .]{0,47}\.(?<format>txt|md|docx))[」》”""]?(?:的)?(?:文本文件|文件|文档)?" +
            @"(?:[，, ]*(?:保存在|保存到|放在|放到)(?:我的)?(?:桌面|下载|文档)(?:上|文件夹|目录|里)?)?" +
            @"(?:[，, ]*(?:文件内容为|内容为|内容是|内容|写入|写上|正文)[：: ]*(?<body>.+)|[。！!]?)$",
            RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromMilliseconds(150));
        if (!match.Success) return false;
        var name = match.Groups["name"].Value.Trim();
        var instruction = input;
        if (match.Groups["body"].Success)
        {
            content = match.Groups["body"].Value;
            instruction = instruction[..match.Groups["body"].Index];
        }
        plan = new(CompanionPlanAction.CreateDocument, 1, Instruction: instruction,
            Format: match.Groups["format"].Value.ToLowerInvariant(), FileName: name);
        return true;
    }

    public static async Task<CreatedDocument> CreateAsync(
        string instruction,
        string format,
        string? fileName,
        DateTimeOffset now,
        CancellationToken token,
        Func<string, CancellationToken, Task<string>>? generate = null,
        string? outputDirectory = null, string? literal = null)
    {
        format = format.Trim().TrimStart('.').ToLowerInvariant();
        if (format is not ("docx" or "md" or "txt"))
            throw new ArgumentException("只支持生成 docx、md 或 txt 文档。", nameof(format));
        var cleanInstruction = instruction.Trim();
        if (cleanInstruction.Length is < 2 or > 1200)
            throw new ArgumentException("文档生成要求为空或过长。", nameof(instruction));

        generate ??= (prompt, stop) => CodexTasks.RunAsync(prompt, stop);
        var title = SafeStem(fileName, now);
        var directory = !string.IsNullOrWhiteSpace(outputDirectory)
            ? outputDirectory
            : ResolveOutputDirectory(cleanInstruction);
        if (string.IsNullOrWhiteSpace(directory)) throw new IOException("未找到目标文件夹。");
        token.ThrowIfCancellationRequested();

        var prompt =
            "请直接完成下面这份文档，输出可以放进最终文件的完整正文。只输出正文，不解释过程，不使用 Markdown 代码围栏，"
            + "不要声称已经创建或保存文件；表格用清晰的纯文本行表示。\n\n用户要求：" + cleanInstruction;
        var content = literal ?? (await generate(prompt, token)).Trim();
        if (content.Length > 40000 || literal == null && content.Length == 0)
            throw new InvalidDataException("生成的文档为空或超过 4 万字。");
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(directory);
        var path = NewPath(directory, title, format);
        var staging = Path.Combine(directory, $".jingjing-{Guid.NewGuid():N}.{format}");
        try
        {
            CodexTasks.SaveCopy(staging, content);
            var verify = CodexTasks.ReadDocument(staging, allowEmpty: literal != null);
            if (verify.ReplaceLineEndings("\n") != content.ReplaceLineEndings("\n"))
                throw new InvalidDataException("新文档回读内容不一致。");
            token.ThrowIfCancellationRequested();
            File.Move(staging, path, overwrite: false);
            return new(format, Path.GetFileNameWithoutExtension(path), path, content.Length);
        }
        finally
        {
            try { File.Delete(staging); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static string SafeStem(string? requested, DateTimeOffset now)
    {
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        var stem = new string((requested ?? "").Trim()
            .Select(character => invalid.Contains(character) || char.IsControl(character) ? ' ' : character)
            .ToArray())
            .Trim(' ', '.', '。');
        stem = string.Join(" ", stem.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (stem.EndsWith(".docx", StringComparison.OrdinalIgnoreCase) ||
            stem.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
            stem.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            stem = Path.GetFileNameWithoutExtension(stem);
        if (Regex.IsMatch(stem, @"^(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)", RegexOptions.IgnoreCase))
            stem = "_" + stem;
        if (stem.Length == 0) stem = "鲸鲸文档-" + now.ToString("yyyyMMdd-HHmmss");
        if (stem.Length > 48) stem = stem[..48].TrimEnd();
        return stem;
    }

    internal static string ResolveOutputDirectory(string instruction, string? planned = null)
    {
        if (Regex.IsMatch(instruction,
                @"(?:(?:保存|放|存|创建|生成|新建|写)(?:到|在|进|于)|在)(?:我的)?桌面(?:上|里|中|文件夹)?|桌面(?:上|里|中)?(?:创建|生成|保存|新建|放)"))
            return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (Regex.IsMatch(instruction,
                @"(?:(?:保存|放|存|创建|生成|新建|写)(?:到|在|进|于)|在)(?:我的)?下载(?:夹|目录|文件夹)?|下载(?:夹|目录|文件夹)?(?:创建|生成|保存|新建|放)"))
            return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
                is { Length: > 0 } profile
                ? Path.Combine(profile, "Downloads")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "有灵生成");
        if (Regex.IsMatch(instruction,
                @"(?:(?:保存|放|存|创建|生成|新建|写)(?:到|在|进|于)|在)(?:我的)?文档(?:文件夹|目录|里|中)?|文档(?:文件夹|目录)?(?:创建|生成|保存|新建|放)"))
            return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return planned == null
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "有灵生成")
            : ResolveOutputDirectory(planned);
    }

    private static string NewPath(string directory, string stem, string extension)
    {
        var path = Path.Combine(directory, stem + "." + extension);
        for (var index = 2; File.Exists(path) && index < 1000; index++)
            path = Path.Combine(directory, $"{stem}-{index}.{extension}");
        if (File.Exists(path)) throw new IOException("同名文档过多，无法创建新文件。");
        return path;
    }
}
