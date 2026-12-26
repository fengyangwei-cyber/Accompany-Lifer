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
    public static async Task<CreatedDocument> CreateAsync(
        string instruction,
        string format,
        string? fileName,
        DateTimeOffset now,
        CancellationToken token,
        Func<string, CancellationToken, Task<string>>? generate = null,
        string? outputDirectory = null)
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
        Directory.CreateDirectory(directory);
        var path = NewPath(directory, title, format);

        var prompt =
            "请直接完成下面这份文档，输出可以放进最终文件的完整正文。只输出正文，不解释过程，不使用 Markdown 代码围栏，"
            + "不要声称已经创建或保存文件；表格用清晰的纯文本行表示。\n\n用户要求：" + cleanInstruction;
        var content = (await generate(prompt, token)).Trim();
        if (content.Length is < 2 or > 40000)
            throw new InvalidDataException("生成的文档为空或超过 4 万字。");
        token.ThrowIfCancellationRequested();
        CodexTasks.SaveCopy(path, content);
        var verify = CodexTasks.ReadDocument(path).ReplaceLineEndings("\n").Trim();
        if (!string.Equals(verify, content.ReplaceLineEndings("\n").Trim(), StringComparison.Ordinal))
        {
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw new InvalidDataException("新文档回读内容不一致。");
        }
        return new(format, title, path, content.Length);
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
        if (stem.Length == 0) stem = "有灵文档-" + now.ToString("yyyyMMdd-HHmmss");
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
