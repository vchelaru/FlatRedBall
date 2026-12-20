using FlatRedBall.Instructions;
using Shouldly;
using Xunit;

namespace EngineUnitTests.Instructions;

// Set("Member").To(value) must not build a generic type over the member's type at runtime: Native AOT has no
// precompiled code for a runtime instantiation over a value type, so that throws when the instruction is made.
public class SetInstructionTests
{
    public class Instructable : IInstructable
    {
        public InstructionList Instructions { get; } = new InstructionList();
        public float Drag { get; set; }
        public int Count;
    }

    [Fact]
    public void Set_ShouldCreateAnInstructionWithoutTheMembersTypeAsAGenericArgument()
    {
        var instructable = new Instructable();

        var instruction = instructable.Set(nameof(Instructable.Drag)).To(6f).After(0);

        instruction.GetType().GetGenericArguments().ShouldNotContain(typeof(float));
    }

    [Fact]
    public void Set_ShouldSetAPropertyWhenExecuted()
    {
        var instructable = new Instructable();

        instructable.Set(nameof(Instructable.Drag)).To(6f).After(0).Execute();

        instructable.Drag.ShouldBe(6f);
    }

    [Fact]
    public void Set_ShouldSetAFieldWhenExecuted()
    {
        var instructable = new Instructable();

        instructable.Set(nameof(Instructable.Count)).To(3).After(0).Execute();

        instructable.Count.ShouldBe(3);
    }

    [Fact]
    public void Set_ShouldAddTheInstructionToTheCaller()
    {
        var instructable = new Instructable();

        var instruction = instructable.Set(nameof(Instructable.Drag)).To(6f).After(0);

        instructable.Instructions.ShouldContain(instruction);
    }
}
