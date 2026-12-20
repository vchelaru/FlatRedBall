using System.IO;
using FlatRedBall.Glue.VSHelpers.Projects;
using GlueUnitTests.TestSupport;
using Shouldly;

namespace GlueUnitTests.VSHelpers;

// A synced project links the main project's files with an Include outside its own folder and a Link
// naming where the file sits in the project. Renaming the file must move both, or the synced project
// keeps the old name in its tree and, for content, copies the file to the old output path.
public class VisualStudioProjectRenameLinkTests
{
    [Theory]
    [InlineData(@"..\Main\Entities\Slime.cs", @"Entities\Slime.cs", @"..\Main\Entities\Blob.cs", @"Entities\Blob.cs")]
    [InlineData(@"..\Main\Entities\Slime.cs", @"Entities\Slime.cs", @"..\Main\Entities\Enemies\Blob.cs", @"Entities\Enemies\Blob.cs")]
    [InlineData(@"..\Main\Content\Slime.png", @"Assets\Content\Slime.png", @"..\Main\Content\Blob.png", @"Assets\Content\Blob.png")]
    public void RenameItem_ShouldUpdateLink_WhenTheItemIsLinked(string oldInclude, string oldLink, string newInclude, string expectedLink)
    {
        string? directory = null;
        try
        {
            var project = TestVisualStudioProjectFactory.CreateInNewTempDirectory(out directory,
                extraItemGroupXml: $@"<Compile Include=""{oldInclude}""><Link>{oldLink}</Link></Compile>");
            project.Load(project.FullFileName.FullPath);

            project.RenameItem(oldInclude, newInclude);

            var item = project.GetItem(newInclude);
            item.ShouldNotBeNull();
            item.GetLink().ShouldBe(expectedLink);
            project.GetItem(expectedLink).ShouldBeSameAs(item);
        }
        finally
        {
            if (directory != null) Directory.Delete(directory, recursive: true);
        }
    }
}
