using System;
using System.Linq;
using FlatRedBall.Glue.CodeGeneration;
using FlatRedBall.Glue.CodeGeneration.CodeBuilder;
using FlatRedBall.Glue.Elements;
using FlatRedBall.Glue.SaveClasses;
using GlueUnitTests.TestSupport;
using OfficialPlugins.CollisionPlugin.Managers;
using OfficialPlugins.PropertyGrid;
using OfficialPlugins.VariableDisplay;
using Shouldly;
using WpfDataUi;

namespace GlueUnitTests.CollisionPlugin;

// GitHub issue #1723: a collision relationship's Collision tab has an IsCollisionActive checkbox, so the
// IsActive variable the ATI keeps as a placeholder must not also show in the Variables tab. Projects that
// already set IsActive as a variable must still generate it.
public class CollisionRelationshipIsActiveVariableTests : IDisposable
{
    private readonly GlueProjectSave _originalGlueProject;
    private readonly ScreenSave _screen;
    private readonly NamedObjectSave _relationship;

    public CollisionRelationshipIsActiveVariableTests()
    {
        GlueTestBootstrap.EnsureInitialized();
        GlueTestBootstrap.EnsureCollisionPluginAssetTypesRegistered();

        _originalGlueProject = ObjectFinder.Self.GlueProject;
        ObjectFinder.Self.GlueProject = new GlueProjectSave();

        _screen = new ScreenSave { Name = "Screens/GameScreen" };
        ObjectFinder.Self.GlueProject.Screens.Add(_screen);

        _relationship = new NamedObjectSave
        {
            InstanceName = "PlayerVsSolid",
            SourceType = SourceType.FlatRedBallType,
            SourceClassType = AssetTypeInfoManager.Self.CollisionRelationshipAti.QualifiedRuntimeTypeName.QualifiedType,
        };
        _screen.NamedObjects.Add(_relationship);
    }

    public void Dispose()
    {
        ObjectFinder.Self.GlueProject = _originalGlueProject;
    }

    [StaFact]
    public void UpdateShownVariables_ShouldShowNoVariables_ForCollisionRelationship()
    {
        var grid = new DataUiGrid();

        NamedObjectVariableShowingLogic.UpdateShownVariables(grid, _relationship, _screen,
            AssetTypeInfoManager.Self.CollisionRelationshipAti);

        // No IsActive, and no reflected CollisionRelationship members in its place.
        grid.Categories.SelectMany(item => item.Members)
            .OfType<NamedObjectSaveVariableDataGridItem>()
            .ShouldBeEmpty();
    }

    [Fact]
    public void GenerateVariableAssignment_ShouldAssignIsActive_WhenRelationshipHasIsActiveInstruction()
    {
        _relationship.InstructionSaves.Add(new CustomVariableInNamedObject
        {
            Member = "IsActive",
            Type = "bool",
            Value = false,
        });
        var codeBlock = new CodeBlockBase();

        NamedObjectSaveCodeGenerator.GenerateVariableAssignment(_relationship, codeBlock, _screen);

        codeBlock.ToString().ShouldContain("PlayerVsSolid.IsActive = false;", Case.Sensitive);
    }
}
