using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using GlueCli;
using GlueUnitTests.TestSupport;
using Shouldly;
using Xunit;
using static GlueUnitTests.Cli.GlueCliTestRun;

namespace GlueUnitTests.Cli;

/// <summary>
/// <c>GlueCli set-file-exclusion</c> and <c>set-startup-screen</c> against a temp copy of Samples/Beefball. For
/// exclusion, the copy gets a synced project: a second copy of Beefball.csproj next to it, listed in the .gluj.
/// </summary>
[Trait("Category", "BuildSmoke")]
public class ProjectCommandTests
{
    // A valid 1x1 png.
    static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    [StaFact]
    public void SetFileExclusion_ShouldRemoveTheFileFromTheSyncedProject_AndPutItBack()
    {
        using var project = GoldProject.CopyOutOfRepo("Samples/Beefball");
        var syncedCsproj = AddSyncedProject(project, "BeefballWeb");
        var png = Path.Combine(project.Root, "Beefball", "Content", "Screens", "GameScreen", "Background.png");
        Directory.CreateDirectory(Path.GetDirectoryName(png)!);
        File.WriteAllBytes(png, Png);
        var (addExit, addOutput) = Run("add-file", project.Root, "--element", "GameScreen", "--file", png);
        addExit.ShouldBe(GlueCliRunner.ExitSuccess, addOutput);
        File.ReadAllText(syncedCsproj).ShouldContain("Background.png", Case.Sensitive);

        // Every synced-project case is in this one test: the editor's Project Exclusion tab, created on the first
        // file selection with a synced project, belongs to that test's thread.
        var (unknownExit, unknownOutput) = Run("set-file-exclusion", project.Root, "--element", "GameScreen", "--file", "Background",
            "--synced-project", "Web", "--excluded", "true", "--json");
        unknownExit.ShouldBe(GlueCliRunner.ExitErrors, unknownOutput);
        Parse(unknownOutput).EditFailures.ShouldHaveSingleItem().ShouldContain("Synced projects: BeefballWeb", Case.Sensitive);

        // A dry run copies the synced project, which sits outside the game's folder, along with the game.
        var syncedBefore = File.ReadAllText(syncedCsproj);
        var (dryExit, dryOutput) = Run("set-file-exclusion", project.Root, "--element", "GameScreen", "--file", "Background",
            "--synced-project", "BeefballWeb", "--excluded", "true", "--dry-run");
        dryExit.ShouldBe(GlueCliRunner.ExitSuccess, dryOutput);
        dryOutput.ShouldContain("../BeefballWeb/BeefballWeb.csproj", Case.Sensitive, dryOutput);
        File.ReadAllText(syncedCsproj).ShouldBe(syncedBefore);

        var (exitCode, output) = Run("set-file-exclusion", project.Root, "--element", "GameScreen", "--file", "Background",
            "--synced-project", "BeefballWeb", "--excluded", "true", "--json");

        exitCode.ShouldBe(GlueCliRunner.ExitSuccess, output);
        EditProperty(Parse(output), "wasExcluded").ShouldBe("False");
        File.ReadAllText(syncedCsproj).ShouldNotContain("Background.png", Case.Sensitive, output);
        File.ReadAllText(Path.Combine(project.Root, "Beefball", "Beefball.csproj")).ShouldContain("Background.png", Case.Sensitive);
        var file = ReadJson(project, "Screens", "GameScreen.glsj").GetProperty("ReferencedFiles").EnumerateArray().Single();
        file.GetProperty("ProjectsToExcludeFrom").EnumerateArray().Select(item => item.GetString()).ShouldBe(new[] { "BeefballWeb" });

        var (includeExit, includeOutput) = Run("set-file-exclusion", project.Root, "--element", "GameScreen", "--file", "Background",
            "--synced-project", "BeefballWeb", "--excluded", "false");

        includeExit.ShouldBe(GlueCliRunner.ExitSuccess, includeOutput);
        File.ReadAllText(syncedCsproj).ShouldContain("Background.png", Case.Sensitive);
    }

