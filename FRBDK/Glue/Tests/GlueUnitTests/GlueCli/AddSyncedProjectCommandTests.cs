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
/// <c>GlueCli add-synced-project</c> against a temp copy of Samples/Beefball, with the repo's web template folder
/// so the create step needs no download. Building the web project needs the wasm-tools workload.
/// </summary>
[Trait("Category", "BuildSmoke")]
public class AddSyncedProjectCommandTests
{
    static string WebTemplate => Path.Combine(GoldProject.FindRepoRoot(), "Templates", "FlatRedBallWebTemplate");

    [StaFact]
    public void AddSyncedProject_ShouldCreateASyncedWebProject_ThatBuilds()
    {
        using var project = GoldProject.CopyOutOfRepo("Samples/Beefball");
        Regen(project.Root);

        var (exitCode, output) = Run("add-synced-project", project.Root, "--template", WebTemplate,
            "--name", "BeefballWeb", "--json");

        exitCode.ShouldBe(GlueCliRunner.ExitSuccess, output);
        var csproj = Path.Combine(project.Root, "BeefballWeb", "BeefballWeb", "BeefballWeb.csproj");
        File.Exists(csproj).ShouldBeTrue(output);
        EditProperty(Parse(output), "project").ShouldBe(@"../BeefballWeb/BeefballWeb/BeefballWeb.csproj");

        var gluj = JsonDocument.Parse(File.ReadAllText(Path.Combine(project.Root, "Beefball", "Beefball.gluj"))).RootElement;
        gluj.GetProperty("SyncedProjects").EnumerateArray().Select(item => item.GetString())
            .ShouldBe(new[] { "../BeefballWeb/BeefballWeb/BeefballWeb.csproj" });

        // The game's Game1 is linked in, so the template's own copy is gone.
        File.Exists(Path.Combine(Path.GetDirectoryName(csproj)!, "Game1.cs")).ShouldBeFalse();
        var contents = File.ReadAllText(csproj);
        contents.ShouldContain(@"<Link>Screens\GameScreen.cs</Link>", Case.Sensitive);
        contents.ShouldContain(@"<Link>Game1.cs</Link>", Case.Sensitive);

        var (buildExit, buildOutput) = NestedDotnetCli.Run($"build \"{csproj}\" -c Debug");
        buildExit.ShouldBe(0, buildOutput);
    }

    [StaFact]
    public void AddSyncedProject_ShouldExitOne_ForAnUnknownTemplate()
    {
        using var project = GoldProject.CopyOutOfRepo("Samples/Beefball");

        var (exitCode, output) = Run("add-synced-project", project.Root, "--template", "android", "--name", "BeefballAndroid");

        exitCode.ShouldBe(GlueCliRunner.ExitErrors, output);
        output.ShouldContain("Unknown template android", Case.Sensitive);
        Directory.Exists(Path.Combine(project.Root, "BeefballAndroid")).ShouldBeFalse();
    }
}
