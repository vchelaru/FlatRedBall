using FlatRedBall.Glue.Plugins.ExportedInterfaces;
using FlatRedBall.Glue.Plugins.ExportedInterfaces.CommandInterfaces;
using FlatRedBall.Glue.SaveClasses;
using FlatRedBall.IO;
using System;
using FlatRedBall.Glue.Controls;
using FlatRedBall.Glue.FormHelpers;
using System.IO;
using FlatRedBall.Glue.VSHelpers.Projects;
using FlatRedBall.Glue.Elements;
using System.Collections.Generic;
using FlatRedBall.Glue.Managers;
using FlatRedBall.Glue.ContentPipeline;
using FlatRedBall.Glue.Projects;
using EditorObjects.Parsing;
using FlatRedBall.Glue.Errors;
using System.Linq;
using FlatRedBall.Glue.IO;
using Microsoft.Build.Evaluation;
using FlatRedBall.Glue.VSHelpers;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using System.Xml.XPath;

namespace FlatRedBall.Glue.Plugins.ExportedImplementations.CommandInterfaces;

class ProjectCommands : IProjectCommands
{
    private FileReferenceManager _fileReferenceManager;

    // Transitional pattern (see REFACTORING.md): defaults to the real singleton in production, so this
    // is a zero-behavior-change substitution for the ~30 previous GlueState.Self reads in this class.
    // Tests can override via this internal field to avoid needing a live GlueState.Self.
    internal IGlueState _glueState = GlueState.Self;

    public void Initialize(FileReferenceManager fileReferenceManager)
    {
        _fileReferenceManager = fileReferenceManager;
    }

    /// <summary>
    /// Saves the main project and synced projects immediately if run from an existing task. Adds a task if not.
    /// </summary>
    public void SaveProjects()
    {
        TaskManager.Self.AddOrRunIfTasked(
            SaveProjectsImmediately,
            nameof(SaveProjects),
            TaskExecutionPreference.AddOrMoveToEnd);
    }

    public void SaveProjectsImmediately()
    {
        TaskManager.Self.WarnIfNotInTask();
        var toLock = _glueState.CurrentMainProject;

        ///////////////////////early out///////////////////////
        if (toLock == null || ProjectWriteHold.IsHeld)
        {
            return;
        }
        /////////////////////end early out////////////////////
        lock (toLock)
        {
            bool shouldSync = false;
            // IsDirty means that the project has items that haven't
            // been updated to the "evaluated" list, not if it needs to
            // be saved.
            //if (mProjectBase != null && mProjectBase.IsDirty)
            var mainProject = _glueState.CurrentMainProject;
            // toList to reduce the chance of having a collection modified exception:
            var projects = ProjectManager.SyncedProjects.ToList();
            if (mainProject != null)
            {
                bool succeeded = true;
                try
                {
                    mainProject.Save(mainProject.FullFileName.FullPath);
                }
                catch (UnauthorizedAccessException)
                {
                    DialogService.ShowMessage("Could not save the file because the file is in use");
                    succeeded = false;
                }

                if (succeeded)
                {
                    shouldSync = true;
                }
                if (ProjectManager.ContentProject != null && ProjectManager.ContentProject != mainProject)
                {
                    ProjectManager.ContentProject.Save(ProjectManager.ContentProject.FullFileName.FullPath);
                    shouldSync = true;
                }

                //Sync all synced projects
                if (shouldSync || ProjectManager.HaveNewProjectsBeenSyncedSinceSave)
                {
                    var syncedProjects = ProjectManager.SyncedProjects.ToArray();
                    foreach (var syncedProject in syncedProjects)
                    {
                        ProjectSyncer.SyncProjects(mainProject, syncedProject, false);
                    }
                }
            }

            foreach (var syncedProject in projects)
            {
                try
                {
                    syncedProject.Save(syncedProject.FullFileName.FullPath);
                }
                catch (Exception e)
                {
                    PluginManager.ReceiveError(e.ToString());
                    syncedProject.IsDirty = true;
                }
                if (syncedProject.ContentProject != syncedProject)
                {
                    syncedProject.ContentProject.Save(syncedProject.ContentProject.FullFileName.FullPath);
                }
            }

            ProjectManager.HaveNewProjectsBeenSyncedSinceSave = false;
        }
    }


    public void CreateAndAddPartialFile(IElement element, string partialName, string code)
    {
        var fileName = element.Name + ".Generated." + partialName + ".cs";
        var fullFileName = _glueState.CurrentMainProject.Directory + fileName;

        if (CodeWritePolicy.IsSuppressedCodeFile(fullFileName))
        {
            return;
        }

        var save = false; // we'll be doing manual saving after it's created
        ProjectManager.CodeProjectHelper.CreateAndAddPartialGeneratedCodeFile(fileName, save);

        // Now we can save it:
        FileManager.SaveText(code, fullFileName);
    }

    public void AddContentFileToProject(string absoluteFileName, bool saveProjects = true)
    {
        GlueCommands.Self.ProjectCommands.UpdateFileMembershipInProject(_glueState.CurrentMainProject, absoluteFileName, false, false, null);
        if (saveProjects)
        {
            SaveProjects();
        }
    }