    [StaFact]
    public void Regen_ShouldRemoveSyncedProjectLinks_ToFilesTheGameNoLongerHas()
    {
        using var project = GoldProject.CopyOutOfRepo("Samples/Beefball");
        var syncedCsproj = AddSyncedProject(project, "BeefballWeb", withoutItems: true);
        var contents = File.ReadAllText(syncedCsproj);
        var firstItemGroup = contents.IndexOf("<ItemGroup>", StringComparison.Ordinal) + "<ItemGroup>".Length;
        File.WriteAllText(syncedCsproj, contents.Insert(firstItemGroup,
            "\r\n    <Compile Include=\"..\\Beefball\\DeletedByAPull.cs\"><Link>DeletedByAPull.cs</Link></Compile>"));

        var (exitCode, output) = Run("regen", project.Root);

        exitCode.ShouldBe(GlueCliRunner.ExitSuccess, output);
        var synced = File.ReadAllText(syncedCsproj);
        synced.ShouldNotContain("DeletedByAPull.cs", Case.Sensitive);
        synced.ShouldContain(@"<Link>Screens\GameScreen.cs</Link>", Case.Sensitive);
    }

    [StaFact]
    public void RenameEntity_ShouldUpdateTheSyncedProjectLink()
    {
        using var project = GoldProject.CopyOutOfRepo("Samples/Beefball");
        var syncedCsproj = AddSyncedProject(project, "BeefballWeb", withoutItems: true);

        var (exitCode, output) = Run("rename", project.Root, "--element", "Entities\\Puck", "--to", "Disc");

        exitCode.ShouldBe(GlueCliRunner.ExitSuccess, output);
        var synced = File.ReadAllText(syncedCsproj);
        synced.ShouldContain(@"<Link>Entities\Disc.cs</Link>", Case.Sensitive);
        synced.ShouldNotContain(@"Entities\Puck.cs", Case.Sensitive);
    }

    [StaFact]
    public void SetStartupScreen_ShouldSaveTheScreen()
    {
        using var project = GoldProject.CopyOutOfRepo("Samples/Beefball");
        Run("add-screen", project.Root, "--name", "Level2").exitCode.ShouldBe(GlueCliRunner.ExitSuccess);

        var (exitCode, output) = Run("set-startup-screen", project.Root, "--screen", "Level2", "--json");

        exitCode.ShouldBe(GlueCliRunner.ExitSuccess, output);
        EditProperty(Parse(output), "screen").ShouldBe("Screens\\Level2");
        // Game1.Generated.cs's startup line comes from GameCommunicationPlugin, which the test host does not load.
        ReadJson(project, "Beefball.gluj").GetProperty("StartUpScreen").GetString().ShouldBe("Screens\\Level2");
    }

    [StaFact]
    public void SetStartupScreen_ShouldExitOne_ForAnEntity()
    {
        using var project = GoldProject.CopyOutOfRepo("Samples/Beefball");

        var (exitCode, output) = Run("set-startup-screen", project.Root, "--screen", "Entities\\Puck", "--json");

        exitCode.ShouldBe(GlueCliRunner.ExitErrors, output);
        Parse(output).EditFailures.ShouldHaveSingleItem().ShouldContain("is an entity", Case.Sensitive);
    }

    /// <summary>
    /// Copies Beefball.csproj to a sibling folder and lists it in the .gluj's SyncedProjects. With
    /// <paramref name="withoutItems"/>, the copy loses its code and content items, so sync links the game's
    /// files into it the way it does for a project made from a template.
    /// </summary>
    internal static string AddSyncedProject(TempDir project, string name, bool withoutItems = false)
    {
        var folder = Path.Combine(project.Root, name);
        Directory.CreateDirectory(folder);
        var csproj = Path.Combine(folder, name + ".csproj");
        var contents = File.ReadAllText(Path.Combine(project.Root, "Beefball", "Beefball.csproj"));
        if (withoutItems)
        {
            contents = System.Text.RegularExpressions.Regex.Replace(contents,
                @"<(Compile|None|Content) Include=""[^""]*""\s*(/>|>.*?</\1>)", "",
                System.Text.RegularExpressions.RegexOptions.Singleline);
        }
        File.WriteAllText(csproj, contents);
        var glujPath = Path.Combine(project.Root, "Beefball", "Beefball.gluj");
        File.WriteAllText(glujPath, File.ReadAllText(glujPath)
            .Replace("\"SyncedProjects\": []", $"\"SyncedProjects\": [ \"../{name}/{name}.csproj\" ]"));
        return csproj;
    }

    static JsonElement ReadJson(TempDir project, params string[] pathInProject) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(new[] { project.Root, "Beefball" }.Concat(pathInProject).ToArray()))).RootElement;
}
