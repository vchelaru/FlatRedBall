﻿using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FlatRedBall.Glue.Controls;
using FlatRedBall.Glue.Managers;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using FlatRedBall.Glue.Tasks;
using FlatRedBall.IO;

namespace FlatRedBall.Glue.IO;

/// <summary>
/// Remembers the text of each .gluj/.glsj/.glej file as Glue last read or wrote it, so Glue never writes over a
/// file that changed on disk since (a git pull, another tool). Such a write is skipped and the file is reloaded
/// from disk instead: the disk version wins over whatever Glue holds in memory for that file. Each skipped write
/// is logged to <see cref="LogFilePath"/> with what asked for the save, so the save can be traced and fixed.
/// </summary>
public static class GlueFileBaseline
{
    record Baseline(string Text, DateTime Time, string How);

    static readonly ConcurrentDictionary<FilePath, Baseline> baselines = new();
    static readonly AsyncLocal<string> saveRequestedBy = new();
    static readonly object logLock = new();
    static int hasShownReport;

    /// <summary>
    /// Reloads a file that changed on disk. Queued as a task, like the watcher's own reaction. Tests replace it
    /// to see the reload requested.
    /// </summary>
    internal static Action<FilePath> ReloadChangedFile = filePath =>
        TaskManager.Self.Add(
            async () => await UpdateReactor.UpdateFile(filePath),
            $"{FileWatchManager.ReactingToChangedFileTaskPrefix} {FileChangeType.Modified} {filePath}",
            TaskExecutionPreference.Asap);

    /// <summary>Where skipped writes are logged. Tests point it at their own folder.</summary>
    internal static string LogFilePath = FileManager.UserApplicationDataForThisApplication + "SkippedGlueSaves.log";

