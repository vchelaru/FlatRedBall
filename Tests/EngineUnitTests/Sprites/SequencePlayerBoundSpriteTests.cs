using System.Collections.Generic;
using FlatRedBall;
using FlatRedBall.Content.AnimationChain;
using FlatRedBall.Graphics.Animation;
using Shouldly;

namespace EngineUnitTests.Sprites;

/// <summary>
/// A track whose name matches an entry of existingSprites drives that Sprite instead of making its own: the player never
/// attaches, adds, removes or reorders it.
/// </summary>
public class SequencePlayerBoundSpriteTests
{
    static AnimationChainList Source()
    {
        var chain = new FlatRedBall.Graphics.Animation.AnimationChain { Name = "Loop", Loop = true };
        chain.Add(new AnimationFrame { FrameLength = 0.5f });
        var idle = new FlatRedBall.Graphics.Animation.AnimationChain { Name = "Idle", Loop = true };
        idle.Add(new AnimationFrame { FrameLength = 0.5f });
        return new AnimationChainList { chain, idle };
    }

    static SequenceSave Sequence(string name, string track, bool flipHorizontal = false)
    {
        var sequence = new SequenceSave { Name = name, Loop = true };
        var trackSave = new SequenceTrackSave { Name = track, FlipHorizontal = flipHorizontal };
        trackSave.Chains.Add(new SequenceChainReferenceSave { Source = "a.achj", Chain = "Loop" });
        sequence.Tracks.Add(trackSave);
        return sequence;
    }

    [Fact]
    public void BoundTrack_UsesTheEntitysSprite_AndLeavesItsParentAlone()
    {
        var owner = new PositionedObject();
        var shadow = new Sprite { Visible = true };
        shadow.AttachTo(owner);
        shadow.RelativeZ = -0.1f;
        var file = new SequenceListSave();
        file.Sequences.Add(Sequence("Grow", "Shadow"));
        file.Sequences.Add(Sequence("Idle", "Shadow"));
        var player = new SequencePlayer(owner, new SequenceList(file, _ => Source()),
            new Dictionary<string, Sprite> { ["Shadow"] = shadow });

        player["Grow"].Tracks["Shadow"].IsBound.ShouldBeTrue();
        player["Grow"].Tracks["Shadow"].Sprite.ShouldBeSameAs(shadow);
        player["Idle"].Tracks["Shadow"].Sprite.ShouldBeSameAs(shadow);
        shadow.Visible.ShouldBeFalse();

        player["Grow"].Play();
        shadow.Visible.ShouldBeTrue();
        shadow.Parent.ShouldBeSameAs(owner);
        shadow.RelativeZ.ShouldBe(-0.1f);

        player["Grow"].Stop();
        shadow.Visible.ShouldBeFalse();

        // Removing the player leaves the entity's Sprite attached.
        player.RemoveFromManagers();
        shadow.Parent.ShouldBeSameAs(owner);
    }

    // The owner may switch a bound Sprite's chain or list while the sequence is stopped; playing again switches it back.
    // A flipped track takes the driven path, which sets the chain separately.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BoundTrack_ReplayedAfterOwnerChangedChain_SwitchesBackToSequenceChain(bool flipHorizontal)
    {
        var body = new Sprite();
        var file = new SequenceListSave();
        file.Sequences.Add(Sequence("Attack", "Body", flipHorizontal));
        var player = new SequencePlayer(new PositionedObject(), new SequenceList(file, _ => Source()),
            new Dictionary<string, Sprite> { ["Body"] = body });

        player["Attack"].Play();
        var sequenceList = body.AnimationChains;
        body.CurrentChain.Name.ShouldBe("Loop");
        player["Attack"].Stop();

        body.CurrentChainName = "Idle";
        player["Attack"].Play();
        body.CurrentChain.Name.ShouldBe("Loop");
        player["Attack"].Stop();

        var ownersList = Source();
        body.AnimationChains = ownersList;
        body.CurrentChainName = "Idle";
        player["Attack"].Play();
        body.AnimationChains.ShouldBeSameAs(sequenceList);
        body.CurrentChain.Name.ShouldBe("Loop");
    }

    [Fact]
    public void UnmatchedTrack_StillGetsItsOwnSprite()
    {
        var file = new SequenceListSave();
        file.Sequences.Add(Sequence("Idle", "Body"));
        var player = new SequencePlayer(new PositionedObject(), new SequenceList(file, _ => Source()),
            new Dictionary<string, Sprite> { ["Other"] = new Sprite() });

        player["Idle"].Tracks["Body"].IsBound.ShouldBeFalse();
        player["Idle"].Tracks["Body"].Pivot.ShouldNotBeNull();
    }
}
