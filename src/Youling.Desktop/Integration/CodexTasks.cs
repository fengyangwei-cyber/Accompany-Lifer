using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Youling.Infrastructure.Windows.Cloud;

namespace Youling.Desktop.Integration;

internal static class CodexTasks
{
    private static readonly XNamespace Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    public static string ReadDocument(string file, bool allowEmpty = false)
    {
        if (new FileInfo(file).Length > 12_000_000) throw new InvalidDataException();
        var ext = Path.GetExtension(file).ToLowerInvariant();
        string text;
        if (ext == ".docx")
        {
            using var archive = ZipFile.OpenRead(file);
            var entry = archive.GetEntry("word/document.xml");
            if (entry == null || entry.Length > 8_000_000) throw new InvalidDataException();
            using var input = entry.Open();
            using var xml = XmlReader.Create(input, new XmlReaderSettings
                { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 8000000 });
            var doc = XDocument.Load(xml);
            text = string.Join("\n", doc.Descendants(Word + "p").Select(p =>
                string.Concat(p.Descendants(Word + "t").Select(t => t.Value))));
        }
        else if (ext is ".txt" or ".md") text = File.ReadAllText(file, new UTF8Encoding(false, true));
        else throw new InvalidDataException();
        if ((!allowEmpty && string.IsNullOrWhiteSpace(text)) || text.Length > 40000) throw new InvalidDataException();
        return text;
    }

    public static void SaveCopy(string path, string text)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".docx" or ".md" or ".txt")) throw new InvalidDataException();
        using var file = new FileStream(path, FileMode.CreateNew);
        if (ext != ".docx")
        {
            using var writer = new StreamWriter(file);
            writer.Write(text);
            return;
        }
        using var archive = new ZipArchive(file, ZipArchiveMode.Create);
        void Add(string name, string data)
        {
            using var writer = new StreamWriter(archive.CreateEntry(name).Open());
            writer.Write(data);
        }
        Add("[Content_Types].xml", """
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
            </Types>
            """);
        Add("_rels/.rels", """
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
            </Relationships>
            """);
        var body = new XElement(Word + "body", text.ReplaceLineEndings("\n").Split('\n').Select(line =>
            new XElement(Word + "p", new XElement(Word + "r", new XElement(Word + "t",
                new XAttribute(XNamespace.Xml + "space", "preserve"), line)))));
        Add("word/document.xml", new XElement(Word + "document", new XAttribute(XNamespace.Xmlns + "w", Word), body).ToString());
    }

    private static async Task<string> GenerateViaCloudAsync(string prompt, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var cloud = new DeepSeekTextClient();
        return await cloud.CompleteAsync(
            "你是桌面伙伴的创作与整理能力。只输出给用户看的结果，不展示工具、模型或过程，不声称修改了文件。",
            prompt, token);
    }

    internal static string ResolveCli()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenAI", "Codex", "bin");
        var folder = Directory.Exists(root) ? Directory.GetDirectories(root)
            .Select(d => Path.Combine(d, "codex.exe")).Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() : null;
        return folder ?? throw new FileNotFoundException("未找到 Codex 桌面版 CLI。");
    }

    public static async Task<string> RunAsync(string prompt, CancellationToken token)
    {
        string cli;
        try { cli = ResolveCli(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return await GenerateViaCloudAsync(prompt, token);
        }
        var root = Directory.CreateTempSubdirectory("YoulingTask-");
        var result = Path.Combine(root.FullName, "answer.txt");
        try
        {
            var start = new ProcessStartInfo(cli)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = root.FullName,
                RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = true,
                StandardInputEncoding = new UTF8Encoding(false)
            };
            foreach (var key in start.Environment.Keys.Where(k => k.StartsWith("YOULING_", StringComparison.OrdinalIgnoreCase)).ToArray())
                start.Environment.Remove(key);
            foreach (var arg in new[] { "exec", "--ignore-user-config", "--ephemeral", "--skip-git-repo-check",
                "--sandbox", "read-only", "--color", "never", "-o", result, "-" })
                start.ArgumentList.Add(arg);
            using var process = Process.Start(start) ?? throw new IOException();
            using var registration = token.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            });
            var output = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
            var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
            await process.StandardInput.WriteAsync(prompt.AsMemory(), token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(output, errors);
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0 || !File.Exists(result))
            {
                // 桌面版与独立 CLI 的登录状态可能不同。独立 CLI 未登录时，
                // 自动使用已经配置的 DeepSeek 完成同一任务，不再让用户二次登录。
                return await GenerateViaCloudAsync(prompt, token);
            }
            var answer = await File.ReadAllTextAsync(result, token);
            return !string.IsNullOrWhiteSpace(answer) ? answer.Trim() : throw new InvalidDataException();
        }
        finally
        {
            try { File.Delete(result); root.Delete(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
