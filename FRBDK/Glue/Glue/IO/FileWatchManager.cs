using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.IO;
using FlatRedBall.IO;
using Glue;
using FlatRedBall.Glue.VSHelpers;
using System.Collections.ObjectModel;
using FlatRedBall.Glue.Managers;
using System.Threading;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using System.Threading.Tasks;

namespace FlatRedBall.Glue.IO
{
    #region Enums

    enum IgnoreReason
    {
        NotIgnored,
        OutsideOfProject,
        BuiltFile,
        GeneratedCodeFile
    }

    #endregion

    public static class FileWatchManager
    {
        #region Fields

        static ChangedFileGroup filesWaitingToBeFlushed;

        public static bool PerformFlushing = true;

        public static bool IsPrintingDiagnosticOutput = false;

        static bool IsFlushing;
        #endregion

        #region Properties

        static SemaphoreSlim semaphoreSlim = new SemaphoreSlim(1);
        #endregion

        #region Methods

        public static void Initialize()
        {
            filesWaitingToBeFlushed = new ChangedFileGroup();
        }

        // Default suppression window for self-saves. Matches Gum's
        // FileWatchIgnoreList default. Long enough to cover a slow disk +
        // antivirus + OS event delivery cycle, short enough that a stale
        // suppression doesn't swallow legitimate user edits.
        private static readonly TimeSpan DefaultSelfSaveSuppressionWindow = TimeSpan.FromSeconds(5);

        /// <summary>
        /// Suppresses watcher reactions to a file Glue is about to write itself.
        /// Despite the name, this is now TIME-BASED (default 5s window) -- it
        /// silently absorbs any number of OS events the save produces. The old
        /// counter-based behavior was fragile because atomic-save writes fire
        /// Created + Deleted + Renamed events for a single save, while in-place
        /// writes fire only Modified, and a fixed-N counter mismatched the
        /// actual event count. See <see cref="ChangedFileGroup"/>'s class
        /// summary for the full rationale.
        ///
        /// All existing call sites have been left unchanged; they automatically
        /// get the time-based upgrade through this facade. New call sites can
        /// use this method or call <see cref="IgnoreChangeOnFileUntil(FilePath, DateTimeOffset)"/>
        /// directly with an explicit expiration.
        /// </summary>
        public static void IgnoreNextChangeOnFile(FilePath filePath) => IgnoreNextChangeOnFile(filePath.FullPath);

        /// <inheritdoc cref="IgnoreNextChangeOnFile(FilePath)"/>
        public static void IgnoreNextChangeOnFile(string file)
        {
#if !UNIT_TESTS
            filesWaitingToBeFlushed.IgnoreChangeOnFileUntil(
                new FilePath(file),
                DateTimeOffset.Now + DefaultSelfSaveSuppressionWindow);
#endif
        }

        public static void IgnoreChangeOnFileUntil(FilePath filePath, DateTimeOffset expiration) =>
            filesWaitingToBeFlushed.IgnoreChangeOnFileUntil(filePath, expiration);

        static readonly System.Collections.Concurrent.ConcurrentDictionary<FilePath, (DateTime lastWriteUtc, long length)> selfWrittenFiles = new();

        /// <summary>
        /// Records a file Glue just had an external tool write (a content build, say), so the watcher does not react
        /// to that write. There is no time window: a change is skipped only while the file still has the last-write
        /// time and length recorded here, so a later change still gets a reaction. Call it from the task that ran
        /// the tool, once the tool has exited: reactions run as later queued tasks, so they see the record.
        /// </summary>
        public static void IgnoreChangesWhileUnchanged(FilePath filePath)
        {
            if (TryGetStamp(filePath, out var stamp))
            {
                selfWrittenFiles[filePath] = stamp;
            }
        }

        /// <summary>
        /// Whether the file was recorded by <see cref="IgnoreChangesWhileUnchanged"/> and has not changed since. A
        /// changed or deleted file is forgotten, so it is reacted to from then on.
        /// </summary>
        internal static bool IsUnchangedSelfWrite(FilePath filePath)
        {
            if (!selfWrittenFiles.TryGetValue(filePath, out var recorded))
            {
                return false;
            }

            if (TryGetStamp(filePath, out var current) && current == recorded)
            {
                return true;
            }

            selfWrittenFiles.TryRemove(filePath, out _);
            return false;
        }

        static bool TryGetStamp(FilePath filePath, out (DateTime lastWriteUtc, long length) stamp)
        {
            var info = new FileInfo(filePath.FullPath);
            if (!info.Exists)
            {
                stamp = default;
                return false;
            }

            stamp = (info.LastWriteTimeUtc, info.Length);
            return true;
        }

