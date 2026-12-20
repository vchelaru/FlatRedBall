using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlatRedBall.Glue.Elements;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using FlatRedBall.Glue.SaveClasses;
using FlatRedBall.Glue.VSHelpers.Projects;
using GlueUnitTests.TestSupport;
using Gum.DataTypes;
using GumPlugin.Managers;
using Microsoft.Build.Evaluation;
using Shouldly;
using Xunit;

namespace GlueUnitTests.GumPluginTests;

/// <summary>
/// GitHub issue #2568: regenerating after a Gum element is removed from the Gum project must drop that
/// element's GumRuntimes/Forms code from the .csproj and delete its generated files, keeping custom partials
/// on disk.
/// </summary>
public class RemovedGumElementCodeCleanupTests : IDisposable
{
    readonly VisualStudioProject _originalMainProject;
    readonly GlueProjectSave _originalGlueProject;
    readonly string _originalRelativeDirectory;
    readonly GumProjectSave _originalGumProjectSave;
    readonly List<string> _directories = new();

    public RemovedGumElementCodeCleanupTests()
    {
        GlueTestBootstrap.EnsureInitialized();

        _originalMainProject = GlueState.Self.CurrentMainProject;
        _originalGlueProject = ObjectFinder.Self.GlueProject;
        _originalRelativeDirectory = FlatRedBall.IO.FileManager.RelativeDirectory;
        _originalGumProjectSave = Gum.Managers.ObjectFinder.Self.GumProjectSave;
    }

