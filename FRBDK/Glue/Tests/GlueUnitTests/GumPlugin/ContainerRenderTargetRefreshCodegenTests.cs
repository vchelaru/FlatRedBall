using System;
using System.IO;
using FlatRedBall.Glue.Managers;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using FlatRedBall.Glue.SaveClasses;
using Gum.DataTypes;
using GlueUnitTests.TestSupport;
using GlueUnitTests.Tasks;
using GumPlugin.CodeGeneration;
using Shouldly;
using Xunit;

namespace GlueUnitTests.GumPluginTests;

// The generated ContainerRuntime lets a render-target container cache its baked image (Manual refresh mode)
// instead of re-rendering its children every frame. GumGeneratedCodeCompilesTests compiles the result against
// the real GumCore at LatestVersion; this pins the version gate.
[Collection(nameof(TaskManagerSequentialCollection))]
public class ContainerRenderTargetRefreshCodegenTests : IDisposable
{
    private readonly FlatRedBall.Glue.VSHelpers.Projects.VisualStudioProject _originalMainProject;
    private readonly GlueProjectSave _originalGlueProject;
    private readonly bool _originalSynchronousMode;
    private readonly GumProjectSave _originalGumProjectSave;
    private readonly string _tempProjectDirectory;

    public ContainerRenderTargetRefreshCodegenTests()
    {
        GlueTestBootstrap.EnsureInitialized();

        _originalMainProject = GlueState.Self.CurrentMainProject;
        _originalGlueProject = FlatRedBall.Glue.Elements.ObjectFinder.Self.GlueProject;
        _originalSynchronousMode = TaskManager.SynchronousMode;
        _originalGumProjectSave = Gum.Managers.ObjectFinder.Self.GumProjectSave;

        GlueState.Self.CurrentMainProject = TestVisualStudioProjectFactory.CreateInNewTempDirectory(out _tempProjectDirectory);
        TaskManager.SynchronousMode = true;
        Gum.Managers.ObjectFinder.Self.GumProjectSave = new GumProjectSave
        {
            FullFileName = Path.Combine(_tempProjectDirectory, "GumProject", "GumProject.gumx"),
        };
    }

    public void Dispose()
    {
        GlueState.Self.CurrentMainProject = _originalMainProject;
        FlatRedBall.Glue.Elements.ObjectFinder.Self.GlueProject = _originalGlueProject;
        TaskManager.SynchronousMode = _originalSynchronousMode;
        Gum.Managers.ObjectFinder.Self.GumProjectSave = _originalGumProjectSave;
        try { Directory.Delete(_tempProjectDirectory, recursive: true); } catch { }
    }

    static string GenerateContainer(int fileVersion)
    {
        FlatRedBall.Glue.Elements.ObjectFinder.Self.GlueProject = new GlueProjectSave { FileVersion = fileVersion };
        // Refreshes the version-dependent skip lists for this FileVersion.
        GlueTestBootstrap.EnsureGumPluginCodeGeneratorsInitialized();
        var container = new StandardElementSave { Name = "Container" };
        container.Initialize(Gum.Managers.StandardElementsManager.Self.GetDefaultStateFor("Container"));
        return GueDerivingClassCodeGenerator.Self.GenerateCodeFor(container);
    }

    [Fact]
    public void ContainerRuntime_ShouldExposeRenderTargetRefreshMode_AtTheGatingVersion()
    {
        var code = GenerateContainer((int)GlueProjectSave.GluxVersions.GumContainerRenderTargetRefreshMode);

        code.ShouldContain("public global::RenderingLibrary.Graphics.RenderTargetRefreshMode RenderTargetRefreshMode");
        code.ShouldMatch(@"public void RefreshRenderTarget\s*\(\)");
    }

    [Fact]
    public void ContainerRuntime_ShouldNotExposeRenderTargetRefreshMode_BelowTheGatingVersion()
    {
        var code = GenerateContainer((int)GlueProjectSave.GluxVersions.GumContainerRenderTargetRefreshMode - 1);

        code.ShouldNotContain("RenderTargetRefreshMode");
        code.ShouldNotContain("RefreshRenderTarget");
    }
}
