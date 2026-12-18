using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FlatRedBall.Glue.Elements;
using FlatRedBall.Glue.IO;
using FlatRedBall.Glue.Managers;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using FlatRedBall.Glue.Plugins.ExportedImplementations.CommandInterfaces;
using FlatRedBall.Glue.SaveClasses;
using FlatRedBall.Glue.Tasks;
using FlatRedBall.IO;
using GlueUnitTests.TestSupport;
using Newtonsoft.Json.Linq;
using Shouldly;
using Xunit;

namespace GlueUnitTests.IO;

// Glue must never write a .gluj/.glsj/.glej whose content changed on disk since Glue last read or wrote it (a git
// pull during startup, or right after a Glue save). It reloads the file instead.
public class GlueFileBaselineTests : IDisposable
{
    // Long path: the watcher reports long paths, and the temp directory can be an 8.3 short path. Our own folder,
    // because the watcher watches the folder above the project and other writes there would hold off its flush.
    readonly string directory = Path.Combine(LongPath(Path.GetTempPath()), nameof(GlueFileBaselineTests) + "_" + Guid.NewGuid().ToString("N"));
    readonly FlatRedBall.Glue.VSHelpers.Projects.VisualStudioProject originalMainProject;
    readonly GlueProjectSave originalGlueProject;
    readonly string originalRelativeDirectory;
    readonly string originalDefaultRelativeDirectory;
    readonly Action<FilePath> originalReload;
    readonly List<FilePath> reloads = new();
    readonly string originalLogFilePath;
    readonly Action<string> originalShowLogPrompt;
    readonly List<string> logPrompts = new();
    readonly string projectDirectory;

    public GlueFileBaselineTests()
    {
        GlueTestBootstrap.EnsureInitialized();
        Directory.CreateDirectory(directory);
        originalMainProject = GlueState.Self.CurrentMainProject;
        originalGlueProject = ObjectFinder.Self.GlueProject;
        originalRelativeDirectory = FileManager.RelativeDirectory;
        originalDefaultRelativeDirectory = FileManager.DefaultRelativeDirectory;
        originalReload = GlueFileBaseline.ReloadChangedFile;
        GlueFileBaseline.ReloadChangedFile = filePath => { lock (reloads) { reloads.Add(filePath); } };
        originalLogFilePath = GlueFileBaseline.LogFilePath;
        originalShowLogPrompt = GlueFileBaseline.ShowLogPrompt;
        GlueFileBaseline.LogFilePath = Path.Combine(directory, "SkippedGlueSaves.log");
        GlueFileBaseline.ShowLogPrompt = logFilePath => { lock (logPrompts) { logPrompts.Add(logFilePath); } };

        GlueState.Self.CurrentMainProject =
            TestVisualStudioProjectFactory.CreateInNewTempDirectory(out projectDirectory, parentDirectory: directory);
        FileManager.RelativeDirectory = projectDirectory + "\\";
        FileManager.DefaultRelativeDirectory = projectDirectory + "\\";
    }

    public void Dispose()
    {
        GlueFileBaseline.ReloadChangedFile = originalReload;
        GlueFileBaseline.LogFilePath = originalLogFilePath;
        GlueFileBaseline.ShowLogPrompt = originalShowLogPrompt;
        GlueFileBaseline.Clear();
        // Turns the watcher off rather than back on: an earlier test's project folder may be gone already.
        GlueState.Self.CurrentMainProject = null;
        FileWatchManager.UpdateToProjectDirectory();
        GlueState.Self.CurrentMainProject = originalMainProject;
        ObjectFinder.Self.GlueProject = originalGlueProject;
        FileManager.RelativeDirectory = originalRelativeDirectory;
        FileManager.DefaultRelativeDirectory = originalDefaultRelativeDirectory;
        try { Directory.Delete(directory, recursive: true); } catch (Exception) { }
    }

    FilePath GlujPath => GlueState.Self.GlueProjectFileName;
    FilePath LevelPath => new(Path.Combine(projectDirectory, "Screens", "Level.glsj"));

    // Writes a project with one screen, then loads it from the early read the way startup does.
    void CreateAndLoadProject()
    {
        var project = new GlueProjectSave { FileVersion = GlueProjectSave.LatestVersion };
        project.Screens.Add(new ScreenSave { Name = "Screens\\Level" });
        // The project's version decides whether GlujPath is a .gluj or a .glux.
        ObjectFinder.Self.GlueProject = project;
        project.Save("GLUE", GlujPath.FullPath, out var saveException).ShouldBeTrue(saveException?.ToString());
        GlueFileBaseline.Clear();

        var earlyRead = GlueProjectSaveExtensions.Prefetch(GlujPath);
        ObjectFinder.Self.GlueProject = GlueProjectSaveExtensions.Load(GlujPath, earlyRead);
    }

