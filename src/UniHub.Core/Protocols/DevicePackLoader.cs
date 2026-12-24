using System.Collections.Immutable;
using System.Text.Json;

namespace UniHub.Core.Protocols;

public sealed record PackDiagnostic(PackSource Source, string FileName, string Message);
public sealed record PackLoadReport(ImmutableArray<DevicePack> Packs, ImmutableArray<PackDiagnostic> Diagnostics);

/// <summary>Call Load again after a directory change. Every report is an independent immutable snapshot.</summary>
public sealed class DevicePackLoader(string? builtInDirectory = null, string? userDirectory = null)
{
    private const int MaxPackBytes = 128 * 1024;

    public PackLoadReport Load()
    {
        var packs = new Dictionary<string, DevicePack>(StringComparer.Ordinal);
        var diagnostics = ImmutableArray.CreateBuilder<PackDiagnostic>();
        LoadDirectory(builtInDirectory ?? Path.Combine(AppContext.BaseDirectory, "protocols", "packs"),
            PackSource.BuiltIn);
        LoadDirectory(userDirectory ?? Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "UniHub", "packs"), PackSource.User);
        return new([.. packs.Values.OrderBy(p => p.Id, StringComparer.Ordinal)], diagnostics.ToImmutable());

        void LoadDirectory(string directory, PackSource source)
        {
            try
            {
                var root = LocalDirectory(directory);
                CheckDirectory(root);
                foreach (var path in Directory.EnumerateFileSystemEntries(root, "*.json").Order(StringComparer.Ordinal))
                {
                    var name = Path.GetFileName(path);
                    try
                    {
                        if (!Path.GetExtension(name).Equals(".json", StringComparison.OrdinalIgnoreCase) ||
                            Path.GetDirectoryName(path) != root || name.Contains(':'))
                            throw new InvalidDataException("Expected a direct JSON child.");
                        var pack = DevicePackParser.Parse(ReadPack(root, path), source);
                        if (packs.TryGetValue(pack.Id, out var existing) && existing.Source == source)
                            throw new InvalidDataException($"Duplicate pack id '{pack.Id}' in this directory.");
                        packs[pack.Id] = pack;
                    }
                    catch (Exception ex) when (Recoverable(ex))
                    {
                        diagnostics.Add(new(source, name, ex.Message));
                    }
                }
            }
            catch (Exception ex) when (source == PackSource.User &&
                ex is DirectoryNotFoundException or FileNotFoundException)
            {
                // A user need not have created the extension directory yet.
            }
            catch (Exception ex) when (Recoverable(ex))
            {
                diagnostics.Add(new(source, "", ex.Message));
            }
        }
    }

    private static bool Recoverable(Exception ex) => ex is IOException or UnauthorizedAccessException or
        InvalidDataException or JsonException or ArgumentException or NotSupportedException or InvalidOperationException;

    private static string LocalDirectory(string directory)
    {
        if (!Path.IsPathFullyQualified(directory) || directory.Replace('\\', '/').StartsWith("//", StringComparison.Ordinal))
            throw new InvalidDataException("Expected an absolute local pack directory.");
        var parts = directory[Path.GetPathRoot(directory)!.Length..].Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(p => p.EndsWith('.') || p.EndsWith(' ') || p.Contains(':')))
            throw new InvalidDataException("Invalid pack directory or path traversal.");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
    }

    private static void CheckDirectory(string directory)
    {
        // Walk from the volume down, so we do not enumerate through a junction in a parent.
        var path = Path.GetPathRoot(directory)!;
        CheckAttributes(path, true);
        foreach (var part in directory[path.Length..].Split(Path.DirectorySeparatorChar))
        {
            path = Path.Combine(path, part);
            CheckAttributes(path, true);
        }
    }

    private static void CheckAttributes(string path, bool directory)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Reparse points are not allowed.");
        if (attributes.HasFlag(FileAttributes.Directory) != directory)
            throw new InvalidDataException("Unexpected file type.");
    }

    private static byte[] ReadPack(string root, string path)
    {
        CheckDirectory(root);
        CheckAttributes(path, false);
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        CheckDirectory(root);
        CheckAttributes(path, false);
        long length = file.Length;
        if (length is <= 0 or > MaxPackBytes)
            throw new InvalidDataException($"Pack size must be 1..{MaxPackBytes} bytes.");
        var bytes = new byte[length];
        file.ReadExactly(bytes);
        return bytes;
    }
}