    public void CallUpdateFileMembershipsOnAllFiles()
    {
        var allReferencedFileSaves = ObjectFinder.Self.GetAllReferencedFiles();
        Managers.TaskManager.Self.Add(() =>
        {

            // We can parallel for to update the cache using all threads. We'll do top-level. This won't
            // catch everything, but will take care of many of the top level files including .achx files which
            // might be causing slowdown in games like Deadvivors.
            var filePaths = allReferencedFileSaves.Select(item => GlueCommands.Self.GetAbsoluteFilePath(item))
                .ToHashSet()
                .ToArray();


            GlueCommands.Self.GluxCommands.RequestFileCache(this);
            var fileCommands = GlueCommands.Self.FileCommands;
            var fileReferenceManager = FileReferenceManager.Self;

            Parallel.ForEach(filePaths, filePath =>
            {
                fileReferenceManager.GetFilesReferencedBy(filePath, TopLevelOrRecursive.TopLevel);
            });

            try
            {
                var wasAnythingModified = false;
                foreach (var rfs in allReferencedFileSaves)
                {
                    if (UpdateFileMembershipInProject(rfs,
                        // By not re-evaluating, we go faster. We can re-evaluate after everything is added
                        reEvaluateAfterAdd: false))
                    {
                        wasAnythingModified = true;
                    }
                }

                if (wasAnythingModified)
                {
                    _glueState.CurrentMainProject.ReevaluateItems();
                    foreach (var item in _glueState.SyncedProjects)
                    {
                        (item as VisualStudioProject)?.ReevaluateItems();
                    }
                    SaveProjects();
                }
            }
            finally
            {
                GlueCommands.Self.GluxCommands.RemoveFileCache(this);
            }
        },
        $"Calling UpdateFileMembershipInProject on {allReferencedFileSaves.Count} file(s)",
        TaskExecutionPreference.AddOrMoveToEnd);
    }

    /// <summary>
    /// Adds or updates the file type of the RFS in the main Visual Studio project. If the RFS has project specific files, then those
    /// files are updated in the appropriate synced project.
    /// </summary>
    /// <remarks>
    /// This method does not update synced projects if the synced projects use the same file.  The reason is because
    /// this is taken care of when the projects are saved later on.
    /// </remarks>
    /// <param name="referencedFileSave">The RFS representing the file to update membership on.</param>
    /// <returns>Whether anything was added to any projects.</returns>
    public bool UpdateFileMembershipInProject(ReferencedFileSave referencedFileSave, bool reEvaluateAfterAdd = true)
    {
        // Decide membership from files an external tool (gumcli fonts) has finished writing.
        FlatRedBall.Glue.IO.ExternalFileWrites.WaitIfInTask();

        var assetTypeInfo = referencedFileSave.GetAssetTypeInfo();

        bool shouldSkip = assetTypeInfo != null && assetTypeInfo.ExcludeFromContentProject;

        bool wasAnythingAdded = false;

        if (!shouldSkip)
        {

            bool useContentPipeline = referencedFileSave.UseContentPipeline || (assetTypeInfo != null && assetTypeInfo.MustBeAddedToContentPipeline);
            if (assetTypeInfo != null && useContentPipeline)
            {
                if (!assetTypeInfo.CanBeAddedToContentPipeline)
                {
                    useContentPipeline = false;
                }
            }
            var projectName = _glueState.CurrentMainProject.Name;
            var isExcludedFromProject = referencedFileSave.ProjectsToExcludeFrom.Contains(projectName);
            if (!isExcludedFromProject)
            {
                var absoluteFilePath = GlueCommands.Self.GetAbsoluteFilePath(referencedFileSave);
                wasAnythingAdded = UpdateFileMembershipInProject(_glueState.CurrentMainProject, absoluteFilePath,
                    useContentPipeline, false,
                    fileRfs: referencedFileSave,
                    reEvaluateAfterAdd: reEvaluateAfterAdd,
                    reasonForAdd: $"{referencedFileSave} Explicitly added as file in FRB");
            }

            foreach (ProjectSpecificFile projectSpecificFile in referencedFileSave.ProjectSpecificFiles)
            {
                isExcludedFromProject = referencedFileSave.ProjectsToExcludeFrom.Contains(projectSpecificFile.ProjectName);
                if (!isExcludedFromProject)
                {
                    VisualStudioProject foundProject = (VisualStudioProject)ProjectManager.GetProjectByName(projectSpecificFile.ProjectName);
                    wasAnythingAdded |= UpdateFileMembershipInProject(foundProject, projectSpecificFile.File, useContentPipeline, true, fileRfs: referencedFileSave);
                }
            }
        }
        return wasAnythingAdded;
    }