    // What a teammate's pull does: adds an instance to the screen's file.
    void AddInstanceOnDisk(string instanceName)
    {
        var json = JObject.Parse(File.ReadAllText(LevelPath.FullPath));
        if (json["NamedObjects"] is not JArray namedObjects)
        {
            json["NamedObjects"] = namedObjects = new JArray();
        }
        namedObjects.Add(new JObject { ["InstanceName"] = instanceName });
        File.WriteAllText(LevelPath.FullPath, json.ToString());
    }

    [Fact]
    public void SaveProjectAndElements_ShouldNotOverwriteAnElement_ThatChangedOnDiskSinceTheLoad()
    {
        CreateAndLoadProject();
        AddInstanceOnDisk("YogSothothInstance");

        GluxCommands.Self.SaveProjectAndElementsImmediately();

        File.ReadAllText(LevelPath.FullPath).ShouldContain("YogSothothInstance");
        reloads.ShouldContain(LevelPath);
    }

    [Fact]
    public async Task SaveElement_ShouldNotOverwrite_WhenTheFileChangedRightAfterGluesOwnSave()
    {
        CreateAndLoadProject();
        var level = ObjectFinder.Self.GlueProject.Screens.Single();
        await GlueCommands.Self.GluxCommands.SaveElementAsync(level);

        AddInstanceOnDisk("YogSothothInstance");
        await GlueCommands.Self.GluxCommands.SaveElementAsync(level);

        File.ReadAllText(LevelPath.FullPath).ShouldContain("YogSothothInstance");
        reloads.ShouldContain(LevelPath);
    }

    [Fact]
    public async Task SkippedWrite_ShouldLogTheChangeAndWhatAskedForTheSave_AndPromptOnce()
    {
        CreateAndLoadProject();
        var level = ObjectFinder.Self.GlueProject.Screens.Single();
        AddInstanceOnDisk("YogSothothInstance");

        await GlueCommands.Self.GluxCommands.SaveElementAsync(level);
        await GlueCommands.Self.GluxCommands.SaveElementAsync(level);

        var log = File.ReadAllText(GlueFileBaseline.LogFilePath);
        log.ShouldContain("Glue did not save " + LevelPath.FullPath);
        log.ShouldContain("YogSothothInstance");
        // The save runs as a queued task, so only the stack captured when it was queued names this caller.
        log.ShouldContain(nameof(SkippedWrite_ShouldLogTheChangeAndWhatAskedForTheSave_AndPromptOnce));
        log.Split("==== ").Length.ShouldBe(3);
        logPrompts.ShouldBe(new[] { GlueFileBaseline.LogFilePath });
    }

    [Fact]
    public async Task Save_ShouldWrite_WhenOnlyGlueChangedTheFile()
    {
        CreateAndLoadProject();
        var level = ObjectFinder.Self.GlueProject.Screens.Single();
        level.NamedObjects.Add(new NamedObjectSave { InstanceName = "AddedInGlue" });

        await GlueCommands.Self.GluxCommands.SaveElementAsync(level);
        GluxCommands.Self.SaveProjectAndElementsImmediately();

        File.ReadAllText(LevelPath.FullPath).ShouldContain("AddedInGlue");
        reloads.ShouldBeEmpty();
        File.Exists(GlueFileBaseline.LogFilePath).ShouldBeFalse();
        logPrompts.ShouldBeEmpty();
        // The watcher skips Glue's own write.
        FileWatchManager.IsUnchangedSelfWrite(LevelPath).ShouldBeTrue();
    }

    [Fact]
    public async Task Watcher_ShouldReactToAnElement_ThatChangesRightAfterGlueSavedIt()
    {
        CreateAndLoadProject();
        FileWatchManager.UpdateToProjectDirectory();
        var reactions = new List<string>();
        void OnTask(TaskEvent taskEvent, GlueTaskBase task)
        {
            if (task.DisplayInfo?.StartsWith(FileWatchManager.ReactingToChangedFileTaskPrefix) == true)
            {
                lock (reactions) { reactions.Add(task.DisplayInfo); }
            }
        }
        TaskManager.Self.TaskAddedOrRemoved += OnTask;
        try
        {
            GluxCommands.Self.SaveProjectAndElementsImmediately();
            await Task.Delay(300);
            AddInstanceOnDisk("YogSothothInstance");
            // Past the watcher's 500 ms debounce, and well inside the old 5 s self-save window.
            await Task.Delay(1500);
            await FileWatchManager.Flush();
            await TaskManager.Self.WaitForAllTasksFinished();
        }
        finally
        {
            TaskManager.Self.TaskAddedOrRemoved -= OnTask;
        }

        reactions.ShouldContain(item => item.EndsWith("Level.glsj"));
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern uint GetLongPathName(string shortPath, System.Text.StringBuilder longPath, uint bufferLength);

    static string LongPath(string path)
    {
        var builder = new System.Text.StringBuilder(1024);
        return GetLongPathName(path, builder, (uint)builder.Capacity) > 0 ? builder.ToString() : path;
    }
}
