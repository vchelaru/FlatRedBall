using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using GlueCli;
using GlueUnitTests.TestSupport;
using Shouldly;
using Xunit;
using static GlueUnitTests.Cli.GlueCliTestRun;

namespace GlueUnitTests.Cli;

/// <summary>
/// <c>GlueCli move</c> against temp copies of Samples/Beefball (entity instances in lists, rectangles in a
/// ShapeCollection, collision relationships) and Samples/Platformer/LadderDemo (a level derived from GameScreen).
/// </summary>
[Trait("Category", "BuildSmoke")]
public class MoveCommandTests
{
    [StaFact]
    public void MoveAll_ShouldShiftEveryPositionedObject_AndSkipTheRest()
    {
        using var project = GoldProject.CopyOutOfRepo("Samples/Beefball");
        var file = Path.Combine(project.Root, "Beefball", "Screens", "GameScreen.glsj");
        var before = Positions(file);

        var (exitCode, output) = Run("move", project.Root, "--element", "GameScreen", "--all", "--by", "64,-32.5", "--json");

        exitCode.ShouldBe(GlueCliRunner.ExitSuccess, output);
        var after = Positions(file);
        var positioned = new[] { "PlayerBall1", "PlayerBall2", "Puck1", "LeftGoal", "RightGoal", "ScoreHud1",
            "Wall1", "Wall2", "Wall3", "Wall4", "Wall5", "Wall6" };
        foreach (var name in after.Keys)
        {
            // An object with no X or Y in the file counts as 0.
            after[name].ShouldBe(positioned.Contains(name)
                ? ((before[name].x ?? 0) + 64, (before[name].y ?? 0) - 32.5)
                : (null, null), name);
        }

        var edit = (JsonElement)Parse(output).Edit!;
        edit.GetProperty("moved").EnumerateArray().Select(item => item.GetProperty("object").GetString())
            .ShouldBe(positioned, ignoreOrder: true);
        edit.GetProperty("skipped").EnumerateArray().Select(item => item.GetString())
            .ShouldBe(after.Keys.Except(positioned), ignoreOrder: true);
        File.ReadAllText(Path.Combine(project.Root, "Beefball", "Screens", "GameScreen.Generated.cs"))
            .ShouldContain("Puck1.X = 64f;", Case.Sensitive);
    }

    [StaFact]
    public void MoveBy_ShouldShiftOnlyTheNamedObjects_AndOnlyTheAxisWithAnOffset()
    {
        using var project = GoldProject.CopyOutOfRepo("Samples/Beefball");
        var file = Path.Combine(project.Root, "Beefball", "Screens", "GameScreen.glsj");
        var expected = Positions(file);
        expected["Wall1"] = (null, 316);
        expected["PlayerBall1"] = (-180, 16);

        // Wall1 is named twice, and moves once.
        var (exitCode, output) = Run("move", project.Root, "--element", "GameScreen", "--object", "Wall1, PlayerBall1,wall1", "--by", "0,16");

        exitCode.ShouldBe(GlueCliRunner.ExitSuccess, output);
        Positions(file).ShouldBe(expected);
    }

