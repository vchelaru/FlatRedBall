using FlatRedBall.Glue.Elements;
using FlatRedBall.Glue.SaveClasses;
using FlatRedBall.Glue.ViewModels;
using GlueUnitTests.TestSupport;
using Shouldly;
using Xunit;

namespace GlueUnitTests;

/// <summary>
/// The "Call Activity" recommendation shown when adding a list names the existing list that already
/// calls Activity. It must name the object as the user sees it (EnemyList), not its generated backing field (mEnemyList).
/// </summary>
public class AddObjectActivityRecommendationTests
{
    readonly GlueProjectSave _project;
    readonly ScreenSave _screen;

    public AddObjectActivityRecommendationTests()
    {
        GlueTestBootstrap.EnsureInitialized();
        _project = new GlueProjectSave();
        _project.Entities.Add(new EntitySave { Name = "Entities\\Enemy" });
        _project.Entities.Add(new EntitySave { Name = "Entities\\Boss", BaseEntity = "Entities\\Enemy" });
        _screen = new ScreenSave { Name = "Screens\\GameScreen" };
        _screen.NamedObjects.Add(new NamedObjectSave
        {
            InstanceName = "EnemyList",
            SourceType = SourceType.FlatRedBallType,
            SourceClassType = "PositionedObjectList<T>",
            SourceClassGenericType = "Entities\\Enemy",
            HasPublicProperty = true,
            CallActivity = true
        });
        _project.Screens.Add(_screen);
        ObjectFinder.Self.GlueProject = _project;
    }

    string RecommendationForNewListOf(string entityName)
    {
        var viewModel = new AddObjectViewModel
        {
            ForcedElementToAddTo = _screen,
            SourceType = SourceType.FlatRedBallType,
            SourceClassType = "PositionedObjectList<T>",
            SourceClassGenericType = entityName
        };
        return viewModel.ActivityRecommendationText;
    }

    [Fact]
    public void ActivityRecommendation_SameTypeListExists_NamesListByInstanceName()
    {
        var text = RecommendationForNewListOf("Entities\\Enemy");

        text.ShouldContain("EnemyList");
        text.ShouldNotContain("mEnemyList");
    }

    [Fact]
    public void ActivityRecommendation_BaseTypeListExists_NamesListByInstanceName()
    {
        var text = RecommendationForNewListOf("Entities\\Boss");

        text.ShouldContain("EnemyList");
        text.ShouldNotContain("mEnemyList");
    }
}
