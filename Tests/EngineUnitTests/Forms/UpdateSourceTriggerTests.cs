using System.ComponentModel;
using EngineUnitTests.TestSupport;
using FlatRedBall;
using FlatRedBall.Gui;
using FlatRedBall.Forms.Controls;
using FlatRedBall.Forms.Data;
using Gum.Wireframe;
using RenderingLibrary.Graphics;
using Shouldly;
using Xunit;

namespace EngineUnitTests.Forms;

/// <summary>
/// When a TextBox's two-way Text binding writes back to the view model: on each edit
/// (PropertyChanged, also the default) or only when focus leaves (LostFocus).
/// </summary>
[Collection(nameof(EngineStatefulTestCollection))]
public class UpdateSourceTriggerTests
{
    class TextViewModel : INotifyPropertyChanged
    {
        string? _text;
        public string? Text
        {
            get => _text;
            set { _text = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text))); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public UpdateSourceTriggerTests()
    {
        EngineTestBootstrap.EnsureInitialized();
        // What a FlatRedBall game assigns at startup; the reflection fallback cannot set Text on a Text renderable.
        GraphicalUiElement.SetPropertyOnRenderable = CustomSetPropertyOnRenderable.SetPropertyOnRenderable;
        // Command-line initialization creates no cursor, and TextBox reads the main cursor when focus changes.
        if (GuiManager.Cursors == null || GuiManager.Cursors.Count == 0)
        {
            // No game window exists, so the cursor must not ask whether one is in focus.
            GuiManager.Initialize(new Cursor(Camera.Main) { RequiresGameWindowInFocus = false, Active = false });
        }
    }

    static TextBox CreateBoundTextBox(TextViewModel vm, UpdateSourceTrigger? trigger)
    {
        var visual = new GraphicalUiElement(new InvisibleRenderable());
        new GraphicalUiElement(new Text()) { Name = "TextInstance" }.Parent = visual;
        new GraphicalUiElement(new InvisibleRenderable()) { Name = "CaretInstance" }.Parent = visual;

        var textBox = new TextBox(visual) { BindingContext = vm };
        var binding = trigger == null
            ? new Binding(nameof(TextViewModel.Text))
            : new Binding(nameof(TextViewModel.Text)) { UpdateSourceTrigger = trigger.Value };
        textBox.SetBinding(nameof(TextBox.Text), binding);
        return textBox;
    }

    [Fact]
    public void DefaultTrigger_EachEditReachesViewModel()
    {
        var vm = new TextViewModel { Text = "initial" };
        var textBox = CreateBoundTextBox(vm, trigger: null);

        textBox.IsFocused = true;
        textBox.Text = "a";
        vm.Text.ShouldBe("a");
        textBox.Text = "ab";
        vm.Text.ShouldBe("ab");
    }

    [Fact]
    public void PropertyChangedTrigger_EachEditReachesViewModel()
    {
        var vm = new TextViewModel { Text = "initial" };
        var textBox = CreateBoundTextBox(vm, UpdateSourceTrigger.PropertyChanged);

        textBox.IsFocused = true;
        textBox.Text = "a";
        vm.Text.ShouldBe("a");
        textBox.Text = "ab";
        vm.Text.ShouldBe("ab");
    }

    [Fact]
    public void SettingText_RaisesTextChangedOnce()
    {
        var textBox = CreateBoundTextBox(new TextViewModel(), trigger: null);
        int raised = 0;
        textBox.TextChanged += (_, _) => raised++;

        textBox.Text = "a";
        raised.ShouldBe(1);

        textBox.SetTextNoTranslate("ab");
        raised.ShouldBe(2);
    }

    [Fact]
    public void LostFocusTrigger_EditReachesViewModelOnlyWhenFocusLeaves()
    {
        var vm = new TextViewModel { Text = "initial" };
        var textBox = CreateBoundTextBox(vm, UpdateSourceTrigger.LostFocus);

        textBox.IsFocused = true;
        textBox.Text = "typed";
        vm.Text.ShouldBe("initial");

        textBox.IsFocused = false;
        vm.Text.ShouldBe("typed");
    }
}