    /// <summary>
    /// Adds the argument fileRelativeToProject to the argument Visual Studio project if it's not already part of the project.
    /// If the file is part of the project, this updates the reference type, such as cmpile or content. This is an optionally recursive
    /// call so it will also add all referenced files to the project.
    /// </summary>
    /// <param name="project"></param>
    /// <param name="fileName"></param>
    /// <param name="useContentPipeline">Whether this file must be part of the content pipeline. See internal notes on this variable.</param>
    /// <param name="shouldLink"></param>
    /// <param name="parentFile"></param>
    /// <returns>Whether the project was modified.</returns>
    public bool UpdateFileMembershipInProject(VisualStudioProject project,
        FilePath fileName, bool useContentPipeline, bool shouldLink,
        string? parentFile = null,
        bool recursive = true,
        List<string> alreadyReferencedFiles = null,
        ReferencedFileSave fileRfs = null,
        bool reEvaluateAfterAdd = true,
        string reasonForAdd = "")
    {
        bool wasProjectModified = false;
        ///////////////////Early Out/////////////////////
        if (project == null || _glueState.CurrentMainProject == null) return wasProjectModified;

        if (ShouldSkipBecauseDirectory(fileName)) return wasProjectModified;

        /////////////////End Early Out//////////////////
        bool preserveCase = _glueState.CurrentGlueProject.FileVersion >= (int)GlueProjectSave.GluxVersions.CaseSensitiveLoading;

        string fileToAddAbsolute = fileName.FullPath;

        fileToAddAbsolute = fileToAddAbsolute.Replace("/", "\\");

        bool isFileAlreadyPartOfProject = false;

        bool needsToBeInContentProject = ShouldFileBeInContentProject(fileName);

        BuildItemMembershipType bimt = BuildItemMembershipType.CopyIfNewer;

        // useContentPipeline can come from the parent file, if it uses content pipeline. But there may be other cases where we want to force content pepeline

        if (!useContentPipeline)
        {
            useContentPipeline = GetIfShouldUseContentPipeline(fileToAddAbsolute, fileRfs);
        }

        if (useContentPipeline)
        {
            bimt = BuildItemMembershipType.CompileOrContentPipeline;
        }
        else if (!project.ContentProject.ContentCopiedToOutput)
        {
            bimt = BuildItemMembershipType.Content;
        }

        if (!needsToBeInContentProject)
        {
            isFileAlreadyPartOfProject = project.IsFilePartOfProject(fileName.FullPath, BuildItemMembershipType.CompileOrContentPipeline);
        }

        string fileRelativeToContent = fileName.RelativeTo(project.ContentProject.FullFileName.GetDirectoryContainingThis());
        fileRelativeToContent = fileRelativeToContent.Replace("/", "\\");

        if (!isFileAlreadyPartOfProject && needsToBeInContentProject)
        {
            // Here we're going to get the absolute file name.
            // We want to get the file name 

            isFileAlreadyPartOfProject = project.ContentProject.IsFilePartOfProject(fileRelativeToContent, bimt);

            // If we care about case sensitivity, we need to make sure the file is added with the right case or else it won't work on case-sensitive platforms.
            ProjectItem buildItem = null;
            if (preserveCase && isFileAlreadyPartOfProject)
            {
                buildItem = ((VisualStudioProject)project.ContentProject).GetItem(fileRelativeToContent);

                if (buildItem != null && buildItem.EvaluatedInclude != fileRelativeToContent)
                {
                    // treat it as if it's not part of the project already
                    isFileAlreadyPartOfProject = false;
                }
            }

            if (!isFileAlreadyPartOfProject)
            {
                buildItem = ((VisualStudioProject)project.ContentProject).GetItem(fileRelativeToContent);
                if (buildItem != null)
                {
                    // The item is here but it's using the wrong build types.  Let's
                    // remove it and readd it so that it gets added with the right options.
                    // Let's remove it and say it's not part of the project so it gets removed and readded
                    project.ContentProject.RemoveItem(fileRelativeToContent);
                }
            }
        }


        bool shouldSkipAdd = useContentPipeline &&
            project.ContentProject is VisualStudioProject &&
            !((VisualStudioProject)project.ContentProject).AllowContentCompile;

        bool shouldRemoveFile = shouldSkipAdd &&
            project.ContentProject.IsFilePartOfProject(fileRelativeToContent, bimt);

        if (shouldRemoveFile)
        {
            // It's using content pipeline, so we use XNBs not PNGs
            var buildItem = ((VisualStudioProject)project.ContentProject).GetItem(fileRelativeToContent);
            if (buildItem != null)
            {
                // The item is here but it's using the wrong build types.  Let's
                // remove it and readd it so that it gets added with the right options.
                // Let's remove it and say it's not part of the project so it gets removed and readded
                project.ContentProject.RemoveItem(fileRelativeToContent);
            }
        }


        if (!isFileAlreadyPartOfProject && !shouldSkipAdd)
        {
            wasProjectModified = true;

            if (needsToBeInContentProject)
            {
                AddFileToContentProject(project, useContentPipeline, shouldLink, fileToAddAbsolute, fileRfs, reEvaluateAfterAdd, reasonForAdd:reasonForAdd);
            }
            else
            {
                ProjectManager.CodeProjectHelper.AddFileToCodeProject(project, fileToAddAbsolute);
            }
        }

        var listOfReferencedFiles = new List<string>();

        // Glue is going to assume .cs files can't reference content:
        if (fileName.Extension != ".cs")
        {
            var inner = new List<FilePath>();
            FileReferenceManager.Self.GetFilesReferencedBy(fileName, TopLevelOrRecursive.TopLevel, inner);
            listOfReferencedFiles.AddRange(inner.Select(item => item.StandardizedCaseSensitive));
            if (alreadyReferencedFiles != null)
            {
                listOfReferencedFiles = listOfReferencedFiles.Except(alreadyReferencedFiles).ToList();
            }
        }

        bool shouldAddChildren = true;


        if (fileName.Extension == "x" || useContentPipeline)
        {
            shouldAddChildren = false;
        }

        if (alreadyReferencedFiles == null)
        {
            alreadyReferencedFiles = new List<string>();
        }
        alreadyReferencedFiles.AddRange(listOfReferencedFiles);

        if (shouldAddChildren && listOfReferencedFiles != null && recursive)
        {
            for (int i = 0; i < listOfReferencedFiles.Count; i++)
            {
                string file = listOfReferencedFiles[i];

                if (file.Contains(@"../"))
                {
                    string message = "The file\n\n" + fileToAddAbsolute + "\n\nincludes the file\n\n" + file + "\n\n" +
                        "This file should not contain ../ in the path.  This likely happened if you saved the file " +
                        "in a FRBDK tool and didn't select the \"Copy to relative\" option.\n\nYou should probably shut " +
                        "down Glue, fix this problem, then re-open your project.";

                    DialogService.ShowMessage(message);
                }
                else
                {
                    wasProjectModified |= UpdateFileMembershipInProject(project, file, useContentPipeline, shouldLink, fileToAddAbsolute,
                        recursive: true, alreadyReferencedFiles: alreadyReferencedFiles, reEvaluateAfterAdd:reEvaluateAfterAdd,
                        reasonForAdd:$"Referenced by {fileName}");
                }
            }
        }

        return wasProjectModified;
    }