        public static void UpdateToProjectDirectory()
        {
            if (GlueState.Self.CurrentMainProject?.FullFileName != null)
            {
                string directory = GlueState.Self.CurrentMainProject.FullFileName.GetDirectoryContainingThis().FullPath;

                // XNA 4 has the content project level with the code project.  That means we should be watching
                // one directory above where the .csproj file is so that we're capturing all changes including ones
                // occurring in the Content project
                directory = FileManager.GetDirectory(directory);
                while(ShouldMoveUpForRoot(directory))
                {
                    directory = FileManager.GetDirectory(directory);
                }

                // Could be null if initialization failed due to XNA not being installed
                if (filesWaitingToBeFlushed != null)
                {
                    filesWaitingToBeFlushed.Path = directory;
                    filesWaitingToBeFlushed.Enabled = true;
                }
            }
            else
            {
                // Could be null if initialization failed due to XNA not being installed
                if (filesWaitingToBeFlushed != null)
                {
                    filesWaitingToBeFlushed.Enabled = false;
                }
            }
        }

        private static bool ShouldMoveUpForRoot(string directory)
        {
            string folderName = FileManager.RemovePath(directory).Replace("/", "").Replace("\\", "");

            bool returnValue = folderName == GlueState.Self.CurrentMainProject.Name && string.IsNullOrEmpty(Directory.GetFiles(directory).FirstOrDefault(s => FileManager.GetExtension(s) == "sln"));
            return returnValue;
        }

        private static bool IsFileIgnoredBasedOnFileType(FilePath filePath, out IgnoreReason reason)
        {
            bool isIgnored = false;
            reason = IgnoreReason.NotIgnored;

            FilePath projectDirectory = null;
            var glueProjectDirectory = GlueState.Self.CurrentGlueProjectDirectory;
            if (glueProjectDirectory != null)
            {
                projectDirectory = new FilePath(GlueState.Self.CurrentGlueProjectDirectory);
            }

            // early out:
            if(projectDirectory == null)
            {
                return false;
            }

            var contentDirectory = new FilePath(GlueState.Self.ContentDirectory);
            var solutionFolder = GlueState.Self.CurrentSlnFileName?.GetDirectoryContainingThis();

            var objFolder = new FilePath(projectDirectory.FullPath + "obj/");
            var binFolder = new FilePath(projectDirectory.FullPath + "bin/");
            // This block of code checks
            // if the changed file sits outside
            // of the current project.  If the file
            // is a .csproj file then we want to still
            // process it.
            if (!projectDirectory.IsRootOf(filePath) && 
                !contentDirectory.IsRootOf(filePath) && 
                filePath.Extension != "csproj" )
            {

                // don't ignore if it's a built XNB, we want those copied over:
                if(filePath.Extension == "xnb" && solutionFolder != null && filePath.IsRelativeTo(solutionFolder))
                {
                    // don't ignore it!
                }
                else
                {
                    reason = IgnoreReason.OutsideOfProject;
                    isIgnored = true;
                }
            }

            if(!isIgnored && objFolder.IsRootOf(filePath))
            {
                reason = IgnoreReason.BuiltFile;
                isIgnored = true;
            }

            if (!isIgnored && binFolder.IsRootOf(filePath))
            {
                reason = IgnoreReason.BuiltFile;
                isIgnored = true;
            }

            if (!isIgnored && filePath.FullPath.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase))
            {
                reason = IgnoreReason.GeneratedCodeFile;
                isIgnored = true;
            }

            if(!isIgnored)
            {
                // Tiled has files that should be ignored:
                // This addresses https://github.com/vchelaru/FlatRedBall/issues/1815
                // This could have been handled by a plugin but I'm not sure it's worth
                // the extra complexity for it. If this code extends more to handle plugin-specific
                // content types, then perhaps we need a way to ignore through the PluginManager.
                isIgnored = filePath.Extension == "tiled-session";

                if(!isIgnored)
                {
                    isIgnored = filePath.FullPath.EndsWith("tiled-session.lock");
                }
                // This check takes the place of regex. I did this to avoid regex
                if(!isIgnored &&
                    // lower-case it, because filePath.Extension is lower-case already
                    filePath.FullPath.ToLowerInvariant().EndsWith(".tiled-session." + filePath.Extension))
                {
                    isIgnored = true;
                }
            }

            return isIgnored;                
        }

        #endregion

        #region Flush Files

