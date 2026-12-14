using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FlatRedBall.Glue.IO;
using FlatRedBall.Glue.Managers;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using FlatRedBall.Glue.Tasks;
using FlatRedBall.Glue.VSHelpers.Projects;
using FlatRedBall.IO;
using GlueUnitTests.TestSupport;
using Shouldly;
using Xunit;

namespace GlueUnitTests.IO;

// Glue reloads a .csproj that changed on disk. It must react to every change made outside Glue, including one made
// right after Glue's own save, and must not react to its own writes.
public class CsprojReloadTests : IDisposable
{
    // Long path: the watcher reports long paths, and the temp directory can be an 8.3 short path.
    readonly string directory = Path.Combine(LongPath(Path.GetTempPath()), nameof(CsprojReloadTests) + "_" + Guid.NewGuid().ToString("N"));
    readonly VisualStudioProject originalProject;
    readonly string originalRelativeDirectory;
    readonly string originalDefaultRelativeDirectory;
    readonly Func<string, Task> originalReload;
    readonly List<string> reloads = new();

    public CsprojReloadTests()
    {
        GlueTestBootstrap.EnsureInitialized();
        Directory.CreateDirectory(directory);
        originalProject = GlueState.Self.CurrentMainProject;
        originalRelativeDirectory = FileManager.RelativeDirectory;
        originalDefaultRelativeDirectory = FileManager.DefaultRelativeDirectory;
        originalReload = UpdateReactor.ReloadMainProject;
        UpdateReactor.ReloadMainProject = fileName =>
        {
            lock (reloads) { reloads.Add(fileName); }
            return Task.CompletedTask;
        };
    }

    public void Dispose()
    {
        UpdateReactor.ReloadMainProject = originalReload;
        GlueState.Self.SyncedProjects.Clear();
        // Turns the watcher off rather than back on: an earlier test's project folder may be gone already.
        GlueState.Self.CurrentMainProject = null;
        FileWatchManager.UpdateToProjectDirectory();
        GlueState.Self.CurrentMainProject = originalProject;
        FileManager.RelativeDirectory = originalRelativeDirectory;
        FileManager.DefaultRelativeDirectory = originalDefaultRelativeDirectory;
        try { Directory.Delete(directory, recursive: true); } catch (Exception) { }
    }