    /// <summary>
    /// Whether <paramref name="fileName"/> should be skipped by UpdateFileMembershipInProject because it
    /// refers to a directory rather than a file. Directories can reach this method via FileSystemWatcher
    /// Created/Renamed events (which fire for folders too, not just files) or via the recursive "referenced
    /// files" walk. A directory's path always ends with a path separator, and MSBuild rejects that as an
    /// Include value ("A file item cannot end with a path separator."), so callers must bail out before any
    /// Include gets written.
    /// </summary>
    internal static bool ShouldSkipBecauseDirectory(FilePath fileName) => fileName.IsDirectory;

    private static bool GetIfShouldUseContentPipeline(FilePath filePath, ReferencedFileSave rfs = null)
    {
        // grab the RFS and see if the rfs forces it
        rfs = rfs ?? GlueCommands.Self.GluxCommands.GetReferencedFileSaveFromFile(filePath);
        bool useContentPipeline = false;
        if (rfs != null && rfs.UseContentPipeline)
        {
            var ati = rfs.GetAssetTypeInfo();
            useContentPipeline = ati == null || ati.CanBeAddedToContentPipeline == true;
        }

        if (!useContentPipeline)
        {
            // let plugins decide:
            var returnedValue = PluginManager.GetIfUsesContentPipeline(filePath);
            if (returnedValue != null)
            {
                useContentPipeline = returnedValue.Value;
            }
        }

        return useContentPipeline;
    }

    private bool ShouldFileBeInContentProject(FilePath filePath)
    {
        var mainContentProject = _glueState.CurrentMainContentProject;
        var mainProject = _glueState.CurrentMainProject;

        bool toReturn = false;

        if (mainContentProject != null && mainProject != null)
        {
            var contentFolder = mainContentProject.GetAbsoluteContentFolder();

            toReturn = filePath.IsRelativeTo(contentFolder);

            // If this is a .cs file and the content project is the same project as the main project, then it's actually a code file
            if (toReturn && mainContentProject.FullFileName == mainProject.FullFileName && filePath.Extension == "cs")
            {
                toReturn = false;
            }

        }
        return toReturn;
    }

    private static void AddFileToContentProject(ProjectBase project, bool useContentPipeline,
        bool shouldLink, string fileToAddAbsolute,
        ReferencedFileSave rfs, bool reEvaluateAfterAdd = true,
        string reasonForAdd = "")
    {
        // Glue does not maintain this project's .csproj, so there is no content item to add - and
        // nothing to report. The item would only ever exist in the in-memory project, never on disk,
        // while "Added X as content" told the user Glue had changed a file it must not touch. Checked
        // per project rather than at the callers so synced projects are judged individually.
        if (!project.IsMaintainedByGlue)
        {
            return;
        }

        string relativeFileName = FileManager.MakeRelative(
            fileToAddAbsolute,
            project.ContentProject.FullFileName.GetDirectoryContainingThis().FullPath + project.ContentProject.ContentDirectory);

        if (relativeFileName.StartsWith(ProjectManager.ContentDirectoryRelative))
        {
            relativeFileName = relativeFileName.Substring(ProjectManager.ContentDirectoryRelative.Length);
        }

        if (!useContentPipeline && project.ContentProject.IsFilePartOfProject(fileToAddAbsolute, BuildItemMembershipType.CompileOrContentPipeline))
        {
            if (rfs != null)
            {
                rfs.UseContentPipeline = false;
                ContentPipelineHelper.ReactToUseContentPipelineChange(rfs);
            }

        }
        else if (useContentPipeline && project.ContentProject.IsFilePartOfProject(fileToAddAbsolute, BuildItemMembershipType.CopyIfNewer))
        {
            if (rfs != null)
            {
                rfs.UseContentPipeline = true;
                ContentPipelineHelper.ReactToUseContentPipelineChange(rfs);
            }
        }
        else
        {
            var contentProject = (VisualStudioProject)project.ContentProject;
            contentProject.AddContentBuildItem(
                fileToAddAbsolute,
                shouldLink ? SyncedProjectRelativeType.Linked : SyncedProjectRelativeType.Contained,
                useContentPipeline, rfs, reEvaluateAfterAdd);

        }

        if(reasonForAdd != string.Empty)
        {
            PluginManager.ReceiveOutput("Added " + relativeFileName + $" to {project.Name} as content. Reason: {reasonForAdd}");
        }
        else
        {
            PluginManager.ReceiveOutput("Added " + relativeFileName + $" to {project.Name} as content");
        }
    }

