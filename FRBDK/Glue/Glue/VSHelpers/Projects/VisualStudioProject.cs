using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using System.Windows.Forms.VisualStyles;
using EditorObjects.Parsing;
using FlatRedBall.Glue.AutomatedGlue;
using FlatRedBall.Glue.Controls;
using FlatRedBall.Glue.Elements;
using FlatRedBall.Glue.IO;
using FlatRedBall.Glue.Managers;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using FlatRedBall.Glue.Plugins.ExportedInterfaces;
using FlatRedBall.Glue.SaveClasses;
using FlatRedBall.Glue.Utilities;
using FlatRedBall.Glue.VSHelpers;
using FlatRedBall.IO;
using Microsoft.Build.Evaluation;
using Newtonsoft.Json.Linq;
using Container = EditorObjects.IoC.Container;

namespace FlatRedBall.Glue.VSHelpers.Projects
{

    public abstract class VisualStudioProject : ProjectBase
    {
        #region Fields

        Project mProject;
        private string mName;
        string mRootNamespace;

        List<string> mExtensionsToIgnore = new List<string>();

        // The .csproj text as Glue last read or wrote it. When the file on disk no longer matches, something outside
        // Glue edited it, and Save merges that edit in instead of writing over it.
        string lastSyncedText;

        public int? FlatRedBallSyntaxVersion { get; set; } 

        #endregion

        #region Properties

        Dictionary<string, ProjectItem> mBuildItemDictionaries =
            new Dictionary<string, ProjectItem>(StringComparer.OrdinalIgnoreCase);

        protected Dictionary<string, ProjectItem> LinkedDictionary = new Dictionary<string, ProjectItem>(StringComparer.OrdinalIgnoreCase);

        public IEnumerable<ProjectItem> EvaluatedItems
        {
            get
            {
                // Cloning alone isn't enough to make this thread safe: mProject.AllEvaluatedItems is a
                // live, non-thread-safe collection, and List.AddRange reads its Count then CopyTo's from
                // it as two separate operations, so a mutation landing between them (e.g. a concurrent
                // AddCodeBuildItem/RemoveItem/AddNugetPackage call, all of which take lock(this)) can
                // still throw. Taking the same lock here is what actually makes it thread safe.
                lock (this)
                {
                    var clone = new List<ProjectItem>();
                    clone.AddRange(mProject.AllEvaluatedItems);
                    return clone;
                }
            }
        }

        public override FilePath FullFileName
        {
            get
            {
                return
                    mProject.ProjectFileLocation.File;
            }
        }

        public override bool IsDirty
        {
            get { return mProject.IsDirty; }
            set
            {
                if (value)
                {
                    mProject.MarkDirty();
                }
            }
        }

        public Project Project
        {
            get { return mProject; }
        }

        public override string Name
        {
            get
            {
                if (string.IsNullOrEmpty(mName))
                {
                    mName = FileManager.RemoveExtension(FileManager.RemovePath(Project.ProjectFileLocation.File));
                }

                return mName;
            }
        }

        public override string RootNamespace
        {
            get
            {
                return mRootNamespace;

            }
        }

        /// <summary>
        /// Whether contnet files can be directly added to the project. This is only true for XNA content projects, which are no longer supported
        /// as of 2024. For all modern projects like FNA and XNA, this is false.
        /// </summary>
        public virtual bool AllowContentCompile { get { return true; } }

        public virtual string DefaultContentAction { get { return "None"; } }

        public virtual BuildItemMembershipType DefaultContentBuildType
        { get => BuildItemMembershipType.CopyIfNewer; }

        protected virtual bool NeedCopyToOutput { get { return true; } }

        public abstract string NeededVisualStudioVersion { get; }

        public string DotNetVersionString { get; private set; }

        public Version DotNetVersion { get; private set; }

        public decimal? DotNetVersionNumber { get; private set; }

        public string ExecutableName { get; private set; }

        #endregion

        #region Methods

        public override string ProcessInclude(string path)
        {
            return path.Replace("/", "\\");
        }

        #region Constructor

        protected VisualStudioProject(Project project)
        {
            mProject = project;
            lastSyncedText = EvaluatedText(project);

            CodeProject = this;

            FindRootNamespace();

            GetDotNetVersion();
        }

        private void GetDotNetVersion()
        {
            var property = mProject.AllEvaluatedProperties.FirstOrDefault(item => item.Name == "TargetFrameworkVersion");
            DotNetVersionString = property?.EvaluatedValue ?? "Unknown";


            if(DotNetVersionString?.StartsWith("v") == true)
            {
                var afterV = DotNetVersionString.Substring(1);

                try
                {
                    DotNetVersionNumber = Decimal.Parse(afterV);
                }
                catch { }

                try
                {
                    DotNetVersion = new Version(afterV);
                }
                catch { }
            }
        }

        #endregion

        #region Add Items