    [StaFact]
    public void MoveTo_ShouldWriteWhatSettingXAndYWrites()
    {
        using var moved = GoldProject.CopyOutOfRepo("Samples/Beefball");
        using var set = GoldProject.CopyOutOfRepo("Samples/Beefball");

        var (exitCode, output) = Run("move", moved.Root, "--element", "GameScreen", "--object", "Wall1", "--to", "-120.5,40");

        exitCode.ShouldBe(GlueCliRunner.ExitSuccess, output);
        RunWithStdin(@"set-variable --element GameScreen --object Wall1 --variable X --value -120.5
set-variable --element GameScreen --object Wall1 --variable Y --value 40
", "batch", set.Root, "--stdin").exitCode.ShouldBe(GlueCliRunner.ExitSuccess);
        Positions(Path.Combine(moved.Root, "Beefball", "Screens", "GameScreen.glsj"))["Wall1"].ShouldBe((-120.5, 40));
        foreach (var file in new[] { "GameScreen.glsj", "GameScreen.Generated.cs" })
        {
            File.ReadAllText(Path.Combine(moved.Root, "Beefball", "Screens", file))
                .ShouldBe(File.ReadAllText(Path.Combine(set.Root, "Beefball", "Screens", file)));
        }
    }

    [StaFact]
    public void Move_ShouldMoveNothing_WhenOneNamedObjectHasNoPosition()
    {
        using var project = GoldProject.CopyOutOfRepo("Samples/Beefball");
        var file = Path.Combine(project.Root, "Beefball", "Screens", "GameScreen.glsj");
        var before = File.ReadAllBytes(file);

        var (exitCode, output) = Run("move", project.Root, "--element", "GameScreen",
            "--object", "Wall1,GoalList,PuckVsGoal,Wal2", "--by", "5,5", "--json");

        exitCode.ShouldBe(GlueCliRunner.ExitErrors, output);
        var failures = Parse(output).EditFailures;
        failures.Count.ShouldBe(3, output);
        failures[0].ShouldStartWith("GoalList (FlatRedBall.Math.PositionedObjectList<T>) has no X and Y variables");
        failures[1].ShouldStartWith("PuckVsGoal (");
        failures[2].ShouldStartWith("Screens\\GameScreen has no object 'Wal2'. Did you mean:");
        File.ReadAllBytes(file).ShouldBe(before);
    }

    [StaFact]
    public void MoveAll_ShouldOffsetTheInheritedPosition_InTheDerivedScreenOnly_AndSkipFileObjects()
    {
        using var project = GoldProject.CopyOutOfRepo("Samples/Platformer/LadderDemo");
        var screens = Path.Combine(project.Root, "LadderDemo", "Screens");
        var levelFile = Path.Combine(screens, "Level1.glsj");
        var baseFile = Path.Combine(screens, "GameScreen.glsj");
        // Level1's Player1 repeats the base's 64,-64; without its own values it inherits them.
        var level = JsonNode.Parse(File.ReadAllText(levelFile))!;
        var player = level["NamedObjects"]!.AsArray().Single(nos => (string)nos!["InstanceName"]! == "PlayerList")!
            ["ContainedObjects"]!.AsArray().Single()!.AsObject();
        player.Remove("InstructionSaves");
        // A Sprite that comes from a scene file has X and Y variables, but its position is the file's.
        level["NamedObjects"]!.AsArray().Add(JsonNode.Parse(
            """{"InstanceName":"FileSprite","SourceClassType":"FlatRedBall.Sprite","SourceType":0,"SourceFile":"Screens/Level1/Scene.scnx","SourceName":"A (Sprite)"}"""));
        File.WriteAllText(levelFile, level.ToJsonString());
        var baseBefore = File.ReadAllBytes(baseFile);

        var (exitCode, output) = Run("move", project.Root, "--element", "Level1", "--all", "--by", "10,-20");

        exitCode.ShouldBe(GlueCliRunner.ExitSuccess, output);
        var positions = Positions(levelFile);
        positions["Player1"].ShouldBe((74, -84));
        positions["Map"].ShouldBe((null, null));
        positions["FileSprite"].ShouldBe((null, null));
        File.ReadAllBytes(baseFile).ShouldBe(baseBefore);

        // The base's Map has no file of its own, but it is still a map.
        (exitCode, output) = Run("move", project.Root, "--element", "GameScreen", "--all", "--by", "10,-20");

        exitCode.ShouldBe(GlueCliRunner.ExitSuccess, output);
        Positions(baseFile).Where(item => item.Value != (null, null)).Select(item => item.Key).ShouldBe(new[] { "Player1" });
    }

    [StaFact]
    public void Move_ShouldSeeEarlierBatchLines_AndWriteNothing_InADryRun()
    {
        using var project = GoldProject.CopyOutOfRepo("Samples/Beefball");
        var file = Path.Combine(project.Root, "Beefball", "Screens", "GameScreen.glsj");
        var before = File.ReadAllBytes(file);
        const string lines = @"add-object --element GameScreen --type Sprite --name S1
move --element GameScreen --object S1 --to 10,20
move --element GameScreen --object S1 --by 1,2
";

        var (exitCode, output) = RunWithStdin(lines, "batch", project.Root, "--stdin", "--dry-run");

        exitCode.ShouldBe(GlueCliRunner.ExitSuccess, output);
        output.ShouldContain("S1: 10,20 -> 11,22", Case.Sensitive);
        File.ReadAllBytes(file).ShouldBe(before);

        (exitCode, output) = RunWithStdin(lines, "batch", project.Root, "--stdin");

        exitCode.ShouldBe(GlueCliRunner.ExitSuccess, output);
        Positions(file)["S1"].ShouldBe((11, 22));
    }

    [Theory]
    [InlineData("exactly one of --object or --all", "--by", "1,2")]
    [InlineData("exactly one of --object or --all", "--object", "A", "--all", "--by", "1,2")]
    [InlineData("exactly one of --by or --to", "--object", "A")]
    [InlineData("exactly one of --by or --to", "--object", "A", "--by", "1,2", "--to", "1,2")]
    [InlineData("--to moves a single --object", "--object", "A,B", "--to", "1,2")]
    [InlineData("--to moves a single --object", "--all", "--to", "1,2")]
    [InlineData("--by takes two numbers", "--all", "--by", "1")]
    [InlineData("--to takes two numbers", "--object", "A", "--to", "1,b")]
    public void Move_ShouldExitTwo_WhenTheArgumentsDoNotFit(string message, params string[] options)
    {
        var (exitCode, output) = Run(new[] { "move", "NoSuchProject", "--element", "GameScreen" }.Concat(options).ToArray());

        exitCode.ShouldBe(GlueCliRunner.ExitUsageOrLoadFailure, output);
        output.ShouldContain(message, Case.Sensitive);
    }

    /// <summary>Every object's own X and Y in the element file, null where it has none.</summary>
    static Dictionary<string, (double? x, double? y)> Positions(string file)
    {
        var positions = new Dictionary<string, (double?, double?)>();
        void Add(JsonElement namedObjects)
        {
            foreach (var nos in namedObjects.EnumerateArray())
            {
                double? Value(string member) => nos.TryGetProperty("InstructionSaves", out var instructions)
                    ? instructions.EnumerateArray().Where(item => item.GetProperty("Member").GetString() == member)
                        .Select(item => (double?)item.GetProperty("Value").GetDouble()).SingleOrDefault()
                    : null;
                positions.Add(nos.GetProperty("InstanceName").GetString()!, (Value("X"), Value("Y")));
                if (nos.TryGetProperty("ContainedObjects", out var contained))
                {
                    Add(contained);
                }
            }
        }
        Add(JsonDocument.Parse(File.ReadAllText(file)).RootElement.GetProperty("NamedObjects"));
        return positions;
    }
}
