using System.IO;
using FlatRedBall.Glue.VSHelpers.Projects;
using GlueUnitTests.TestSupport;
using Shouldly;

namespace GlueUnitTests.VSHelpers;

// A synced project finds its linked items by Link as well as by Include. Loading must record each Link and
// removing an item must forget it, or a re-added file collides with the stale entry.
public class VisualStudioProjectLinkLookupTests
{
    [Fact]
    public void GetItem_ShouldFindALinkedItemByItsLink_AfterLoad_AndNotAfterRemoval()
    {
        string? directory = null;
        try
        {
            var project = TestVisualStudioProjectFactory.CreateInNewTempDirectory(out directory,
                extraItemGroupXml: @"<None Include=""..\Main\Content\Slime.png""><Link>Content\Slime.png</Link></None>");
            project.Load(project.FullFileName.FullPath);

            var item = project.GetItem(@"Content\Slime.png");
            item.ShouldNotBeNull();
            item.EvaluatedInclude.ShouldBe(@"..\Main\Content\Slime.png");

            project.RemoveItem(@"..\Main\Content\Slime.png").ShouldBeTrue();

            project.GetItem(@"Content\Slime.png").ShouldBeNull();
        }
        finally
        {
            if (directory != null) Directory.Delete(directory, recursive: true);
        }
    }
}
