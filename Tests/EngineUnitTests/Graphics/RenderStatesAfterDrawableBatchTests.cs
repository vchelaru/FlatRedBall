using System.Reflection;
using EngineUnitTests.TestSupport;
using FlatRedBall;
using FlatRedBall.Graphics;
using Microsoft.Xna.Framework.Graphics;
using Shouldly;
using Xunit;

namespace EngineUnitTests.Graphics;

// A drawable batch such as Gum's GumIdb draws with its own SpriteBatch, which leaves its own sampler state on the device.
// FRB's sprites drawn after it must go back to FRB's texture filter, or a Linear Gum project makes point-filtered tiles seam.
[Collection(nameof(EngineStatefulTestCollection))]
public class RenderStatesAfterDrawableBatchTests : IDisposable
{
    static readonly FieldInfo GraphicsOptionsField = typeof(FlatRedBallServices)
        .GetField("mGraphicsOptions", BindingFlags.NonPublic | BindingFlags.Static)!;

    readonly FakeRenderStateTarget _target = new();
    readonly IRenderStateTarget _originalTarget;
    readonly object? _originalGraphicsOptions;
    readonly TextureAddressMode _originalAddressMode;

    public RenderStatesAfterDrawableBatchTests()
    {
        EngineTestBootstrap.EnsureInitialized();

        _originalTarget = Renderer.RenderStateTarget;
        _originalGraphicsOptions = GraphicsOptionsField.GetValue(null);
        _originalAddressMode = Renderer.TextureAddressMode;

        Renderer.RenderStateTarget = _target;
        GraphicsOptionsField.SetValue(null, new GraphicsOptions());
    }

    public void Dispose()
    {
        Renderer.ForceSetTextureAddressMode(_originalAddressMode);
        GraphicsOptionsField.SetValue(null, _originalGraphicsOptions);
        Renderer.RenderStateTarget = _originalTarget;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void FixRenderStatesAfterBatchDraw_ShouldRestorePointFiltering_AfterBatchLeftLinear(int samplerIndex)
    {
        Renderer.ForceSetTextureAddressMode(TextureAddressMode.Clamp);
        FlatRedBallServices.GraphicsOptions.TextureFilter = TextureFilter.Point;
        // What a Gum project set to Linear filtering leaves on the device after GumIdb draws.
        _target.SamplerStates[samplerIndex] = SamplerState.LinearClamp;

        Renderer.FixRenderStatesAfterBatchDraw();

        _target.SamplerStates[samplerIndex].ShouldBeSameAs(SamplerState.PointClamp);
    }

    [Fact]
    public void FixRenderStatesAfterBatchDraw_ShouldRestoreLinearFiltering_AfterBatchLeftPoint()
    {
        Renderer.ForceSetTextureAddressMode(TextureAddressMode.Wrap);
        FlatRedBallServices.GraphicsOptions.TextureFilter = TextureFilter.Linear;
        _target.SamplerStates[0] = SamplerState.PointClamp;

        Renderer.FixRenderStatesAfterBatchDraw();

        _target.SamplerStates[0].ShouldBeSameAs(SamplerState.LinearWrap);
    }

    [Fact]
    public void DrawZBufferedDrawableBatches_ShouldRestoreFrbStates_AfterBatchLeftItsOwn()
    {
        Renderer.ForceSetTextureAddressMode(TextureAddressMode.Clamp);
        FlatRedBallServices.GraphicsOptions.TextureFilter = TextureFilter.Point;
        Renderer.BlendOperation = BlendOperation.Regular;
        var batch = new StateChangingBatch(() =>
        {
            _target.SetSamplerState(0, SamplerState.LinearWrap);
            _target.SetBlendState(BlendState.Additive);
            _target.SetRasterizerState(RasterizerState.CullCounterClockwise);
        });

        Renderer.DrawZBufferedDrawableBatches(new Camera(), new List<IDrawableBatch> { batch });

        batch.DrawCount.ShouldBe(1);
        _target.SamplerStates[0].ShouldBeSameAs(SamplerState.PointClamp);
        _target.BlendState.ShouldBeSameAs(Renderer.GetBlendStateFor(BlendOperation.Regular));
        _target.RasterizerState.ShouldBeSameAs(RasterizerState.CullNone);
    }

    class StateChangingBatch : IDrawableBatch
    {
        readonly Action _changeStates;
        public StateChangingBatch(Action changeStates) => _changeStates = changeStates;
        public int DrawCount { get; private set; }
        public float X => 0;
        public float Y => 0;
        public float Z => 0;
        public bool UpdateEveryFrame => false;
        public void Draw(Camera camera)
        {
            DrawCount++;
            _changeStates();
        }
        public void Update() { }
        public void Destroy() { }
    }

    class FakeRenderStateTarget : IRenderStateTarget
    {
        public SamplerState?[] SamplerStates { get; } = new SamplerState?[2];
        public RasterizerState? RasterizerState { get; private set; }
        public BlendState? BlendState { get; private set; }

        public void SetSamplerState(int index, SamplerState samplerState) => SamplerStates[index] = samplerState;
        public void SetRasterizerState(RasterizerState rasterizerState) => RasterizerState = rasterizerState;
        public void SetBlendState(BlendState blendState) => BlendState = blendState;
    }
}
