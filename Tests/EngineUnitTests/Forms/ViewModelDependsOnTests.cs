using FlatRedBall.Forms.MVVM;
using Shouldly;

namespace EngineUnitTests.Forms;

/// <summary>
/// A [DependsOn] child is only re-notified when its value differs from the last value notified.
/// That comparison must use what the UI last received, whichever path notified the child.
/// </summary>
public class ViewModelDependsOnTests
{
    class DirectNotifyViewModel : ViewModel
    {
        public int Bonus;

        public int Weapon
        {
            get => Get<int>();
            set => Set(value);
        }

        [DependsOn(nameof(Weapon))]
        public int Total => Weapon + Bonus;

        public void NotifyTotal() => NotifyPropertyChanged(nameof(Total));
    }

    class InnerViewModel : ViewModel
    {
        public int Value
        {
            get => Get<int>();
            set => Set(value);
        }
    }

    class OwnerViewModel : ViewModel
    {
        public InnerViewModel Inner
        {
            get => Get<InnerViewModel>();
            set => Set(value);
        }

        public int Offset
        {
            get => Get<int>();
            set => Set(value);
        }

        [DependsOn(nameof(Inner), nameof(InnerViewModel.Value))]
        [DependsOn(nameof(Offset))]
        public int Total => Inner.Value + Offset;

        public OwnerViewModel()
        {
            Inner = new InnerViewModel();
        }
    }

    [Fact]
    public void ParentChange_NotifiesChild_AfterChildWasNotifiedDirectly()
    {
        var viewModel = new DirectNotifyViewModel();
        int? lastSeen = null;
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(viewModel.Total)) lastSeen = viewModel.Total;
        };

        viewModel.Weapon = 1;
        lastSeen.ShouldBe(1);

        viewModel.Bonus = 1;
        viewModel.NotifyTotal();
        lastSeen.ShouldBe(2);

        viewModel.Weapon = 0;
        lastSeen.ShouldBe(viewModel.Total);
    }

    [Fact]
    public void ParentChange_NotifiesChild_AfterOwnerReplacementNotifiedIt()
    {
        var viewModel = new OwnerViewModel();
        int? lastSeen = null;
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(viewModel.Total)) lastSeen = viewModel.Total;
        };

        viewModel.Offset = 1;
        lastSeen.ShouldBe(1);

        viewModel.Inner = new InnerViewModel { Value = 5 };
        lastSeen.ShouldBe(6);

        viewModel.Offset = -4;
        lastSeen.ShouldBe(viewModel.Total);
    }
}
