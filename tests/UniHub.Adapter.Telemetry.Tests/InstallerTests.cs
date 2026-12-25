using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace UniHub.Adapter.Telemetry.Tests;

// Run the actual package gate on disposable, non-executable fixtures. Never run setup.
public sealed class InstallerTests : IDisposable
{
    private readonly DirectoryInfo payload = Directory.CreateTempSubdirectory("UniHub package ");

    private static string Recipe() => ReadSource("installer/UniHub.iss");

    private static string ReadSource(string file, [CallerFilePath] string source = "") =>
        File.ReadAllText(Path.GetFullPath("../../" + file, Path.GetDirectoryName(source)!)).ReplaceLineEndings("\n");

    [Fact]
    public void BilingualRecipeAllowsAnExplicitLanguageFileAndDefaultsToTheCompilerCopy()
    {
        var recipe = Recipe();
        Assert.Contains("#ifndef ChineseIslFile\n  #define ChineseIslFile \"compiler:Languages\\ChineseSimplified.isl\"\n#endif", recipe);
        Assert.Contains("Name: \"english\"; MessagesFile: \"compiler:Default.isl\"", recipe);
        Assert.Contains("Name: \"chinesesimp\"; MessagesFile: \"{#ChineseIslFile}\"", recipe);
        var build = ReadSource("scripts/build-installer.ps1");
        Assert.Contains(@"'Languages\ChineseSimplified.isl'", build);
        Assert.Contains("throw \"Missing ChineseSimplified.isl", build);
        Assert.Contains("& $compiler \"/DChineseIslFile=$ChineseIslPath\"", build);
        Assert.Contains("if ($LASTEXITCODE -ne 0) { throw \"ISCC failed", build);
    }

    [Fact]
    public void InstallerLanguageIsPinnedAndCheckedBeforeUseInBothWorkflows()
    {
        var helper = ReadSource("scripts/inno-setup.ps1");
        Assert.Contains("https://raw.githubusercontent.com/jrsoftware/issrc/c2913c993858a781fcb455bac8b8949c1c366cb8/Files/Languages/Unofficial/ChineseSimplified.isl", helper);
        Assert.Contains("$expected = '7D544B9BB1D142CFA11F2E5D3CC8ABE2E55F8E066C5124E3772675AA236E1278'", helper);
        Assert.Contains("$path = Join-Path $DownloadDirectory", helper);
        const string expected = """
                    Invoke-WebRequest -Uri $uri -OutFile $path -ErrorAction Stop
                }
                $actual = (Get-FileHash -LiteralPath $path -Algorithm SHA256 -ErrorAction Stop).Hash
                if ($actual -ne $expected) { throw "ChineseSimplified.isl SHA-256 mismatch: expected $expected, got $actual" }
                return $path
            """;
        var normalized = expected.ReplaceLineEndings("\n");
        Assert.Contains(normalized, helper);
        Assert.Equal(normalized, expected.ReplaceLineEndings("\r\n").ReplaceLineEndings("\n"));
        foreach (var name in new[] { "ci", "release" })
        {
            var workflow = ReadSource($".github/workflows/{name}.yml");
            Assert.Contains(". ./scripts/inno-setup.ps1\n" +
                "          $isl = Get-VerifiedChineseIsl -Compiler (Find-InnoCompiler) -DownloadDirectory $env:RUNNER_TEMP\n" +
                "          ./scripts/build-installer.ps1 -ChineseIslPath $isl", workflow);
        }
    }

    [Fact]
    public void ReleaseRequiresAnUnclaimedTagBeforeCreatingAssets()
    {
        var workflow = ReadSource(".github/workflows/release.yml");
        var beforeCreate = workflow.Split("gh release create \"$tag\"");
        Assert.Equal(2, beforeCreate.Length);
        Assert.Contains("gh release view \"$tag\" --json isDraft", beforeCreate[0]);
        Assert.Contains("throw \"A $kind already exists", beforeCreate[0]);
        Assert.Contains("-ne 'release not found'", beforeCreate[0]);
        Assert.DoesNotContain("--clobber", workflow);
    }

    [Fact]
    public void StartMenuOffersLocalizedDemoWithoutChangingNormalLaunch()
    {
        var recipe = Recipe();
        Assert.Contains("english.Demo=Axis (Demo Mode)\n", recipe);
        Assert.Contains("chinesesimp.Demo=执一（体验模式）\n", recipe);
        var icons = recipe.Split("[Icons]")[1].Split("[Run]")[0];
        Assert.Contains(@"Name: ""{commonprograms}\Axis""; Filename: ""{app}\UniHub.Host.exe""; WorkingDir: ""{app}""" + "\n", icons);
        Assert.Contains(@"Name: ""{commonprograms}\{cm:Demo}""; Filename: ""{app}\UniHub.Host.exe""; Parameters: ""--mode=mock""; WorkingDir: ""{app}""" + "\n", icons);
        var run = recipe.Split("[Run]")[1].Split("[UninstallDelete]")[0];
        Assert.Contains("""Filename: "{app}\UniHub.Host.exe"; WorkingDir: "{app}"; Description: "{cm:Launch}"; Flags: postinstall nowait skipifsilent runasoriginaluser unchecked""", run);
    }

    [Fact]
    public void FreshInstallRequiresExplicitServiceOptIn()
    {
        var recipe = Recipe();
        Assert.Contains("""Name: "service"; Description: "{cm:Service}"; Flags: unchecked checkedonce; Check: not DaemonInstalled""", recipe);
        var install = recipe.Split("procedure CurStepChanged")[1].Split("function InitializeUninstall")[0];
        Assert.Contains("if not DaemonInstalled and not WizardIsTaskSelected('service') then exit;", install);
        Assert.Contains("if DaemonWasRunning or WizardIsTaskSelected('service') then Args := '-StartAfterInstall';", install);
    }