    public void CreateAndAddCodeFile(string relativeFileName)
    {
        //////////////Early Out///////////////////
        // Just in case this is called when the project is unloaded:
        if (_glueState.CurrentGlueProject == null)
        {
            return;
        }
        ////////////End Early Out////////////////

        // see if the file exists. If not, create it:
        FilePath filePath = _glueState.CurrentGlueProjectDirectory + relativeFileName;

        CreateAndAddCodeFile(filePath);
    }

    public void CreateAndAddCodeFile(FilePath filePath)
    {
        CreateAndAddCodeFile(filePath, save: true);
    }

    public ProjectItem CreateAndAddCodeFile(FilePath filePath, bool save = true)
    {
        if (CodeWritePolicy.IsSuppressedCodeFile(filePath))
        {
            return null;
        }

        var directory = filePath.GetDirectoryContainingThis();

        System.IO.Directory.CreateDirectory(directory.FullPath);

        if (filePath.Exists() == false)
        {
            // will get back in later
            GlueCommands.Self.TryMultipleTimes(() => System.IO.File.WriteAllText(filePath.FullPath, ""));
        }

        ProjectItem added = null;

        var mainProject = _glueState.CurrentMainProject;

        if (mainProject?.CodeProject == null)
        {
            throw new NullReferenceException("Main Project");
        }

        if (mainProject.CodeProject.IsFilePartOfProject(filePath.FullPath) == false)
        {
            added = ((VisualStudioProject)mainProject.CodeProject).AddCodeBuildItem(filePath.FullPath);

            if (save)
            {
                GlueCommands.Self.TryMultipleTimes(mainProject.Save, 5);
            }
        }

        return added;
    }

    public async Task TryAddCodeFileToProjectAsync(FilePath codeFilePath, bool saveOnAdd = false)
    {
        await TaskManager.Self.AddAsync(() =>
        {
            var mainProject = _glueState.CurrentMainProject;
            if (mainProject.CodeProject.IsFilePartOfProject(codeFilePath.FullPath) == false)
            {
                ((VisualStudioProject)mainProject.CodeProject).AddCodeBuildItem(codeFilePath.FullPath);

                SaveProjects();
            }
        }, $"Adding {codeFilePath} to project");
    }

    public void CopyToBuildFolder(ReferencedFileSave rfs)
    {
        FilePath source = _glueState.ContentDirectory + rfs.Name;

        CopyToBuildFolder(source);
    }

    public string CopyToBuildFolderTaskIdFor(FilePath filePath) =>
        $"{nameof(CopyToBuildFolder)} {filePath}";


    public void CopyToBuildFolder(FilePath absoluteSource)
    {
        var taskExecutionPreference = TaskExecutionPreference.AddOrMoveToEnd;

        if (GlueCommands.Self.GameHostCommands?.IsGameRunning() == true)
        {
            taskExecutionPreference = TaskExecutionPreference.Asap;
        }

        TaskManager.Self.AddOrRunIfTasked(() =>
        {
            // This is the location when running from Glue
            // Maybe eventually I'll fix glue build to build to the same location as the project...
            if (absoluteSource.Exists() && _glueState.CurrentMainProject != null)
            {
                var fileToCopyItem = _glueState.CurrentMainProject.GetItem(absoluteSource);


                if (fileToCopyItem != null)
                {
                    var outputDirectory = _glueState.CurrentMainProject.GetOutputDirectory() + "Content/";

                    FilePath destination = outputDirectory + FileManager.MakeRelative(absoluteSource.FullPath, _glueState.ContentDirectory);

                    var link = fileToCopyItem.GetLink();
                    if (!string.IsNullOrEmpty(link))
                    {
                        // it seems that links have Content already appended so we should not have content

                        destination = _glueState.CurrentMainProject.GetOutputDirectory() + link;
                    }

                    try
                    {
                        // Maybe the project was never built...
                        System.IO.Directory.CreateDirectory(destination.GetDirectoryContainingThis().FullPath);
                        System.IO.File.Copy(absoluteSource.FullPath, destination.FullPath, true);
                        if (FileWatchManager.IsPrintingDiagnosticOutput)
                        {
                            PluginManager.ReceiveOutput("Copied " + absoluteSource.FullPath + " ==> " + destination.FullPath);
                        }
                    }
                    catch (Exception e)
                    {
                        // this could really overwhelm the user with popups, so let's just show output:
                        PluginManager.ReceiveOutput("Error copying file:\n\n" + e.ToString());
                    }

                }

            }

        }, CopyToBuildFolderTaskIdFor(absoluteSource), taskExecutionPreference);
    }

