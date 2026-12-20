using FlatRedBall.Graphics;
using Microsoft.Xna.Framework.Graphics;
using Shouldly;
using Xunit;

namespace EngineUnitTests.Graphics;

// Switching to Modulate, SubtractAlpha or Modulate2X reuses one BlendState per mode. A new one per switch is
// garbage with a finalizer, paid every frame by games that interleave these modes.
public class BlendStateReuseTests
{
    [Theory]
    [InlineData(BlendOperation.Modulate)]
    [InlineData(BlendOperation.SubtractAlpha)]
    [InlineData(BlendOperation.Modulate2X)]
    [InlineData(BlendOperation.Regular)]
    [InlineData(BlendOperation.Add)]
    [InlineData(BlendOperation.NonPremultipliedAlpha)]
    public void GetBlendStateFor_ShouldReturnTheSameInstance_EachTime(BlendOperation blendOperation)
    {
        var first = Renderer.GetBlendStateFor(blendOperation);
        var second = Renderer.GetBlendStateFor(blendOperation);

        second.ShouldBeSameAs(first);
    }

    [Fact]
    public void GetBlendStateFor_SubtractAlpha_ShouldSubtractTheSourceAlpha()
    {
        var blendState = Renderer.GetBlendStateFor(BlendOperation.SubtractAlpha);

        blendState.AlphaBlendFunction.ShouldBe(BlendFunction.ReverseSubtract);
        blendState.AlphaSourceBlend.ShouldBe(Blend.One);
        blendState.AlphaDestinationBlend.ShouldBe(Blend.One);
        blendState.ColorSourceBlend.ShouldBe(Blend.Zero);
        blendState.ColorDestinationBlend.ShouldBe(Blend.InverseSourceAlpha);
    }

    [Fact]
    public void GetBlendStateFor_Modulate_ShouldMultiplyByTheDestination()
    {
        var blendState = Renderer.GetBlendStateFor(BlendOperation.Modulate);

        blendState.ColorSourceBlend.ShouldBe(Blend.DestinationColor);
        blendState.AlphaSourceBlend.ShouldBe(Blend.DestinationColor);
        blendState.ColorDestinationBlend.ShouldBe(Blend.InverseSourceAlpha);
        blendState.AlphaDestinationBlend.ShouldBe(Blend.Zero);
    }
}
