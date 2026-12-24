using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace UniHub.Adapter.Telemetry.Tests;

// Run the actual package gate on disposable, non-executable fixtures. Never run setup.
public sealed class InstallerTests : IDisposable
{
    private readonly DirectoryInfo payload = Directory.CreateTempSubdirectory("UniHub package ");

    public InstallerTests()
    {
        CopyProtocols();
        CopyDependencies();
        foreach (string library in new[] { "hostfxr", "hostpolicy", "coreclr", "Microsoft.ui.xaml",
                     "Microsoft.Graphics.Canvas", "Microsoft.Graphics.Canvas.Interop",
                     "Microsoft.WindowsAppRuntime", "System.Windows.Forms", "UniHub.Adapter.PlatformSensors" })
            File.WriteAllText(Path.Combine(payload.FullName, library + ".dll"), "fixture");
        foreach (string name in new[] { "UniHub.Host", "UniHub.Daemon", "UniHub.SessionAgent" })
            foreach (string suffix in new[] { ".exe", ".dll", ".runtimeconfig.json", ".deps.json" })
                File.WriteAllText(Path.Combine(payload.FullName, name + suffix), "fixture");
        File.WriteAllText(Path.Combine(payload.FullName, "UniHub.Host.pri"), "fixture");
        File.Copy(Assembly.Load("LibreHardwareMonitorLib").Location, Path.Combine(payload.FullName, "LibreHardwareMonitorLib.dll"));
    }

    private void CopyDependencies([CallerFilePath] string source = "")
    {
        var root = Path.GetFullPath("../..", Path.GetDirectoryName(source)!);
        foreach (var name in new[] { "LICENSE", "THIRD_PARTY_NOTICES.md", "protocols/LICENSE" })
            File.Copy(Path.Combine(root, name), Path.Combine(payload.FullName, name));
        var brand = payload.CreateSubdirectory("assets/brand");
        foreach (var file in Directory.GetFiles(Path.Combine(root, "assets/brand")))
            File.Copy(file, Path.Combine(brand.FullName, Path.GetFileName(file)));
        var pawnio = payload.CreateSubdirectory("protocols/pawnio");
        foreach (var name in new[] { "SmbusPIIX4.bin", "PawnIO.Modules.LICENSE" })
        {
            File.Copy(Path.Combine(root, "protocols/pawnio", name), Path.Combine(payload.FullName, name));
            File.Copy(Path.Combine(root, "protocols/pawnio", name), Path.Combine(pawnio.FullName, name));
        }
    }

    [Theory]
    [InlineData("SmbusPIIX4.bin")]
    [InlineData("PawnIO.Modules.LICENSE")]
    public async Task RejectsChangedPawnIoProtocolCopy(string name)
    {
        File.AppendAllText(Path.Combine(payload.FullName, "protocols/pawnio", name), "changed");
        var (code, output) = await ValidateAsync();
        Assert.NotEqual(0, code);
        Assert.Contains("Missing or changed PawnIO protocol file", output);
    }

    private void CopyProtocols([CallerFilePath] string source = "")
    {
        foreach (var name in new[] { "packs", "schema", "firmware" })
        {
            var directory = payload.CreateSubdirectory("protocols/" + name);
            foreach (var file in Directory.GetFiles(Path.GetFullPath("../../protocols/" + name,
                Path.GetDirectoryName(source)!), "*.json"))
                File.Copy(file, Path.Combine(directory.FullName, Path.GetFileName(file)));
        }
    }