    /// <summary>
    /// Tells the user about the log, once per loaded project, without holding up the save task that found the
    /// skipped write. Tests replace it.
    /// </summary>
    internal static Action<string> ShowLogPrompt = logFilePath => _ = Task.Run(() =>
    {
        var shouldOpen = DialogService.ShowChoice(
            "Glue did not save a file because it changed on disk since Glue loaded it (for example, from a git pull). " +
            "Glue reloaded it from disk. If you just changed it in Glue, make that change again.\n\n" +
            "Glue wrote a log of what happened. Please send it to the FlatRedBall team so we can fix the cause:\n" +
            logFilePath,
            ("Open log", true),
            ("Close", false));
        if (shouldOpen)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(logFilePath) { UseShellExecute = true });
            }
            catch (Exception)
            {
                GlueCommands.Self.PrintError("Could not open " + logFilePath);
            }
        }
    });

    /// <summary>Records the text Glue just read from <paramref name="filePath"/>.</summary>
    public static void RecordRead(FilePath filePath, string text) =>
        baselines[filePath] = new Baseline(text, DateTime.Now, "read");

    public static void Clear()
    {
        baselines.Clear();
        hasShownReport = 0;
    }

    /// <summary>
    /// The call stack of whatever asked for the save about to run. Saves run as queued tasks, so the stack at
    /// the write itself shows only the task runner; the log needs the stack from when the save was queued.
    /// </summary>
    public static string CaptureSaveRequester() => Environment.StackTrace;

    /// <summary>Runs <paramref name="save"/> with <paramref name="requestedBy"/> as the stack logged for any write it skips.</summary>
    public static void RunSave(string requestedBy, Action save)
    {
        saveRequestedBy.Value = requestedBy;
        try { save(); }
        finally { saveRequestedBy.Value = null; }
    }

    /// <inheritdoc cref="RunSave(string, Action)"/>
    public static async Task RunSave(string requestedBy, Func<Task> save)
    {
        saveRequestedBy.Value = requestedBy;
        try { await save(); }
        finally { saveRequestedBy.Value = null; }
    }

    /// <summary>
    /// Whether the file's text on disk differs from what Glue last read or wrote. A file Glue never read, or one
    /// that is gone, counts as unchanged, so Glue still creates new files and re-creates deleted ones.
    /// </summary>
    public static bool HasChangedOnDisk(FilePath filePath) => HasChangedOnDisk(filePath, out _, out _);

    static bool HasChangedOnDisk(FilePath filePath, out Baseline baseline, out string diskText)
    {
        diskText = null;
        if (!baselines.TryGetValue(filePath, out baseline) || !File.Exists(filePath.FullPath))
        {
            return false;
        }

        try
        {
            diskText = File.ReadAllText(filePath.FullPath);
            return Normalize(diskText) != Normalize(baseline.Text);
        }
        catch (IOException)
        {
            // Something else is writing it right now, so it is changing on disk.
            return true;
        }
    }

    /// <summary>
    /// Whether Glue may write <paramref name="filePath"/>. If not, the file changed on disk since Glue last read
    /// or wrote it: this logs and reports that, and requests a reload of the file.
    /// </summary>
    public static bool CanWrite(FilePath filePath)
    {
        if (!HasChangedOnDisk(filePath, out var baseline, out var diskText))
        {
            return true;
        }

        var logged = TryLog(filePath, baseline, diskText);
        GlueCommands.Self.PrintError(
            $"Did not save {filePath.FullPath}: it changed on disk since Glue last read it. Reloading it from disk. " +
            "If you just changed it in Glue, make that change again." +
            (logged ? $" Details are in {LogFilePath}" : ""));
        ReloadChangedFile(filePath);
        if (logged && Interlocked.Exchange(ref hasShownReport, 1) == 0)
        {
            ShowLogPrompt(LogFilePath);
        }
        return false;
    }

    /// <summary>
    /// Writes <paramref name="text"/> to <paramref name="filePath"/> and records it, so the watcher skips this
    /// write but still reacts to any later one. Call <see cref="CanWrite"/> first.
    /// </summary>
    public static void Write(FilePath filePath, string text)
    {
        FileManager.SaveText(text, filePath.FullPath);
        baselines[filePath] = new Baseline(text, DateTime.Now, "wrote");
        FileWatchManager.IgnoreChangesWhileUnchanged(filePath);
    }

    static bool TryLog(FilePath filePath, Baseline baseline, string diskText)
    {
        var entry = new StringBuilder();
        entry.AppendLine($"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} Glue did not save {filePath.FullPath}");
        entry.AppendLine($"Glue last {baseline.How} it at {baseline.Time:yyyy-MM-dd HH:mm:ss.fff}. " +
            $"Its write time on disk is {File.GetLastWriteTime(filePath.FullPath):yyyy-MM-dd HH:mm:ss.fff}.");
        AppendDifference(entry, baseline.Text, diskText);
        entry.AppendLine($"Glue task running: {TaskManager.Self.CurrentTaskDescription}");
        var requestedBy = saveRequestedBy.Value;
        entry.AppendLine(requestedBy != null ? "Save requested by:" : "Save running at:");
        entry.AppendLine(requestedBy ?? Environment.StackTrace);
        entry.AppendLine();

        try
        {
            lock (logLock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogFilePath));
                File.AppendAllText(LogFilePath, entry.ToString());
            }
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    static void AppendDifference(StringBuilder entry, string glueText, string diskText)
    {
        if (diskText == null)
        {
            entry.AppendLine("The file could not be read: something else was writing it.");
            return;
        }

        var glueLines = Normalize(glueText).Split('\n').Select(line => line.Trim()).ToHashSet();
        var diskLines = Normalize(diskText).Split('\n').Select(line => line.Trim()).ToHashSet();
        AppendLines(entry, "Lines only on disk:", diskLines.Except(glueLines).ToList());
        AppendLines(entry, "Lines only in Glue's copy:", glueLines.Except(diskLines).ToList());
    }

    static void AppendLines(StringBuilder entry, string heading, List<string> lines)
    {
        const int maxLines = 20;
        entry.AppendLine($"{heading} {lines.Count}");
        foreach (var line in lines.Take(maxLines))
        {
            entry.AppendLine("  " + line);
        }
        if (lines.Count > maxLines)
        {
            entry.AppendLine("  ...");
        }
    }

    // A git checkout can turn line endings around without changing the content.
    static string Normalize(string text) => text.Replace("\r\n", "\n");
}
