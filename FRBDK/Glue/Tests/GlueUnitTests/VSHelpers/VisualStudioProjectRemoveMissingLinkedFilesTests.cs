using System.IO;
using FlatRedBall.Glue.VSHelpers.Projects;
using GlueUnitTests.TestSupport;
using Shouldly;

namespace GlueUnitTests.VSHelpers;

// Sync only adds, so a file the main project lost outside Glue (a pull, a hand edit) stayed linked in the
// synced project and broke only that project's build with a missing-file error.
public class VisualStudioProjectRemoveMissingLinkedFilesTests
{
    [Fact]
    public void RemoveMissingLinkedFiles_ShouldRemoveOnlyLinksToMissingFilesInTheMainProjectFolder()
    {
        string? root = null;
        try
        {
            root = Path.Combine(Path.GetTempPath(), "GlueUnitTests_" + System.Guid.NewGuid());
            var mainDirectory = Path.Combine(root, "Main");
            Directory.CreateDirectory(mainDirectory);
            File.WriteAllText(Path.Combine(mainDirectory, "Kept.cs"), "");
            Directory.CreateDirectory(Path.Combine(root, "Shared"));

            var project = TestVisualStudioProjectFactory.CreateInNewTempDirectory(out _, parentDirectory: root,
                extraItemGroupXml: @"
<Compile Include=""..\Main\Kept.cs""><Link>Kept.cs</Link></Compile>
<Compile Include=""..\Main\Deleted.cs""><Link>Deleted.cs</Link></Compile>
<None Include=""..\Main\Content\Deleted.png""><Link>Content\Deleted.png</Link></None>
<Compile Include=""..\Shared\Missing.cs""><Link>Missing.cs</Link></Compile>
<Compile Include=""OwnMissing.cs"" />");
            project.Load(project.FullFileName.FullPath);

            project.RemoveMissingLinkedFiles(mainDirectory + Path.DirectorySeparatorChar).ShouldBeTrue();

            project.GetItem(@"..\Main\Kept.cs").ShouldNotBeNull();
            project.GetItem(@"..\Main\Deleted.cs").ShouldBeNull();
            project.GetItem(@"..\Main\Content\Deleted.png").ShouldBeNull();
            project.GetItem(@"..\Shared\Missing.cs").ShouldNotBeNull();
            project.GetItem("OwnMissing.cs").ShouldNotBeNull();
        }
        finally
        {
            if (root != null) Directory.Delete(root, recursive: true);
        }
    }
}
