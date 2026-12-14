using System;
using System.IO;
using System.Linq;
using FlatRedBall.Glue.VSHelpers.Projects;
using GlueUnitTests.TestSupport;
using Shouldly;
using Xunit;

namespace GlueUnitTests.Projects;

// An edit made to the .csproj on disk after Glue read it (a git pull, a text editor) must survive Glue's next save
// of that .csproj, and so must Glue's own unsaved changes.
public class VisualStudioProjectExternalEditTests : IDisposable
{
    string directory;
    ClassLibraryProject project;
    string csproj;

    public VisualStudioProjectExternalEditTests()
    {
        GlueTestBootstrap.EnsureInitialized();
    }

    public void Dispose()
    {
        try { if (directory != null) Directory.Delete(directory, recursive: true); } catch (Exception) { }
    }

    void Create(string extraItemGroupXml = null)
    {
        project = TestVisualStudioProjectFactory.CreateInNewTempDirectory(out directory, extraItemGroupXml: extraItemGroupXml);
        csproj = project.FullFileName.FullPath;
        project.Load(csproj);
    }

    void EditOnDisk(Func<string, string> edit) => File.WriteAllText(csproj, edit(File.ReadAllText(csproj)));

    void AddOnDisk(string include) =>
        EditOnDisk(text => text.Replace("<ItemGroup>", $"<ItemGroup>\n    <Compile Include=\"{include}\" />"));

    string SavedText() => File.ReadAllText(csproj);

    [Fact]
    public void Save_ShouldKeepAnItemAddedOnDisk_AndTheItemGlueAdded()
    {
        Create();
        AddOnDisk("PulledFromGit.cs");

        project.AddCodeBuildItem(Path.Combine(directory, "AddedByGlue.cs"));
        project.Save(csproj);

        SavedText().ShouldContain("AddedByGlue.cs");
        SavedText().ShouldContain("PulledFromGit.cs");
    }

    [Fact]
    public void Save_ShouldMakeTheItemAddedOnDiskPartOfTheInMemoryProject()
    {
        Create();
        AddOnDisk("PulledFromGit.cs");

        project.AddCodeBuildItem(Path.Combine(directory, "AddedByGlue.cs"));
        project.Save(csproj);

        project.IsFilePartOfProject(Path.Combine(directory, "PulledFromGit.cs")).ShouldBeTrue();
    }

    [Fact]
    public void Save_ShouldKeepAnItemGlueRemoved_Removed()
    {
        Create("<Compile Include=\"RemovedByGlue.cs\" />");
        AddOnDisk("PulledFromGit.cs");

        project.RemoveItem(Path.Combine(directory, "RemovedByGlue.cs")).ShouldBeTrue();
        project.Save(csproj);

        SavedText().ShouldNotContain("RemovedByGlue.cs");
        SavedText().ShouldContain("PulledFromGit.cs");
    }

    [Fact]
    public void Save_ShouldNotBringBackAnItemRemovedOnDisk()
    {
        Create("<Compile Include=\"RemovedOnDisk.cs\" />");
        EditOnDisk(text => text.Replace("<Compile Include=\"RemovedOnDisk.cs\" />", ""));

        project.AddCodeBuildItem(Path.Combine(directory, "AddedByGlue.cs"));
        project.Save(csproj);

        SavedText().ShouldNotContain("RemovedOnDisk.cs");
        SavedText().ShouldContain("AddedByGlue.cs");
        project.IsFilePartOfProject(Path.Combine(directory, "RemovedOnDisk.cs")).ShouldBeFalse();
    }

    [Fact]
    public void Save_ShouldKeepAPropertyAddedOnDisk()
    {
        Create();
        EditOnDisk(text => text.Replace("</PropertyGroup>", "<Nullable>enable</Nullable>\n  </PropertyGroup>"));

        project.AddCodeBuildItem(Path.Combine(directory, "AddedByGlue.cs"));
        project.Save(csproj);

        SavedText().ShouldContain("<Nullable>enable</Nullable>");
        SavedText().ShouldContain("AddedByGlue.cs");
    }

    [Fact]
    public void Save_ShouldKeepMetadataGlueChanged()
    {
        Create("<PackageReference Include=\"SomePackage\" Version=\"1.0.0\" />");
        AddOnDisk("PulledFromGit.cs");

        project.Project.Items.Single(item => item.EvaluatedInclude == "SomePackage").SetMetadataValue("Version", "2.0.0");
        project.Save(csproj);

        SavedText().ShouldContain("2.0.0");
        SavedText().ShouldNotContain("1.0.0");
        SavedText().ShouldContain("PulledFromGit.cs");
    }

    [Fact]
    public void Save_ShouldKeepEditsOnDisk_AcrossSeveralSaves()
    {
        Create();
        AddOnDisk("FirstPull.cs");
        project.AddCodeBuildItem(Path.Combine(directory, "FirstGlueAdd.cs"));
        project.Save(csproj);

        AddOnDisk("SecondPull.cs");
        project.AddCodeBuildItem(Path.Combine(directory, "SecondGlueAdd.cs"));
        project.Save(csproj);

        var saved = SavedText();
        saved.ShouldContain("FirstPull.cs");
        saved.ShouldContain("FirstGlueAdd.cs");
        saved.ShouldContain("SecondPull.cs");
        saved.ShouldContain("SecondGlueAdd.cs");
    }

    [Fact]
    public void Save_ShouldKeepAnEditMadeOnDisk_BetweenEvaluatingAndConstructingTheProject()
    {
        // Glue evaluates the .csproj early, on a background thread, and constructs the project from that evaluation
        // later: an edit landing in between is on disk but not in memory.
        project = TestVisualStudioProjectFactory.CreateInNewTempDirectory(out directory);
        csproj = project.FullFileName.FullPath;
        var evaluated = new Microsoft.Build.Evaluation.Project(csproj, null, null, new Microsoft.Build.Evaluation.ProjectCollection());
        AddOnDisk("PulledFromGit.cs");
        project = new ClassLibraryProject(evaluated);
        project.Load(csproj);

        project.AddCodeBuildItem(Path.Combine(directory, "AddedByGlue.cs"));
        project.Save(csproj);

        SavedText().ShouldContain("PulledFromGit.cs");
        SavedText().ShouldContain("AddedByGlue.cs");
    }

    [Fact]
    public void Save_ShouldWriteGlueChanges_WhenNothingChangedOnDisk()
    {
        Create("<Compile Include=\"RemovedByGlue.cs\" />");

        project.AddCodeBuildItem(Path.Combine(directory, "AddedByGlue.cs"));
        project.RemoveItem(Path.Combine(directory, "RemovedByGlue.cs"));
        project.Save(csproj);

        SavedText().ShouldContain("AddedByGlue.cs");
        SavedText().ShouldNotContain("RemovedByGlue.cs");
    }
}