        /// <summary>
        /// Adds the argument absoluteFile to the project. This method will not first check
        /// if the file is already part of the project or not. See IsFilePartOfProject for
        /// checking if the file is already part of the project.
        /// </summary>
        /// <param name="absoluteFile">The absolute file name to add.</param>
        /// <returns>The ProjectItem which was created and added to the project.</returns>
        public ProjectItem AddContentBuildItem(string absoluteFile,
            SyncedProjectRelativeType relativityType = SyncedProjectRelativeType.Contained,
            bool forceToContentPipeline = false,
            ReferencedFileSave rfs = null,
            bool reEvaluateAfterAdd = true)
        {
            /////////////////////////Early Out////////////////////////////
            string extension = FileManager.GetExtension(absoluteFile);
            rfs = rfs ?? Container.Get<IGlueCommands>().FileCommands.GetReferencedFile(absoluteFile);

            bool handledByContentPipelinePlugin = Plugins.EmbeddedPlugins.SyncedProjects.SyncedProjectLogic.Self
                .GetIfHandledByContentPipelinePlugin(this, extension, rfs);
            if (handledByContentPipelinePlugin)
            {
                return null;
            }
            ///////////////////End Early Out//////////////////////////////
            lock (this)
            {
                string relativeFileName = MakeRelativeForProject(absoluteFile, this.Directory);

                ProjectItem buildItem = null;

                bool addToContentPipeline = false;
                AssetTypeInfo assetTypeInfo = rfs?.GetAssetTypeInfo() ?? AvailableAssetTypes.Self.GetAssetTypeFromExtension(extension);

                if (assetTypeInfo != null)
                {
                    addToContentPipeline = assetTypeInfo.MustBeAddedToContentPipeline || forceToContentPipeline;
                }


                // August 14, 2011
                // Not sure why this
                // is here - I assume
                // because I thought when
                // I originally wrote this
                // that if something didn't
                // have an AssetTypeInfo, then
                // it couldn't be added to the content
                // pipeline...but I think CSVs can be.
                // So I'm going to remove this for now and
                // see what problems it causes.
                //if (forceToContentPipeline && assetTypeInfo == null)
                //{
                //    return;
                //}


                string itemInclude = MakeRelativeForProject(absoluteFile, this.Directory);

                itemInclude = ProcessInclude(itemInclude);


                #region If added to content pipeline

                if (addToContentPipeline && AllowContentCompile)
                {
                    buildItem = mProject.AddItem("Compile", ProcessInclude(itemInclude)).First();

                    // this can be slow on larger projects (around 200-300 ms)
                    // and we do it down below too, so why are we doing it here as well?
                    //mProject.ReevaluateIfNecessary();

                    if (string.IsNullOrEmpty(assetTypeInfo.ContentImporter) ||
                        string.IsNullOrEmpty(assetTypeInfo.ContentProcessor))
                    {
                        throw new InvalidOperationException("There is missing import/process data for ." + extension + " files");

                    }

                    buildItem.SetMetadataValue("Importer", assetTypeInfo.ContentImporter);
                    buildItem.SetMetadataValue("Processor", assetTypeInfo.ContentProcessor);

                }

                #endregion

                #region else, just copy the file

                else
                {
                    buildItem = mProject.AddItem(DefaultContentAction, itemInclude).FirstOrDefault();

                    // This is handled down below, no need to evaluate here too
                    //mProject.ReevaluateIfNecessary();
                    if (ContentCopiedToOutput)
                    {
                        try
                        {
                            buildItem.SetMetadataValue("CopyToOutputDirectory", "PreserveNewest");
                        }
                        catch (Exception exception)
                        {
                            throw new Exception("Error trying to add build item " + buildItem + " to project: " + exception.ToString());
                        }

                    }
                }

                #endregion
                try
                {
                    mBuildItemDictionaries.Add(itemInclude, buildItem);


                }
                catch
                {
                    int m = 3;

                }
                string name = FileManager.RemovePath(FileManager.RemoveExtension(relativeFileName));

                buildItem.SetMetadataValue("Name", name);

                if (relativityType == SyncedProjectRelativeType.Linked)
                {
                    string linkValue;
                    string path = null;

                    if (MasterProjectBase != null)
                    {
                        // OriginalProjectBaseIfSynced is the master project, but not sure why we check that if we already have
                        // the MasterProjectBase. It was causing a NullReferenceException so I put an extra check.
                        if (MasterProjectBase.OriginalProjectBaseIfSynced != null)
                        {
                            path = MasterProjectBase.OriginalProjectBaseIfSynced.ContentProject.FullContentPath;
                        }
                        else
                        {
                            path = MasterProjectBase.ContentProject.FullContentPath;
                        }
                    }
                    // This will be null if we're creating a linked content file without a source project - which is the case for MonoGame projects
                    // linking audio files:
                    else if (OriginalProjectBaseIfSynced != null)
                    {
                        path = OriginalProjectBaseIfSynced.ContentProject.FullContentPath;
                    }

                    if (path != null)
                    {
                        linkValue = ContentDirectory + MakeRelativeForProject(absoluteFile, path);
                        linkValue = FileManager.RemoveDotDotSlash(linkValue);
                        linkValue = ProcessInclude(linkValue);



                        buildItem.SetMetadataValue("Link", linkValue);

                        LinkedDictionary.Add(linkValue, buildItem);

                    }
                }

                if(reEvaluateAfterAdd)
                {
                    ReevaluateItems();
                }

                return buildItem;
            }

        }

        public void ReevaluateItems()
        {
            try
            {
                mProject.ReevaluateIfNecessary();
            }
            catch
            {
                // this can be readonly so wait and try again
                System.Threading.Thread.Sleep(1000);
                mProject.ReevaluateIfNecessary();

            }
        }

        public void AddProjectReference(string projectPath)
        {
            var tempProj = new Project(projectPath, null, null, new ProjectCollection());

            var csprojFolder = this.FullFileName.GetDirectoryContainingThis();
            var newProjectPathRelative = new FilePath(projectPath).RelativeTo(csprojFolder);

            var projectValue = $"{tempProj.Properties.Where(item => item.Name == "ProjectGuid").Select(item => item.EvaluatedValue).FirstOrDefault()}";

            var metadata = new Dictionary<string, string>
            {
                {
                    "Name", tempProj.Properties.Where(item => item.Name == "AssemblyName").Select(item => item.EvaluatedValue).FirstOrDefault()
                }
            };

            if (!string.IsNullOrEmpty(projectValue))
            {
                metadata["Project"] = $"{tempProj.Properties.Where(item => item.Name == "ProjectGuid").Select(item => item.EvaluatedValue).FirstOrDefault()}";
            }

            Project.AddItem(
                "ProjectReference",
                newProjectPathRelative,
                metadata);
        }

        public virtual ProjectItem AddCodeBuildItem(string fileName)
        {
            return AddCodeBuildItem(fileName, false, "");
        }

        struct ProjectItemWithFile
        {
            public ProjectItem ProjectItem;
            public string FileName;
        }

        protected virtual void AddCodeBuildItems(ProjectBase sourceProjectBase)
        {
            List<ProjectItemWithFile> projectItemsWithFileNames = new List<ProjectItemWithFile>();

            var sourceCodeFiles = ((VisualStudioProject)sourceProjectBase).EvaluatedItems
                .Where(item => item.UnevaluatedInclude.EndsWith(".cs") && !ShouldIgnoreFile(item.UnevaluatedInclude) && IsSyncedCodeFile(item.UnevaluatedInclude))
                .ToList();

            foreach (var bi in sourceCodeFiles)
            {
                string fileName;

                if (SaveAsAbsoluteSyncedProject)
                {
                    fileName = sourceProjectBase.FullFileName.GetDirectoryContainingThis().FullPath + bi.UnevaluatedInclude;
                }
                else if (SaveAsRelativeSyncedProject)
                {
                    fileName = MakeRelativeForProject(
                        sourceProjectBase.FullFileName.GetDirectoryContainingThis().FullPath,
                        FullFileName.GetDirectoryContainingThis().FullPath) + bi.UnevaluatedInclude;
                }
                else
                {
                    fileName = bi.UnevaluatedInclude;
                }


                if (!IsFilePartOfProject(fileName, BuildItemMembershipType.CompileOrContentPipeline) &&
                    !IsFilePartOfProject(bi.UnevaluatedInclude, BuildItemMembershipType.CompileOrContentPipeline))
                {
                    projectItemsWithFileNames.Add(new ProjectItemWithFile { FileName = fileName, ProjectItem = bi });
                }
            }

            foreach(var item in projectItemsWithFileNames)
            {
                if (SaveAsAbsoluteSyncedProject || SaveAsRelativeSyncedProject)
                {
                    AddCodeBuildItem(item.FileName, true, item.ProjectItem.UnevaluatedInclude, reevaluateProjectAfterAdd:false);
                }
                else
                {
                    AddCodeBuildItem(item.ProjectItem.UnevaluatedInclude);
                }
            }

            Project.ReevaluateIfNecessary();
        }

