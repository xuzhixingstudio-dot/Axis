using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace UniHub.Daemon;

// Created only after the complete package was verified. No probing beside the service executable.
public sealed class VerifiedPlugin
{
    private readonly Lazy<Assembly> assembly;
    private readonly string entryType;

    internal VerifiedPlugin(PluginManifest manifest, Dictionary<string, byte[]> files,
        ITrustedPluginRoot root, DirectoryInfo folder)
    {
        entryType = manifest.EntryType;
        assembly = new(() => new PluginContext(manifest, files, root, folder)
            .LoadFromStream(new MemoryStream(files[manifest.Assembly], writable: false)));
    }

    public T Create<T>() where T : class
    {
        var type = assembly.Value.GetType(entryType, throwOnError: true)!;
        if (type.Assembly != assembly.Value || !typeof(T).IsAssignableFrom(type)) throw new InvalidCastException();
        return (T)Activator.CreateInstance(type)!;
    }

    private sealed class PluginContext : AssemblyLoadContext
    {
        private readonly Dictionary<string, byte[]> managed;
        private readonly Dictionary<string, string> native;
        private readonly Dictionary<string, byte[]> files;
        private readonly ITrustedPluginRoot root;
        private readonly DirectoryInfo folder;

        internal PluginContext(PluginManifest manifest, Dictionary<string, byte[]> files,
            ITrustedPluginRoot root, DirectoryInfo folder) : base(isCollectible: false)
        {
            this.files = files;
            this.root = root;
            this.folder = folder;
            managed = manifest.Managed.ToDictionary(name => Path.GetFileNameWithoutExtension(name),
                name => files[name], StringComparer.OrdinalIgnoreCase);
            native = manifest.Native.ToDictionary(name => Path.GetFileNameWithoutExtension(name),
                StringComparer.OrdinalIgnoreCase);
        }

        protected override Assembly Load(AssemblyName name)
        {
            var simple = name.Name ?? throw new FileLoadException();
            if (simple is "UniHub.Shared" or "UniHub.Transport" ||
                (simple == Path.GetFileName(simple) &&
                 File.Exists(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), simple + ".dll"))))
                return Default.LoadFromAssemblyName(name);
            if (!managed.TryGetValue(simple, out var bytes)) throw new FileLoadException(simple);
            return LoadFromStream(new MemoryStream(bytes, writable: false));
        }

        protected override nint LoadUnmanagedDll(string name)
        {
            var key = name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
            if (!native.TryGetValue(key, out var relative)) throw new DllNotFoundException(name);
            var file = new FileInfo(Path.Combine(folder.FullName, relative));
            for (var parent = file.Directory; parent != null; parent = parent.Parent)
            {
                InstalledPluginRoot.RejectLink(parent);
                if (parent.FullName.Length >= folder.FullName.Length) root.RequireAdministratorProtection(parent);
            }
            InstalledPluginRoot.RejectLink(file);
            root.RequireAdministratorProtection(file);
            using var handle = file.Open(FileMode.Open, FileAccess.Read, FileShare.Read);
            var bytes = files[relative];
            if (handle.Length != bytes.Length) throw new InvalidDataException(name);
            byte[] current = new byte[bytes.Length];
            handle.ReadExactly(current);
            if (!current.AsSpan().SequenceEqual(bytes)) throw new InvalidDataException(name);
            const uint searchSystem32 = 0x800;
            var module = LoadLibraryExW(file.FullName, 0, searchSystem32);
            return module != 0 ? module : throw new DllNotFoundException(name);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern nint LoadLibraryExW(string path, nint file, uint flags);
    }
}
