using System;
using EngineUnitTests.TestSupport;
using FlatRedBall.Forms.Controls.Popups;
using Gum.Wireframe;
using RenderingLibrary;
using RenderingLibrary.Graphics;
using Shouldly;
using Xunit;

namespace EngineUnitTests.Forms;

[Collection(nameof(EngineStatefulTestCollection))]
public class ToastTests : IDisposable
{
    readonly Func<IRenderableIpso, GraphicalUiElement, string, object?, bool> _originalSetPropertyOnRenderable;

    public ToastTests()
    {
        EngineTestBootstrap.EnsureInitialized();
        // Generated Game1 code installs this in every Gum game; Toast's setter depends on it.
        _originalSetPropertyOnRenderable = GraphicalUiElement.SetPropertyOnRenderable;
        GraphicalUiElement.SetPropertyOnRenderable = CustomSetPropertyOnRenderable.SetPropertyOnRenderable;
    }

    public void Dispose()
    {
        GraphicalUiElement.SetPropertyOnRenderable = _originalSetPropertyOnRenderable;
    }

    [Fact]
    public void Text_AfterSet_ShouldReturnSetValue()
    {
        var visual = new GraphicalUiElement(new InvisibleRenderable());
        var textInstance = new GraphicalUiElement(new Text(null)) { Name = "TextInstance" };
        textInstance.Parent = visual;

        var toast = new Toast(visual);
        toast.Text = "Saved";

        toast.Text.ShouldBe("Saved");
    }
}