    private void CopyToBuildFolder(FilePath absoluteSource, string outputPathRelativeToCsProj)
    {
        string buildFolder = FileManager.GetDirectory(_glueState.CurrentCodeProjectFileName.FullPath) + outputPathRelativeToCsProj + "Content/";
        string destination = buildFolder + FileManager.MakeRelative(absoluteSource.FullPath, _glueState.ContentDirectory);

        string destinationFolder = FileManager.GetDirectory(destination);

        // We used to only check the bin folder, but we want to check the specific
        // destination folder. If this is a new entity or a new folder in an entity, 
        // there's no reason to copy this over yet - it means the game hasn't been built
        // with this file:
        // Update July 13, 2021 LIES! Due to the level editor, now we do want to copy it over
        //if (System.IO.Directory.Exists(destinationFolder))
        System.IO.Directory.CreateDirectory(destinationFolder);

        if (absoluteSource.Exists())
        {
            try
            {
                System.IO.File.Copy(absoluteSource.FullPath, destination, true);

                PluginManager.ReceiveOutput("Copied " + absoluteSource + " ==> " + destination);
            }
            catch (Exception e)
            {
                // this could really overwhelm the user with popups, so let's just show output:
                PluginManager.ReceiveOutput("Error copying file:\n\n" + e.ToString());
            }
        }
    }

    public void AddDirectory(string folderName, ITreeNode treeNodeToAddTo)
    {

        if (treeNodeToAddTo.IsGlobalContentContainerNode())
        {
            string rootDirectory = FileManager.RelativeDirectory;
            if (ProjectManager.ContentProject != null)
            {
                rootDirectory = ProjectManager.ContentProject.GetAbsoluteContentFolder();
            }

            string directory = rootDirectory + "GlobalContent/" + folderName;

            Directory.CreateDirectory(directory);
        }
        else if (treeNodeToAddTo.IsRootEntityNode())
        {
            string directory = _glueState.CurrentGlueProjectDirectory + "Entities/" +
                folderName;

            Directory.CreateDirectory(directory);
        }
        else if (treeNodeToAddTo.IsRootScreenNode())
        {
            string directory = _glueState.CurrentGlueProjectDirectory + "Screens/" + folderName;

            Directory.CreateDirectory(directory);
        }
        else if (treeNodeToAddTo.IsDirectoryNode())
        {
            // This used to use RelativeDirectory, but
            // I think we want this to be content, so not
            // sure why it uses RelativeDirectory...
            //string directory = FileManager.RelativeDirectory +
            //    currentTreeNode.GetRelativePath() +
            //    tiw.Result;
            // Update October 16, 2011
            // An Enity has both folders
            // in the code folder (represented
            // by RelativeDirectory) as well as
            // in the Content project.  An Entity
            // may not have files in the Content folder,
            // but it must have code files.  Therefore, we
            // create folders in the code directory tree and
            // we worry about content when NamedObjectSaves are
            // added to a given Entity later.
            //string directory = currentTreeNode.GetRelativePath() +
            //    tiw.Result;
            // Update February 17, 2012
            // But...when we add a new folder
            // to an Entity, we want that folder
            // to show up in the tree view in Glue.
            // Glue only scans the content folder (WRONG! See correction below), so
            // we want to make sure this folder exists
            // so it shows up okay.
            // Update March 11, 2018
            // If we create a folder in the code directory,
            // then Glue will pick that up when constructing
            // the entities tree structure and will add empty
            // folders there. We only want to add to the code whenever
            // an entity is created, or when a user adds a folder to the
            // entities tree node.
            // Therefore, only create a folder in the content folder path,
            // and code folders will be created only when the user explicitly
            // adds a folder to the Entities tree node.
            // Update August 3, 2021
            // Actually, Glue scans the code folders for entities not the content
            // folders for the reasons given above - an entity must have code but may
            // not have content. The RootEntityNode else if check above adds to the code
            // folder, and we should respect that here too. We must tolerate empty folders
            // but unless the .glux were to have explicit folder add/removes like .csproj, this
            // is just something we'll have to deal with.
            // Update December 27, 2022
            // Actually, we are going to use the code folder if we're dealing with a folder in an
            // entity, and content folder if we're dealing with a folder in global content. I think 
            // the confusion above may have originated from the fact that we treat folders differently
            // in global content (use the Content directory) vs screens/entities (use the code folder directory);
            string directory;

            var isGlobalContentDirectory = treeNodeToAddTo.IsFolderForGlobalContentFiles();
            if (isGlobalContentDirectory)
            {
                directory = _glueState.ContentDirectory +
                    treeNodeToAddTo.GetRelativeFilePath() +
                    folderName;
            }
            else
            {

                directory = _glueState.CurrentGlueProjectDirectory +
                        treeNodeToAddTo.GetRelativeFilePath() +
                        folderName;
            }
            directory = GlueCommands.Self.GetAbsoluteFileName(directory, true);

            Directory.CreateDirectory(directory);

        }
        else if (treeNodeToAddTo.IsFilesContainerNode() || treeNodeToAddTo.IsFolderInFilesContainerNode())
        {
            string directory =
                treeNodeToAddTo.GetRelativeFilePath() + folderName;

            Directory.CreateDirectory(GlueCommands.Self.GetAbsoluteFileName(directory, true));

            GlueCommands.Self.RefreshCommands.RefreshCurrentElementTreeNode();
        }
        else if (treeNodeToAddTo.IsFolderInFilesContainerNode())
        {

            throw new NotImplementedException();
        }

        var containingElementNode = treeNodeToAddTo.GetContainingElementTreeNode();

        GlueElement element = null;
        if (containingElementNode != null)
        {
            element = containingElementNode.Tag as GlueElement;
        }

        if (containingElementNode == null)
        {
            GlueCommands.Self.RefreshCommands.RefreshGlobalContent();
        }
        else
        {
            GlueCommands.Self.RefreshCommands.RefreshTreeNodeFor(element);
        }

        GlueCommands.Self.RefreshCommands.RefreshDirectoryTreeNodes();
    }