        /// <summary>
        /// Drops changes queued before a project load. The load reads every file from disk, so reacting to them
        /// afterwards only reloads the project again.
        /// </summary>
        public static void DiscardPendingChanges() => filesWaitingToBeFlushed?.Clear();

        public static void FlushAndClearIgnores()
        {
            _ = Flush();
            filesWaitingToBeFlushed.ClearIgnores();
        }

        public const string ReactingToChangedFileTaskPrefix = "Reacting to changed file";

        /// <summary>
        /// Loops through all files that have been changed since the last flush, allowing
        /// Glue (and plugins) to react to these changed files. 
        /// </summary>
        /// <remarks>
        /// The handling of the system event is in ChangedFileGroup.
        /// </remarks>
        public static async Task Flush()
        {
            await semaphoreSlim.WaitAsync();
            if (!IsFlushing && PerformFlushing)
            {
                IsFlushing = true;


                var filesToFlush = new List<FileChange>();


                if (filesWaitingToBeFlushed.CanFlush)
                {
                    filesToFlush.AddRange(filesWaitingToBeFlushed.AllFiles);
                    if (FileWatchManager.IsPrintingDiagnosticOutput && filesToFlush.Count > 0)
                    {
                        GlueCommands.Self.PrintOutput($"Flushing {filesToFlush.Count} files");
                    }
                    filesWaitingToBeFlushed.Clear();
                }

                bool shouldRefreshUnreferencedFiles = false;

                var distinctFiles =
                    filesToFlush.Distinct().ToArray();

                foreach (var file in distinctFiles)
                {

                    var fileChangeCopy = file;

                    // The task internally will skip files if they are to be ignored, but projects can have
                    // *so many* generated files, that putting a check here on generated can eliminate hundreds
                    // of tasks from being created, improving startup performance
                    IgnoreReason reason;
                    bool isIgnored = IsFileIgnoredBasedOnFileType(fileChangeCopy.FilePath, out reason);

                    // November 12, 2019
                    // Vic asks - why do we only ignore files that are generated here?
                    //var skip = isIgnored && reason == IgnoreReason.GeneratedCodeFile;
                    var skip = isIgnored || IsUnchangedSelfWrite(fileChangeCopy.FilePath);

                    if (!skip)
                    {
                        // If individual files changed, we will flush. But if a directory changed, we'll ignore that
                        // for refreshing unreferenced files. Unreferenced files can change if a file changes or is deleted 
                        // or added, so the specific file will appear in this list. Use that not the directory. 
                        if (!fileChangeCopy.FilePath.IsDirectory)
                        {
                            shouldRefreshUnreferencedFiles = true;
                        }
                        TaskManager.Self.Add(async () =>
                        {
                            if (FileWatchManager.IsPrintingDiagnosticOutput)
                            {
                                GlueCommands.Self.PrintOutput($"Flushing {file} files");
                            }

                            // A file an external tool is still writing (a font gumcli is generating)
                            // is reacted to once it is complete.
                            ExternalFileWrites.WaitIfInTask();
                            var didReact = await FlushChangedFile(fileChangeCopy);
                            if (didReact)
                            {
                                UnreferencedFilesManager.Self.IsRefreshRequested = true;
                            }
                        },
                            $"{ReactingToChangedFileTaskPrefix} {fileChangeCopy.ChangeType} {fileChangeCopy.FilePath}");
                    }
                }

                if (shouldRefreshUnreferencedFiles)
                {
                    UnreferencedFilesManager.Self.TryRefreshUnreferencedFiles(createTask: true);
                }
                IsFlushing = false;
            }
            semaphoreSlim.Release();
        }


        private static async Task<bool> FlushChangedFile(FileChange file)
        {
            bool wasAnythingChanged = false;

            IgnoreReason reason = IgnoreReason.NotIgnored;
            bool isIgnored = false;

            isIgnored = IsFileIgnoredBasedOnFileType(file.FilePath, out reason);

            // Checked again here: the task that wrote the file may have recorded it after the flush queued this.
            if (IsUnchangedSelfWrite(file.FilePath))
            {
                return false;
            }

            if (!isIgnored)
            {
                bool handled = await UpdateReactor.UpdateFile(file.FilePath, file.ChangeType);
                wasAnythingChanged |= handled;
            }
            else if (reason == IgnoreReason.BuiltFile)
            {
                Plugins.PluginManager.ReactToChangedBuiltFile(file.FilePath.FullPath);
                wasAnythingChanged = true;
            }


            return wasAnythingChanged;
        }

        #endregion
    }
}
