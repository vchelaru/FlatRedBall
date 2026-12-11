using FlatRedBall.Glue.Managers;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using FlatRedBall.Glue.SaveClasses;

namespace GlueCli.Commands;

/// <summary>
/// <c>set-startup-screen</c>: the editor's "Set as StartUp Screen", through the same
/// <c>GluxCommands.StartUpScreenName</c> setter: saves the .gluj, regenerates the Game class's startup code and
/// tells the plugins.
/// </summary>
public static class SetStartupScreenCommand
{
    public static readonly CliCommand Definition = new()
    {
        Name = "set-startup-screen",
        Summary = "Make a screen the one the game starts on.",
        Usage = "set-startup-screen <project> --screen <screen>",
        Description =
@"Does what the editor's ""Set as StartUp Screen"" does: sets the project's StartUpScreen, saves the .gluj,
regenerates the startup code in the Game class and lets plugins react.

The run fails (exit 1, nothing saved) when the screen does not exist; the message lists close matches.

With --json, ""edit"" holds {screen, previousScreen}.",
        Options = new CliOption[]
        {
            new("screen", "screen", "The screen to start on, such as Level1 or Screens\\Level1. Required."),
        },
        Examples = new[]
        {
            ("set-startup-screen MyGame --screen Level1", "Start the game on Level1."),
        },
        IsEdit = true,
        ValidateArguments = context => context.Has("screen") ? null : "set-startup-screen needs --screen.",
        Run = RunAsync,
    };

    /// <summary>What --json reports under <c>edit</c>.</summary>
    public sealed record SetStartupScreen(string Screen, string? PreviousScreen);

    static async Task RunAsync(CliContext context)
    {
        var element = CliLookup.FindElement(context.Get("screen")!, out var error);
        if (element == null)
        {
            context.Fail(error!);
            return;
        }
        if (element is not ScreenSave screen)
        {
            context.Fail($"{element.Name} is an entity. Only a screen can be the startup screen.");
            return;
        }

        var previous = GlueCommands.Self.GluxCommands.StartUpScreenName;
        GlueCommands.Self.GluxCommands.StartUpScreenName = screen.Name;
        await TaskManager.Self.WaitForAllTasksFinished();

        context.Report(new SetStartupScreen(screen.Name, previous),
            previous == screen.Name ? $"{screen.Name} was already the startup screen." : $"Startup screen: {previous ?? "(none)"} -> {screen.Name}.");
    }
}
