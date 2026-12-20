using System;
using System.IO;
using System.Linq;
using FlatRedBall.Glue;
using FlatRedBall.Glue.Elements;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using FlatRedBall.Glue.SaveClasses;
using GlueUnitTests.TestSupport;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Shouldly;
using Xunit;

namespace GlueUnitTests.CodeGeneration;

// At project version CsvClassesHaveClone every CSV-generated class has a typed Clone(), so games copy a row
// without FileManager.CloneObject (XmlSerializer, which Native AOT can't run). Older versions generate no Clone
// because a user partial may already define one.
public class CsvCloneCodeGenerationTests : IDisposable
{
    const int CloneVersion = (int)GlueProjectSave.GluxVersions.CsvClassesHaveClone;

    // Tags and Counts resolve to List<T> types in Glue (typed members); Drops names a game type Glue can't
    // resolve, so it is generated as an untyped member.
    const string Csv =
        "\"Name (string, required)\",Speed (float),Tags (List<string>),Counts (List<int>),Drops (List<MyGame.LootDrop>)\n" +
        "Walk,100,fast,1,\n" +
        ",,light,2,\n";

    const string Driver = """
        namespace MyGame
        {
            public class LootDrop { }

            public static class Driver
            {
                public static string Run()
                {
                    var original = new TestProject.DataTypes.Movement { Name = "Walk", Speed = 100 };
                    original.Tags.Add("fast");
                    original.Counts.Add(1);
                    original.Drops.Add(new LootDrop());

                    var clone = original.Clone();
                    clone.Speed = 5;
                    clone.Tags.Add("light");
                    clone.Counts.Add(2);
                    clone.Drops.Add(new LootDrop());

                    var empty = new TestProject.DataTypes.Movement { Tags = null }.Clone();

                    return string.Join("|",
                        original.Speed, original.Tags.Count, original.Counts.Count, original.Drops.Count,
                        clone.Name, clone.Speed, clone.Tags.Count, clone.Counts.Count, clone.Drops.Count,
                        object.ReferenceEquals(clone.Drops[0], original.Drops[0]), empty.Tags == null);
                }
            }
        }
        """;

    readonly FlatRedBall.Glue.VSHelpers.Projects.VisualStudioProject _originalMainProject;
    readonly GlueProjectSave _originalGlueProject;
    readonly string _originalRelativeDirectory;
    readonly string _tempProjectDirectory;

    public CsvCloneCodeGenerationTests()
    {
        GlueTestBootstrap.EnsureInitialized();

        _originalMainProject = GlueState.Self.CurrentMainProject;
        _originalGlueProject = ObjectFinder.Self.GlueProject;
        _originalRelativeDirectory = FlatRedBall.IO.FileManager.RelativeDirectory;

        GlueState.Self.CurrentMainProject = TestVisualStudioProjectFactory.CreateInNewTempDirectory(out _tempProjectDirectory);
        FlatRedBall.IO.FileManager.RelativeDirectory = _tempProjectDirectory + "\\";
    }

    public void Dispose()
    {
        GlueState.Self.CurrentMainProject = _originalMainProject;
        ObjectFinder.Self.GlueProject = _originalGlueProject;
        FlatRedBall.IO.FileManager.RelativeDirectory = _originalRelativeDirectory;

        try { Directory.Delete(_tempProjectDirectory, recursive: true); }
        catch { /* best-effort cleanup */ }
    }

    string GenerateMovementClass(int fileVersion)
    {
        var project = new GlueProjectSave { FileVersion = fileVersion };
        var rfs = new ReferencedFileSave { Name = "GlobalContent/Movement.csv" };
        project.GlobalFiles.Add(rfs);
        ObjectFinder.Self.GlueProject = project;

        var csvPath = GlueCommands.Self.GetAbsoluteFileName(rfs);
        Directory.CreateDirectory(Path.GetDirectoryName(csvPath)!);
        File.WriteAllText(csvPath, Csv);

        CsvCodeGenerator.GenerateAndSaveDataClass(rfs, AvailableDelimiters.Comma);

        var generated = Directory.GetFiles(_tempProjectDirectory, "Movement.Generated.cs", SearchOption.AllDirectories);
        generated.Length.ShouldBe(1);
        return File.ReadAllText(generated[0]);
    }

    [Fact]
    public void Clone_ShouldCopyFieldsAndGiveEachListItsOwnCopy()
    {
        var code = GenerateMovementClass(CloneVersion);

        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(item => Path.GetFileName(item) is "System.Private.CoreLib.dll" or "System.Runtime.dll" or "System.Collections.dll" or "System.Linq.dll")
            .Select(item => MetadataReference.CreateFromFile(item));

        var compilation = CSharpCompilation.Create("GeneratedCsv" + Guid.NewGuid().ToString("N"),
            new[] { CSharpSyntaxTree.ParseText(code), CSharpSyntaxTree.ParseText(Driver) },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        result.Diagnostics.Where(item => item.Severity == DiagnosticSeverity.Error)
            .Select(item => item.ToString()).ShouldBeEmpty(code);

        var assembly = System.Reflection.Assembly.Load(stream.ToArray());
        var output = (string)assembly.GetType("MyGame.Driver")!.GetMethod("Run")!.Invoke(null, null)!;

        // Original untouched by edits to the clone; list elements are shared, null lists stay null.
        output.ShouldBe("100|1|1|1|Walk|5|2|2|2|True|True");
    }

    [Fact]
    public void Clone_ShouldNotBeGenerated_BelowTheCloneVersion()
    {
        var code = GenerateMovementClass(CloneVersion - 1);

        code.ShouldContain("public partial class Movement");
        code.ShouldNotContain("Clone(");
    }
}
