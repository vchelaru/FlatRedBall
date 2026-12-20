using System.Reflection;
using System.Runtime.Serialization;
using EngineUnitTests.TestSupport;
using FlatRedBall;
using FlatRedBall.Graphics.Animation;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Shouldly;

namespace EngineUnitTests.Sprites;

/// <summary>
/// A frame's ScaleX/ScaleY multiplies a TextureScale Sprite's texture-derived size about its center, and glides by
/// the scale curve while the Sprite plays.
/// </summary>
[Collection(nameof(EngineStatefulTestCollection))]
public class SpriteFrameScaleTests
{
    public SpriteFrameScaleTests()
    {
        EngineTestBootstrap.EnsureInitialized();
    }

    // A 100x100 texture without a graphics device.
    static readonly Texture2D Texture = CreateTexture();

    static Texture2D CreateTexture()
    {
        var texture = (Texture2D)FormatterServices.GetUninitializedObject(typeof(Texture2D));
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        typeof(Texture2D).GetField("width", flags)!.SetValue(texture, 100);
        typeof(Texture2D).GetField("height", flags)!.SetValue(texture, 100);
        return texture;
    }

    // Shows a 20 wide, 40 tall region, so an unscaled TextureScale 1 Sprite has ScaleX 10 and ScaleY 20.
    static AnimationFrame Frame(float scaleX = 1, float scaleY = 1, string? type = null, bool skip = false) => new()
    {
        Texture = Texture,
        LeftCoordinate = 0.1f,
        RightCoordinate = 0.3f,
        TopCoordinate = 0.2f,
        BottomCoordinate = 0.6f,
        FrameLength = 1,
        ScaleX = scaleX,
        ScaleY = scaleY,
        ScaleInterpolation = type,
        SkipScaleKeyframe = skip,
    };

    static Sprite Play(params AnimationFrame[] frames)
    {
        var chain = new AnimationChain { Name = "c" };
        chain.AddRange(frames);
        var sprite = new Sprite { TextureScale = 1, AnimationChains = new AnimationChainList { chain } };
        sprite.CurrentChainName = "c";
        sprite.Animate = true;
        return sprite;
    }

    // TimeManager caps one update at MaxFrameTime (0.5s), so longer waits are played as several updates.
    static void Step(Sprite sprite, double seconds)
    {
        while (seconds > 1e-9)
        {
            double chunk = System.Math.Min(seconds, TimeManager.MaxFrameTime);
            TimeManager.Update(new GameTime(TimeSpan.Zero, TimeSpan.FromSeconds(chunk)));
            sprite.AnimateSelf(TimeManager.CurrentTime);
            seconds -= chunk;
        }
    }

    [Fact]
    public void UpdateToAnimationFrame_FrameScale_MultipliesSizeAboutTheCenter()
    {
        var sprite = new Sprite { TextureScale = 1, X = 5, Y = 7 };

        sprite.UpdateToAnimationFrame(Frame(2, 0.5f));

        sprite.ScaleX.ShouldBe(20, 0.01f);
        sprite.ScaleY.ShouldBe(10, 0.01f);
        sprite.X.ShouldBe(5f);
        sprite.Y.ShouldBe(7f);
    }

    [Fact]
    public void UpdateToAnimationFrame_NegativeScale_MirrorsWithTheSameSize()
    {
        var sprite = new Sprite { TextureScale = 1 };

        sprite.UpdateToAnimationFrame(Frame(-1, 1));

        sprite.ScaleX.ShouldBe(-10, 0.01f);
        sprite.ScaleY.ShouldBe(20, 0.01f);
    }

    [Fact]
    public void UpdateToAnimationFrame_TextureScaleZero_LeavesManualSizeAlone()
    {
        var sprite = new Sprite { ScaleX = 3, ScaleY = 4 };

        sprite.UpdateToAnimationFrame(Frame(2, 2));

        sprite.ScaleX.ShouldBe(3f);
        sprite.ScaleY.ShouldBe(4f);
    }

    [Fact]
    public void UpdateToAnimationFrame_DefaultScaleAfterScaledFrame_ReturnsToTextureSize()
    {
        var sprite = new Sprite { TextureScale = 1 };
        sprite.UpdateToAnimationFrame(Frame(2, 2));

        sprite.UpdateToAnimationFrame(Frame());

        sprite.ScaleX.ShouldBe(10, 0.01f);
        sprite.ScaleY.ShouldBe(20, 0.01f);
    }

    [Fact]
    public void AnimateSelf_LinearScale_SpriteSizeGlidesMidFrame()
    {
        var sprite = Play(Frame(1, 1, type: "Linear"), Frame(3, -1));

        Step(sprite, 0.5);

        sprite.CurrentFrameIndex.ShouldBe(0);
        sprite.ScaleX.ShouldBe(20, 0.01f);
        sprite.ScaleY.ShouldBe(0, 0.01f);
    }

    [Fact]
    public void AnimateSelf_SkippedScaleFrame_GlideSpansThroughIt()
    {
        var sprite = Play(Frame(1, type: "Linear"), Frame(99, skip: true), Frame(3));

        Step(sprite, 1.5);

        sprite.CurrentFrameIndex.ShouldBe(1);
        sprite.ScaleX.ShouldBe(25, 0.01f);
    }
}
