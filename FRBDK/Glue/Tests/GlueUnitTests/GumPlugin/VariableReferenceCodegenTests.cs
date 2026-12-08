using System;
using System.Collections.Generic;
using FlatRedBall.Glue.Managers;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using FlatRedBall.Glue.SaveClasses;
using Gum.DataTypes;
using Gum.DataTypes.Variables;
using StateSave = Gum.DataTypes.Variables.StateSave;
using GlueUnitTests.TestSupport;
using GlueUnitTests.Tasks;
using GumPlugin.CodeGeneration;
using Shouldly;

namespace GlueUnitTests.GumPluginTests;

// Issue #2545: Gum stores a design token binding as a VariableReferences row such as
// "Color = {Brand:color.primary}" and bakes the resolved value into the save. The default-state
// reference loop read any row with a "." as instance.property and emitted
// "{Brand:color.PropertyChanged += ...", which does not compile.
[Collection(nameof(TaskManagerSequentialCollection))]
public class VariableReferenceCodegenTests : IDisposable
{
    private readonly FlatRedBall.Glue.VSHelpers.Projects.VisualStudioProject _originalMainProject;
    private readonly GlueProjectSave _originalGlueProject;
    private readonly bool _originalSynchronousMode;
    private readonly GumProjectSave? _originalGumProjectSave;
    private readonly string _tempProjectDirectory;

    public VariableReferenceCodegenTests()
    {
        GlueTestBootstrap.EnsureInitialized();

        _originalMainProject = GlueState.Self.CurrentMainProject;
        _originalGlueProject = FlatRedBall.Glue.Elements.ObjectFinder.Self.GlueProject;
        _originalSynchronousMode = TaskManager.SynchronousMode;
        _originalGumProjectSave = Gum.Managers.ObjectFinder.Self.GumProjectSave;

        var vsProject = TestVisualStudioProjectFactory.CreateInNewTempDirectory(out _tempProjectDirectory);
        GlueState.Self.CurrentMainProject = vsProject;

        FlatRedBall.Glue.Elements.ObjectFinder.Self.GlueProject = new GlueProjectSave
        {
            FileVersion = GlueProjectSave.LatestVersion
        };
        TaskManager.SynchronousMode = true;

        Gum.Managers.ObjectFinder.Self.GumProjectSave = new GumProjectSave
        {
            FullFileName = System.IO.Path.Combine(_tempProjectDirectory, "GumProject", "GumProject.gumx"),
            Version = (int)GumProjectSave.GumxVersions.ShapeVariableExpansion
        };

        // See CustomVariableStateCodegenTests: drop the process-wide element-name cache.
        Gum.Managers.ObjectFinder.Self.ForceResetCache();
        Gum.Managers.ObjectFinder.Self.DisableCache();
    }

    public void Dispose()
    {
        GlueState.Self.CurrentMainProject = _originalMainProject;
        FlatRedBall.Glue.Elements.ObjectFinder.Self.GlueProject = _originalGlueProject;
        TaskManager.SynchronousMode = _originalSynchronousMode;
        Gum.Managers.ObjectFinder.Self.GumProjectSave = _originalGumProjectSave;

        try
        {
            System.IO.Directory.Delete(_tempProjectDirectory, recursive: true);
        }
        catch
        {
            // best-effort cleanup; a stray temp dir isn't worth failing the test over
        }
    }

    private ComponentSave BuildComponentWithReferences(params string[] rows)
    {
        var gumProject = Gum.Managers.ObjectFinder.Self.GumProjectSave!;

        var container = new StandardElementSave { Name = "Container" };
        container.Initialize(Gum.Managers.StandardElementsManager.Self.GetDefaultStateFor("Container"));
        gumProject.StandardElements.Add(container);

        var comp = new ComponentSave { Name = "Comp", BaseType = "Container" };
        comp.Instances.Add(new InstanceSave { Name = "Target", BaseType = "Container" });
        comp.Instances.Add(new InstanceSave { Name = "Other", BaseType = "Container" });

        var defaultState = new StateSave { Name = "Default" };
        defaultState.VariableLists.Add(new VariableListSave<string>
        {
            Name = "Target.VariableReferences",
            Type = "string",
            Value = new List<string>(rows)
        });
        comp.States.Add(defaultState);
        comp.Initialize(defaultState);
        gumProject.Components.Add(comp);
        return comp;
    }

    [Fact]
    public void TokenRows_AreSkipped_PlainReferenceStillWired()
    {
        GlueTestBootstrap.EnsureGumPluginCodeGeneratorsInitialized();
        var comp = BuildComponentWithReferences(
            "Width = {Brand:spacing.md}",
            "X = {Brand:spacing.md} * 2 + Other.X",
            "Height = Other.Height");

        var source = GueDerivingClassCodeGenerator.Self.GenerateCodeFor(comp);

        source.ShouldNotContain("{Brand");
        source.ShouldNotContain("Target.X = ");
        source.ShouldContain("Other.PropertyChanged += (sender, args) =>");
        source.ShouldContain("Target.Height = Other.Height;");
    }
}
