using System;
using System.Collections.Concurrent;
using System.IO;
using FlatRedBall.Glue.Managers;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using FlatRedBall.Glue.Tasks;
using FlatRedBall.IO;

namespace FlatRedBall.Glue.IO;

/// <summary>
/// Remembers the text of each .gluj/.glsj/.glej file as Glue last read or wrote it, so Glue never writes over a
/// file that changed on disk since (a git pull, another tool). Such a write is skipped and the file is reloaded
/// from disk instead: the disk version wins over whatever Glue holds in memory for that file.
/// </summary>
public static class GlueFileBaseline
{
    static readonly ConcurrentDictionary<FilePath, string> baselines = new();

    /// <summary>
    /// Reloads a file that changed on disk. Queued as a task, like the watcher's own reaction. Tests replace it
    /// to see the reload requested.
    /// </summary>
    internal static Action<FilePath> ReloadChangedFile = filePath =>
        TaskManager.Self.Add(
            async () => await UpdateReactor.UpdateFile(filePath),
            $"{FileWatchManager.ReactingToChangedFileTaskPrefix} {FileChangeType.Modified} {filePath}",
            TaskExecutionPreference.Asap);

    /// <summary>Records the text Glue just read from <paramref name="filePath"/>.</summary>
    public static void RecordRead(FilePath filePath, string text) => baselines[filePath] = text;

    public static void Clear() => baselines.Clear();

    /// <summary>
    /// Whether the file's text on disk differs from what Glue last read or wrote. A file Glue never read, or one
    /// that is gone, counts as unchanged, so Glue still creates new files and re-creates deleted ones.
    /// </summary>
    public static bool HasChangedOnDisk(FilePath filePath)
    {
        if (!baselines.TryGetValue(filePath, out var baseline) || !File.Exists(filePath.FullPath))
        {
            return false;
        }

        try
        {
            return Normalize(File.ReadAllText(filePath.FullPath)) != Normalize(baseline);
        }
        catch (IOException)
        {
            // Something else is writing it right now, so it is changing on disk.
            return true;
        }
    }

    /// <summary>
    /// Whether Glue may write <paramref name="filePath"/>. If not, the file changed on disk since Glue last read
    /// or wrote it: this reports that and requests a reload of the file.
    /// </summary>
    public static bool CanWrite(FilePath filePath)
    {
        if (!HasChangedOnDisk(filePath))
        {
            return true;
        }

        GlueCommands.Self.PrintError(
            $"Did not save {filePath.FullPath}: it changed on disk since Glue last read it. Reloading it from disk. " +
            "If you just changed it in Glue, make that change again.");
        ReloadChangedFile(filePath);
        return false;
    }

    /// <summary>
    /// Writes <paramref name="text"/> to <paramref name="filePath"/> and records it, so the watcher skips this
    /// write but still reacts to any later one. Call <see cref="CanWrite"/> first.
    /// </summary>
    public static void Write(FilePath filePath, string text)
    {
        FileManager.SaveText(text, filePath.FullPath);
        baselines[filePath] = text;
        FileWatchManager.IgnoreChangesWhileUnchanged(filePath);
    }

    // A git checkout can turn line endings around without changing the content.
    static string Normalize(string text) => text.Replace("\r\n", "\n");
}
