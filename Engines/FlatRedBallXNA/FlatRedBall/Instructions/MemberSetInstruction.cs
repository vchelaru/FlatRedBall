using System.Diagnostics.CodeAnalysis;
using FlatRedBall.Instructions.Reflection;

namespace FlatRedBall.Instructions
{
    /// <summary>
    /// Sets a member by name on a target when executed. Created by Set("Member").To(value).After(time). Unlike
    /// Instruction&lt;TargetType, ValueType&gt;, it is not generic over the member's type, so it needs no runtime
    /// generic instantiation and works under Native AOT.
    /// </summary>
    internal class MemberSetInstruction<[DynamicallyAccessedMembers(LateBinder.AccessedMembers)] TargetType> : Instruction
    {
        TargetType target;
        readonly string member;
        readonly object value;

        public MemberSetInstruction(TargetType target, string member, object value)
        {
            this.target = target;
            this.member = member;
            this.value = value;
        }

        public override object Target
        {
            get => target;
            set => target = (TargetType)value;
        }

        public override void Execute() => LateBinder<TargetType>.Instance.SetValue(target, member, value);

        public override void ExecuteOn(object target) => LateBinder<TargetType>.Instance.SetValue(target, member, value);

        public override string ToString() => member + " = " + value + ", Time = " + mTimeToExecute;
    }
}
