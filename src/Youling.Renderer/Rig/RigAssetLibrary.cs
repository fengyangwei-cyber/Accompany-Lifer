using System.Text.Json;

namespace Youling.Renderer.Rig;

public sealed class RigAssetLibrary
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public async ValueTask<RigManifest> LoadAsync(
        string rigDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rigDirectory);
        var root = Path.GetFullPath(rigDirectory);
        var manifestPath = Path.Combine(root, "rig.json");
        await using var stream = new FileStream(
            manifestPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 8192,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        var manifest = await JsonSerializer.DeserializeAsync<RigManifest>(
            stream,
            SerializerOptions,
            cancellationToken).ConfigureAwait(false);
        var issues = RigManifestValidator.Validate(manifest);
        if (issues.Count > 0 || manifest is null)
        {
            throw new InvalidDataException(
                $"Rig manifest is invalid: {string.Join("; ", issues.Select(issue => $"{issue.Code}: {issue.Message}"))}");
        }

        foreach (var part in manifest.Parts)
        {
            var assetPath = ResolveInsideRoot(root, part.AssetPath);
            if (!File.Exists(assetPath))
            {
                throw new FileNotFoundException(
                    $"Rig part '{part.Id}' references a missing asset.",
                    assetPath);
            }
        }

        return manifest;
    }

    public string ResolvePartAsset(string rigDirectory, RigManifest manifest, string partId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rigDirectory);
        ArgumentNullException.ThrowIfNull(manifest);

        var part = manifest.Parts.FirstOrDefault(item => item.Id == partId) ??
                   throw new KeyNotFoundException($"Part '{partId}' does not exist.");
        return ResolveInsideRoot(Path.GetFullPath(rigDirectory), part.AssetPath);
    }

    private static string ResolveInsideRoot(string root, string relativePath)
    {
        var combined = Path.GetFullPath(Path.Combine(root, relativePath));
        var rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        if (!combined.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Rig asset path escapes its local asset root.");
        }

        return combined;
    }
}