    public void MakeGeneratedCodeItemsNested()
    {
        TaskManager.Self.AddOrRunIfTasked(MakeGeneratedCodeItemsNestedImmediately,
            nameof(MakeGeneratedCodeItemsNested));
    }

    public void MakeGeneratedCodeItemsNestedImmediately()
    {
        foreach (var bi in _glueState.CurrentMainProject.EvaluatedItems)
        {

            string biInclude = bi.UnevaluatedInclude;

            if (biInclude.EndsWith(".cs") && FileManager.RemovePath(biInclude).IndexOf('.') != FileManager.RemovePath(biInclude).Length - 3)
            {
                // Don't do it for factories!
                if (bi.UnevaluatedInclude.StartsWith("Factories\\") || bi.UnevaluatedInclude.StartsWith("Factories/"))
                {
                    continue;
                }
                else
                {
                    string whatToNestUnder = FileManager.RemovePath(bi.UnevaluatedInclude);
                    whatToNestUnder = whatToNestUnder.Substring(0, whatToNestUnder.IndexOf('.')) + ".cs";

                    // make sure there is an object to nest under in this directory
                    string whatToNextUnderWithPath = FileManager.GetDirectory(bi.UnevaluatedInclude, RelativeType.Relative) + whatToNestUnder;

                    if (_glueState.CurrentMainProject.GetItem(whatToNextUnderWithPath) != null)
                    {
                        _glueState.CurrentMainProject.MakeBuildItemNested(bi, whatToNestUnder);

                        foreach (VisualStudioProject project in ProjectManager.SyncedProjects)
                        {
                            var associatedBuildItem = project.GetItem(GlueCommands.Self.GetAbsoluteFileName(biInclude, false));
                            if (associatedBuildItem != null)
                            {
                                project.MakeBuildItemNested(associatedBuildItem, whatToNestUnder);
                            }
                        }
                    }
                    else
                    {
                        // Don't do anything - this guy shouldn't be nested
                    }
                }
            }
        }
    }

    public void RemoveFromProjectsTask(FilePath filePath, bool save = true)
    {
        TaskManager.Self.Add(() =>
            ProjectManager.RemoveItemFromAllProjects(filePath.FullPath, save),
            $"Removing {filePath.FullPath}");
    }

    public void RemoveFromProjects(FilePath filePath, bool saveAfterRemoving = true)
    {
        ProjectManager.RemoveItemFromAllProjects(filePath.FullPath, saveAfterRemoving);
    }

    public void RemoveFromProjects(string absoluteFileName)
    {
        ProjectManager.RemoveItemFromAllProjects(absoluteFileName, performSave: true);
    }

    public void CreateNewProject()
    {
        NewProjectHelper.CreateNewProject();
    }

    public void AddNugetIfNotAdded(string packageName, string versionNumber)
    {
#pragma warning disable CS4014 // Because this call is not awaited, execution of the current method continues before the call is completed
        AddNugetIfNotAddedWithReturn(packageName, versionNumber);
#pragma warning restore CS4014 // Because this call is not awaited, execution of the current method continues before the call is completed
    }

