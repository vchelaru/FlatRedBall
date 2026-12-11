using System.Linq;
using FlatRedBall.Glue.CodeGeneration.CodeBuilder;
using FlatRedBall.Glue.Parsing;
using Shouldly;
using Xunit;

namespace GlueUnitTests.CodeGeneration;

public class GlobalContentInitializeAsyncCodeGenerationTests
{
    [Fact]
    public void GenerateInitializeAsyncLoads_ShouldWaitAFrameOnlyOnceTheTimeBudgetHasPassed()
    {
        var block = new CodeDocument();

        GlobalContentCodeGenerator.GenerateInitializeAsyncLoads(block, new[] { "LoadA", "LoadB" });

        var lines = block.ToString().Replace("\r\n", "\n").Split('\n').Select(line => line.Trim()).ToList();

        lines.ShouldContain("loadInfo.TotalItemCount = 2;");
        lines.Count(line => line == "if (timeSinceLastFrame.ElapsedMilliseconds >= AsyncLoadMillisecondsPerFrame)").ShouldBe(2);

        // Every frame wait sits inside the time-budget check, never straight after a load.
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i] == "await global::FlatRedBall.TimeManager.DelayFrames(1);")
            {
                lines[i - 1].ShouldBe("{");
                lines[i - 2].ShouldStartWith("if (timeSinceLastFrame");
            }
        }
    }
}