        /// <summary>
        /// Whether the unevaluated include should be synced from a source project to a linked project.
        /// If true, the file is linked. If false, the file is not linked. 
        /// </summary>
        /// <param name="unevaluatedInclude"></param>
        /// <returns></returns>
        private bool IsSyncedCodeFile(string unevaluatedInclude)
        {
            if(unevaluatedInclude == "Program.cs")
            {
                return false;
            }

            return true;
        }

        public void AddNugetPackage(string packageName, string versionNumber)
        {
            lock (this)
            {
                ProjectItem projectItem = this.Project.AddItem("PackageReference", packageName).First();
                projectItem.SetMetadataValue("Version", versionNumber);
                mBuildItemDictionaries.Add(packageName, projectItem);
                Project.ReevaluateIfNecessary();

                // No need to update Link, that's not used here...
            }
        }

        protected ProjectItem AddCodeBuildItem(string fileName, bool isSyncedProject, string nameRelativeToThisProject, bool reevaluateProjectAfterAdd = true)
        {
            lock (this)
            {
                if (!FileManager.IsRelative(fileName))
                {
                    fileName = MakeRelativeForProject(fileName, this.Directory);
                }

                string fleNameFixedSlashes = fileName.Replace('/', '\\');



                if (mBuildItemDictionaries.ContainsKey(fleNameFixedSlashes))
                {
                    return mBuildItemDictionaries[fleNameFixedSlashes];
                }


                if (!FileManager.IsRelative(fileName) && !isSyncedProject)
                {
                    fileName = MakeRelativeForProject(fileName,
                                                        FileManager.GetDirectory(this.FullFileName.FullPath));
                }

                fileName = fileName.Replace('/', '\\');
                ProjectItem item;
                item = this.Project.AddItem("Compile", fileName).First();
                if(reevaluateProjectAfterAdd)
                {
                    Project.ReevaluateIfNecessary();
                }
                item.UnevaluatedInclude = fileName;
                if (isSyncedProject)
                {
                    item.SetMetadataValue("Link", nameRelativeToThisProject);

                    LinkedDictionary.Add(nameRelativeToThisProject, item);


                    if (nameRelativeToThisProject.Contains("Generated"))
                    {
                        var parent = FileManager.RemovePath(fileName).Replace(".Generated", "");
                        MakeBuildItemNested(item, parent);
                    }
                }


                mBuildItemDictionaries.Add(fleNameFixedSlashes, item);

                return item;
            }
        }

        #endregion

        public bool IsCodeItem(ProjectItem buildItem)
        {
            if (buildItem.ItemType == "Compile")
            {
                return true;
            }
            else
            {
                return false;
            }

        }

        public override bool IsFilePartOfProject(string fileToUpdate, BuildItemMembershipType membershipType)
        {
            return IsFilePartOfProject(fileToUpdate, membershipType, true);
        }

        public override bool IsFilePartOfProject(string fileToUpdate, BuildItemMembershipType membershipType, bool relativeItem)
        {
            ProjectItem buildItem;
            if (relativeItem)
            {
                buildItem = GetItem(fileToUpdate);
            }
            else
            {
                buildItem = GetItem(fileToUpdate, false);
            }

            if (buildItem == null)
            {
                if (membershipType == BuildItemMembershipType.Content)
                {
                    buildItem = GetItem("Content\\" + fileToUpdate);
                    if (buildItem != null && buildItem.ItemType == "Content")
                    {
                        return true;
                    }
                }

                if (buildItem == null)
                {
                    return false;
                }
            }
            else
            {
                if (membershipType == BuildItemMembershipType.CompileOrContentPipeline)
                {
                    if (!AllowContentCompile || buildItem.ItemType == "Compile" || buildItem.ItemType == "Content")
                    {
                        return true;
                    }
                }
                else if (membershipType == BuildItemMembershipType.Content)
                {
                    if (!AllowContentCompile || buildItem.ItemType == "Compile" || buildItem.ItemType == "Content")
                    {
                        return true;
                    }
                    else if (relativeItem == false)
                    {
                        return true;
                    }
                }
                else if (membershipType == BuildItemMembershipType.CopyIfNewer)
                {
                    bool compile = FileManager.GetExtension(fileToUpdate) == "x";
                    if (compile)
                    {
                        if (!AllowContentCompile || buildItem.ItemType == "Compile")
                        {
                            return true;
                        }
                    }
                    else
                    {
                        if (!NeedCopyToOutput || buildItem.HasMetadata("CopyToOutputDirectory"))
                        {
                            return true;
                        }
                    }
                }
                else if (membershipType == BuildItemMembershipType.Any)
                {
                    return true;
                }
                else if (membershipType.ToString() == buildItem.ItemType)
                {
                    return true;
                }

            }

            return false;

            /*

            // Even though there's some code duplication, let's do the if statement outside of the loop to speed things up
            if (membershipType == BuildItemMembershipType.CompileOrContentPipeline)
            {
                int count = mProject.EvaluatedItems.Count;
                for (int i = 0; i < count ; i++)
                {
                    BuildItem buildItem = mProject.EvaluatedItems[i];

                    if (buildItem.Include.ToLower().Replace("/", "\\") == fileToUpdate)
                    {
                        if (buildItem.Name == "Compile" || buildItem.Name == "Content")
                        {
                            return true;
                        }
                    }
                }
            }
            else if (membershipType == BuildItemMembershipType.CopyIfNewer)
            {
                bool compile = FileManager.GetExtension(fileToUpdate) == "x";

                int count = mProject.EvaluatedItems.Count;
                if (compile)
                {
                    for (int i = 0; i < count; i++)
                    {
                        BuildItem buildItem = mProject.EvaluatedItems[i];

                        if (buildItem.Include.ToLower().Replace("/", "\\") == fileToUpdate)
                        {
                            if (buildItem.Name == "Compile")
                            {
                                return true;
                            }
                        }
                    }
                }
                else
                {
                    for (int i = 0; i < count; i++)
                    {
                        BuildItem buildItem = mProject.EvaluatedItems[i];

                        if (buildItem.Include.ToLower().Replace("/", "\\") == fileToUpdate)
                        {
                            if (buildItem.HasMetadata("CopyToOutputDirectory"))
                            {
                                return true;
                            }
                        }
                    }
                }

            }
            return false;
             */
        }

