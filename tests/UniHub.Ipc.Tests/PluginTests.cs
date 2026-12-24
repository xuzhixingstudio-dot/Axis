using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using UniHub.Daemon;

namespace UniHub.Ipc.Tests;

public sealed class PluginTests : ITrustedPluginRoot, IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("UniHub.Tests.");
    public string DirectoryPath => root.FullName;
    private string Package => Path.Combine(DirectoryPath, "sample");
    private readonly TrustedPlugin entry = new("sample", []);
    private bool protectedDirectory = true;

    public PluginTests()
    {
        Directory.CreateDirectory(Path.Combine(Package, "bin"));
        File.Copy(typeof(PluginTests).Assembly.Location, Path.Combine(Package, "sample.dll"));
        foreach (var path in new[] { "bin/native.dll", "managed.dll", "config.json", "schema.json" })
            File.WriteAllText(Path.Combine(Package, path), "{}");
        WriteManifest();
        foreach (var path in Directory.GetFiles(Package, "*", SearchOption.AllDirectories))
            entry.Sha256.Add(Path.GetRelativePath(Package, path).Replace('\\', '/'), Hash(path));
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private void WriteManifest(string assembly = "sample.dll")
    {
        var json = JsonSerializer.Serialize(new
        {
            assembly,
            entryType = typeof(ExamplePlugin).FullName,
            managed = new[] { "managed.dll" },
            native = new[] { "bin/native.dll" },
            configuration = new[] { "config.json" },
            schema = new[] { "schema.json" }
        });
        File.WriteAllText(Path.Combine(Package, "manifest.json"), json);
    }

    void ITrustedPluginRoot.RequireAdministratorProtection(FileSystemInfo item)
    {
        if (!protectedDirectory) throw new UnauthorizedAccessException();
    }

    private TrustedPluginRegistry Scan() => new(this, [entry]);

    [Fact]
    public void LoaderCannotFallBackToUndeclaredHostDependencies()
    {
        using var plugin = Scan().Plugins["sample"].Create<IDisposable>();
        var context = AssemblyLoadContext.GetLoadContext(plugin.GetType().Assembly)!;
        var hostAssembly = typeof(TrustedPluginRegistry).Assembly.GetName();
        Assert.Throws<FileLoadException>(() => context.LoadFromAssemblyName(hostAssembly));
    }

    [Fact]
    public void VerifiedActivationUsesCheckedBytesAndRequiresRestartForNewInventory()
    {
        var plugin = Scan().Plugins["sample"];
        File.WriteAllText(Path.Combine(Package, "sample.dll"), "replaced");
        using var instance = plugin.Create<IDisposable>();
        Assert.Equal(typeof(ExamplePlugin).FullName, instance.GetType().FullName);
        Assert.NotSame(typeof(ExamplePlugin).Assembly, instance.GetType().Assembly);
        Assert.Throws<InvalidDataException>(() => Scan());
    }

    [Theory]
    [InlineData("manifest.json")]
    [InlineData("sample.dll")]
    [InlineData("managed.dll")]
    [InlineData("bin/native.dll")]
    [InlineData("config.json")]
    [InlineData("schema.json")]
    public void DetectsTamperingOfEachPart(string path)
    {
        File.AppendAllText(Path.Combine(Package, path), " ");
        Assert.Throws<InvalidDataException>(() => Scan());
    }

    [Fact]
    public void RejectsUnprotectedDirectory()
    {
        protectedDirectory = false;
        Assert.Throws<UnauthorizedAccessException>(() => Scan());
    }

    [Fact]
    public void RejectsMissingOrAdditionalFiles()
    {
        File.WriteAllText(Path.Combine(Package, "extra.dll"), "x");
        Assert.Throws<InvalidDataException>(() => Scan());
        File.Delete(Path.Combine(Package, "extra.dll"));
        File.Delete(Path.Combine(Package, "bin/native.dll"));
        Assert.Throws<InvalidDataException>(() => Scan());
    }

    [Fact]
    public void PluginCannotAuthorizeItsOwnDependencies()
    {
        entry.Sha256.Remove("bin/native.dll");
        Assert.Throws<InvalidDataException>(() => Scan());
    }

    [Theory]
    [InlineData("../escape.dll")]
    [InlineData("bin/../../escape.dll")]
    [InlineData(@"C:\escape.dll")]
    [InlineData(@"\\server\share\file")]
    [InlineData("sample.dll:stream")]
    [InlineData("/absolute")]
    public void RejectsEscapeEvenWhenManifestHashMatches(string path)
    {
        WriteManifest(path);
        entry.Sha256["manifest.json"] = Hash(Path.Combine(Package, "manifest.json"));
        Assert.Throws<InvalidDataException>(() => Scan());
        entry.Sha256.Add(path, new string('0', 64));
        Assert.Throws<InvalidDataException>(() => Scan());
    }

    [Fact]
    public void RejectsRealJunctionBeforeFollowingIt()
    {
        string dest = root.CreateSubdirectory("outside").FullName;
        string link = Directory.CreateDirectory(Path.Combine(Package, "jump")).FullName;
        CreateJunction(link, dest);
        try
        {
            Assert.True(File.GetAttributes(link).HasFlag(FileAttributes.ReparsePoint));
            Assert.Throws<InvalidDataException>(() => Scan());
        }
        finally { Directory.Delete(link); }
    }

    // Directory junctions do not need developer mode or the symbolic-link privilege.
    private static void CreateJunction(string path, string target)
    {
        using var handle = CreateFileW(path, 0x40000000, 0, 0, 3, 0x02200000, 0);
        byte[] substitute = Encoding.Unicode.GetBytes(@"\??\" + target);
        byte[] display = Encoding.Unicode.GetBytes(target);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(0xA0000003u);
        writer.Write((ushort)(12 + substitute.Length + display.Length));
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        writer.Write((ushort)substitute.Length);
        writer.Write((ushort)(substitute.Length + 2));
        writer.Write((ushort)display.Length);
        writer.Write(substitute);
        writer.Write((ushort)0);
        writer.Write(display);
        writer.Write((ushort)0);
        Assert.True(DeviceIoControl(handle, 0x900A4, stream.ToArray(), (int)stream.Length, 0, 0, out _, 0));
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security,
        uint creation, uint flags, nint template);

    [DllImport("kernel32.dll")]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] data, int length,
        nint output, int size, out int count, nint overlapped);

    public void Dispose() => root.Delete(recursive: true);
}

public sealed class ExamplePlugin : IDisposable
{
    public void Dispose() { }
}
