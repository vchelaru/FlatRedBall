using FlatRedBall.Glue.Plugins.EmbeddedPlugins.ProjectExclusionPlugin;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using FlatRedBall.Glue.SaveClasses;

namespace GlueCli.Commands;

/// <summary>
/// <c>set-file-exclusion</c>: excludes a file from a synced project, or includes it again, the way the editor's
/// Project Exclusion tab does (<see cref="ProjectMembershipManager"/>): every reference to the same file changes,
/// then the synced project drops or regains the file.
/// </summary>
public static class SetFileExclusionCommand
{
    public static readonly CliCommand Definition = new()
    {
        Name = "set-file-exclusion",
        Summary = "Exclude a file from a synced project (such as a web build), or include it again.",
        Usage = "set-file-exclusion <project> (--element <element> | --global) --file <file> --synced-project <name> --excluded <true|false>",
        Description =
@"Does what checking or unchecking a project on the file's Project Exclusion tab does in the editor: the file
is added to or removed from ProjectsToExcludeFrom on every screen, entity and Global Content reference to the
same file, and the synced project's .csproj drops the file (excluded true) or gets it back (excluded false).
Then saves the element files and the projects.

<file> is the file's name in Glue (Screens/GameScreen/Background.png), its name in code when only one file
has it (Background), or its path on disk. <name> is the synced project's name as the editor lists it; the
error lists the project's synced projects.

With --json, ""edit"" holds {element, file, syncedProject, excluded, wasExcluded, changedElements}.",
        Options = new CliOption[]
        {
            new("element", "element", "Screen or entity that has the file."),
            new("global", null, "The file is in Global Content."),
            new("file", "file", "The file: its name in Glue, in code, or its path on disk. Required."),
            new("synced-project", "name", "The synced project to exclude the file from or include it in. Required."),
            new("excluded", "true|false", "true excludes the file from the synced project, false includes it. Required."),
        },
        Examples = new[]
        {
            ("set-file-exclusion MyGame --element Screens\\Level1 --file Screens/Level1/Music.mp3 --synced-project MyGameWeb --excluded true",
                "Leave Level1's music out of the web build."),
        },
        IsEdit = true,
        ValidateArguments = ValidateArguments,
        Run = RunAsync,
    };

    /// <summary>What --json reports under <c>edit</c>.</summary>
    public sealed record SetFileExclusion(string? Element, string File, string SyncedProject, bool Excluded, bool WasExcluded,
        IReadOnlyList<string> ChangedElements);

    static string? ValidateArguments(CliContext context)
    {
        if (context.Has("global") == context.Has("element"))
        {
            return "Pass --element <element> or --global, not both.";
        }
        foreach (var required in new[] { "file", "synced-project", "excluded" })
        {
            if (!context.Has(required))
            {
                return $"set-file-exclusion needs --{required}.";
            }
        }
        if (!bool.TryParse(context.Get("excluded"), out _))
        {
            return "--excluded must be true or false.";
        }
        return null;
    }

    static Task RunAsync(CliContext context)
    {
        GlueElement? element = null;
        if (context.Has("element"))
        {
            element = CliLookup.FindElement(context.Get("element")!, out var elementError);
            if (element == null)
            {
                context.Fail(elementError!);
                return Task.CompletedTask;
            }
        }
        var rfs = DeleteCommand.FindFile(context, element);
        if (rfs == null)
        {
            return Task.CompletedTask;
        }

        var requested = context.Get("synced-project")!;
        var syncedNames = GlueState.Self.SyncedProjects.Select(project => project.Name).ToList();
        var syncedProject = syncedNames.FirstOrDefault(name => string.Equals(name, requested, StringComparison.OrdinalIgnoreCase));
        if (syncedProject == null)
        {
            context.Fail(syncedNames.Count == 0
                ? "The project has no synced projects, so there is nothing to exclude the file from."
                : $"The project has no synced project '{requested}'. Synced projects: {string.Join(", ", syncedNames)}.");
            return Task.CompletedTask;
        }

        var excluded = bool.Parse(context.Get("excluded")!);
        var wasExcluded = rfs.ProjectsToExcludeFrom.Contains(syncedProject);
        var before = CliChanges.Snapshot();
        if (excluded)
        {
            ProjectMembershipManager.Self.ExcludeFileFromProject(syncedProject, rfs);
        }
        else
        {
            ProjectMembershipManager.Self.IncludeFileInProject(syncedProject, rfs);
        }

        var result = new SetFileExclusion(element?.Name, rfs.Name, syncedProject, excluded, wasExcluded, CliChanges.ChangedElements(before));
        context.Report(result,
            $"{(excluded ? "Excluded" : "Included")} {rfs.Name} {(excluded ? "from" : "in")} {syncedProject}" +
            (wasExcluded == excluded ? " (no change)." : ".") +
            (result.ChangedElements.Count > 0 ? Environment.NewLine + "  changed elements: " + string.Join(", ", result.ChangedElements) : ""));
        return Task.CompletedTask;
    }
}
