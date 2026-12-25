using System.Globalization;
using FlatRedBall.Glue.Elements;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using FlatRedBall.Glue.SaveClasses;

namespace GlueCli.Commands;

/// <summary>
/// <c>move</c>: sets X and Y on one or more objects through the same call <see cref="SetVariableCommand"/> makes
/// (<see cref="FlatRedBall.Glue.Plugins.ExportedInterfaces.CommandInterfaces.IGluxCommands.SetVariableOnAsync"/>).
/// Every object is checked before the first one changes, and the runner saves and generates once at the end.
/// </summary>
public static class MoveCommand
{
    public static readonly CliCommand Definition = new()
    {
        Name = "move",
        Summary = "Move objects in a screen or entity: shift several by an offset, or put one at an X,Y position.",
        Usage = "move <project> --element <element> (--object <names> | --all) (--by <dx,dy> | --to <x,y>)",
        Description =
@"Sets X and Y on the objects, the way set-variable sets them one at a time. If any object cannot be moved,
none is.

--by adds the offset to each object's current X and Y. An object with no X or Y of its own counts from the
value it inherits (from the base screen or entity, or from its entity's default), else from 0. --to sets both
on one object.

--all moves every object with a position, at any depth (objects inside lists and ShapeCollections included).
It skips objects without X and Y variables (lists, collision relationships) and objects that come from a file,
such as a map. Naming an object without X and Y in --object fails the run. A map can be moved by name.

An object defined by a base screen or entity moves in this element only, as with set-variable: the base keeps
its position.

With --json, ""edit"" holds {element, moved, skipped}. moved lists {object, oldX, oldY, newX, newY} for each
object, and skipped the names --all left alone.",
        Options = new CliOption[]
        {
            new("element", "element", "Screen or entity that holds the objects. Required."),
            new("object", "names", "Object to move, or several separated by commas."),
            new("all", null, "Move every object with a position in the element. Only with --by."),
            new("by", "dx,dy", "Offset to add to X and Y."),
            new("to", "x,y", "New X and Y. Only with a single --object."),
        },
        Examples = new[]
        {
            ("move MyGame --element GameScreen --all --by 64,-32", "Shift everything placed in GameScreen."),
            ("move MyGame --element GameScreen --object Door1,Door2,Chest --by 0,16", "Shift three objects up by 16."),
            ("move MyGame --element GameScreen --object Player1 --to 120.5,-300 --json", "Put one object at a position, JSON output."),
        },
        IsEdit = true,
        ValidateArguments = ValidateArguments,
        Run = RunAsync,
    };

    /// <summary>What --json reports under <c>edit</c>.</summary>
    public sealed record Move(string Element, IReadOnlyList<MovedObject> Moved, IReadOnlyList<string> Skipped);

    public sealed record MovedObject(string Object, float OldX, float OldY, float NewX, float NewY);

    static string? ValidateArguments(CliContext context)
    {
        if (!context.Has("element"))
        {
            return "move needs --element.";
        }
        if (context.Has("object") == context.Has("all"))
        {
            return "move needs exactly one of --object or --all.";
        }
        if (context.Has("by") == context.Has("to"))
        {
            return "move needs exactly one of --by or --to.";
        }
        if (context.Has("object") && ObjectNames(context).Length == 0)
        {
            return "--object names no object.";
        }
        if (context.Has("to") && (context.Has("all") || ObjectNames(context).Length > 1))
        {
            return "--to moves a single --object. Use --by to shift several.";
        }
        var option = context.Has("by") ? "by" : "to";
        return TryParsePair(context.Get(option)!, out _, out _)
            ? null
            : $"--{option} takes two numbers separated by a comma, such as 64,-32. Got '{context.Get(option)}'.";
    }

    static async Task RunAsync(CliContext context)
    {
        var element = CliLookup.FindElement(context.Get("element")!, out var elementError);
        if (element == null)
        {
            context.Fail(elementError!);
            return;
        }
        GlueState.Self.CurrentElement = element;

        var targets = new List<NamedObjectSave>();
        var skipped = new List<string>();
        if (context.Has("all"))
        {
            foreach (var nos in element.AllNamedObjects)
            {
                if (!IsFromFile(nos) && HasPosition(nos))
                {
                    targets.Add(nos);
                }
                else
                {
                    skipped.Add(nos.InstanceName);
                }
            }
            if (targets.Count == 0)
            {
                context.Fail($"{element.Name} has no objects with a position to move.");
            }
        }
        else
        {
            foreach (var name in ObjectNames(context))
            {
                var nos = SetVariableCommand.FindObject(context, element, name);
                if (nos != null && !HasPosition(nos))
                {
                    context.Fail($"{nos.InstanceName} ({nos.SourceClassType ?? nos.SourceType.ToString()}) has no X and Y variables, so it cannot be moved.");
                }
                else if (nos != null && !targets.Contains(nos))
                {
                    targets.Add(nos);
                }
            }
        }
        if (context.HasFailed)
        {
            return;
        }

        var isOffset = context.Has("by");
        TryParsePair(context.Get(isOffset ? "by" : "to")!, out var x, out var y);
        // Computed before the first change, so no object's move can affect another's.
        var moves = targets.Select(nos =>
        {
            var oldX = CurrentValue(nos, element, "X");
            var oldY = CurrentValue(nos, element, "Y");
            return (nos, moved: new MovedObject(nos.InstanceName, oldX, oldY, isOffset ? oldX + x : x, isOffset ? oldY + y : y));
        }).ToList();

        foreach (var (nos, moved) in moves)
        {
            // An offset of 0 leaves that axis as it is, rather than writing the value an object inherits onto it.
            if (!isOffset || x != 0)
            {
                await SetAsync(nos, "X", moved.NewX);
            }
            if (!isOffset || y != 0)
            {
                await SetAsync(nos, "Y", moved.NewY);
            }
        }

        var result = new Move(element.Name, moves.Select(item => item.moved).ToList(), skipped);
        var lines = new List<string> { $"Moved {result.Moved.Count} object(s) in {element.Name}:" };
        lines.AddRange(result.Moved.Select(item => FormattableString.Invariant(
            $"  {item.Object}: {item.OldX},{item.OldY} -> {item.NewX},{item.NewY}")));
        if (skipped.Count > 0)
        {
            lines.Add("  skipped (no position, or from a file): " + string.Join(", ", skipped));
        }
        context.Report(result, string.Join(Environment.NewLine, lines));
    }

    /// <summary>The runner saves and generates the element once, after every object has moved.</summary>
    static Task SetAsync(NamedObjectSave nos, string variable, float value) =>
        GlueCommands.Self.GluxCommands.SetVariableOnAsync(nos, variable, value, performSaveAndGenerateCode: false, updateUi: false, recordUndo: false);

    /// <summary>
    /// A file's object, or an object of a file's type (a base screen's Map, whose file each level supplies). A map's
    /// tile collision has no position, so --all moving the map would pull the two apart.
    /// </summary>
    static bool IsFromFile(NamedObjectSave nos) =>
        nos.SourceType == SourceType.File || !string.IsNullOrEmpty(nos.GetAssetTypeInfo()?.Extension);

    /// <summary>Whether set-variable could set both X and Y on the object.</summary>
    static bool HasPosition(NamedObjectSave nos)
    {
        var variables = SetVariableCommand.GetVariableNames(nos);
        return variables.Contains("X") && variables.Contains("Y");
    }

    static float CurrentValue(NamedObjectSave nos, GlueElement element, string variable) =>
        Convert.ToSingle(ObjectFinder.Self.GetValueRecursively(nos, element, variable) ?? 0f, CultureInfo.InvariantCulture);

    static string[] ObjectNames(CliContext context) =>
        context.Get("object")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? Array.Empty<string>();

    static bool TryParsePair(string text, out float x, out float y)
    {
        x = y = 0;
        var parts = text.Split(',');
        return parts.Length == 2 && TryParse(parts[0], out x) && TryParse(parts[1], out y);
    }

    static bool TryParse(string text, out float value) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);
}
