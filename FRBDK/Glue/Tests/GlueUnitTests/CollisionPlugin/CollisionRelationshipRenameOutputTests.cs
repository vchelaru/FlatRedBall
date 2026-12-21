using System;
using System.Collections.Generic;
using System.IO;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using GlueUnitTests.Tasks;
using FlatRedBall.Glue.Elements;
using FlatRedBall.Glue.Plugins;
using FlatRedBall.Glue.SaveClasses;
using GlueUnitTests.TestSupport;
using OfficialPlugins.CollisionPlugin.Controllers;
using OfficialPlugins.CollisionPlugin.Managers;
using Shouldly;
using Xunit;

namespace GlueUnitTests.CollisionPlugin;

/// <summary>
/// Renaming an object a collision relationship uses prints which relationship was repointed. The line names the
/// relationship as the user sees it (EnemyVsWalls), not its generated backing field (mEnemyVsWalls).
/// </summary>
[Collection(nameof(TaskManagerSequentialCollection))]
public class CollisionRelationshipRenameOutputTests : IDisposable
{
    readonly FlatRedBall.Glue.VSHelpers.Projects.VisualStudioProject _originalMainProject;
    readonly GlueProjectSave _originalGlueProject;
    readonly string _originalRelativeDirectory;
    readonly string _tempProjectDirectory;

    public CollisionRelationshipRenameOutputTests()
    {
        GlueTestBootstrap.EnsureInitialized();
        GlueTestBootstrap.EnsureCollisionPluginAssetTypesRegistered();
        OutputRecordingPlugin.EnsureRegistered();

        _originalMainProject = GlueState.Self.CurrentMainProject;
        _originalGlueProject = ObjectFinder.Self.GlueProject;
        _originalRelativeDirectory = FlatRedBall.IO.FileManager.RelativeDirectory;
        // The rename saves the project, which needs a real project file.
        GlueState.Self.CurrentMainProject = TestVisualStudioProjectFactory.CreateInNewTempDirectory(out _tempProjectDirectory);
        FlatRedBall.IO.FileManager.RelativeDirectory = _tempProjectDirectory + "\\";
    }

    public void Dispose()
    {
        GlueState.Self.CurrentMainProject = _originalMainProject;
        ObjectFinder.Self.GlueProject = _originalGlueProject;
        FlatRedBall.IO.FileManager.RelativeDirectory = _originalRelativeDirectory;
        try
        {
            Directory.Delete(_tempProjectDirectory, recursive: true);
        }
        catch
        {
            // best-effort cleanup
        }
    }

    [Fact]
    public void HandleNamedObjectRenamed_ShouldNameTheRelationshipByInstanceName_InTheOutput()
    {
        var project = new GlueProjectSave();
        project.Entities.Add(new EntitySave { Name = "Entities\\Enemy" });
        var screen = new ScreenSave { Name = "Screens\\GameScreen" };
        var list = new NamedObjectSave
        {
            InstanceName = "FoeList",
            SourceType = SourceType.FlatRedBallType,
            SourceClassType = "PositionedObjectList<T>",
            SourceClassGenericType = "Entities\\Enemy"
        };
        var relationship = new NamedObjectSave
        {
            InstanceName = "EnemyVsWalls",
            SourceType = SourceType.FlatRedBallType,
            SourceClassType = AssetTypeInfoManager.Self.CollisionRelationshipAti.QualifiedRuntimeTypeName.QualifiedType,
            HasPublicProperty = true
        };
        relationship.Properties.SetValue("FirstCollisionName", "EnemyList");
        screen.NamedObjects.Add(list);
        screen.NamedObjects.Add(relationship);
        project.Screens.Add(screen);
        ObjectFinder.Self.GlueProject = project;

        lock (OutputRecordingPlugin.Output) { OutputRecordingPlugin.Output.Clear(); }

        CollisionRelationshipViewModelController.HandleNamedObjectRenamed(list, "EnemyList");

        List<string> output;
        lock (OutputRecordingPlugin.Output) { output = new List<string>(OutputRecordingPlugin.Output); }
        output.ShouldContain(line => line.Contains("Renaming EnemyVsWalls.EnemyList to EnemyVsWalls.FoeList"), string.Join("\n", output));
        output.ShouldNotContain(line => line.Contains("mEnemyVsWalls"));
    }

    class OutputRecordingPlugin : PluginBase
    {
        static readonly object _lock = new();
        static bool _registered;

        public static List<string> Output { get; } = new();

        public static void EnsureRegistered()
        {
            lock (_lock)
            {
                if (!_registered)
                {
                    _registered = true;
                    PluginManager.RegisterPlugin(new OutputRecordingPlugin());
                }
            }
        }

        public override string FriendlyName => "Collision Rename Output Recording Plugin (test)";
        public override System.Version Version => new(1, 0);

        public override void StartUp()
        {
            OnOutputHandler = output =>
            {
                lock (Output) { Output.Add(output); }
            };
        }

        public override bool ShutDown(FlatRedBall.Glue.Plugins.Interfaces.PluginShutDownReason shutDownReason) => true;
    }
}
