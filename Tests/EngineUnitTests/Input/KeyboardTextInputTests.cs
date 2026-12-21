using FlatRedBall.Input;
using Shouldly;
using Xunit;

namespace EngineUnitTests.Input;

// On FNA, typed characters come from TextInputEXT.TextInput rather than from mapping pressed keys.
// Keyboard.GetStringTyped is what InputManager pushes into the focused IInputReceiver's HandleCharEntered,
// so these tests drive the platform-independent part: characters handed to ReceiveTextInput come out of
// GetStringTyped on the next frame.
public class KeyboardTextInputTests
{
    static Keyboard CreateTextInputKeyboard() => new Keyboard { UsesTextInputEvents = true };

    [Fact]
    public void GetStringTyped_ReturnsCharactersReceivedSinceLastUpdate()
    {
        var keyboard = CreateTextInputKeyboard();

        keyboard.ReceiveTextInput('H');
        keyboard.ReceiveTextInput('é');
        keyboard.ReceiveTextInput('!');
        keyboard.Update();

        keyboard.GetStringTyped().ShouldBe("Hé!");
    }

    [Fact]
    public void GetStringTyped_IsEmptyOnFrameAfterCharactersWereReturned()
    {
        var keyboard = CreateTextInputKeyboard();

        keyboard.ReceiveTextInput('a');
        keyboard.Update();
        keyboard.Update();

        keyboard.GetStringTyped().ShouldBe("");
    }

    [Fact]
    public void GetStringTyped_SkipsControlCharacters()
    {
        // FNA sends backspace, enter, tab, delete, home, end and ctrl+V as characters too. Receivers already get
        // those keys through HandleKeyDown, so passing them on as characters would apply them twice.
        var keyboard = CreateTextInputKeyboard();

        foreach (var c in new[] { (char)2, (char)3, '\b', '\t', '\r', (char)127, (char)22 })
        {
            keyboard.ReceiveTextInput(c);
        }
        keyboard.ReceiveTextInput('x');
        keyboard.Update();

        keyboard.GetStringTyped().ShouldBe("x");
    }
}
