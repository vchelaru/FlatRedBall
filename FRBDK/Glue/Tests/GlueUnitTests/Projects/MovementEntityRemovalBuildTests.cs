using System.IO;
using System.Threading.Tasks;
using FlatRedBall.Glue.Managers;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using GlueUnitTests.TestSupport;
using Shouldly;
using Xunit;

namespace GlueUnitTests.Projects;

/// <summary>
/// Making an entity top-down adds project-wide classes that use members of DataTypes.TopDownValues, and those
/// members only exist while some entity's csv feeds that class. Deleting the last top-down entity has to take
/// those classes with it, or the project no longer compiles (issue #1691). Beefball has no movement entities
/// of its own, so it stands in for a new project.
/// </summary>
[Trait("Category", "BuildSmoke")]
public class MovementEntityRemovalBuildTests : DeleteDialogTestBase
{
    [StaFact]
    public async Task Beefball_AddThenRemoveTopDownEntity_ThenBuild_ShouldSucceed()
    {
        GlueTestBootstrap.EnsureGameProjectPluginsRegistered();

        using var project = GoldProject.CopyOutOfRepo("Samples/Beefball");
        var csproj = Path.Combine(project.Root, "Beefball", "Beefball.csproj");
        GoldProject.DeleteGeneratedCode(project.Root);
        await GoldProject.LoadInGlueAsync(csproj);

        var entity = GlueCommands.Self.GluxCommands.EntityCommands.AddEntity("Entities\\TopDownRemovalTestEntity", is2D: true);
        TopDownPlugin.Controllers.MainController.Self.ResetViewModel();
        new global::EntityInputMovementPlugin.Logic.EntityInputMovementCommands().MakeEntityTopDown(entity);
        await TaskManager.Self.WaitForAllTasksFinished();

        File.Exists(Path.Combine(project.Root, "Beefball", "TopDown", "TopDownAnimationControllerGenerator.Generated.cs")).ShouldBeTrue(
            "Pins the fixture: making the entity top-down should have added the shared animation controller.");

        AnswerDeleteDialog();
        (await GlueCommands.Self.DialogCommands.AskToRemoveEntityAsync(entity)).ShouldBeTrue();
        await TaskManager.Self.WaitForAllTasksFinished();

        GlueTestBootstrap.RecordedDialogMessages.ShouldBeEmpty();
        ErrorRecordingPlugin.Errors.ShouldBeEmpty();

        var (exitCode, output) = NestedDotnetCli.Run($"build \"{csproj}\" -c Debug");
        exitCode.ShouldBe(0, $"dotnet build failed after removing the top-down entity:\n{output}");
    }
}