        public override bool IsFrbSourceLinked()
        {
            // Use EvaluatedItems (a cloned snapshot), not mProject.AllEvaluatedItems directly - the
            // latter can be mutated by a concurrent reevaluation on another thread (e.g. TaskManager's
            // background codegen) while this enumerates it, throwing "Collection was modified".
            foreach(var item in EvaluatedItems)
            {
                if(item.ItemType == "ProjectReference")
                {
                    var filename = Path.GetFileName(item.EvaluatedInclude);
                    if(filename == "FlatRedBallDesktopGLNet6.csproj")
                    {
                        return true;
                    }
                }

            }
            return false;
        }

        // nope! This reads the .csproj for the file version # which is old, it doesn't get updated by the build. We'd have to load the .dll to see
        // the version and this could be slow, so removing this...
        //public override Version GetFrbDllVersion()
        //{
        //    var evaluated = mProject.AllEvaluatedItems.FirstOrDefault(item => item.EvaluatedInclude.Contains("FlatRedBallDesktopGL,"));
        //    Version version = new Version(1,0);
        //    if(evaluated != null)
        //    {
        //        var includeSplit = evaluated.EvaluatedInclude.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(item => item.Trim()).ToArray();

        //        var versionAsString = includeSplit.FirstOrDefault(item => item.StartsWith("Version="))?.Substring("Version=".Length);

        //        if(!string.IsNullOrWhiteSpace(versionAsString))
        //        {
        //            version = new Version(versionAsString);
        //        }
        //    }

        //    return version;
        //}

        public override void Load(string fileName)
        {
            bool wasChanged = BuildItemDictionaries(resolveDuplicates: true);

            FindRootNamespace();


            ExecutableName = mProject.GetProperty("AssemblyName")?.EvaluatedValue ??
                FileManager.RemoveExtension(FileManager.RemovePath(fileName));


            if (wasChanged && IsMaintainedByGlue)
            {
                mProject.Save(mProject.ProjectFileLocation.File);
                FileWatchManager.IgnoreChangesWhileUnchanged(FullFileName);
                lastSyncedText = TryReadAllText(mProject.FullPath);
            }

            LoadContentProject();

            FindSyntaxVersion();
        }

        /// <summary>
        /// Rebuilds the item lookups from the evaluated project. With <paramref name="resolveDuplicates"/>, a duplicate
        /// entry asks the user how to resolve it; without, the first entry found wins.
        /// </summary>
        /// <returns>Whether resolving duplicates changed the project.</returns>
        bool BuildItemDictionaries(bool resolveDuplicates)
        {
            mBuildItemDictionaries.Clear();
            LinkedDictionary.Clear();

            bool wasChanged = false;

            for (int i = mProject.AllEvaluatedItems.Count - 1; i > -1; i--)
            {
                ProjectItem buildItem = mProject.AllEvaluatedItems.ElementAt(i);

                string evaluatedInclude = buildItem.EvaluatedInclude;

                if (buildItem.IsImported)
                {
                    //Do Nothing

                    // 04-12-2012
                    // Some computers add a duplicate mscorlib when loading the core Project. Glue would catch this and remove it, 
                    // but for some reason this would remove all instances...causing problems when loading the project. We aren't 
                    // sure why, but if we check for the isIncluded flag it seems to fix it, and isIncluded doesn't seem to be true 
                    // on things added by Glue - and that's ultimately what we want to check duplicates on.
                }
                else if (mBuildItemDictionaries.ContainsKey(evaluatedInclude))
                {
                    // do the two have the same 
                    var areSameItemType = buildItem.ItemType == mBuildItemDictionaries[evaluatedInclude].ItemType;

                    if(areSameItemType && resolveDuplicates)
                    {
                        ResolveDuplicateProjectEntry(buildItem);
                        wasChanged = true;
                    }
                    // else no worries, don't touch it...

                }
                else
                {
                    mBuildItemDictionaries[buildItem.UnevaluatedInclude] = buildItem;

                    var linkMetadata = buildItem.Metadata.FirstOrDefault(metadata => String.Equals(metadata.ItemType, "Link", StringComparison.OrdinalIgnoreCase));
                    if(linkMetadata != null)
                    {
                        var foundLink = linkMetadata?.EvaluatedValue;
                        LinkedDictionary.Add(foundLink, buildItem);
                    }

                }
            }

            return wasChanged;
        }

        protected virtual void FindSyntaxVersion()
        {
            // derived are responsible for this
        }

        public override void Unload()
        {
            Project.ProjectCollection.UnloadProject(Project);


            if (this.ContentProject != this && this.ContentProject != null && this.ContentProject is VisualStudioProject)
            {
                var contentAsVsProject = this.ContentProject as VisualStudioProject;

                var contentProjectBase = contentAsVsProject.Project;

                contentProjectBase.ProjectCollection.UnloadProject(contentProjectBase);

            }
        }

        internal void ResolveDuplicateProjectEntry(ProjectItem buildItem)
        {
            var resolution = DuplicateProjectEntryDialog.Show(buildItem.UnevaluatedInclude);

            switch (resolution)
            {
                case DuplicateProjectEntryResolution.RemoveDuplicate:
                    mProject.RemoveItem(buildItem);
                    mProject.ReevaluateIfNecessary();
                    break;
                case DuplicateProjectEntryResolution.RemoveDuplicateAndShowList:
                    StringBuilder stringBuilder = new StringBuilder();
                    foreach (var item in mProject.AllEvaluatedItems)
                    {
                        stringBuilder.AppendLine(item.ItemType + " " + item.UnevaluatedInclude);
                    }
                    string whereToSave = FileManager.UserApplicationDataForThisApplication + "ProjectFileOutput.txt";
                    FileManager.SaveText(stringBuilder.ToString(), whereToSave);
                    Process.Start(new ProcessStartInfo(whereToSave) { UseShellExecute = true });

                    mProject.RemoveItem(buildItem);
                    mProject.ReevaluateIfNecessary();
                    break;
                case DuplicateProjectEntryResolution.CancelLoad:
                    throw new Exception("Duplicate entries found: " + buildItem.ItemType + " " + buildItem.UnevaluatedInclude);
            }
        }

        public ProjectItem GetItem(string itemName)
        {
            return GetItem(itemName, true);
        }

        public ProjectItem GetItem(FilePath filepath)
        {
            return GetItem(filepath.FullPath, true);
        }