    [Fact]
    public void UpgradeKeepsServiceUnlessRemovalWasExplicitlySelected()
    {
        var recipe = Recipe();
        Assert.Contains(@"RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\UniHubDaemon')", recipe);
        Assert.Contains("""Name: "removeservice"; Description: "{cm:RemoveService}"; Flags: unchecked dontinheritcheck; Check: CanRemoveDaemon""", recipe);
        Assert.Contains("Result := DaemonInstalled and not WizardSilent;", recipe);
        var prepare = recipe.Split("function PrepareToInstall")[1].Split("procedure RemoveDaemon")[0];
        Assert.Contains("if not RememberDaemonState then", prepare.Split("'-PrepareUpgrade'")[0]);
        Assert.Contains(@"RunScript(ExpandConstant('{tmp}\install-daemon.ps1'), '-PrepareUpgrade')", prepare);
        Assert.Contains("Get-Service -Name UniHubDaemon -ErrorAction Stop", recipe);
        Assert.Contains("DaemonWasRunning := Result and (ExitCode = 10);", recipe);
        var install = recipe.Split("procedure CurStepChanged")[1].Split("function InitializeUninstall")[0];
        Assert.Contains("if CanRemoveDaemon and WizardIsTaskSelected('removeservice') then\n  begin\n    RemoveDaemon;\n    exit;", install);
        Assert.Equal(1, Regex.Count(install, @"\bRemoveDaemon\b", RegexOptions.IgnoreCase));
        Assert.Contains("Args := '';", install);
        Assert.Contains(@"RunScript(ExpandConstant('{app}\install-daemon.ps1'), Args)", install);
    }

    [Fact]
    public void UninstallStopsAndRemovesServiceButRetainsUserData()
    {
        var recipe = Recipe();
        Assert.Contains(@"%LocalAppData%\UniHub", recipe);
        Assert.DoesNotContain("{localappdata}", recipe, StringComparison.OrdinalIgnoreCase);
        var deletes = recipe.Split("[UninstallDelete]")[1].Split("[Code]")[0].Trim();
        Assert.Equal(@"Type: files; Name: ""{commonstartup}\Axis SessionAgent.lnk""", deletes);
        var uninstall = recipe.Split("procedure CurUninstallStepChanged")[1];
        Assert.Contains("if CurUninstallStep = usUninstall then", uninstall);
        Assert.Contains(@"RunScript(ExpandConstant('{app}\install-daemon.ps1'), '-PrepareUpgrade')", uninstall);
        Assert.Contains("RemoveDaemon;", uninstall.Split("'-PrepareUpgrade'")[1]);
    }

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
        // The gate checks the Windows x64 binary's bytes, including on ARM test hosts.
        const string lhm = "LibreHardwareMonitorLib.dll";
        File.Copy(Path.Combine(AppContext.BaseDirectory, lhm), Path.Combine(payload.FullName, lhm));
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

    [Theory]
    [InlineData(null)]
    [InlineData("UniHub.SetupHelper.dll")]
    [InlineData("UniHub.SetupHelper.runtimeconfig.json")]
    [InlineData("install-daemon.ps1")]
    [InlineData("UniHub.SetupHelper.sha256")]
    public async Task OnlyInstallerAcceptsCompleteSetupPayload(string? tamper)
    {
        static string Scripts([CallerFilePath] string source = "") => Path.GetFullPath("../../scripts", Path.GetDirectoryName(source)!);
        var lines = new List<string>();
        foreach (var name in new[] { "UniHub.SetupHelper.exe", "UniHub.SetupHelper.dll", "UniHub.SetupHelper.runtimeconfig.json",
                     "UniHub.SetupHelper.deps.json", "install-daemon.ps1", "uninstall-daemon.ps1" })
        {
            var path = Path.Combine(payload.FullName, name);
            if (name.EndsWith(".ps1", StringComparison.Ordinal)) File.Copy(Path.Combine(Scripts(), name), path);
            else File.WriteAllText(path, "fixture");
            lines.Add($"{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)))}  {name}");
        }
        File.WriteAllLines(Path.Combine(payload.FullName, "UniHub.SetupHelper.sha256"), lines);
        if (tamper == null)
        {
            var portable = await ValidateAsync();
            Assert.NotEqual(0, portable.Item1);
            Assert.Contains("Unexpected setup artifact", portable.Item2);
        }
        else File.AppendAllText(Path.Combine(payload.FullName, tamper), "changed");
        var (code, output) = await ValidateAsync(installer: true);
        if (tamper == null) Assert.True(code == 0, output);
        else
        {
            Assert.NotEqual(0, code);
            Assert.Contains(tamper == "UniHub.SetupHelper.sha256" ? "Invalid setup manifest" : "Changed setup dependency", output);
        }
    }

    private async Task<(int, string)> ValidateAsync(bool installer = false, [CallerFilePath] string source = "")
    {
        string script = Path.GetFullPath("../../scripts/build-installer.ps1", Path.GetDirectoryName(source)!);
        var info = new ProcessStartInfo(OperatingSystem.IsWindows() ? "powershell.exe" : "pwsh")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "RemoteSigned",
                "-File", script, "-ValidateOnly", payload.FullName }
        };
        if (installer) info.ArgumentList.Add("-InstallerPayload");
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
