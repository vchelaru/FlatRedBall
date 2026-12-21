using System.IO;
using System.Threading.Tasks;
using System.Xml.Linq;
using FlatRedBall.Glue.IO;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using FlatRedBall.Glue.VSHelpers.Projects;
using FlatRedBall.IO;
using GlueUnitTests.TestSupport;
using GumPlugin.Managers;
using Shouldly;
using Xunit;

namespace GlueUnitTests.GumPluginTests;

/// <summary>
/// GitHub issue #1693: a component deleted in Gum leaves its Forms files behind. Opening the project, or the
/// .gumx changing while Glue is open, must drop them from the .csproj, delete the generated file and keep the
/// custom partial on disk.
/// </summary>
[Trait("Category", "BuildSmoke")]
public class RemovedGumComponentFormsProjectLoadTests
{
    const string GeneratedInclude = @"Forms\Components\Controls\Issue1693RemovedForms.Generated.cs";
    const string CustomInclude = @"Forms\Components\Controls\Issue1693RemovedForms.cs";

    [StaFact]
    public async Task LoadProject_ComponentRemovedFromGumProject_RemovesItsFormsFiles()
    {
        GlueTestBootstrap.EnsureGameProjectPluginsRegistered();

        using var project = GoldProject.CopyOutOfRepo("Samples/FormsSampleProject");
        var projectDirectory = Path.Combine(project.Root, "FormsSampleProject");
        var csprojPath = Path.Combine(projectDirectory, "FormsSampleProject.csproj");

        // The state Glue finds after the component was deleted in Gum while Glue was closed: its Forms files
        // are still on disk and in the csproj, but the .gumx no longer lists it.
        WriteOrphanedFormsFiles(projectDirectory);
        AddCompileItems(csprojPath, GeneratedInclude, CustomInclude);

        await GoldProject.LoadInGlueAsync(csprojPath);

        AssertFormsFilesRemoved(projectDirectory);
    }

    [StaFact]
    public async Task GumProjectChanged_ComponentRemovedFromGumProject_RemovesItsFormsFiles()
    {
        GlueTestBootstrap.EnsureGameProjectPluginsRegistered();

        using var project = GoldProject.CopyOutOfRepo("Samples/FormsSampleProject");
        var projectDirectory = Path.Combine(project.Root, "FormsSampleProject");
        var csprojPath = Path.Combine(projectDirectory, "FormsSampleProject.csproj");

        await GoldProject.LoadInGlueAsync(csprojPath);

        // The component's Forms files as Glue generated them before it was deleted in Gum.
        WriteOrphanedFormsFiles(projectDirectory);
        await GlueCommands.Self.ProjectCommands.TryAddCodeFileToProjectAsync(new FilePath(Path.Combine(projectDirectory, GeneratedInclude)));
        await GlueCommands.Self.ProjectCommands.TryAddCodeFileToProjectAsync(new FilePath(Path.Combine(projectDirectory, CustomInclude)));
        GlueState.Self.CurrentMainProject.IsFilePartOfProject(GeneratedInclude, BuildItemMembershipType.CompileOrContentPipeline)
            .ShouldBeTrue("setup: the generated file should start out in the project");

        // Gum saves the .gumx without the component; Glue's file watcher reports the change.
        var gumxPath = Gum.Managers.ObjectFinder.Self.GumProjectSave.FullFileName;
        FileChangeManager.Self.HandleFileChange(new FilePath(gumxPath), FileChangeType.Modified);

        AssertFormsFilesRemoved(projectDirectory);
    }

    static void WriteOrphanedFormsFiles(string projectDirectory)
    {
        foreach (var include in new[] { GeneratedInclude, CustomInclude })
        {
            var path = Path.Combine(projectDirectory, include);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "// code");
        }
    }

    static void AssertFormsFilesRemoved(string projectDirectory)
    {
        var mainProject = GlueState.Self.CurrentMainProject;
        mainProject.IsFilePartOfProject(GeneratedInclude, BuildItemMembershipType.CompileOrContentPipeline).ShouldBeFalse();
        mainProject.IsFilePartOfProject(CustomInclude, BuildItemMembershipType.CompileOrContentPipeline).ShouldBeFalse();
        File.Exists(Path.Combine(projectDirectory, GeneratedInclude)).ShouldBeFalse();
        File.Exists(Path.Combine(projectDirectory, CustomInclude)).ShouldBeTrue();
    }

    static void AddCompileItems(string csprojPath, params string[] includes)
    {
        var document = XDocument.Load(csprojPath);
        var ns = document.Root!.Name.Namespace;

        var itemGroup = new XElement(ns + "ItemGroup");
        foreach (var include in includes)
        {
            itemGroup.Add(new XElement(ns + "Compile", new XAttribute("Include", include)));
        }

        document.Root.Add(itemGroup);
        document.Save(csprojPath);
    }
}