        public ProjectItem GetItem(string itemName, bool standardizeItemName)
        {
            if (standardizeItemName)
            {
                itemName = StandardizeItemName(itemName);
            }
            else
            {
                itemName = itemName.Replace("/", "\\");
            }

            if(mBuildItemDictionaries.ContainsKey(itemName))
            {
                return mBuildItemDictionaries[itemName];
            }
            else if(LinkedDictionary.ContainsKey(itemName))
            {
                return LinkedDictionary[itemName];
            }
            else
            {
                //List<ProjectItem> values;
                //lock (this)
                //{
                //    values = mBuildItemDictionaries.Values.ToList();
                //}

                //foreach (var item in values)
                //{
                //    // This may be a link
                //    var foundLink = item.Metadata.FirstOrDefault(metadata => String.Equals(metadata.ItemType, "Link", StringComparison.OrdinalIgnoreCase))?.EvaluatedValue;

                //    if (!string.IsNullOrEmpty(foundLink) && foundLink.Equals(itemName, System.StringComparison.InvariantCultureIgnoreCase))
                //    {
                //        return item;
                //    }
                //}
                return null;// mBuildItemDictionaries[itemName];
            }
        }

        /// <summary>
        /// The Link a linked item gets when its Include changes from <paramref name="oldInclude"/> to
        /// <paramref name="newInclude"/>: the path segments that changed are swapped at the end of the Link.
        /// Null when the Link does not end with the changed segments, so there is nothing safe to rewrite.
        /// </summary>
        static string? GetRenamedLink(string oldInclude, string newInclude, string oldLink)
        {
            var oldSegments = oldInclude.Replace('/', '\\').Split('\\');
            var newSegments = newInclude.Replace('/', '\\').Split('\\');
            var linkSegments = oldLink.Replace('/', '\\').Split('\\');

            var sharedCount = 0;
            while (sharedCount < oldSegments.Length - 1 && sharedCount < newSegments.Length - 1 &&
                string.Equals(oldSegments[sharedCount], newSegments[sharedCount], StringComparison.OrdinalIgnoreCase))
            {
                sharedCount++;
            }

            var oldTail = oldSegments[sharedCount..];
            if (oldTail.Length > linkSegments.Length)
            {
                return null;
            }

            var linkHead = linkSegments[..^oldTail.Length];
            var linkTail = linkSegments[^oldTail.Length..];
            if (!linkTail.SequenceEqual(oldTail, StringComparer.OrdinalIgnoreCase))
            {
                return null;
            }

            return string.Join('\\', linkHead.Concat(newSegments[sharedCount..]));
        }

        public void RenameItem(string oldName, string newName)
        {
            string unmodifiedNewName = newName;

            oldName = StandardizeItemName(oldName);
            newName = StandardizeItemName(newName);

            ProjectItem item = GetItem(oldName);

            // August 11, 2024
            // There seems to be 
            // some kind of race condition
            // that can cause this to be null
            // Vic hansn't been able to reproduce
            // it with breakpoints, but it does happen
            // when running normally. Fortunately FRB should
            // pick up that the factory is missing on project
            // reload and clean that up so let's just suppress 
            // the error:
            /////////////////////////////////Early Out///////////////////////////////
            if(item == null)
            {
                return;
            }
            /////////////////////////////End Early Out///////////////////////////////


            mBuildItemDictionaries.Remove(oldName);

            var oldInclude = item.UnevaluatedInclude;
            item.UnevaluatedInclude = unmodifiedNewName.Replace("/", "\\");

            // This could already exist (like in duplicate entries), so use the assignment rather than add:
            //mBuildItemDictionaries.Add(newName, item);
            mBuildItemDictionaries[newName] = item;

            // A synced project links the main project's files, and the Link decides where the file shows in
            // the project and, for content, where it is copied on build. It has to follow the rename.
            var oldLink = item.GetLink();
            var newLink = oldLink == null ? null : GetRenamedLink(oldInclude, item.UnevaluatedInclude, oldLink);
            if (newLink != null)
            {
                item.SetLink(newLink);
                LinkedDictionary.Remove(oldLink);
                LinkedDictionary[newLink] = item;
            }

            if (newName.EndsWith(".Generated.cs", StringComparison.OrdinalIgnoreCase))
            {
                string parentFileName = FileManager.RemovePath(newName)
                    .Replace(".Generated.cs", ".cs", StringComparison.OrdinalIgnoreCase);

                // Unlike MakeBuildItemNested (which only sets DependentUpon if it's missing - the
                // add-a-new-item case), a rename must always overwrite the existing value so it
                // tracks the renamed parent .cs file (#1771).
                item.SetMetadataValue("DependentUpon", parentFileName);
            }

        }

        public FilePath GetOutputDirectory()
        {
            var outputPathProperty = Project.Properties
                            .ToArray()
                            .FirstOrDefault(item => item.Name == "OutputPath");

            var thisDirectory = FullFileName.GetDirectoryContainingThis();

            if (outputPathProperty != null)
            {
                var debugPath = outputPathProperty.EvaluatedValue.Replace('\\', '/');

                return thisDirectory + debugPath;
            }
            else
            {
                // default?
                return thisDirectory + "bin/Debug/";
            }
        }

        public override void UpdateContentFile(string sourceFileName)
        {
            string relativeFileName = MakeRelativeForProject(sourceFileName, this.Directory);
            if (!IsFilePartOfProject(relativeFileName, BuildItemMembershipType.Content))
            {
                AddContentBuildItem(sourceFileName);
            }

            else
            {
                HashSet<FilePath> listOfReferencedFiles;

                if (FileHelper.DoesFileReferenceContent(sourceFileName))
                {
                    listOfReferencedFiles = FileReferenceManager.Self.GetFilesReferencedBy(sourceFileName);
                }
                else
                {
                    listOfReferencedFiles = new HashSet<FilePath>();
                }



                string relativeDirectory = relativeFileName.Substring(0, relativeFileName.LastIndexOf("\\") + 1);
                if (relativeDirectory == "")
                {
                    relativeDirectory = relativeFileName.Substring(0, relativeFileName.LastIndexOf("/") + 1);
                }

                string sourceDirectory = FileManager.GetDirectory(sourceFileName);
                string relativeFile;

                relativeFile = MakeRelativeForProject(sourceFileName, sourceDirectory);
                CopyFileToProjectRelativeLocation(sourceFileName, relativeDirectory + relativeFile);

                foreach (var file in listOfReferencedFiles)
                {
                    UpdateContentFile(file.FullPath);
                }
            }
        }

        public void MakeBuildItemNested(ProjectItem item, string parent)
        {
            string fullPathParent = item.EvaluatedInclude;

            // this first index should usually work, but leaving the else in just in case it doesn't.
            if (fullPathParent.Contains("\\"))
            {
                int lastIndex = fullPathParent.LastIndexOf("\\");
                fullPathParent = fullPathParent.Substring(0, lastIndex + 1);
            }
            else
            {
                fullPathParent = FileManager.GetDirectory(fullPathParent);
            }
            if (IsFilePartOfProject(fullPathParent + parent, BuildItemMembershipType.CompileOrContentPipeline))
            {

                if (!item.Metadata.Any(metadata => metadata.ItemType == "DependentUpon"))
                {
                    item.SetMetadataValue("DependentUpon", parent);
                }
            }
        }