    public async Task<string> AddNugetIfNotAddedWithReturn(string packageName, string versionNumber)
    {
        //////////////Early Out///////////////////
        // Just in case this is called when the project is unloaded:
        if (_glueState.CurrentGlueProject == null)
        {
            return null;
        }
        ////////////End Early Out////////////////

        if (string.IsNullOrWhiteSpace(packageName))
        {
            throw new ArgumentException(nameof(packageName));
        }
        if (string.IsNullOrWhiteSpace(versionNumber))
        {
            throw new ArgumentException(nameof(versionNumber));
        }

        var hasNugetsEmbeddedInCsproj = _glueState.CurrentGlueProject.FileVersion >= (int)GlueProjectSave.GluxVersions.NugetPackageInCsproj;
        // If not....do we fail silently?
        // So far this is for adding Newtonsoft json, and if we don't have it the user will get a compile error so maybe that's enough to guide them?
        if (hasNugetsEmbeddedInCsproj)
        {
            return await TaskManager.Self.AddAsync(() =>
            {
                var mainProject = _glueState.CurrentMainProject;

                if (mainProject?.CodeProject == null)
                {
                    throw new NullReferenceException("Main Project");
                }

                // A synced project (Glue > Add Synced Project) has its own .csproj, and the general
                // per-save sync (VisualStudioProject.SyncTo) only mirrors Compile/Content items, not
                // PackageReference - so it needs the package added here too or it's missing the
                // reference and full of compile errors.
                var projectsToUpdate = new List<VisualStudioProject> { mainProject };
                projectsToUpdate.AddRange(_glueState.SyncedProjects.OfType<VisualStudioProject>());

                string addedOrExistingVersionNumber = null;
                bool anyPackageAdded = false;

                foreach (var projectToUpdate in projectsToUpdate)
                {
                    var codeProject = projectToUpdate.CodeProject as VisualStudioProject;

                    if (!codeProject.HasPackage(packageName, out var existingVersionNumber))
                    {
                        codeProject.AddNugetPackage(packageName, versionNumber);
                        anyPackageAdded = true;
                        addedOrExistingVersionNumber = versionNumber;
                    }
                    else
                    {
                        addedOrExistingVersionNumber ??= existingVersionNumber;
                    }
                }

                if (anyPackageAdded)
                {
                    GlueCommands.Self.ProjectCommands.SaveProjects();
                }

                return addedOrExistingVersionNumber;
            }, $"Adding Nuget Package {packageName}");
        }

        return null;
    }

    public void AddAssemblyBinding(string name, string publicKeyToken, string oldVersion, string newVersion)
    {
        string appConfig = FileManager.GetDirectory(_glueState.CurrentCodeProjectFileName.FullPath) + "app.config";

        if (File.Exists(appConfig))
        {
            var doc = XDocument.Load(appConfig);
            var configurationNode = doc.XPathSelectElement("configuration");
            if (configurationNode == null)
            {
                configurationNode = new XElement("configuration");
                doc.Add(configurationNode);
            }

            var runtimeNode = doc.XPathSelectElement("configuration/runtime");
            if (runtimeNode == null)
            {
                runtimeNode = new XElement("runtime");
                configurationNode.Add(runtimeNode);
            }

            var assemblyBindingNode = doc.XPathSelectElement("configuration/runtime/assemblyBinding");
            if (assemblyBindingNode == null)
            {
                XNamespace ns = "urn:schemas-microsoft-com:asm.v1";
                assemblyBindingNode = new XElement("assemblyBinding", new XAttribute("xlmns", ns));
                runtimeNode.Add(assemblyBindingNode);
            }

            var identityNode = doc.XPathSelectElements("configuration/runtime/assemblyBinding/dependentAssembly/assemblyIdentity").Where(item => item.Name == name).FirstOrDefault();
            XElement dependentAssembly;
            if (identityNode == null)
            {
                dependentAssembly = new XElement("dependentAssembly");
                assemblyBindingNode.Add(dependentAssembly);

                identityNode = new XElement("assemblyIdentity");
                identityNode.SetAttributeValue("name", name);
                identityNode.SetAttributeValue("publicKeyToken", publicKeyToken);
                identityNode.SetAttributeValue("culture", "neutral");
                dependentAssembly.Add(identityNode);
            }
            else
            {
                dependentAssembly = identityNode.Parent;
            }

            var redirectNode = dependentAssembly.XPathSelectElement("bindingRedirect");
            if (redirectNode == null)
            {
                redirectNode = new XElement("bindingRedirect");
                dependentAssembly.Add(redirectNode);
            }

            redirectNode.SetAttributeValue("oldVersion", oldVersion);
            redirectNode.SetAttributeValue("newVersion", newVersion);

            doc.Save(appConfig);
        }
    }

    public ProjectBase AddSyncedProject(FilePath filePath)
    {
        bool doesProjectAlreadyExist = false;

        ProjectBase syncedProject = null;

        if (_glueState.CurrentMainProject.FullFileName == filePath)
        {
            doesProjectAlreadyExist = true;
        }

        if (!doesProjectAlreadyExist)
        {
            foreach (var project in _glueState.SyncedProjects)
            {
                var existingFileName = project.FullFileName;
                if (existingFileName == filePath)
                {
                    doesProjectAlreadyExist = true;
                    break;
                }
            }
        }

        if (!doesProjectAlreadyExist)
        {
            syncedProject = ProjectCreator.CreateProject(filePath.FullPath).Project;

            syncedProject.OriginalProjectBaseIfSynced = _glueState.CurrentMainProject;

            syncedProject.Load(filePath.FullPath);

            ProjectLoader.ApplySyncedProjectPathMode(syncedProject, _glueState.CurrentMainProject);

            lock (ProjectManager.SyncedProjects)
            {
                // IGlueState.SyncedProjects is intentionally read-only (IEnumerable<ProjectBase>); the
                // mutable concrete list lives on the singleton, so mutation goes through it directly.
                GlueState.Self.SyncedProjects.Add(syncedProject);
            }

            ProjectManager.HaveNewProjectsBeenSyncedSinceSave = true;

            PluginManager.ReactToSyncedProjectLoad(syncedProject);

            ProjectSyncer.UpdateSyncedProjectsInGlux();

            GluxCommands.Self.SaveGlujFile();
            GlueCommands.Self.ProjectCommands.SaveProjects();
        }
        return syncedProject;
    }

}
