using OfficialPlugins.FrbSourcePlugin.Managers;
using Shouldly;
using Xunit;

namespace GlueUnitTests.Projects;

// Linking to source defaults to the checkouts the game already references, so a synced project links to the same
// FlatRedBall and Gum as the game wherever they are, not only under Documents\GitHub.
public class FrbSourceDefaultLocationTests
{
    static readonly string[] KidDefenseStyleReferences =
    {
        @"..\..\Tests\KidDefense.Logic\KidDefense.Logic.csproj",
        @"..\..\..\FlatRedBall\Engines\FlatRedBallXNA\FlatRedBallDesktopGLNet6\FlatRedBallDesktopGLNet6.csproj",
        @"..\..\..\Gum\GumCore\GumCoreXnaPc\GumCore.DesktopGlNet6\GumCore.DesktopGlNet6.csproj",
    };

    [Fact]
    public void FindSourceRoot_ShouldReturnTheFlatRedBallCheckoutTheGameReferences()
    {
        AddSourceManager.FindSourceRoot(@"F:\Repos\MyGame\GameProject\MyGame\", KidDefenseStyleReferences, "Engines")
            .ShouldBe(@"F:\Repos\FlatRedBall");
    }

    [Fact]
    public void FindSourceRoot_ShouldReturnTheGumCheckoutTheGameReferences()
    {
        AddSourceManager.FindSourceRoot(@"F:\Repos\MyGame\GameProject\MyGame\", KidDefenseStyleReferences, "GumCore")
            .ShouldBe(@"F:\Repos\Gum");
    }

    [Fact]
    public void FindSourceRoot_ShouldReturnNull_WhenTheGameIsNotLinkedToSource()
    {
        AddSourceManager.FindSourceRoot(@"F:\Repos\MyGame\GameProject\MyGame\",
            new[] { @"..\..\Tests\KidDefense.Logic\KidDefense.Logic.csproj" }, "Engines").ShouldBeNull();
    }
}