        public override void Save(string fileName)
        {
            if (Managers.ProjectWriteHold.IsHeld)
            {
                return;
            }
            if (!IsMaintainedByGlue)
            {
                // An FRB2 project owns its own .csproj. Items other code added still live in the
                // in-memory MSBuild project (so IsFilePartOfProject keeps answering sensibly for the
                // rest of the session) - they just never reach disk.
                return;
            }

            // this used to save a backup, but doing so
            // changes the mProject's file name. Since the
            // mProject is used to get this project's file name,
            // which is in turn used by Glue to determine the Glue
            // folder, saving a backup temporarily sets the file (and 
            // folder) to the temporary location. I'm going to remove the
            // backup saving because Glue doesn't handle it well anyway, and
            // it's causing a problem with Camera setup.
            // Update Feb 26, 2017
            // It seems like calling 
            // Save on mProject will actually
            // only write to disk if it's modified...
            // either that or it does always write to disk
            // but the file watch manager doesn't pick up the
            // change, causing accumulated ignores. So instead
            // we're going to check if the file actually changed,
            // and only if it did will we raise the events and write
            // all text.

            bool shouldSave = false;

            // April 14, 2017:
            // I used to use a Unicode
            // StringWriter, but it saved
            // the projects with utf-16 encoding
            // (in the XML). Switching to a UTF8...
            //using (var stringWriter = new UnicodeStringWriter())
            using (var stringWriter = new Utf8StringWriter())
            {
                var oldText = System.IO.File.ReadAllText(fileName);
                string newText;

                lock (this)
                {
                    if (lastSyncedText != null && oldText != lastSyncedText)
                    {
                        MergeEditsMadeOnDisk(lastSyncedText, oldText);
                    }

                    mProject.ReevaluateIfNecessary();

                    mProject.Save(stringWriter);

                    newText = stringWriter.ToString();
                    lastSyncedText = newText;
                }

                if (oldText != newText)
                {
                    RaiseSaving(FullFileName.FullPath);

                    System.IO.File.WriteAllText(FullFileName.FullPath, newText, stringWriter.Encoding);
                    // Skips only this write: a change made right after it still gets reloaded.
                    FileWatchManager.IgnoreChangesWhileUnchanged(FullFileName);
                }
            }
        }

        /// <summary>
        /// The text the project was evaluated from. That is the file on disk unless the file changed after the
        /// evaluation (Glue evaluates early, on a background thread), in which case it is the evaluated XML, so the
        /// change still counts as made on disk.
        /// </summary>
        static string EvaluatedText(Project project)
        {
            var diskText = TryReadAllText(project.FullPath);
            if (diskText == null)
            {
                return null;
            }

            try
            {
                using var collection = new ProjectCollection();
                var diskRoot = Microsoft.Build.Construction.ProjectRootElement.Create(
                    System.Xml.XmlReader.Create(new StringReader(diskText)), collection);
                return diskRoot.RawXml == project.Xml.RawXml ? diskText : project.Xml.RawXml;
            }
            catch (Exception exception) when (exception is System.Xml.XmlException or Microsoft.Build.Exceptions.InvalidProjectFileException)
            {
                // Caught mid-write by another tool: what is on disk is not what was evaluated.
                return project.Xml.RawXml;
            }
        }

        static string TryReadAllText(string fileName) =>
            !string.IsNullOrEmpty(fileName) && System.IO.File.Exists(fileName) ? System.IO.File.ReadAllText(fileName) : null;

        /// <summary>
        /// Takes the .csproj as it now is on disk and replays onto it the item changes Glue made in memory since
        /// <paramref name="baseText"/> (the text Glue last read or wrote): items Glue added, items Glue removed, and
        /// items whose metadata Glue changed. Everything else on disk is kept as is. Glue changes .csproj files only
        /// through items, so this loses none of its changes; where both sides changed the same item, Glue's version wins.
        /// </summary>
        void MergeEditsMadeOnDisk(string baseText, string diskText)
        {
            var baseItems = ReadItemsByKey(baseText);
            // Copied out because the reload below replaces the elements Glue's project holds.
            var glueItems = mProject.Xml.Items.Select(ItemSnapshot.From).ToLookup(item => item.Key, StringComparer.OrdinalIgnoreCase);

            var addedByGlue = glueItems.Where(group => !baseItems.Contains(group.Key)).Select(group => group.First()).ToList();
            var removedByGlue = baseItems.Where(group => !glueItems.Contains(group.Key)).Select(group => group.Key).ToList();
            var changedByGlue = glueItems
                .Where(group => baseItems.Contains(group.Key) &&
                    !group.First().Metadata.SequenceEqual(baseItems[group.Key].First().Metadata))
                .Select(group => group.First())
                .ToList();

            mProject.Xml.ReloadFrom(System.Xml.XmlReader.Create(new StringReader(diskText)), throwIfUnsavedChanges: false);

            var diskItems = mProject.Xml.Items.ToLookup(item => ItemSnapshot.From(item).Key, StringComparer.OrdinalIgnoreCase);

            foreach (var key in removedByGlue)
            {
                foreach (var element in diskItems[key])
                {
                    element.Parent.RemoveChild(element);
                }
            }

            foreach (var glueItem in changedByGlue)
            {
                foreach (var element in diskItems[glueItem.Key])
                {
                    foreach (var metadata in element.Metadata.ToList())
                    {
                        element.RemoveChild(metadata);
                    }
                    glueItem.CopyMetadataTo(element);
                }
            }

            foreach (var glueItem in addedByGlue)
            {
                if (!diskItems.Contains(glueItem.Key))
                {
                    var group = mProject.Xml.ItemGroups.FirstOrDefault(itemGroup => itemGroup.Condition == glueItem.GroupCondition)
                        ?? AddItemGroup(glueItem.GroupCondition);
                    var element = group.AddItem(glueItem.ItemType, glueItem.Include);
                    element.Condition = glueItem.Condition;
                    glueItem.CopyMetadataTo(element);
                }
            }

            mProject.ReevaluateIfNecessary();
            BuildItemDictionaries(resolveDuplicates: false);
        }

        Microsoft.Build.Construction.ProjectItemGroupElement AddItemGroup(string condition)
        {
            var group = mProject.Xml.AddItemGroup();
            group.Condition = condition;
            return group;
        }

        static ILookup<string, ItemSnapshot> ReadItemsByKey(string projectText)
        {
            using var collection = new ProjectCollection();
            var root = Microsoft.Build.Construction.ProjectRootElement.Create(
                System.Xml.XmlReader.Create(new StringReader(projectText)), collection);
            return root.Items.Select(ItemSnapshot.From).ToLookup(item => item.Key, StringComparer.OrdinalIgnoreCase);
        }

