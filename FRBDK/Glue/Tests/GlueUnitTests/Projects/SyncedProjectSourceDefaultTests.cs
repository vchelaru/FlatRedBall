using System.IO;
using FlatRedBall.Glue.Projects;
using GlueUnitTests.TestSupport;
using Npc.ViewModels;
using Shouldly;

namespace GlueUnitTests.Projects;

// Sync never copies project references, so a synced project made for a source-linked game has to link
// to source when it is created or it builds against the template's older NuGet packages.
public class SyncedProjectSourceDefaultTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ApplySyncedProjectDefaults_ShouldCheckTheSourceBox_OnlyWhenTheMainProjectIsLinked(bool mainIsLinked)
    {
        string? directory = null;
        try
        {
            var mainProject = TestVisualStudioProjectFactory.CreateInNewTempDirectory(out directory,
                extraItemGroupXml: mainIsLinked
                    ? @"<ProjectReference Include=""..\FlatRedBall\Engines\FlatRedBallXNA\FlatRedBallDesktopGLNet6\FlatRedBallDesktopGLNet6.csproj"" />"
                    : null);
            mainProject.Load(mainProject.FullFileName.FullPath);
            var viewModel = new NewProjectViewModel();

            NewProjectHelper.ApplySyncedProjectDefaults(viewModel, mainProject);

            viewModel.IsSourceCheckboxChecked.ShouldBe(mainIsLinked);
        }
        finally
        {
            if (directory != null) Directory.Delete(directory, recursive: true);
        }
    }
}