    public void Dispose()
    {
        GlueState.Self.CurrentMainProject = _originalMainProject;
        ObjectFinder.Self.GlueProject = _originalGlueProject;
        FlatRedBall.IO.FileManager.RelativeDirectory = _originalRelativeDirectory;
        Gum.Managers.ObjectFinder.Self.GumProjectSave = _originalGumProjectSave;

        foreach (var directory in _directories)
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch
            {
                // best-effort cleanup
            }
        }
    }

    static GumProjectSave CreateGumProject()
    {
        var project = new GumProjectSave();

        void Add<T>(List<T> list, T element) where T : ElementSave
        {
            element.States.Add(new Gum.DataTypes.Variables.StateSave { Name = "Default" });
            list.Add(element);
        }

        Add(project.StandardElements, new StandardElementSave { Name = "Text" });
        Add(project.Components, new ComponentSave { Name = "Controls/Button" });
        Add(project.Screens, new Gum.DataTypes.ScreenSave { Name = "MenuScreenGum" });
        return project;
    }

    ClassLibraryProject CreateProject(string compileItems, out string directory, string parentDirectory = null, string projectName = "TestProject")
    {
        var project = TestVisualStudioProjectFactory.CreateInNewTempDirectory(out directory, projectName,
            extraItemGroupXml: compileItems, parentDirectory: parentDirectory);
        if (parentDirectory == null)
        {
            _directories.Add(directory);
        }
        return project;
    }

    static string Compile(string include) => $"<Compile Include=\"{include}\" />";

    static List<string> GetIncludesToRemove(GumProjectSave gumProject, VisualStudioProject project, string glueProjectDirectory)
    {
        var toRemove = new List<ProjectItem>();
        FileReferenceTracker.FillWithCodeBuildItemsToRemove(gumProject, toRemove, project, glueProjectDirectory);
        return toRemove.Select(item => item.EvaluatedInclude).ToList();
    }

    [Fact]
    public void RemovedStandardElement_GeneratedRuntimeDirectlyInGumRuntimes_IsRemoved()
    {
        var project = CreateProject(Compile(@"GumRuntimes\ArcRuntime.Generated.cs"), out var directory);

        GetIncludesToRemove(CreateGumProject(), project, directory + "\\")
            .ShouldBe(new[] { @"GumRuntimes\ArcRuntime.Generated.cs" });
    }

    [Fact]
    public void RemovedComponentOrScreen_CustomAndGeneratedRuntimes_AreRemoved()
    {
        var project = CreateProject(
            Compile(@"GumRuntimes\Controls\OldButtonRuntime.cs") +
            Compile(@"GumRuntimes\Controls\OldButtonRuntime.Generated.cs") +
            Compile(@"GumRuntimes\OldScreenGumRuntime.cs") +
            Compile(@"GumRuntimes\OldScreenGumRuntime.Generated.cs"),
            out var directory);

        GetIncludesToRemove(CreateGumProject(), project, directory + "\\").ShouldBe(new[]
        {
            @"GumRuntimes\Controls\OldButtonRuntime.cs",
            @"GumRuntimes\Controls\OldButtonRuntime.Generated.cs",
            @"GumRuntimes\OldScreenGumRuntime.cs",
            @"GumRuntimes\OldScreenGumRuntime.Generated.cs",
        });
    }

    [Fact]
    public void RemovedComponent_CustomAndGeneratedForms_AreRemoved()
    {
        var project = CreateProject(
            Compile(@"Forms\Components\Controls\OldButtonForms.cs") +
            Compile(@"Forms\Components\Controls\OldButtonForms.Generated.cs"),
            out var directory);

        GetIncludesToRemove(CreateGumProject(), project, directory + "\\").ShouldBe(new[]
        {
            @"Forms\Components\Controls\OldButtonForms.cs",
            @"Forms\Components\Controls\OldButtonForms.Generated.cs",
        });
    }

    [Fact]
    public void ExistingElements_AndOtherGumRuntimesFiles_AreKept()
    {
        var project = CreateProject(
            Compile(@"GumRuntimes\TextRuntime.Generated.cs") +
            Compile(@"GumRuntimes\Controls\ButtonRuntime.cs") +
            Compile(@"GumRuntimes\Controls\ButtonRuntime.Generated.cs") +
            Compile(@"GumRuntimes\MenuScreenGumRuntime.cs") +
            Compile(@"GumRuntimes\MenuScreenGumRuntime.Generated.cs") +
            Compile(@"Forms\Components\Controls\ButtonForms.cs") +
            Compile(@"Forms\Components\Controls\ButtonForms.Generated.cs") +
            Compile(@"GumRuntimes\GumIdb.Generated.cs") +
            Compile(@"Screens\GameScreenRuntime.cs"),
            out var directory);

        GetIncludesToRemove(CreateGumProject(), project, directory + "\\").ShouldBeEmpty();
    }

    [Fact]
    public void SyncedProject_LinkedRuntimeOfRemovedElement_IsResolvedAgainstThatProject()
    {
        var parent = Path.Combine(Path.GetTempPath(), "GlueUnitTests_" + Guid.NewGuid());
        _directories.Add(parent);
        CreateProject("", out var mainDirectory, parent, "Main");
        var syncedProject = CreateProject(
            $"<Compile Include=\"..\\{Path.GetFileName(mainDirectory)}\\GumRuntimes\\ArcRuntime.Generated.cs\" />",
            out _, parent, "Synced");

        // Glue resolves relative paths against the main project; the synced project's own includes must not be.
        FlatRedBall.IO.FileManager.RelativeDirectory = mainDirectory + "\\";

        GetIncludesToRemove(CreateGumProject(), syncedProject, mainDirectory + "\\").Count.ShouldBe(1);
    }

    [Fact]
    public void RemoveUnreferencedFilesFromVsProject_RemovedElement_DropsItemsAndDeletesOnlyGeneratedFile()
    {
        var project = CreateProject(
            Compile(@"GumRuntimes\ArcRuntime.Generated.cs") +
            Compile(@"GumRuntimes\OldButtonRuntime.cs") +
            Compile(@"GumRuntimes\TextRuntime.Generated.cs"),
            out var directory);
        // Load indexes the items, which RemoveItem needs; Glue loads every project it opens.
        project.Load(project.FullFileName.FullPath);
        project.ContentProject = project;
        GlueState.Self.CurrentMainProject = project;
        ObjectFinder.Self.GlueProject = new GlueProjectSave { FileVersion = (int)GlueProjectSave.LatestVersion };
        FlatRedBall.IO.FileManager.RelativeDirectory = directory + "\\";

        foreach (var file in new[] { "ArcRuntime.Generated.cs", "OldButtonRuntime.cs", "TextRuntime.Generated.cs" })
        {
            Directory.CreateDirectory(Path.Combine(directory, "GumRuntimes"));
            File.WriteAllText(Path.Combine(directory, "GumRuntimes", file), "// code");
        }

        var gumProject = CreateGumProject();
        var gumxPath = Path.Combine(directory, "Content", "GumProject", "GumProject.gumx");
        Directory.CreateDirectory(Path.GetDirectoryName(gumxPath)!);
        gumProject.Save(gumxPath, saveElements: false);
        gumProject.FullFileName = gumxPath;
        Gum.Managers.ObjectFinder.Self.GumProjectSave = gumProject;

        FileReferenceTracker.Self.RemoveUnreferencedFilesFromVsProject();

        project.EvaluatedItems.Where(item => item.ItemType == "Compile").Select(item => item.EvaluatedInclude)
            .ShouldBe(new[] { @"GumRuntimes\TextRuntime.Generated.cs" });
        File.Exists(Path.Combine(directory, "GumRuntimes", "ArcRuntime.Generated.cs")).ShouldBeFalse();
        File.Exists(Path.Combine(directory, "GumRuntimes", "OldButtonRuntime.cs")).ShouldBeTrue();
        File.Exists(Path.Combine(directory, "GumRuntimes", "TextRuntime.Generated.cs")).ShouldBeTrue();
    }
}
