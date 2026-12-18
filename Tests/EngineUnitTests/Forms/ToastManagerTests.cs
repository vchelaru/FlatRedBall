using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using EngineUnitTests.TestSupport;
using FlatRedBall.Forms;
using FlatRedBall.Forms.Controls;
using FlatRedBall.Forms.Controls.Popups;
using FlatRedBall.Gui;
using FlatRedBall.Instructions;
using Shouldly;
using Xunit;

namespace EngineUnitTests.Forms;

// ToastManager's loop asks DefaultFormsTemplates for a Toast visual once per message it shows, so the
// template's call count is the number of toasts the loop tried to show. The template returns null, which
// makes the loop skip the toast without waiting out its duration.
[Collection(nameof(EngineStatefulTestCollection))]
public class ToastManagerTests : IDisposable
{
    readonly VisualTemplate? _originalTemplate;
    readonly bool _hadOriginalTemplate;
    int _toastsCreated;

    public ToastManagerTests()
    {
        EngineTestBootstrap.EnsureInitialized();
        EnsureGuiManagerWindowList();
        _hadOriginalTemplate = FrameworkElement.DefaultFormsTemplates.TryGetValue(typeof(Toast), out _originalTemplate);
        FrameworkElement.DefaultFormsTemplates[typeof(Toast)] = new VisualTemplate(() =>
        {
            Interlocked.Increment(ref _toastsCreated);
            return null!;
        });
    }

    public void Dispose()
    {
        if (_hadOriginalTemplate)
        {
            FrameworkElement.DefaultFormsTemplates[typeof(Toast)] = _originalTemplate!;
        }
        else
        {
            FrameworkElement.DefaultFormsTemplates.Remove(typeof(Toast));
        }
    }

    [Fact]
    public void DestroyLiveToasts_WithQueuedToasts_ShouldNeverShowThem()
    {
        ToastManager.Show("first");
        ToastManager.Show("second");

        ToastManager.DestroyLiveToasts();

        // Messages are handled in order, so once this one has been shown, the two above are settled.
        ToastManager.Show("after destroy");
        PumpMainThreadUntil(() => _toastsCreated > 0, TimeSpan.FromSeconds(5));
        PumpMainThreadFor(TimeSpan.FromMilliseconds(300));

        _toastsCreated.ShouldBe(1);
    }

    // InitializeCommandLine skips GuiManager, but DestroyLiveToasts reads GuiManager.Windows in debug builds.
    static void EnsureGuiManagerWindowList()
    {
        if (GuiManager.Windows != null)
        {
            return;
        }
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var windows = new List<IWindow>();
        typeof(GuiManager).GetField("mWindowArray", flags)!.SetValue(null, windows);
        typeof(GuiManager).GetField("mReadOnlyWindowArray", flags)!.SetValue(null, new ReadOnlyCollection<IWindow>(windows));
    }

    static void PumpMainThreadUntil(Func<bool> condition, TimeSpan timeout)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition() && stopwatch.Elapsed < timeout)
        {
            InstructionManager.Update();
            Thread.Sleep(5);
        }
    }

    static void PumpMainThreadFor(TimeSpan duration) => PumpMainThreadUntil(() => false, duration);
}
