using System.IO;
using FlatRedBall.Glue.Headless;

namespace GlueCli;

/// <summary>
/// Brings Glue up, once per process, ready for <see cref="GlueCliRunner"/> to load a project.
/// </summary>
public interface IGlueCliHost
{
    /// <param name="csproj">The .csproj about to be loaded. A host may start reading it while Glue starts.</param>
    /// <param name="reportMessage">Receives messages production code would have shown in a dialog while
    /// starting up.</param>
    /// <returns>One line per plugin that failed to start. Any line makes the run fail.</returns>
    IReadOnlyList<string> Prepare(string csproj, Action<string> reportMessage);
}

/// <summary>
/// The real host: Glue's startup with plugins loaded from the Plugins folder next to the exe, as Glue.exe
/// loads them, and the .csproj evaluated while they load. See
/// <see cref="GlueHeadlessHost.EnsureProjectLoadReadyWithInstalledPlugins"/>.
/// </summary>
internal sealed class InstalledPluginsHost : IGlueCliHost
{
    public IReadOnlyList<string> Prepare(string csproj, Action<string> reportMessage)
    {
        var missing = DescribeMissingPlugins(AppContext.BaseDirectory);
        if (missing != null)
        {
            return new[] { missing };
        }
        GlueHeadlessHost.EnsureInitialized();
        return GlueHeadlessHost.EnsureProjectLoadReadyWithInstalledPlugins(reportMessage, csproj);
    }

    /// <summary>
    /// Null when <paramref name="exeDirectory"/> has a Plugins folder with plugins in it. Without one the editor's
    /// plugins (Gum, NAudio, the content pipeline...) never load, and their file types, objects and code
    /// silently go missing, so the run stops instead.
    /// </summary>
    internal static string? DescribeMissingPlugins(string exeDirectory)
    {
        var plugins = Path.Combine(exeDirectory, "Plugins");
        if (Directory.Exists(plugins) && Directory.EnumerateFiles(plugins, "*.dll", SearchOption.AllDirectories).Any())
        {
            return null;
        }
        return $"No plugins found in {plugins}. GlueCli loads the editor's plugins from there, and without them " +
            "plugin file types and objects are missing. Run GlueCli from the editor's folder, or build it with " +
            @"FRBDK\Glue\GlueCli\Build-GlueCli.ps1, which copies the plugins next to it.";
    }
}
