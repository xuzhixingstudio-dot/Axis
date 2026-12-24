using System.Reflection;
using UniHub.Core.Updates;
using UniHub.Shared;

namespace UniHub.Host;

public partial class App
{
    static partial void AddUpdateChecker(bool autoCheck, ref IUpdateChecker? checker);

    static partial void AddUpdateChecker(bool autoCheck, ref IUpdateChecker? checker)
    {
        var assembly = typeof(App).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString(3);
        if (version != null) checker = new GitHubReleaseChecker(version, autoCheck);
    }
}
