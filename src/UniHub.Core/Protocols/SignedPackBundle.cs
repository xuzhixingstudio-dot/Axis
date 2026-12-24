using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

[assembly: InternalsVisibleTo("UniHub.Core.Tests")]

namespace UniHub.Core.Protocols;

/// <summary>
/// A complete, immutable identification snapshot. The existing matcher only grants write
/// candidacy to BuiltIn. Project these packs as User, never as built-in adapter authority.
/// </summary>
public sealed class VerifiedBundle
{
    internal VerifiedBundle(long version, DateTimeOffset published, ImmutableArray<DevicePack> packs)
        => (BundleVersion, PublishedUtc, Report) = (version, published, new(packs, []));

    public long BundleVersion { get; }
    public DateTimeOffset PublishedUtc { get; }
    public PackLoadReport Report { get; }
}

/// <summary>
/// verified-packs.bundle.json is {"algorithm":"es256-sha256","payload":{...},"signature":"..."}.
/// Sign the exact UTF-8 payload object (including braces and internal whitespace) with
/// ECDSA P-256 / SHA-256. Signature is base64 IEEE P1363 r||s, 64 bytes.
/// Payload fields: positive integer bundleVersion, ISO 8601 publishedUtc ending in Z,
/// and packs, an array of inline v1 device pack objects. No archive or file names.
/// The host embeds a base64 DER SubjectPublicKeyInfo in AssemblyMetadata("UniHub.PackSigningKey", ...).
/// Use a dedicated, existing local directory protected from untrusted changes, including
/// its parents. The signed snapshot is also the durable rollback floor. Protect it from
/// deletion/replacement and keep it separate from the loose user and built-in directories.
/// </summary>
public sealed class SignedPackBundle
{
    public const string FileName = "verified-packs.bundle.json";
    public const string Algorithm = "es256-sha256";
    private const int MaxBytes = 4 * 1024 * 1024;
    private readonly string root;
    private readonly byte[] publicKey;

    public SignedPackBundle(string directory) : this(directory, EmbeddedKey()) { }

    private static byte[] EmbeddedKey()
    {
        var pin = Assembly.GetEntryAssembly()?.GetCustomAttributes<AssemblyMetadataAttribute>()
            .SingleOrDefault(a => a.Key == "UniHub.PackSigningKey")?.Value;
        if (string.IsNullOrWhiteSpace(pin))
            throw new CryptographicException("Missing embedded maintainer key.");
        return Convert.FromBase64String(pin);
    }

