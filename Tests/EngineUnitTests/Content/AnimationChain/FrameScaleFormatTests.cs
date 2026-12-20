using EngineUnitTests.TestSupport;
using FlatRedBall.Content.AnimationChain;
using FlatRedBall.Graphics.Animation;
using Shouldly;

namespace EngineUnitTests.Content.AnimationChain;

/// <summary>
/// Per-frame scale (ScaleX/ScaleY plus its keyframe fields) loads from .achx and .achj, round-trips through .achx,
/// and is omitted at its defaults so existing files stay byte-identical.
/// </summary>
[Collection(nameof(EngineStatefulTestCollection))]
public class FrameScaleFormatTests : IDisposable
{
    readonly string _directory = Path.Combine(Path.GetTempPath(), "achx-scale-" + Guid.NewGuid());

    public FrameScaleFormatTests()
    {
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    string Write(string fileName, string contents)
    {
        string path = Path.Combine(_directory, fileName);
        File.WriteAllText(path, contents);
        return path;
    }

    const string ScaledAchx = """
        <?xml version="1.0" encoding="utf-8"?>
        <AnimationChainArraySave xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
          <FileRelativeTextures>true</FileRelativeTextures>
          <TimeMeasurementUnit>Second</TimeMeasurementUnit>
          <CoordinateType>UV</CoordinateType>
          <AnimationChain>
            <Name>c</Name>
            <Frame>
              <TextureName></TextureName>
              <FrameLength>0.1</FrameLength>
              <LeftCoordinate>0</LeftCoordinate>
              <RightCoordinate>1</RightCoordinate>
              <TopCoordinate>0</TopCoordinate>
              <BottomCoordinate>1</BottomCoordinate>
              <ScaleX>-1.5</ScaleX>
              <ScaleY>2</ScaleY>
              <SkipScaleKeyframe>true</SkipScaleKeyframe>
              <ScaleInterpolation>Cubic</ScaleInterpolation>
              <ScaleEasing>InOut</ScaleEasing>
            </Frame>
          </AnimationChain>
        </AnimationChainArraySave>
        """;

    const string ScaledAchj = """
        { "animationChains": [ { "name": "c", "frames": [ {
            "textureName": "a.png", "frameLength": 0.1,
            "scaleX": -1.5, "scaleY": 2, "skipScaleKeyframe": true,
            "scaleInterpolation": "Cubic", "scaleEasing": "InOut"
        } ] } ] }
        """;

    static void AssertScaled(AnimationFrameSave frame)
    {
        frame.ScaleX.ShouldBe(-1.5f);
        frame.ScaleY.ShouldBe(2f);
        frame.SkipScaleKeyframe.ShouldBeTrue();
        frame.ScaleInterpolation.ShouldBe("Cubic");
        frame.ScaleEasing.ShouldBe("InOut");
    }

    static void AssertDefaults(AnimationFrameSave frame)
    {
        frame.ScaleX.ShouldBe(1f);
        frame.ScaleY.ShouldBe(1f);
        frame.SkipScaleKeyframe.ShouldBeFalse();
        frame.ScaleInterpolation.ShouldBeNull();
        frame.ScaleEasing.ShouldBeNull();
    }

    static AnimationFrameSave FirstFrame(AnimationChainListSave save) => save.AnimationChains[0].Frames[0];

    static AnimationFrameSave LoadManually(string path)
    {
        bool original = AnimationChainListSave.ManualDeserialization;
        AnimationChainListSave.ManualDeserialization = true;
        try
        {
            return FirstFrame(AnimationChainListSave.FromFile(path));
        }
        finally
        {
            AnimationChainListSave.ManualDeserialization = original;
        }
    }

    const string OldAchx = """
        <AnimationChainArraySave><AnimationChain><Name>c</Name>
        <Frame><TextureName>a.png</TextureName><FrameLength>0.1</FrameLength></Frame>
        </AnimationChain></AnimationChainArraySave>
        """;

    [Fact]
    public void FromFile_Achx_ReadsScaleFields()
    {
        AssertScaled(FirstFrame(AnimationChainListSave.FromFile(Write("a.achx", ScaledAchx))));
    }

    [Fact]
    public void FromFile_AchxManualDeserialization_ReadsScaleFields()
    {
        AssertScaled(LoadManually(Write("a.achx", ScaledAchx)));
    }

    [Fact]
    public void FromFile_Achj_ReadsScaleFields()
    {
        AssertScaled(FirstFrame(AnimationChainListSave.FromFile(Write("a.achj", ScaledAchj))));
    }

    [Fact]
    public void FromFile_FileWithoutScale_LoadsDefaultsOnEveryPath()
    {
        AssertDefaults(FirstFrame(AnimationChainListSave.FromFile(Write("a.achx", OldAchx))));
        AssertDefaults(LoadManually(Write("b.achx", OldAchx)));
        AssertDefaults(FirstFrame(AnimationChainListSave.FromFile(Write("c.achj", """
            { "animationChains": [ { "name": "c", "frames": [ { "textureName": "a.png", "frameLength": 0.1 } ] } ] }
            """))));
    }

    [Fact]
    public void Save_Achx_RoundTripsScaleWithDocumentedElementNames()
    {
        string savedPath = Path.Combine(_directory, "saved.achx");

        AnimationChainListSave.FromFile(Write("a.achx", ScaledAchx)).Save(savedPath);
        string xml = File.ReadAllText(savedPath);

        xml.ShouldContain("<ScaleX>-1.5</ScaleX>");
        xml.ShouldContain("<ScaleY>2</ScaleY>");
        xml.ShouldContain("<SkipScaleKeyframe>true</SkipScaleKeyframe>");
        xml.ShouldContain("<ScaleInterpolation>Cubic</ScaleInterpolation>");
        xml.ShouldContain("<ScaleEasing>InOut</ScaleEasing>");
        AssertScaled(FirstFrame(AnimationChainListSave.FromFile(savedPath)));
    }

    [Fact]
    public void Save_FromAchj_PreservesScaleInAchx()
    {
        string savedPath = Path.Combine(_directory, "saved.achx");

        AnimationChainListSave.FromFile(Write("a.achj", ScaledAchj)).Save(savedPath);

        AssertScaled(FirstFrame(AnimationChainListSave.FromFile(savedPath)));
    }

    [Fact]
    public void Save_DefaultScale_WritesNoScaleElements()
    {
        var save = new AnimationChainListSave();
        var chain = new AnimationChainSave { Name = "c" };
        chain.Frames.Add(new AnimationFrameSave { FrameLength = 0.1f, TextureName = "a.png" });
        save.AnimationChains.Add(chain);
        string path = Path.Combine(_directory, "saved.achx");

        save.Save(path);

        File.ReadAllText(path).ShouldNotContain("Scale");
    }

    [Fact]
    public void ToAnimationFrame_CopiesScaleFieldsToRuntimeFrame()
    {
        var frame = AnimationChainListSave.FromFile(Write("a.achx", ScaledAchx))
            .ToAnimationChainList("Test", throwError: true)[0][0];

        frame.ScaleX.ShouldBe(-1.5f);
        frame.ScaleY.ShouldBe(2f);
        frame.SkipScaleKeyframe.ShouldBeTrue();
        frame.ScaleInterpolation.ShouldBe("Cubic");
        frame.ScaleEasing.ShouldBe("InOut");
        frame.ScaleCurve.Type.ShouldBe(KeyframeInterpolationType.Cubic);
        frame.ScaleCurve.Easing.ShouldBe(KeyframeEasing.InOut);
        frame.HasKeyframeData.ShouldBeTrue();
    }

    [Fact]
    public void SaveFromRuntimeFrame_PreservesScaleFields()
    {
        // The save ctor reads Texture.Name; an uninitialized Texture2D is enough since only the name is used.
        var texture = (Microsoft.Xna.Framework.Graphics.Texture2D)
            System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Microsoft.Xna.Framework.Graphics.Texture2D));
        texture.Name = "a.png";
        var template = new AnimationFrame
        {
            Texture = texture,
            ScaleX = -1.5f,
            ScaleY = 2f,
            SkipScaleKeyframe = true,
            ScaleInterpolation = "Cubic",
            ScaleEasing = "InOut",
        };

        AssertScaled(new AnimationFrameSave(template));
    }
}
