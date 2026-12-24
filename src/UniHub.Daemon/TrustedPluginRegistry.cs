using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UniHub.Daemon;

// Comes from the host, outside Plugins. Digests cover the exact on-disk bytes, including manifest.json.
public sealed record TrustedPlugin(string Id, Dictionary<string, string> Sha256);

internal sealed record PluginManifest(string Assembly, string EntryType, string[] Managed, string[] Native,
    string[] Configuration, string[] Schema);

public sealed class TrustedPluginRegistry
{
    private static readonly JsonSerializerOptions Json = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    internal static T Parse<T>(byte[] bytes) => JsonSerializer.Deserialize<T>(bytes, Json) ?? throw new JsonException();

    public ImmutableDictionary<string, VerifiedPlugin> Plugins { get; }

    public TrustedPluginRegistry(ITrustedPluginRoot root, IEnumerable<TrustedPlugin> inventory)
    {
        var plugins = ImmutableDictionary.CreateBuilder<string, VerifiedPlugin>(StringComparer.OrdinalIgnoreCase);
        var directory = new DirectoryInfo(root.DirectoryPath);
        foreach (var entry in inventory)
        {
            if (entry == null) throw new InvalidDataException();
            CheckPath(entry.Id, single: true);
            for (var parent = directory; parent != null; parent = parent.Parent)
                InstalledPluginRoot.RejectLink(parent);
            root.RequireAdministratorProtection(directory);
            var folder = new DirectoryInfo(Path.Combine(directory.FullName, entry.Id));
            var expected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, digest) in entry.Sha256)
            {
                CheckPath(name);
                if (digest?.Length != 64 || !expected.TryAdd(name, digest)) throw new InvalidDataException(name);
            }
            var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            VerifyTree(root, folder, folder, expected, files);
            if (expected.Count != files.Count || !files.TryGetValue("manifest.json", out var manifestBytes))
                throw new InvalidDataException("Missing registered files.");
            var manifest = Parse<PluginManifest>(manifestBytes);
            var declared = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "manifest.json" };
            foreach (var path in new[] { manifest.Assembly }.Concat(manifest.Managed).Concat(manifest.Native)
                .Concat(manifest.Configuration).Concat(manifest.Schema))
            {
                CheckPath(path);
                if (!declared.Add(path)) throw new InvalidDataException(path);
            }
            if (!declared.SetEquals(files.Keys)) throw new InvalidDataException("Incomplete plugin manifest.");
            plugins.Add(entry.Id, new VerifiedPlugin(manifest, files, root, folder));
        }
        Plugins = plugins.ToImmutable();
    }

    private static void VerifyTree(ITrustedPluginRoot root, DirectoryInfo folder, DirectoryInfo current,
        Dictionary<string, string> expected, Dictionary<string, byte[]> files)
    {
        InstalledPluginRoot.RejectLink(current);
        root.RequireAdministratorProtection(current);
        foreach (var child in current.EnumerateFileSystemInfos())
        {
            InstalledPluginRoot.RejectLink(child);
            if (child is DirectoryInfo sub)
            {
                VerifyTree(root, folder, sub, expected, files);
                continue;
            }
            var name = Path.GetRelativePath(folder.FullName, child.FullName).Replace('\\', '/');
            if (!expected.TryGetValue(name, out string? digest)) throw new InvalidDataException(name);
            root.RequireAdministratorProtection(child);
            var bytes = File.ReadAllBytes(child.FullName);
            if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(digest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"SHA-256 mismatch: {name}");
            files.Add(name, bytes);
        }
    }

    private static void CheckPath(string path, bool single = false)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\\') || single && path.Contains('/') ||
            path.Split('/').Any(part => part is "" or "." or ".." || part.EndsWith('.') || part.EndsWith(' ') ||
                part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            throw new InvalidDataException($"Invalid plugin path: {path}");
    }
}