    // Only the test assembly can supply an ephemeral pin. Never take a key from a download.
    internal SignedPackBundle(string directory, ReadOnlySpan<byte> maintainerKey)
    {
        if (!Path.IsPathFullyQualified(directory) || directory.Replace('\\', '/').StartsWith("//", StringComparison.Ordinal))
            throw new InvalidDataException("Expected an absolute local directory.");
        var parts = directory[Path.GetPathRoot(directory)!.Length..].Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(p => p.EndsWith('.') || p.EndsWith(' ') || p.Contains(':')))
            throw new InvalidDataException("Invalid directory or traversal.");
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        CheckRoot();
        publicKey = maintainerKey.ToArray();
        using var key = OpenKey();
    }

    private ECDsa OpenKey()
    {
        var key = ECDsa.Create();
        try
        {
            key.ImportSubjectPublicKeyInfo(publicKey, out int read);
            if (read != publicKey.Length ||
                key.ExportParameters(false).Curve.Oid.Value != ECCurve.NamedCurves.nistP256.Oid.Value)
                throw new CryptographicException("Expected a P-256 public key.");
            return key;
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    // The non-elevated host owns the endpoint, HTTP client, timeout and refresh schedule.
    public async Task<VerifiedBundle> SyncAsync(HttpClient client, Uri endpoint, CancellationToken cancellation = default)
    {
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme != Uri.UriSchemeHttps || endpoint.UserInfo.Length != 0)
            throw new ArgumentException("Expected an HTTPS bundle endpoint.", nameof(endpoint));
        using var response = await client.GetAsync(endpoint, HttpCompletionOption.ResponseHeadersRead, cancellation)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri is { } final && final.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("Insecure redirect.");
        await response.Content.LoadIntoBufferAsync(MaxBytes, cancellation).ConfigureAwait(false);
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellation).ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        return Install(bytes);
    }

    public VerifiedBundle Install(ReadOnlySpan<byte> bundle)
    {
        CheckLength(bundle.Length);
        var bytes = bundle.ToArray(); // Persist exactly the bytes we verified.
        var next = Verify(bytes);
        var target = Path.Combine(root, FileName);
        var gate = target + ".lock";
        CheckRoot();
        CheckFile(gate);
        // Keep the lock file so processes always lock the same inode. Contention fails closed.
        using var writer = new FileStream(gate, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        CheckRoot();
        CheckFile(gate);
        var current = Load();
        if (current != null && (next.BundleVersion <= current.BundleVersion || next.PublishedUtc <= current.PublishedUtc))
            throw new InvalidDataException("Bundle version and publication time must both increase.");

        var temp = Path.Combine(root, $".{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            CheckRoot();
            if (!CheckFile(temp) || CheckFile(target) != (current != null))
                throw new InvalidDataException("Bundle store changed.");
            // On Windows an overwrite move fails while a reader still holds the old snapshot.
            // Replace preserves those handles. The first install must never overwrite a new file.
            if (current is null) File.Move(temp, target);
            else File.Replace(temp, target, destinationBackupFileName: null);
            created = false;
            return next;
        }
        finally
        {
            if (created)
            {
                CheckRoot();
                if (CheckFile(temp)) File.Delete(temp);
            }
        }
    }

    public VerifiedBundle? Load()
    {
        CheckRoot();
        var target = Path.Combine(root, FileName);
        if (!CheckFile(target)) return null;
        using var file = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        CheckRoot();
        CheckFile(target);
        long length = file.Length;
        CheckLength(length);
        var bytes = new byte[length];
        file.ReadExactly(bytes);
        return Verify(bytes);
    }

    private VerifiedBundle Verify(byte[] bytes)
    {
        using var doc = JsonDocument.Parse(bytes, new() { AllowDuplicateProperties = false, MaxDepth = 12 });
        var envelope = doc.RootElement;
        if (envelope.ValueKind != JsonValueKind.Object || envelope.EnumerateObject().Count() != 3 ||
            !envelope.TryGetProperty("algorithm", out var algorithm) || algorithm.ValueKind != JsonValueKind.String ||
            algorithm.GetString() != Algorithm ||
            !envelope.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object ||
            !envelope.TryGetProperty("signature", out var encoded) || encoded.ValueKind != JsonValueKind.String ||
            !encoded.TryGetBytesFromBase64(out var signature) || signature.Length != 64)
            throw new InvalidDataException("Invalid or unsigned bundle envelope.");

        using var key = OpenKey();
        if (!key.VerifyData(Encoding.UTF8.GetBytes(payload.GetRawText()), signature, HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
            throw new CryptographicException("Invalid maintainer signature.");

        if (payload.EnumerateObject().Count() != 3 ||
            !payload.TryGetProperty("bundleVersion", out var v) || v.ValueKind != JsonValueKind.Number ||
            !v.TryGetInt64(out long version) || version <= 0 ||
            !payload.TryGetProperty("publishedUtc", out var utc) || utc.ValueKind != JsonValueKind.String ||
            !utc.TryGetDateTimeOffset(out var published) || !utc.GetString()!.EndsWith('Z') ||
            !payload.TryGetProperty("packs", out var packs) || packs.ValueKind != JsonValueKind.Array ||
            packs.GetArrayLength() is < 1 or > 256)
            throw new InvalidDataException("Invalid bundle metadata or pack count.");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var result = ImmutableArray.CreateBuilder<DevicePack>();
        foreach (var item in packs.EnumerateArray())
        {
            var raw = Encoding.UTF8.GetBytes(item.GetRawText());
            if (raw.Length > 128 * 1024) throw new InvalidDataException("Pack exceeds 128 KiB.");
            var pack = DevicePackParser.Parse(raw, PackSource.User);
            if (!ids.Add(pack.Id) || pack.Rules.Any(r => ProtocolMatcher.Blocked(r.Vid, r.Pid)))
                throw new InvalidDataException("Duplicate pack or forbidden VID/PID.");
            result.Add(pack);
        }
        return new(version, published, result.ToImmutable());
    }

    private static void CheckLength(long length)
    {
        if (length is <= 0 or > MaxBytes) throw new InvalidDataException("Invalid bundle size.");
    }

    private void CheckRoot()
    {
        var path = Path.GetPathRoot(root)!;
        CheckDirectory(path);
        foreach (var part in root[path.Length..].Split(Path.DirectorySeparatorChar))
        {
            path = Path.Combine(path, part);
            CheckDirectory(path);
        }

        static void CheckDirectory(string path)
        {
            if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                throw new InvalidDataException("Expected a directory without reparse points.");
        }
    }

    private static bool CheckFile(string path)
    {
        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (FileNotFoundException) { return false; }
        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException("Unexpected directory or reparse point.");
        return true;
    }
}