    [Fact]
    public async Task MissingPackFailsEvenIfAnotherJsonReplacesIt()
    {
        var file = Path.Combine(payload.FullName, "protocols/packs/rog-hid-65b-family.json");
        File.Move(file, file + ".other.json");
        var (code, output) = await ValidateAsync();
        Assert.NotEqual(0, code);
        Assert.Contains("Missing or changed protocol file", output);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CleanInputsPassWithOrWithoutMonitorSidecar(bool includeSidecar)
    {
        if (includeSidecar)
        {
            static string Sidecar([CallerFilePath] string source = "") =>
                Path.GetFullPath("../../assets/devices/monitor.json", Path.GetDirectoryName(source)!);
            File.Copy(Sidecar(), Path.Combine(payload.CreateSubdirectory("assets/devices").FullName, "monitor.json"));
        }
        else Assert.False(Directory.Exists(Path.Combine(payload.FullName, "assets/devices")));
        var packs = Directory.GetFiles(Path.Combine(payload.FullName, "protocols/packs"), "*.json");
        Assert.True(packs.Length >= 8);
        var (code, output) = await ValidateAsync();
        Assert.True(code == 0, output);
        Assert.Contains($"Protocols OK: {packs.Length} built-in packs and device-pack.schema.json", output);
        Assert.Contains("Win2D", output);
        Assert.Contains("0 forbidden artifacts", output);
        Assert.Contains("UniHub.iss static checks OK: Axis-Setup", output);
        Assert.DoesNotContain("Portable package:", output);
    }

    [Theory]
    [InlineData("axis.ico", true)]
    [InlineData("axis-tray-light.ico", false)]
    [InlineData("axis-tray-dark.ico", true)]
    [InlineData("axis-mark-light.svg", false)]
    [InlineData("axis-appicon.svg", true)]
    [InlineData("axis-tray-dark-16px.svg", false)]
    public async Task RejectsMissingOrChangedBrandAsset(string name, bool missing)
    {
        var file = Path.Combine(payload.FullName, "assets/brand", name);
        if (missing) File.Delete(file);
        else File.AppendAllText(file, "changed");
        var (code, output) = await ValidateAsync();
        Assert.NotEqual(0, code);
        Assert.Contains("Missing or changed brand asset", output);
    }

    [Theory]
    [InlineData("brand/photo.png", "Unexpected brand asset")]
    [InlineData("brand/extra.svg", "Unexpected brand asset")]
    [InlineData("brand/extra.ico", "Unexpected brand asset")]
    [InlineData("devices/vendor.PNG", "Unexpected or changed device asset")]
    [InlineData("devices/extra/vendor.png", "Unexpected device directory")]
    public async Task RejectsUnlistedArtwork(string name, string error)
    {
        var file = Path.Combine(payload.FullName, "assets", name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "fixture");
        var (code, output) = await ValidateAsync();
        Assert.NotEqual(0, code);
        Assert.Contains(error, output);
    }

    [Theory]
    [InlineData("LICENSE")]
    [InlineData("THIRD_PARTY_NOTICES.md")]
    [InlineData("protocols/LICENSE")]
    [InlineData("PawnIO.Modules.LICENSE")]
    public async Task RejectsChangedLicenseEvenWhenNonempty(string name)
    {
        File.AppendAllText(Path.Combine(payload.FullName, name), "changed");
        var (code, output) = await ValidateAsync();
        Assert.NotEqual(0, code);
        Assert.Contains("Missing or changed license file", output);
    }

    [Theory]
    [InlineData("pointer-white.png", "", "Missing or empty")]
    [InlineData("he-red.png", "", "Missing or empty")]
    [InlineData("monitor.json", "", "Missing or empty")]
    [InlineData("pointer-white.png", "damaged", "Unexpected or changed device asset")]
    [InlineData("monitor.json", "{", "Unexpected or changed device asset")]
    public async Task RejectsBrokenOptionalArtwork(string name, string data, string error)
    {
        var art = payload.CreateSubdirectory("assets/devices");
        File.WriteAllText(Path.Combine(art.FullName, name), data);
        var (code, output) = await ValidateAsync();
        Assert.NotEqual(0, code);
        Assert.Contains(error, output);
    }

    [Theory]
    [InlineData("wInRing0x64.sys")]
    [InlineData("old.WinRing0.dll")]
    [InlineData("old.MsIo64.sys")]
    [InlineData("old.NTIOLib.sys")]
    [InlineData("UniHub.Host.PDB")]
    [InlineData("InpOutx64.sys")]
    [InlineData("MsIo64.sys")]
    [InlineData("NTIOLib_X64.sys")]
    [InlineData("WebView2Loader.dll")]
    [InlineData("Microsoft.Web.WebView2.Core.dll")]
    [InlineData("RAMSPDToolkit.dll")]
    [InlineData("HAWK.sys.gz")]
    public async Task RejectsNestedArtifacts(string name)
    {
        var nested = payload.CreateSubdirectory("runtimes/win-x64/native");
        File.WriteAllText(Path.Combine(nested.FullName, name), "fixture");
        var (code, output) = await ValidateAsync();
        Assert.NotEqual(0, code);
        Assert.Contains("Forbidden installer artifact", output);
    }

    [Fact]
    public async Task RejectsForbiddenDirectoryEvenWhenEmpty()
    {
        payload.CreateSubdirectory("component/Microsoft.Web.WebView2");
        var (code, output) = await ValidateAsync();
        Assert.NotEqual(0, code);
        Assert.Contains("Forbidden installer artifact", output);
    }

    [Theory]
    [InlineData("protocols/schema/device-pack.schema.json", "Missing or changed protocol file")]
    [InlineData("protocols/packs/standard-display-ddc.json", "Missing or changed protocol file")]
    [InlineData("protocols/firmware/catalog.json", "Missing or empty")]
    [InlineData("UniHub.Host.pri", "Missing or empty")]
    [InlineData("UniHub.Host.exe", "Missing or empty")]
    [InlineData("UniHub.Daemon.dll", "Missing or empty")]
    [InlineData("UniHub.SessionAgent.deps.json", "Missing or empty")]
    [InlineData("Microsoft.ui.xaml.dll", "Missing or empty")]
    [InlineData("Microsoft.Graphics.Canvas.dll", "Missing or empty")]
    [InlineData("Microsoft.Graphics.Canvas.Interop.dll", "Missing or empty")]
    [InlineData("SmbusPIIX4.bin", "Unexpected SmbusPIIX4 module")]
    [InlineData("LibreHardwareMonitorLib.dll", "Unexpected LHM binary")]
    public async Task RejectsIncompleteOrChangedInputs(string file, string error)
    {
        File.WriteAllText(Path.Combine(payload.FullName, file), "");
        var (code, output) = await ValidateAsync();
        Assert.NotEqual(0, code);
        Assert.Contains(error, output);
    }

    [Fact]
    public async Task RejectsSubstitutedFirmwareCatalog()
    {
        File.WriteAllText(Path.Combine(payload.FullName, "protocols/firmware/catalog.json"), "{}");
        var (code, output) = await ValidateAsync();
        Assert.NotEqual(0, code);
        Assert.Contains("Missing or changed protocol file", output);
    }

    [Theory]
    [InlineData("UniHub.Host.pri")]
    [InlineData("protocols/firmware/catalog.json")]
    public async Task RejectsMissingHostResources(string file)
    {
        File.Delete(Path.Combine(payload.FullName, file));
        var (code, output) = await ValidateAsync();
        Assert.NotEqual(0, code);
        Assert.Contains("Missing or empty installer dependency", output);
    }

    private async Task<(int, string)> ValidateAsync([CallerFilePath] string source = "")
    {
        string script = Path.GetFullPath("../../scripts/build-installer.ps1", Path.GetDirectoryName(source)!);
        var info = new ProcessStartInfo(OperatingSystem.IsWindows() ? "powershell.exe" : "pwsh")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "RemoteSigned",
                "-File", script, "-ValidateOnly", payload.FullName }
        };
        // Let Windows PowerShell resolve its own inbox modules even when dotnet ran inside pwsh.
        info.Environment.Remove("PSModulePath");
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await output + await error);
    }

    public void Dispose() => payload.Delete(recursive: true);
}