    // A real FNA game .csproj (the lightest type ProjectCreator recognizes), loaded the way Glue loads one.
    static VisualStudioProject CreateGameProject(string projectDirectory, string name)
    {
        Directory.CreateDirectory(projectDirectory);
        var csproj = Path.Combine(projectDirectory, name + ".csproj");
        File.WriteAllText(csproj, $@"<Project xmlns=""http://schemas.microsoft.com/developer/msbuild/2003"">
  <PropertyGroup>
    <RootNamespace>{name}</RootNamespace>
    <DefineConstants>FNA</DefineConstants>
  </PropertyGroup>
  <ItemGroup>
  </ItemGroup>
</Project>");
        // ProjectSyncer.LocateSolution needs a .sln naming the .csproj.
        File.WriteAllText(Path.Combine(projectDirectory, name + ".sln"), $@"Microsoft Visual Studio Solution File, Format Version 12.00
Project(""{{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}}"") = ""{name}"", ""{name}.csproj"", ""{{11111111-1111-1111-1111-111111111111}}""
EndProject
");
        GlueTestBootstrap.EnsureMsBuildEnvironmentVariable();
        var project = (VisualStudioProject)ProjectCreator.CreateProject(csproj).Project;
        project.Load(csproj);
        return project;
    }

    static void AddOnDisk(string csproj, string include) =>
        File.WriteAllText(csproj, File.ReadAllText(csproj).Replace("<ItemGroup>", $"<ItemGroup>\n    <Compile Include=\"{include}\" />"));

    [Fact]
    public void Save_ShouldMarkItsOwnWriteSoTheWatcherSkipsIt()
    {
        var project = CreateGameProject(Path.Combine(directory, "Game"), "Game");

        project.AddCodeBuildItem(Path.Combine(directory, "Game", "AddedByGlue.cs"));
        project.Save(project.FullFileName.FullPath);

        FileWatchManager.IsUnchangedSelfWrite(project.FullFileName).ShouldBeTrue();
    }

    [Fact]
    public async Task Watcher_ShouldReloadTheProject_WhenTheCsprojChangesRightAfterGlueSaved()
    {
        // The watcher watches the folder above the project, so that folder is our own: other writes to it would keep
        // the watcher's debounce from ever letting a flush through.
        var projectDirectory = Path.Combine(directory, "Game");
        var project = CreateGameProject(projectDirectory, "Game");
        GlueState.Self.CurrentMainProject = project;
        FileWatchManager.UpdateToProjectDirectory();
        // As in a loaded project: the watcher's skip check resolves the names it is given against this, on the
        // watcher's own thread, which uses the default.
        FileManager.DefaultRelativeDirectory = projectDirectory + "\\";
        FileManager.RelativeDirectory = projectDirectory + "\\";
        var csproj = project.FullFileName.FullPath;

        project.AddCodeBuildItem(Path.Combine(projectDirectory, "AddedByGlue.cs"));
        project.Save(csproj);
        await Task.Delay(300);
        AddOnDisk(csproj, "PulledFromGit.cs");
        // Past the watcher's 500 ms debounce.
        await Task.Delay(1500);
        await FileWatchManager.Flush();
        await TaskManager.Self.WaitForAllTasksFinished();

        reloads.ShouldContain(fileName => new FilePath(fileName) == project.FullFileName);
    }

    [Fact]
    public async Task UpdateFile_ShouldReloadTheMainProject_WhenItsCsprojChanges()
    {
        var projectDirectory = Path.Combine(directory, "Game");
        var project = CreateGameProject(projectDirectory, "Game");
        GlueState.Self.CurrentMainProject = project;
        FileManager.RelativeDirectory = projectDirectory + "\\";

        await UpdateReactor.UpdateFile(project.FullFileName);
        await TaskManager.Self.WaitForAllTasksFinished();

        reloads.ShouldContain(fileName => new FilePath(fileName) == project.FullFileName);
    }

    [Fact]
    public async Task UpdateFile_ShouldReloadASyncedProjectFromDisk_WhenItsCsprojChanges()
    {
        var mainDirectory = Path.Combine(directory, "Game");
        GlueState.Self.CurrentMainProject = CreateGameProject(mainDirectory, "Game");
        FileManager.RelativeDirectory = mainDirectory + "\\";
        var syncedCsproj = CreateGameProject(Path.Combine(directory, "GameSynced"), "GameSynced").FullFileName.FullPath;
        ProjectLoader.AddSyncedProjectToProjectManager(syncedCsproj).ShouldBeTrue();
        var originalSynced = GlueState.Self.SyncedProjects.Single();

        AddOnDisk(syncedCsproj, "PulledFromGit.cs");
        await UpdateReactor.UpdateFile(new FilePath(syncedCsproj));
        await TaskManager.Self.WaitForAllTasksFinished();

        var reloaded = GlueState.Self.SyncedProjects.Single();
        reloaded.ShouldNotBeSameAs(originalSynced);
        reloaded.IsFilePartOfProject(Path.Combine(directory, "GameSynced", "PulledFromGit.cs")).ShouldBeTrue();
        reloads.ShouldBeEmpty();
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern uint GetLongPathName(string shortPath, System.Text.StringBuilder longPath, uint bufferLength);

    static string LongPath(string path)
    {
        var builder = new System.Text.StringBuilder(1024);
        return GetLongPathName(path, builder, (uint)builder.Capacity) > 0 ? builder.ToString() : path;
    }
}
