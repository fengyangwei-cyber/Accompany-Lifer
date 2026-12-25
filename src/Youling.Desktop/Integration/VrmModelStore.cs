using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Youling.Gateway.Protocol;

namespace Youling.Desktop.Integration;

internal sealed record VrmModelInfo(
    string StoredFile,
    string DisplayName,
    IReadOnlyList<string> Authors,
    string LicenseUrl,
    string CommercialUsage,
    string Modification,
    string Redistribution,
    long FileSize);

/// <summary>
/// 将用户明确选择的授权 VRM/GLB 复制到本机模型目录，并读取文件内嵌的 VRM 许可元数据。
/// </summary>
internal static class VrmModelStore
{
    public static string ModelsDirectory => Path.Combine(CloudPreferences.DirectoryPath, "models");

    public static VrmModelInfo Import(string sourcePath, string? knownArchetype = null)
    {
        var full = Path.GetFullPath(sourcePath);
        var extension = Path.GetExtension(full).ToLowerInvariant();
        if (extension is not (".vrm" or ".glb")) throw new InvalidDataException("请选择 .vrm 或 .glb 文件。");
        var length = new FileInfo(full).Length;
        if (length is < 128 or > 128L * 1024 * 1024) throw new InvalidDataException("模型需在 128 MB 以内。");
        Directory.CreateDirectory(ModelsDirectory);
        using var stream = File.OpenRead(full);
        var hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        var stored = hash[..20] + extension;
        var target = Path.Combine(ModelsDirectory, stored);
        if (!File.Exists(target)) File.Copy(full, target, false);
        var metadata = ReadMetadata(full);
        return new VrmModelInfo(stored,
            metadata.Name is { Length: > 0 } ? metadata.Name : Path.GetFileNameWithoutExtension(full),
            metadata.Authors ?? [], metadata.LicenseUrl, metadata.Commercial, metadata.Modification,
            metadata.Redistribution, length);
    }

    public static bool IsStored(string? file) =>
        !string.IsNullOrWhiteSpace(file) && File.Exists(Path.Combine(ModelsDirectory, Path.GetFileName(file)));

    private static VrmMetadata ReadMetadata(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: false);
            if (reader.ReadUInt32() != 0x46546C67) return new();
            reader.ReadUInt32();
            reader.ReadUInt32();
            var jsonLength = reader.ReadUInt32();
            if (jsonLength is 0 or > 8_000_000 || reader.ReadUInt32() != 0x4E4F534A) return new();
            var json = reader.ReadBytes((int)jsonLength);
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("extensions", out var extensions)) return new();
            if (extensions.TryGetProperty("VRMC_vrm", out var vrm1) &&
                vrm1.TryGetProperty("meta", out var meta1))
                return ReadVrm1(meta1);
            if (extensions.TryGetProperty("VRM", out var vrm0) &&
                vrm0.TryGetProperty("meta", out var meta0))
                return ReadVrm0(meta0);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException
            or EndOfStreamException) { }
        return new();
    }

    private static VrmMetadata ReadVrm1(JsonElement meta)
    {
        var authors = new List<string>();
        if (meta.TryGetProperty("authors", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var item in list.EnumerateArray())
                if (item.GetString() is { Length: > 0 } author) authors.Add(author);
        return new(
            String(meta, "name"),
            authors,
            String(meta, "licenseUrl") ?? "",
            String(meta, "commercialUsage") ?? "unknown",
            String(meta, "modification") ?? "unknown",
            meta.TryGetProperty("allowRedistribution", out var redistributionId)
                ? (redistributionId.ValueKind == JsonValueKind.True ? "allowed" : "not allowed") : "unknown");
    }

    private static VrmMetadata ReadVrm0(JsonElement meta) =>
        new(String(meta, "title"), [String(meta, "author") ?? ""],
            String(meta, "otherLicenseUrl") ?? "",
            String(meta, "commercialUssageName") ?? "unknown", "see license", "unknown");

    private static string? String(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    private sealed record VrmMetadata(string? Name = null, IReadOnlyList<string>? Authors = null,
        string LicenseUrl = "", string Commercial = "unknown", string Modification = "unknown",
        string Redistribution = "unknown");
}
