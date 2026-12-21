using System;
using System.Collections.Generic;
using EngineUnitTests.TestSupport;
using FlatRedBall;
using FlatRedBall.Entities;
using FlatRedBall.Math.Geometry;
using FlatRedBall.Screens;
using Shouldly;

namespace EngineUnitTests.Entities;

[Collection(nameof(EngineStatefulTestCollection))]
public class DamageableShouldTakeDamageTests : IDisposable
{
    const double FrameTime = 1.0 / 60.0;

    // ScreenManager.CurrentScreen has no public setter; ShouldTakeDamage reads screen time from it.
    static readonly System.Reflection.FieldInfo CurrentScreenField =
        typeof(ScreenManager).GetField("mCurrentScreen", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
        ?? throw new InvalidOperationException("ScreenManager.mCurrentScreen field not found - has it been renamed?");

    readonly double originalCurrentTime;

    public DamageableShouldTakeDamageTests()
    {
        EngineTestBootstrap.EnsureInitialized();
        originalCurrentTime = TimeManager.CurrentTime;
        TimeManager.CurrentTime = 0;
        CurrentScreenField.SetValue(null, new Screen());
    }

    public void Dispose()
    {
        CurrentScreenField.SetValue(null, null);
        TimeManager.CurrentTime = originalCurrentTime;
    }

    static int CountHits(IDamageable damageable, IDamageArea damageArea, int frames)
    {
        int hits = 0;
        for (int i = 0; i < frames; i++)
        {
            if (damageable.ShouldTakeDamage(damageArea))
            {
                hits++;
            }
            TimeManager.CurrentTime += FrameTime;
        }
        return hits;
    }

    [Fact]
    public void ShouldTakeDamage_IntervalOfExactFrames_HitsAtFullRate()
    {
        // 0.05 is exactly 3 frames at 60 fps, so one second of contact is 20 hits.
        var damageable = new FakeDamageable();
        var damageArea = new FakeDamageArea { SecondsBetweenDamage = 0.05 };

        CountHits(damageable, damageArea, 60).ShouldBe(20);
    }

    [Fact]
    public void ShouldTakeDamage_IntervalBetweenFrames_KeepsLeftoverTime()
    {
        // 0.13 is 7.8 frames. Rounding every tick up to 8 frames gives 450 hits in a minute;
        // the real rate is 60 / 0.13 = 461.5 (plus the first hit at time 0).
        var damageable = new FakeDamageable();
        var damageArea = new FakeDamageArea { SecondsBetweenDamage = 0.13 };

        CountHits(damageable, damageArea, 60 * 60).ShouldBeInRange(461, 463);
    }

    [Fact]
    public void ShouldTakeDamage_AfterLongGap_HitsOnceThenResumesInterval()
    {
        var damageable = new FakeDamageable();
        var damageArea = new FakeDamageArea { SecondsBetweenDamage = 0.05 };

        damageable.ShouldTakeDamage(damageArea).ShouldBeTrue();

        // The damageable leaves the area for a second, then comes back.
        TimeManager.CurrentTime += 1;

        // One hit on return, then the normal 3-frame cadence rather than a catch-up burst.
        CountHits(damageable, damageArea, 6).ShouldBe(2);
    }

    class FakeDamageable : IDamageable
    {
        public Dictionary<IDamageArea, double> DamageAreaLastDamage { get; } = new();
        public int TeamIndex => 0;
        public bool IsDamageReceivingEnabled => true;
        public double InvulnerabilityTimeAfterDamage => 0;
        public double LastDamageTime { get; set; }
        public decimal CurrentHealth { get; set; } = 100;
        public decimal MaxHealth { get; set; } = 100;
        public Func<decimal, IDamageArea, decimal> ModifyDamageReceived { get; set; }
        public Action<decimal, IDamageArea> ReactToDamageReceived { get; set; }
        public Action<decimal, IDamageArea> Died { get; set; }
    }

    class FakeDamageArea : IDamageArea
    {
        public event Action Destroyed { add { } remove { } }
        public double SecondsBetweenDamage { get; set; }
        public bool IsDamageDealingEnabled => true;
        public object DamageDealer => null;
        public int TeamIndex => 1;
        public decimal DamageToDeal => 1;
        public Func<decimal, IDamageable, decimal> ModifyDamageDealt { get; set; }
        public Action<decimal, IDamageable> ReactToDamageDealt { get; set; }
        public Action<decimal, IDamageable> KilledDamageable { get; set; }
        public Action<IDamageable> RemovedByCollision { get; set; }
        public ShapeCollection Collision => null;
        public HashSet<string> ItemsCollidedAgainst { get; } = new();
        public HashSet<string> LastFrameItemsCollidedAgainst { get; } = new();
        public HashSet<object> ObjectsCollidedAgainst { get; } = new();
        public HashSet<object> LastFrameObjectsCollidedAgainst { get; } = new();
        public string Name { get; set; }
    }
}
