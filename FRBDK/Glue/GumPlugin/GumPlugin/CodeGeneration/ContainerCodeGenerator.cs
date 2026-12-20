using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FlatRedBall.Glue.CodeGeneration.CodeBuilder;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using Gum.DataTypes;
using Newtonsoft.Json.Linq;
using static FlatRedBall.Glue.SaveClasses.GlueProjectSave;

namespace GumPlugin.CodeGeneration;
public class ContainerCodeGenerator
{
    private readonly GlueState _glueState;

    bool HasIsRenderTarget =>
        _glueState.CurrentGlueProject?.FileVersion >= (int)GluxVersions.GumVisualHasRenderTarget ||
        _glueState.CurrentMainProject?.IsFrbSourceLinked() == true;

    bool HasFrbRuntimeInterfaces =>
        _glueState.CurrentGlueProject?.FileVersion >= (int)GluxVersions.GumHasFrbRuntimeInterfaces ||
        _glueState.CurrentMainProject?.IsFrbSourceLinked() == true;

    public ContainerCodeGenerator(GlueState glueState)
    {
        _glueState = glueState;
    }

    public void AddAdditionalInheritance(StandardElementSave standardElementSave, List<string> inheritanceList)
    {
        // IContainerRuntime mirrors the Alpha/IsRenderTarget properties generated below, which only
        // exist once HasIsRenderTarget is true - same gate applies here.
        if (standardElementSave.Name != "Container" || !HasIsRenderTarget || !HasFrbRuntimeInterfaces)
        {
            return;
        }

        inheritanceList.Add("global::Gum.Wireframe.IContainerRuntime");
    }

    public void GenerateAdditionalMethods(StandardElementSave standardElementSave, ICodeBlock classBodyBlock)
    {
        if (standardElementSave.Name != "Container" || !HasIsRenderTarget)
        {
            return;
        }

        GenerateAlphaProperty(classBodyBlock);
        GenerateIsRenderTargetProperty(classBodyBlock);
        GenerateBlendProperty(classBodyBlock);

        if (HasRenderTargetRefreshMode)
        {
            GenerateRenderTargetRefreshMembers(classBodyBlock);
        }
    }

    bool HasRenderTargetRefreshMode =>
        _glueState.CurrentGlueProject?.FileVersion >= (int)GluxVersions.GumContainerRenderTargetRefreshMode ||
        _glueState.CurrentMainProject?.IsFrbSourceLinked() == true;

    // Runtime-only: the Gum tool has no variable for these, so they come from here rather than the project's
    // variables. Mirrors MonoGameGum's ContainerRuntime. Manual mode caches the baked render target until
    // RefreshRenderTarget is called, instead of re-rendering the children every frame.
    private void GenerateRenderTargetRefreshMembers(ICodeBlock classBodyBlock)
    {
        classBodyBlock.Property("public global::RenderingLibrary.Graphics.RenderTargetRefreshMode", "RenderTargetRefreshMode")
            .Line("get => (mContainedObjectAsIpso as global::RenderingLibrary.Graphics.InvisibleRenderable)?.RenderTargetRefreshMode ?? global::RenderingLibrary.Graphics.RenderTargetRefreshMode.EveryFrame;")
            .Line("set { if (mContainedObjectAsIpso is global::RenderingLibrary.Graphics.InvisibleRenderable invisibleRenderable) invisibleRenderable.RenderTargetRefreshMode = value; }");

        classBodyBlock.Function("public void", "RefreshRenderTarget")
            .Line("if (mContainedObjectAsIpso is global::RenderingLibrary.Graphics.InvisibleRenderable invisibleRenderable) global::RenderingLibrary.Graphics.RenderTargetRenderableExtensions.RefreshRenderTarget(invisibleRenderable);");
    }

    private void GenerateBlendProperty(ICodeBlock classBodyBlock)
    {
        var property = classBodyBlock.Property("public global::Gum.RenderingLibrary.Blend", "Blend")
            .Line("get { if (mContainedObjectAsIpso?.BlendState != null) return global::Gum.RenderingLibrary.BlendExtensions.ToBlend(mContainedObjectAsIpso.BlendState); else return global::Gum.RenderingLibrary.Blend.Normal; }")
            .Line("set { if (mContainedObjectAsIpso is global::RenderingLibrary.Graphics.InvisibleRenderable invisibleRenderable) invisibleRenderable.BlendState = global::Gum.RenderingLibrary.BlendExtensions.ToBlendState(value); }");

        //get { if (mContainedObjectAsIpso?.BlendState != null) return global::Gum.RenderingLibrary.BlendExtensions.ToBlend(mContainedObjectAsIpso.BlendState); else return global::Gum.RenderingLibrary.Blend.Normal; }
        //set { if (mContainedObjectAsIpso is global::RenderingLibrary.Graphics.InvisibleRenderable invisibleRenderable) invisibleRenderable.BlendState = global::Gum.RenderingLibrary.BlendExtensions.ToBlendState(value); }
    }

    private void GenerateAlphaProperty(ICodeBlock classBodyBlock)
    {
        var property = classBodyBlock.Property("public new int", "Alpha")
            .Line("get => mContainedObjectAsIpso?.Alpha ?? 255;")
            .Line("set { if (mContainedObjectAsIpso is global::RenderingLibrary.Graphics.InvisibleRenderable invisibleRenderable) invisibleRenderable.Alpha = value; }");

    }
    private void GenerateIsRenderTargetProperty(ICodeBlock classBodyBlock)
    {
        var property = classBodyBlock.Property("public new bool", "IsRenderTarget")
            .Line("get => mContainedObjectAsIpso?.IsRenderTarget ?? false;")
            .Line("set { if (mContainedObjectAsIpso is global::RenderingLibrary.Graphics.InvisibleRenderable invisibleRenderable) invisibleRenderable.IsRenderTarget = value; }");
    }


    public void AddVariableNamesToSkipForProperties(List<string> variableNamesToSkipForProperties)
    {
        if (!HasIsRenderTarget)
        {
            variableNamesToSkipForProperties.Add("IsRenderTarget");
            // If we globally exclude alpha, then we remove the built-in Alpha logic for Sprites which has
            // been around for a long time. Don't do that, we need to selectively exclude alpha
            //variableNamesToSkipForProperties.Add("Alpha");

        }
    }

    public void AddVariableNamesToSkipForStates(List<string> variableNamesToSkipForStates)
    {
        if (!HasIsRenderTarget)
        {
            variableNamesToSkipForStates.Add("IsRenderTarget");
            // See above for why we don't exclude alpha here:
            //variableNamesToSkipForStates.Add("Alpha");
        }
    }

    internal void AddTypeSpecificVariableNamesToSkipForStates(Dictionary<string, List<string>> typeSpecificVariableNamesToSkipForStates)
    {
        // Alpha/Blend/IsRenderTarget are InvisibleRenderable-backed properties this class generates, gated
        // on HasIsRenderTarget.
        var variablesToSkip = new List<string>();

        if(!HasIsRenderTarget)
        {
            variablesToSkip.Add("Alpha");
            variablesToSkip.Add("Blend");
            variablesToSkip.Add("IsRenderTarget");
        }

        typeSpecificVariableNamesToSkipForStates["Container"] = variablesToSkip;
    }
}