        record MetadataSnapshot(string Name, string Value, string Condition, bool ExpressedAsAttribute);

        record ItemSnapshot(string ItemType, string Include, string Condition, string GroupCondition, IReadOnlyList<MetadataSnapshot> Metadata)
        {
            public string Key => $"{ItemType}|{Include}|{Condition}|{GroupCondition}";

            public static ItemSnapshot From(Microsoft.Build.Construction.ProjectItemElement item) => new(
                item.ItemType, item.Include, item.Condition, item.Parent?.Condition ?? "",
                item.Metadata.Select(metadata => new MetadataSnapshot(metadata.Name, metadata.Value, metadata.Condition, metadata.ExpressedAsAttribute)).ToList());

            public void CopyMetadataTo(Microsoft.Build.Construction.ProjectItemElement element)
            {
                foreach (var metadata in Metadata)
                {
                    element.AddMetadata(metadata.Name, metadata.Value, metadata.ExpressedAsAttribute).Condition = metadata.Condition;
                }
            }
        }

        public override string ToString()
        {
            return mName;
        }

        protected virtual bool NeedToSaveContentProject { get { return true; } }

        public override void SyncTo(ProjectBase projectBase, bool performTranslation)
        {
            Load(FullFileName.FullPath);

            AddCodeBuildItems(projectBase);

            RemoveMissingLinkedFiles(projectBase.Directory);

            Plugins.EmbeddedPlugins.SyncedProjects.SyncedProjectLogic.Self.SyncContentFromTo(
                (VisualStudioProject)projectBase, this);

            // The Load above drops any unsaved removal, such as excluding a file from this project, and the sync
            // only adds, so removing excluded files belongs here.
            Plugins.EmbeddedPlugins.ProjectExclusionPlugin.ProjectMembershipManager.Self.RemoveAllExcludedFiles(
                this, GlueState.Self.CurrentGlueProject);

            if (NeedToSaveContentProject)
            {
                ContentProject.Save(ContentProject.FullFileName.FullPath);
            }

            Save(FullFileName.FullPath);
        }


        public bool HasPackage(string packageName)
        {
            return GetNugetPackageReference(packageName) != null;
        }

        public string GetNugetPackageVersion(string packageName)
        {
            HasPackage(packageName, out var existingVersionNumber);

            return existingVersionNumber;
        }

        public bool HasPackage(string packageName, out string existingVersionNumber)
        {
            if (mBuildItemDictionaries.TryGetValue(packageName, out var buildItem))
            {
                if (buildItem.ItemType == "PackageReference" && buildItem.HasMetadata("Version"))
                {
                    existingVersionNumber = buildItem.Metadata.Where(item => item.Name == "Version").Select(item => item.EvaluatedValue).FirstOrDefault();
                    return true;
                }
            }

            existingVersionNumber = null;
            return false;
        }

        public void RemoveNugetPackage(string packageName)
        {
            lock (this)
            {
                var item = GetNugetPackageReference(packageName);
                if (item != null)
                {
                    RemoveItem(item);
                }
            }
        }

        /// <summary>
        /// Determines if the the project has a project reference with the specified csproj name.  Project reference
        /// nodes have an `Include` value that contains a relative path to the csproj.  The search will do a
        /// string contains to find a `ProjectReference` node that contains the csproj name, regardless of the pathing
        /// in the node.
        /// </summary>
        public bool HasProjectReference(string csprojName)
        {
            if (string.IsNullOrWhiteSpace(csprojName))
            {
                return false;
            }

            if (!csprojName.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                csprojName += ".csproj";
            }

            // EvaluatedItems (a cloned snapshot), not mProject.AllEvaluatedItems directly - see
            // IsFrbSourceLinked for why.
            return EvaluatedItems
                .Where(x => x.ItemType == "ProjectReference")
                .Where(x => x.EvaluatedInclude.Contains(csprojName, StringComparison.OrdinalIgnoreCase))
                .Any();
        }


        public bool RemoveItem(ProjectItem buildItem)
        {
            string itemName = buildItem.EvaluatedInclude.Replace("/", "\\");
            if(mBuildItemDictionaries.ContainsKey(itemName) == false)
            {
                return false;
            }
            RemoveItem(itemName, buildItem);
            return true;
        }

        public bool RemoveItems(IEnumerable<ProjectItem> buildItems)
        {
            bool anyRemoved = false;
            foreach(var item in buildItems)
            {
                string itemName = item.EvaluatedInclude.Replace("/", "\\");

                if (mBuildItemDictionaries.ContainsKey(itemName) == false)
                {
                    continue;
                }

                RemoveItem(itemName, item, reevaluateProject:false);
                anyRemoved = true;
            }

            if(anyRemoved)
            {
                try
                {
                    Project.ReevaluateIfNecessary();
                }
                catch { }
            }

            return anyRemoved;
        }

        /// <summary>
        /// Removes every item whose include resolves to <paramref name="filePath"/> but only if that file does
        /// not exist on disk. Used by the "Remove reference" action on missing-file errors (GitHub issue #2347).
        /// Returns true if at least one item was removed. The caller is responsible for saving the project.
        /// </summary>
        public bool RemoveMissingFileReference(FilePath filePath)
        {
            if (filePath.Exists())
            {
                return false;
            }

            return RemoveItems(GetItemsReferencing(filePath));
        }

        /// <summary>
        /// Returns whether any non-imported item in this project's include resolves to <paramref name="filePath"/>.
        /// </summary>
        public bool IsFileReferenced(FilePath filePath) => GetItemsReferencing(filePath).Count > 0;

        /// <summary>
        /// Removes linked items whose file is under <paramref name="mainProjectDirectory"/> and no longer
        /// exists. Sync only adds links, so this is what drops a file the main project lost outside Glue.
        /// A missing linked file breaks the build anyway, so removing it cannot lose anything that worked.
        /// </summary>
        /// <returns>Whether anything was removed. The caller saves the project.</returns>
        public bool RemoveMissingLinkedFiles(FilePath mainProjectDirectory)
        {
            // The trailing slash keeps a sibling folder such as "MainWeb" from matching "Main".
            var mainRoot = mainProjectDirectory.Standardized.TrimEnd('/') + "/";

            var missing = EvaluatedItems
                .Where(item => !item.IsImported && item.GetLink() != null)
                .Where(item =>
                {
                    FilePath itemPath = this.Directory + item.EvaluatedInclude;
                    return itemPath.Standardized.StartsWith(mainRoot) && !itemPath.Exists();
                })
                .ToList();

            return RemoveItems(missing);
        }

