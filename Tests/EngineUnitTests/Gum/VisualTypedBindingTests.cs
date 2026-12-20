using System;
using Gum.Wireframe;
using Shouldly;
using Xunit;

namespace EngineUnitTests.Gum;

// The typed SetBinding overload takes a lambda instead of a string. The lambda is a compile-time reference to the
// view model member, which keeps Native AOT and trimming from removing it, so the binding still applies there.
public class VisualTypedBindingTests
{
    public class ViewModel
    {
        public float Width { get; set; } = 42;
        public string Label { get; set; } = "hello";
    }

    [Fact]
    public void SetBinding_Typed_ShouldApplyTheViewModelValue()
    {
        var visual = new GraphicalUiElement();

        visual.SetBinding<ViewModel>(nameof(visual.Width), vm => vm.Width);
        visual.BindingContext = new ViewModel();

        visual.Width.ShouldBe(42);
    }

    [Fact]
    public void SetBinding_Typed_ShouldApplyWhenTheBindingContextIsSetFirst()
    {
        var visual = new GraphicalUiElement();
        visual.BindingContext = new ViewModel();

        visual.SetBinding<ViewModel>(nameof(visual.Width), vm => vm.Width);

        visual.Width.ShouldBe(42);
    }

    [Fact]
    public void SetBinding_Typed_ShouldThrow_WhenTheExpressionIsNotAMember()
    {
        var visual = new GraphicalUiElement();

        Should.Throw<ArgumentException>(() => visual.SetBinding<ViewModel>(nameof(visual.Width), vm => vm.Width + 1));
    }

    [Fact]
    public void SetBinding_Typed_ShouldThrow_WhenTheExpressionIsANestedPath()
    {
        var visual = new GraphicalUiElement();

        Should.Throw<ArgumentException>(() => visual.SetBinding<ViewModel>(nameof(visual.Width), vm => vm.Label.Length));
    }
}
