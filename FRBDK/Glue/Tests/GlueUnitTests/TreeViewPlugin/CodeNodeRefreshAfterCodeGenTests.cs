using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FlatRedBall.Glue.Elements;
using FlatRedBall.Glue.Events;
using FlatRedBall.Glue.Managers;
using FlatRedBall.Glue.Plugins;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using FlatRedBall.Glue.Plugins.Interfaces;
using FlatRedBall.Glue.Plugins.ExportedInterfaces.CommandInterfaces;
using FlatRedBall.Glue.SaveClasses;
using FlatRedBall.Glue.VSHelpers.Projects;
using GlueUnitTests.Tasks;
using GlueUnitTests.TestSupport;
using OfficialPlugins.TreeViewPlugin.ViewModels;
using Shouldly;

namespace GlueUnitTests.TreeViewPlugin;

/// <summary>
/// The Code node lists the element's .cs files on disk. Code generation runs after the edit that queued it
/// has already refreshed the tree, so a file it creates (the first event's .Event.cs) must refresh the tree
/// itself, or the Code node shows it only after a project reload.
/// </summary>
[Collection(nameof(TaskManagerSequentialCollection))]
public class CodeNodeRefreshAfterCodeGenTests : IDisposable
{
    readonly VisualStudioProject _originalMainProject;
    readonly GlueProjectSave _originalGlueProject;
    readonly string _originalRelativeDirectory;
    readonly bool _originalSynchronousMode;
    readonly IUiThreadMarshaller _originalMarshaller;
    readonly string _directory;
    readonly GlueProjectSave _project;

    public CodeNodeRefreshAfterCodeGenTests()
    {
        GlueTestBootstrap.EnsureInitialized();
        TreeRefreshForwardingPlugin.EnsureRegistered();

        _originalMainProject = GlueState.Self.CurrentMainProject;
        _originalGlueProject = ObjectFinder.Self.GlueProject;
        _originalRelativeDirectory = FlatRedBall.IO.FileManager.RelativeDirectory;
        _originalSynchronousMode = TaskManager.SynchronousMode;
        _originalMarshaller = TaskManager.UiThreadMarshaller;

        GlueState.Self.CurrentMainProject = TestVisualStudioProjectFactory.CreateInNewTempDirectory(out _directory);
        FlatRedBall.IO.FileManager.RelativeDirectory = _directory + "\\";
        _project = new GlueProjectSave { FileVersion = (int)GlueProjectSave.GluxVersions.ScreensHaveActivityEditMode };
        ObjectFinder.Self.GlueProject = _project;
        TaskManager.SynchronousMode = true;
        TaskManager.UiThreadMarshaller = new InlineUiThreadMarshaller();
    }

    public void Dispose()
    {
        TreeRefreshForwardingPlugin.OnRefresh = null;
        GlueState.Self.CurrentMainProject = _originalMainProject;
        ObjectFinder.Self.GlueProject = _originalGlueProject;
        FlatRedBall.IO.FileManager.RelativeDirectory = _originalRelativeDirectory;
        TaskManager.SynchronousMode = _originalSynchronousMode;
        TaskManager.UiThreadMarshaller = _originalMarshaller;
        try { Directory.Delete(_directory, recursive: true); } catch (Exception) { }
    }

    /// <summary>Stands in for the tree view plugin: hands each element refresh to the test's node.</summary>
    class TreeRefreshForwardingPlugin : PluginBase
    {
        static bool _registered;
        public static Action<GlueElement, TreeNodeRefreshType> OnRefresh;

        public static void EnsureRegistered()
        {
            if (!_registered)
            {
                PluginManager.RegisterPlugin(new TreeRefreshForwardingPlugin());
                _registered = true;
            }
        }

        public override string FriendlyName => nameof(TreeRefreshForwardingPlugin);
        public override Version Version => new(1, 0);
        public override void StartUp() => RefreshTreeNodeFor += (element, type) => OnRefresh?.Invoke(element, type);
        public override bool ShutDown(PluginShutDownReason shutDownReason) => true;
    }

    class InlineUiThreadMarshaller : IUiThreadMarshaller
    {
        public void Invoke(Action action) => action();
        public T Invoke<T>(Func<T> func) => func();
        public Task Invoke(Func<Task> func) => func();
        public Task<T> Invoke<T>(Func<Task<T>> func) => func();
        public void BeginInvoke(Action action) => action();
    }

    GlueElementNodeViewModel ShowInTree(GlueElement element)
    {
        var node = new GlueElementNodeViewModel(null, element, createChildrenNodes: true);
        node.RefreshTreeNodes(TreeNodeRefreshType.All);
        TreeRefreshForwardingPlugin.OnRefresh = (refreshed, type) =>
        {
            if (refreshed == element)
            {
                node.RefreshTreeNodes(type);
            }
        };
        return node;
    }

    static string[] CodeNodeFiles(GlueElementNodeViewModel node) =>
        node.Children.Single(child => child.Text == "Code").Children.Select(child => child.Text).ToArray();

    [StaFact]
    public void GeneratingTheFirstEvent_ShowsTheEventFileInTheCodeNode()
    {
        var screen = new ScreenSave { Name = "Screens\\GameScreen" };
        _project.Screens.Add(screen);
        var node = ShowInTree(screen);
        CodeNodeFiles(node).ShouldNotContain("GameScreen.Event.cs");

        // In the editor, adding an event refreshes the tree and queues this generation behind it, so
        // the tree has already been refreshed when the generation creates .Event.cs.
        screen.Events.Add(new EventResponseSave { EventName = "Thing", DelegateType = "System.EventHandler" });
        GlueCommands.Self.GenerateCodeCommands.GenerateElementCode(screen);

        File.Exists(Path.Combine(_directory, "Screens", "GameScreen.Event.cs")).ShouldBeTrue("premise: codegen created it");
        CodeNodeFiles(node).ShouldContain("GameScreen.Event.cs");
    }

    [StaFact]
    public void MakingAnEntityPooled_ShowsTheFactoryInTheCodeNode()
    {
        // The same gap with a different file: codegen adds the factory once the entity is created by
        // other entities, and nothing else refreshes the tree afterward.
        var entity = new EntitySave { Name = "Entities\\Bullet" };
        _project.Entities.Add(entity);
        FlatRedBall.Glue.Parsing.CodeWriter.GenerateCode(entity).Wait();
        var node = ShowInTree(entity);
        CodeNodeFiles(node).ShouldNotContain("BulletFactory.Generated.cs");

        entity.CreatedByOtherEntities = true;
        GlueCommands.Self.GenerateCodeCommands.GenerateElementCode(entity);

        CodeNodeFiles(node).ShouldContain("BulletFactory.Generated.cs");
    }
}
