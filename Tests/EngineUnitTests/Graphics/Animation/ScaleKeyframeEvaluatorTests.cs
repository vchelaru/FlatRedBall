using FlatRedBall.Graphics.Animation;
using Shouldly;

namespace EngineUnitTests.Graphics.Animation;

/// <summary>
/// Scale is its own keyframe group: it glides by the scale curve, honors SkipScaleKeyframe, and ignores the
/// offset group's settings. Mirrors FlatRedBall2's ScaleKeyframeEvaluatorTests.
/// </summary>
public class ScaleKeyframeEvaluatorTests
{
    static AnimationFrame Frame(float scaleX = 1, float scaleY = 1, string? type = null, string? easing = null,
        bool skip = false)
        => new()
        {
            FrameLength = 1f,
            ScaleX = scaleX,
            ScaleY = scaleY,
            ScaleInterpolation = type,
            ScaleEasing = easing,
            SkipScaleKeyframe = skip,
        };

    static AnimationChain Chain(params AnimationFrame[] frames)
    {
        var chain = new AnimationChain { Name = "c" };
        chain.AddRange(frames);
        return chain;
    }

    [Fact]
    public void EvaluateScale_EmptyChain_ReturnsOne()
    {
        KeyframeEvaluator.EvaluateScale(Chain(), true, 0, 0).ShouldBe(Microsoft.Xna.Framework.Vector2.One);
    }

    [Fact]
    public void EvaluateScale_DefaultSnap_HoldsFrameOwnScale()
    {
        var chain = Chain(Frame(2, 3), Frame(4, 5));

        var scale = KeyframeEvaluator.EvaluateScale(chain, true, 0, 0.9);

        scale.X.ShouldBe(2f);
        scale.Y.ShouldBe(3f);
    }

    [Fact]
    public void EvaluateScale_Linear_ReturnsMidpointAtHalfway()
    {
        var chain = Chain(Frame(1, 2, type: "Linear"), Frame(3, -2));

        var scale = KeyframeEvaluator.EvaluateScale(chain, true, 0, 0.5);

        scale.X.ShouldBe(2f, 0.001f);
        scale.Y.ShouldBe(0f, 0.001f);
    }

    [Fact]
    public void EvaluateScale_EaseOut_FollowsCurve()
    {
        var chain = Chain(Frame(0, type: "Quadratic", easing: "Out"), Frame(1));

        KeyframeEvaluator.EvaluateScale(chain, true, 0, 0.5).X.ShouldBe(0.75f, 0.001f);
    }

    [Fact]
    public void EvaluateScale_SkippedFrame_OwnScaleIgnoredAndGlideSpansIt()
    {
        var chain = Chain(Frame(0, type: "Linear"), Frame(99, 99, type: "Cubic", skip: true), Frame(2));

        // Halfway through the skipped frame is three quarters of the way from frame 0 to frame 2.
        KeyframeEvaluator.EvaluateScale(chain, true, 1, 0.5).X.ShouldBe(1.5f, 0.001f);
    }

    [Fact]
    public void EvaluateScale_OffsetGroupSettings_DoNotAffectScale()
    {
        var first = Frame(1);
        first.OffsetInterpolation = "Linear";
        var second = Frame(3);
        second.SkipOffsetKeyframe = true;
        var chain = Chain(first, second);

        KeyframeEvaluator.EvaluateScale(chain, true, 0, 0.5).X.ShouldBe(1f);
        KeyframeEvaluator.EvaluateScale(chain, true, 1, 0).X.ShouldBe(3f);
    }
}
