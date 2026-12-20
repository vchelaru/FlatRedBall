using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using FlatRedBall.Glue.Plugins.EmbeddedPlugins.SyncedProjects;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using FlatRedBall.Glue.VSHelpers.Projects;
using GlueUnitTests.Cli;
using GlueUnitTests.TestSupport;
using Shouldly;
using Xunit;

namespace GlueUnitTests.SyncedProjects;

/// <summary>
/// Content sync must skip a file excluded from the synced project. It used to look the file up by a path it
/// resolved against the wrong folder, found nothing, and linked the file, which the exclusion pass then removed
/// again on every save.
/// </summary>
[Trait("Category", "BuildSmoke")]
public class SyncContentExclusionTests
{
    [StaFact]
    public async Task SyncContentFromTo_ShouldNotLinkAFileExcludedFromTheSyncedProject()
    {
        GlueTestBootstrap.EnsureGameProjectPluginsRegistered();

        using var project = GoldProject.CopyOutOfRepo("Samples/Beefball");
        ProjectCommandTests.AddSyncedProject(project, "BeefballWeb", withoutItems: true);
        var gameFolder = Path.Combine(project.Root, "Beefball");
        AddFiles(gameFolder, ("Screens/GameScreen/Background.png", "BeefballWeb"), ("Screens/GameScreen/Kept.png", null));

        await GoldProject.LoadInGlueAsync(Path.Combine(gameFolder, "Beefball.csproj"));

        var main = (VisualStudioProject)GlueState.Self.CurrentMainProject;
        var synced = GlueState.Self.SyncedProjects.OfType<VisualStudioProject>().Single();

        SyncedProjectLogic.Self.SyncContentFromTo(main, synced);

        synced.EvaluatedItems.Select(item => item.EvaluatedInclude)
            .ShouldNotContain(include => include.EndsWith("Background.png", StringComparison.OrdinalIgnoreCase));
        synced.EvaluatedItems.Select(item => item.EvaluatedInclude)
            .ShouldContain(include => include.EndsWith("Kept.png", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Adds 1x1 pngs to GameScreen and the game's csproj. A file paired with a synced project name is excluded
    /// from that project.
    /// </summary>
    static void AddFiles(string gameFolder, params (string nameInGlue, string? excludedFrom)[] files)
    {
        var csproj = Path.Combine(gameFolder, "Beefball.csproj");
        var contents = File.ReadAllText(csproj);
        var firstItemGroup = contents.IndexOf("<ItemGroup>", StringComparison.Ordinal) + "<ItemGroup>".Length;
        var referencedFiles = new JsonArray();

        foreach (var (nameInGlue, excludedFrom) in files)
        {
            var absolute = Path.Combine(gameFolder, "Content", nameInGlue.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(absolute)!);
            File.WriteAllBytes(absolute, Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));

            var include = "Content\\" + nameInGlue.Replace('/', '\\');
            contents = contents.Insert(firstItemGroup,
                $"\r\n    <None Include=\"{include}\"><CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory></None>");

            var excluded = new JsonArray();
            if (excludedFrom != null)
            {
                excluded.Add(excludedFrom);
            }
            referencedFiles.Add(new JsonObject { ["Name"] = nameInGlue, ["ProjectsToExcludeFrom"] = excluded });
        }

        File.WriteAllText(csproj, contents);

        var screenPath = Path.Combine(gameFolder, "Screens", "GameScreen.glsj");
        var screen = JsonNode.Parse(File.ReadAllText(screenPath))!.AsObject();
        screen["ReferencedFiles"] = referencedFiles;
        File.WriteAllText(screenPath, screen.ToJsonString());
    }
}
