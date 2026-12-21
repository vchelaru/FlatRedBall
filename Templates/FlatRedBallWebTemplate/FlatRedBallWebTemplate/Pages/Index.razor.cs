using Microsoft.JSInterop;
using Microsoft.Xna.Framework;
using System;

namespace FlatRedBallWebTemplate.Pages
{
    public partial class Index
    {
        Game _game;

        // With IsFixedTimeStep, KNI's Tick busy-waits until the next 1/60 s step is due, which burns
        // most of each browser frame. When UsePacedTick is true, TickDotNet mirrors KNI's time
        // accumulator and skips the call when no step is due yet, so KNI waits at most TickMargin.
        // Step size and step count are still decided inside KNI's Tick. Set to false to call Tick
        // every browser frame (the original behavior).
        static bool UsePacedTick = true;
        static readonly TimeSpan TickMargin = TimeSpan.FromMilliseconds(2);
        readonly System.Diagnostics.Stopwatch _tickClock = System.Diagnostics.Stopwatch.StartNew();
        TimeSpan _lastTickClockTime;
        TimeSpan _pendingGameTime;

        protected override void OnAfterRender(bool firstRender)
        {
            base.OnAfterRender(firstRender);

            if (firstRender)
            {
                JsRuntime.InvokeAsync<object>("initRenderJS", DotNetObjectReference.Create(this));
            }
        }

        [JSInvokable]
        public void TickDotNet()
        {
            // init game
            if (_game == null)
            {
                _game = new Game1();
                _game.Run();
                _lastTickClockTime = _tickClock.Elapsed;
            }

            if (!UsePacedTick)
            {
                _game.Tick();
                return;
            }

            var now = _tickClock.Elapsed;
            _pendingGameTime += now - _lastTickClockTime;
            _lastTickClockTime = now;

            if (_game.IsFixedTimeStep && _pendingGameTime < _game.TargetElapsedTime - TickMargin)
            {
                return;
            }

            _game.Tick();

            // Mirror what KNI just consumed: it waits until a step is due, caps the backlog at
            // MaxElapsedTime, then runs every whole step.
            var step = _game.TargetElapsedTime;
            if (_pendingGameTime < step) _pendingGameTime = step;
            var maxElapsed = TimeSpan.FromTicks(Math.Max(_game.MaxElapsedTime.Ticks, step.Ticks));
            if (_pendingGameTime > maxElapsed) _pendingGameTime = maxElapsed;
            _pendingGameTime = TimeSpan.FromTicks(_pendingGameTime.Ticks % step.Ticks);
        }

    }
}
