using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace UniHub.Adapter.Telemetry.Tests;

public sealed class DistributionTests : IDisposable
{
    private const string Id = "XuzhixingStudio.Axis";
    private const string Download = "https://github.com/xuzhixingstudio-dot/Axis/releases/download/";
    private const string Url = Download + "v1.2.3/Axis-Setup-1.2.3.exe";
    private const string Silent = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART";
    private static readonly string Hash = new('A', 64);
    private readonly DirectoryInfo output = Directory.CreateTempSubdirectory("Axis manifests ");

    private static string Root([CallerFilePath] string source = "") =>
        Path.GetFullPath("../..", Path.GetDirectoryName(source)!);

    private static string Read(string path) =>
        File.ReadAllText(Path.Combine(Root(), path)).ReplaceLineEndings("\n");

    private static string Template(string suffix) => Read($"packaging/winget/{Id}{suffix}.yaml");
    private static string Recipe => Read("installer/UniHub.iss");

    private static async Task Run(bool success, params string[] args)
    {
        var info = new ProcessStartInfo("pwsh")
        {
            WorkingDirectory = Root(), RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, ArgumentList = { "-NoProfile", "-NonInteractive", "-File", "scripts/generate-winget-manifests.ps1" }
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var log = await stdout + await stderr;
        Assert.True(success == (process.ExitCode == 0), log);
        if (success) Assert.Contains("4 manifests OK", log);
        else Assert.Matches("Invalid |Unresolved release placeholders|Supply Version|Expected exactly four", log);
    }

    private Task Generate(string schema = "1.9.0") =>
        Run(true, "-Version", "1.2.3", "-InstallerUrl", Url, "-InstallerSha256", Hash,
            "-OutputDir", output.FullName, "-Strict", "-ManifestVersion", schema);

    [Theory]
    [InlineData("", "version", "DefaultLocale: en-US")]
    [InlineData(".installer", "installer", "InstallerType: inno")]
    [InlineData(".locale.en-US", "defaultLocale", "PackageLocale: en-US")]
    [InlineData(".locale.zh-CN", "locale", "PackageLocale: zh-CN")]
    public void TemplatesUseSimpleYamlAndRequiredKeys(string suffix, string type, string required)
    {
        var text = Template(suffix);
        Assert.StartsWith($"PackageIdentifier: {Id}\nPackageVersion: __VERSION__\n", text);
        Assert.EndsWith($"ManifestType: {type}\nManifestVersion: 1.9.0\n", text);
        Assert.Contains(required + "\n", text);
        var keys = new HashSet<string>();
        foreach (var line in text.TrimEnd().Split('\n'))
        {
            var match = Regex.Match(line, @"^(?:  - |    |  )?([A-Za-z][A-Za-z0-9]*):(?: [^:#\t]+| https://[^\s]+)?$");
            Assert.True(match.Success, line);
            Assert.True(keys.Add(match.Groups[1].Value), line);
        }
        if (suffix.StartsWith(".locale", StringComparison.Ordinal))
        {
            foreach (var key in new[] { "Publisher", "PackageName", "License", "ShortDescription" })
                Assert.Matches($"(?m)^{key}: .+$", text);
            Assert.Contains("License: GPL-3.0-or-later", text);
        }
    }

    [Fact]
    public void MachineInstallerMatchesInno()
    {
        Assert.Contains("PrivilegesRequired=admin", Recipe);
        Assert.Contains("ArchitecturesAllowed=x64os", Recipe);
        Assert.Contains("MinVersion=10.0.22000", Recipe);
        var text = Template(".installer");
        Assert.Contains("Scope: machine\nMinimumOSVersion: 10.0.22000.0", text);
        Assert.Contains("Installers:\n  - Architecture: x64\n    InstallerUrl: __INSTALLER_URL__\n    InstallerSha256: __INSTALLER_SHA256__", text);
    }

    [Fact]
    public void SilentUpgradeNeverRequestsRemoval()
    {
        Assert.Contains($"UpgradeBehavior: install\nInstallerSwitches:\n  Silent: {Silent}\n  SilentWithProgress: /SILENT /SUPPRESSMSGBOXES /NORESTART\nInstallers:", Template(".installer"));
        Assert.Contains("UsePreviousTasks=yes", Recipe);
        Assert.Contains("Flags: unchecked checkedonce; Check: not DaemonInstalled", Recipe);
        Assert.Contains("Flags: unchecked dontinheritcheck; Check: CanRemoveDaemon", Recipe);
        Assert.Contains("Result := DaemonInstalled and not WizardSilent;", Recipe);
        Assert.Contains("if CanRemoveDaemon and WizardIsTaskSelected('removeservice') then", Recipe);
        Assert.Contains("if DaemonWasRunning or WizardIsTaskSelected('service') then Args := '-StartAfterInstall'", Recipe);
    }

    [Fact]
    public void UninstallUsesInnoRegistrationAndSuppressesPrompt()
    {
        Assert.Contains("AppId=UniHub", Recipe);
        Assert.Contains("if not UninstallSilent then MsgBox", Recipe);
        Assert.Matches(@"if CurUninstallStep = usUninstall then[\s\S]*?'-PrepareUpgrade'[\s\S]*?RemoveDaemon;", Recipe);
        Assert.DoesNotContain("Uninstall:", Template(".installer"));
        Assert.Contains($"卸载程序](https://jrsoftware.org/ishelp/topic_uninstcmdline.htm)测试 `{Silent}`", Read("docs/DISTRIBUTION.md"));
    }

    [Fact] public Task CheckTemplates() => Run(true, "-Check");
    [Fact] public Task StrictRejectsTemplates() => Run(false, "-Check", "-Strict");
    [Fact] public Task RejectPartialInput() => Run(false, "-Version", "1.2.3", "-OutputDir", output.FullName);

    [Theory]
    [InlineData("1.6.0")]
    [InlineData("1.9.0")]
    public async Task RoundTrip(string schema)
    {
        await Generate(schema);
        Assert.Equal(4, output.GetFiles().Length);
        foreach (var file in output.GetFiles())
        {
            var text = File.ReadAllText(file.FullName);
            var type = Regex.Match(text, "(?m)^ManifestType: ([a-zA-Z]+)$").Groups[1].Value;
            Assert.StartsWith($"# yaml-language-server: $schema=https://aka.ms/winget-manifest.{type}.{schema}.schema.json\n", text);
            Assert.Contains("PackageVersion: 1.2.3\n", text);
            Assert.Contains($"ManifestVersion: {schema}\n", text);
            Assert.DoesNotContain("__", text);
        }
        var installer = File.ReadAllText(Path.Combine(output.FullName, Id + ".installer.yaml"));
        Assert.Contains("InstallerUrl: " + Url, installer);
        Assert.Contains("InstallerSha256: " + Hash, installer);
        await Run(true, "-Check", "-Strict", "-OutputDir", output.FullName);
    }

    [Theory]
    [InlineData("v1.2", Url, "A", 64)]
    [InlineData("1.2.3", Url, "A", 63)]
    [InlineData("1.2.3", Url, "Z", 64)]
    [InlineData("1.2.3", Download + "v__VERSION__/Axis.exe", "A", 64)]
    [InlineData("1.2.3", Url + "?token=test", "A", 64)]
    [InlineData("1.2.3", "https://github.com/example/Axis/releases/download/v1/Axis.exe", "A", 64)]
    [InlineData("1.2.3", Download + "../Axis.exe", "A", 64)]
    public async Task RejectInvalidInput(string version, string url, string digit, int length)
    {
        await Run(false, "-Version", version, "-InstallerUrl", url, "-InstallerSha256",
            new string(digit[0], length), "-OutputDir", output.FullName);
        Assert.Empty(output.GetFiles());
    }

    [Theory]
    [InlineData(".installer", Silent, "/TASKS=removeservice")]
    [InlineData(".installer", Url, "https://example.org/Axis.exe")]
    [InlineData(".installer", "InstallerSha256: A", "InstallerSha256: G")]
    [InlineData(".locale.zh-CN", "PackageVersion: 1.2.3", "PackageVersion: 9.9.9")]
    [InlineData(".locale.en-US", "PackageName: Axis", "PackageName: Axis\nPublisher: extra")]
    [InlineData("", "DefaultLocale: en-US", "DefaultLocale: en-US\n# file:///local")]
    public async Task RejectAlteredFile(string suffix, string before, string after)
    {
        await Generate();
        var file = Path.Combine(output.FullName, Id + suffix + ".yaml");
        var text = File.ReadAllText(file);
        Assert.Contains(before, text);
        File.WriteAllText(file, text.Replace(before, after));
        await Run(false, "-Check", "-OutputDir", output.FullName);
    }

    [Fact]
    public async Task CheckAgainstIndependentHash()
    {
        await Generate();
        await Run(false, "-Check", "-Strict", "-OutputDir", output.FullName, "-Version", "1.2.3",
            "-InstallerUrl", Url, "-InstallerSha256", new string('B', 64));
    }

    [Theory]
    [InlineData("docs/SIGNING_POLICY.md", "SignPath Foundation|Approvers|未签名|PawnIO|SmartScreen|Smart App Control|受控 CI|书面确认|反作弊")]
    [InlineData("docs/DISTRIBUTION.md", "Win2D 1.4.0|Windows App SDK|GPL|MSIX|LocalSystem|Super I/O|winget validate|杀软扫描|非草稿")]
    public void PublicGuidesContainDisclosures(string path, string required)
    {
        var text = Read(path);
        foreach (var term in required.Split('|')) Assert.Contains(term, text);
        AssertPublic(text);
    }

    [Fact]
    public void PublicTemplatesOnly()
    {
        foreach (var file in Directory.GetFiles(Path.Combine(Root(), "packaging/winget")))
            AssertPublic(File.ReadAllText(file));
    }

    private static void AssertPublic(string text)
    {
        Assert.DoesNotMatch(@"(?i)(?:mac|pc)\d{2}|personal[\\/]common|[a-z]:[\\/]users|/(users|home)/|[\w.+-]+@[\w.-]+\.[a-z]+", text);
        Assert.DoesNotMatch(@"(?i)github\.com/(?!xuzhixingstudio-dot/Axis(?:$|[\s/)])|en/site-policy/)", text);
    }

    public void Dispose() => output.Delete(true);
}