        List<ProjectItem> GetItemsReferencing(FilePath filePath) =>
            EvaluatedItems
                .Where(item => !item.IsImported)
                .Where(item =>
                {
                    FilePath itemPath = this.Directory + item.EvaluatedInclude;
                    return itemPath == filePath;
                })
                .ToList();

        /// <summary>
        /// Removes &lt;Compile Include&gt; entries for Glue-generated files (".Generated.cs",
        /// ".Generated.Event.cs", factories, Gum Forms code) whose backing file no longer exists on disk and
        /// which no element in <paramref name="ownerElements"/> or path in
        /// <paramref name="additionalOwnedRelativePaths"/> currently owns - see GitHub issue #2103. Run at
        /// project load, after codegen has had a chance to (re)create any file a live element still owns,
        /// so "missing on disk" plus "unowned" together are a safe signal the entry is a leftover from a
        /// delete/rename that didn't clean up the csproj (a merge, a manual edit, an older Glue version).
        /// Never touches wildcard or conditional (platform-specific) entries, or hand-authored files - only
        /// Glue's own generated-file naming is a candidate. Also scoped to only the
        /// Screens/Entities/Factories/Forms folders those generated files can ever live under - see GitHub
        /// issue #2170; the <paramref name="ownerElements"/> ownership model only understands Screen/Entity
        /// ownership, so a ".Generated.cs" some other generator wrote elsewhere (e.g.
        /// Performance/PoolList.Generated.cs) would always look orphaned to it.
        /// <paramref name="additionalOwnedRelativePaths"/> exists for ownership sources outside that model -
        /// currently just GumPlugin's Forms-generated paths, since Forms files are owned by Gum elements in
        /// the .gumx, not by any GlueElement (GitHub issue #2185). Returns the removed entries' Include
        /// values.
        /// </summary>
        public List<string> RemoveOrphanedGeneratedCompileItems(
            IEnumerable<GlueElement> ownerElements,
            IEnumerable<string> additionalOwnedRelativePaths = null)
        {
            var ownedRelativePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var element in ownerElements ?? Enumerable.Empty<GlueElement>())
            {
                foreach (var relativePath in DeletionPlanner.GetOwnedGeneratedRelativePaths(element))
                {
                    ownedRelativePaths.Add(relativePath.Replace('/', '\\'));
                }
            }

            foreach (var relativePath in additionalOwnedRelativePaths ?? Enumerable.Empty<string>())
            {
                ownedRelativePaths.Add(relativePath.Replace('/', '\\'));
            }

            var candidates = EvaluatedItems
                .Where(item => item.ItemType == "Compile")
                .Select(item => new CandidateCompileItem
                {
                    UnevaluatedInclude = item.UnevaluatedInclude,
                    IsWildcard = item.UnevaluatedInclude?.Contains("*") == true,
                    IsConditional = !string.IsNullOrEmpty(item.Xml?.Condition)
                        || !string.IsNullOrEmpty((item.Xml?.Parent as Microsoft.Build.Construction.ProjectItemGroupElement)?.Condition)
                });

            var orphanedIncludes = OrphanedGeneratedCompileItemFinder.FindOrphanedIncludes(
                candidates,
                include => File.Exists(this.Directory + include.Replace('\\', '/')),
                ownedRelativePaths);

            var itemsToRemove = orphanedIncludes
                .Select(include => GetItem(include))
                .Where(item => item != null)
                .ToList();

            RemoveItems(itemsToRemove);

            return orphanedIncludes;
        }

        public override bool RemoveItem(string itemName)
        {
            itemName = StandardizeItemName(itemName);


            itemName = itemName.Replace("/", "\\");
            bool removed = false;
            ProjectItem? itemToRemove = null;
            if (mBuildItemDictionaries.TryGetValue(itemName, out var buildItem))
            {
                itemToRemove = buildItem;
                removed = true;
            }

            if(itemToRemove != null)
            {
                RemoveItem(itemName, itemToRemove);
            }
            return removed;
        }

        private void RemoveItem(string itemName, ProjectItem item, bool reevaluateProject = true)
        {
            lock (this)
            {
                Project.RemoveItem(item);
                // Not sure why, but the project can be readonly, so let's try, and move on if it fails:

                mBuildItemDictionaries.Remove(itemName);

                if(item.Metadata.Any(metadata => metadata.ItemType == "Link"))
                {
                    var evaluated = item.Metadata.First(metadata => metadata.ItemType == "Link").EvaluatedValue;
                    if(LinkedDictionary.ContainsKey(evaluated))
                    {
                        LinkedDictionary.Remove(evaluated);
                    }
                }

                if(reevaluateProject)
                {
                    try
                    {
                        Project.ReevaluateIfNecessary();
                    }
                    catch { }
                }
            }
        }

        public void RenameInDictionary(string oldName, string newName, ProjectItem item)
        {
            mBuildItemDictionaries.Remove(oldName.Replace("/", "\\"));

            if (!mBuildItemDictionaries.ContainsKey(newName.Replace("/", "\\")))
            {
                mBuildItemDictionaries.Add(newName.Replace("/", "\\"), item);
            }
        }

        #region Private Methods

        private void FindRootNamespace()
        {
            mRootNamespace = base.RootNamespace;
            if (mProject != null)
            {
                foreach (var bp in mProject.Properties)
                {
                    if (bp.Name == "RootNamespace")
                    {
                        mRootNamespace = bp.EvaluatedValue;
                        break;
                    }
                }
            }
        }

        private ProjectItem GetNugetPackageReference(string packageName)
        {
            if (!mBuildItemDictionaries.TryGetValue(packageName, out var item))
            {
                return null;
            }

            if (item.ItemType == "PackageReference" && item.HasMetadata("Version"))
            {
                return item;
            }

            return null;
        }

        #endregion


        #endregion
    }

    #region Extensions

    public static class BuildItemExtensionMethods
    {
        public static string? GetLink(this ProjectItem buildItem)
        {
            return (string?)buildItem.Metadata.FirstOrDefault(item => item.Name == "Link")?.EvaluatedValue;
        }

        public static bool TrySetLink(this ProjectItem buildItem, string value)
        {
            var existingLink = buildItem.GetLink();
            if (existingLink != value)
            {
                buildItem.SetLink(value);
                return true;
            }
            return false;
        }

        public static void SetLink(this ProjectItem buildItem, string value)
        {
            buildItem.SetMetadataValue("Link", value);
        }
    }


    public sealed class UnicodeStringWriter : System.IO.StringWriter
    {
        public override Encoding Encoding => Encoding.Unicode;
    }

    public sealed class Utf8StringWriter : System.IO.StringWriter
    {
        public override Encoding Encoding => Encoding.UTF8;
    }

    #endregion
}
