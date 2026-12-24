using System.Diagnostics;
using UniHub.Ipc;
using UniHub.SessionAgent;

namespace UniHub.Adapter.Session.Tests;

public sealed class SceneRuleStoreTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("UniHub-SceneRules-");
    private string DirectoryPath => Path.Combine(root.FullName, "UniHub");
    private string FilePath => Path.Combine(DirectoryPath, "scene-rules.json");
    private static readonly SessionReport Foreground = new(SessionEventKind.Foreground, 42);

    [Fact]
    public void MissingFileUsesDefaultsWithoutWritingAndEmptyListOverridesThem()
    {
        var store = new SceneRuleStore(DirectoryPath);
        var defaults = store.Load();
        Assert.Contains(new SceneRule("cs2.exe", "competitive"), defaults);
        Assert.Contains(new SceneRule("VALORANT-Win64-Shipping.exe", "competitive"), defaults);
        Assert.False(Directory.Exists(DirectoryPath));
        store.Save([]);
        Assert.Empty(new SceneRuleStore(DirectoryPath).Load());
    }

    [Fact]
    public void AtomicReplacementPreservesOpenReaderAndLeavesNoTemporaryFiles()
    {
        var store = new SceneRuleStore(DirectoryPath);
        store.Save([new("Example.exe", "quiet")]);
        using var reader = new StreamReader(new FileStream(FilePath, FileMode.Open, FileAccess.Read,
            FileShare.Read | FileShare.Delete));
        store.Save([new("Example.exe", "performance"), new("cs2", "competitive")]);
        Assert.Contains("quiet", reader.ReadToEnd());
        var saved = new SceneRuleStore(DirectoryPath).Load();
        Assert.Equal(new SceneRule("Example.exe", "performance"), saved[0]);
        Assert.Equal(new SceneRule("cs2", "competitive"), saved[1]);
        Assert.Single(Directory.GetFiles(DirectoryPath));
    }

    [Fact]
    public void FailedReplacementKeepsLastFileAndRemovesTemporaryFile()
    {
        var store = new SceneRuleStore(DirectoryPath);
        store.Save([new("Example.exe", "quiet")]);
        if (OperatingSystem.IsMacOS())
        {
            // An open POSIX reader allows rename. Mark only the temporary test file immutable.
            void SetFlag(string flag)
            {
                using var process = Process.Start("/usr/bin/chflags", [flag, FilePath])!;
                process.WaitForExit();
                Assert.Equal(0, process.ExitCode);
            }
            SetFlag("uchg");
            try { Assert.Throws<UnauthorizedAccessException>(() => store.Save([])); }
            finally { SetFlag("nouchg"); }
        }
        else
        {
            using (File.OpenRead(FilePath))
                Assert.ThrowsAny<IOException>(() => store.Save([]));
        }
        Assert.Equal("quiet", Assert.Single(store.Load()).SceneId);
        Assert.Single(Directory.GetFiles(DirectoryPath));
    }

    [Theory]
    [InlineData("cs2.exe", "day")]
    [InlineData("../game.exe", "night")]
    [InlineData("game.exe", " ")]
    [InlineData(".exe", "quiet")]
    public void InvalidOrAmbiguousRulesNeverReplaceValidFile(string name, string scene)
    {
        var store = new SceneRuleStore(DirectoryPath);
        store.Save([new("game", "night")]);
        Assert.Throws<InvalidDataException>(() => store.Save([new("CS2", "competitive"), new(name, scene)]));
        Assert.Equal("night", Assert.Single(store.Load()).SceneId);
    }

    [Theory]
    [InlineData("[")]
    [InlineData("[null]")]
    [InlineData("null")]
    [InlineData("[{}]")]
    public void SameForegroundReloadsValidEditsAndSurvivesBrokenEdits(string invalid)
    {
        var store = new SceneRuleStore(DirectoryPath);
        var engine = new SceneRuleEngine(resolve: _ => "CS2", store: store);
        engine.ChangeSession(SessionEventKind.Ready);
        store.Save([new("cs2.exe", "quiet")]);
        Assert.True(engine.Reload());
        engine.Observe(Foreground);
        Assert.Equal("quiet", engine.TargetSceneId);
        Assert.False(engine.Competitive);
        File.WriteAllText(FilePath, invalid);
        Assert.False(engine.Reload());
        engine.Observe(Foreground);
        Assert.Equal("quiet", engine.TargetSceneId);
        File.WriteAllText(FilePath, """[{"processName":"Cs2.EXE","sceneId":"competitive"}]""");
        Assert.True(engine.Reload());
        engine.Observe(Foreground);
        Assert.True(engine.Competitive);
        engine.ChangeSession(SessionEventKind.Locked);
        Assert.Null(engine.TargetSceneId);
    }

    [Fact]
    public void ExplicitCommandLineListTakesPrecedence()
    {
        var store = new SceneRuleStore(DirectoryPath);
        store.Save([new("cs2", "competitive")]);
        var engine = new SceneRuleEngine(["other.exe"], _ => "cs2", store);
        engine.ChangeSession(SessionEventKind.Ready);
        Assert.True(engine.Reload());
        engine.Observe(Foreground);
        Assert.Null(engine.TargetSceneId);
    }

    [Fact]
    public void AncestorJunctionCannotRedirectReadsOrWrites()
    {
        var target = root.CreateSubdirectory("actual");
        var store = new SceneRuleStore(Path.Combine(DirectoryPath, "child"));
        if (OperatingSystem.IsWindows()) CreateJunction(target);
        else Directory.CreateSymbolicLink(DirectoryPath, target.FullName);
        try
        {
            Assert.Throws<UnauthorizedAccessException>(() => store.Load());
            Assert.Throws<UnauthorizedAccessException>(() => store.Save([]));
            Assert.Empty(target.GetFileSystemInfos());
        }
        finally { Directory.Delete(DirectoryPath); }
    }

    private void CreateJunction(DirectoryInfo target)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true,
            ArgumentList = { "-NoProfile", "-NonInteractive", "-Command",
                "New-Item -ItemType Junction -Path $env:RULE_LINK -Target $env:RULE_TARGET -ErrorAction Stop | Out-Null" },
            Environment = { ["RULE_LINK"] = DirectoryPath, ["RULE_TARGET"] = target.FullName }
        };
        using var process = Process.Start(start)!;
        Assert.True(process.WaitForExit(15000));
        Assert.Equal(0, process.ExitCode);
    }

    public void Dispose() => root.Delete(recursive: true);
}
