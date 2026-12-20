using EditorObjects.Parsing;
using FlatRedBall.Glue.Managers;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using FlatRedBall.Graphics;
using FlatRedBall.IO;
using FlatRedBall.Utilities;
using Gum.DataTypes;
using Gum.Managers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FlatRedBall.Glue.VSHelpers.Projects;
using FlatRedBall.Glue.Plugins;
using Microsoft.Build.Evaluation;
using System.IO;
using FlatRedBall.Glue.Errors;
using FlatRedBall.Glue.IO;
using RenderingLibrary.Graphics;
using GeneralResponse = ToolsUtilities.GeneralResponse;
using static FlatRedBall.Glue.SaveClasses.GlueProjectSave;
using Gum.Wireframe;
using Gum.StateAnimation.SaveClasses;

namespace GumPlugin.Managers
{
    public class FileReferenceTracker : Singleton<FileReferenceTracker>
    {
        #region Enums

        enum ProjectOrDisk
        {
            Project,
            Disk
        }

        #endregion

        #region Fields/Properties

        public bool UseAtlases
        {
            get;
            set;

        }

        /// <summary>
        /// The .gumx read started during Glue's startup, which the first load takes if it is still current.
        /// </summary>
        public GumProjectPrefetch Prefetch { get; set; }

        #endregion

        public static bool CanTrackDependenciesOn(string fileName)
        {

            string extension = GumFileExtensions.Normalize(FileManager.GetExtension(fileName));
            var isOfGumExtension =
                extension == GumProjectSave.ComponentExtension ||
                extension == GumProjectSave.ProjectExtension ||
                extension == GumProjectSave.ScreenExtension ||
                extension == GumProjectSave.StandardExtension ||
                // We want to refresh code when this gets changed, so we have to return true for .ganx files:
                extension == "ganx"
                ;

            bool shouldTrackDependencies = false;

            if (isOfGumExtension && Gum.Managers.ObjectFinder.Self.GumProjectSave != null)
            {
                var gumProjectDirectory =
                    FileManager.GetDirectory(Gum.Managers.ObjectFinder.Self.GumProjectSave.FullFileName);

                shouldTrackDependencies = FileManager.IsRelativeTo(fileName, gumProjectDirectory);
            }

            return shouldTrackDependencies;
        }

        
        private void GetFilesReferencedBy(GumProjectSave gumProjectSave, TopLevelOrRecursive topLevelOrRecursive, List<string> listToFill, ProjectOrDisk projectOrDisk)
        {
            AppState.Self.GumProjectSave = gumProjectSave;

            if(!string.IsNullOrEmpty(gumProjectSave.LocalizationFile))
            {
                var localizationFile =
                    FileManager.GetDirectory(gumProjectSave.FullFileName) + gumProjectSave.LocalizationFile;
                listToFill.Add(localizationFile);
            }
            if(!string.IsNullOrEmpty(gumProjectSave.SinglePixelTextureFile))
            {
                var singlePixelFile =
                    FileManager.GetDirectory(gumProjectSave.FullFileName) + gumProjectSave.SinglePixelTextureFile;
                listToFill.Add(singlePixelFile);
            }

            foreach (var element in gumProjectSave.Screens)
            {
                AddElementFileFor(listToFill, element, projectOrDisk);
            }

            foreach (var element in gumProjectSave.Components)
            {
                AddElementFileFor(listToFill, element, projectOrDisk);
            }

            foreach (var element in gumProjectSave.StandardElements)
            {
                AddElementFileFor(listToFill, element, projectOrDisk);
            }

            // GumIdb loads every behavior the project lists, so the game needs the files as much as the elements.
            var gumFolder = FileManager.GetDirectory(gumProjectSave.FullFileName);
            foreach (var behaviorReference in gumProjectSave.BehaviorReferences)
            {
                listToFill.Add(FileManager.RemoveDotDotSlash(gumFolder + behaviorReference.GetRelativeFilePath(AppState.Self.IsJsonProject)));
            }

            StringFunctions.RemoveDuplicates(listToFill);
        }

        private void AddElementFileFor(List<string> listToFill, ElementSave element, ProjectOrDisk projectOrDisk)
        {
            var gumProject = AppState.Self.GumProjectSave;

            // This could be a link:
            // Even though it could be linked, we require files be copied over to the current location so they can be added to a .csproj and the project can be kept in-tact
            //var reference =
            //    gumProject.ScreenReferences.FirstOrDefault(item => item.Name == element.Name) ??
            //    gumProject.ComponentReferences.FirstOrDefault(item => item.Name == element.Name) ??
            //    gumProject.StandardElementReferences.FirstOrDefault(item => item.Name == element.Name);

            //if(reference?.Link != null)
            //{
            //    var fullFileName = new FilePath(FileManager.RelativeDirectory + reference.Link).FullPath;
            //    listToFill.Add(fullFileName);

            //}
            //else
            {
                string fullFileName = FileManager.RelativeDirectory + element.Subfolder + "\\" + element.Name +
                    "." + element.GetFileExtension(AppState.Self.IsJsonProject);

                fullFileName = FileManager.RemoveDotDotSlash(fullFileName);

                listToFill.Add(fullFileName);

            }
        }

        private void GetFilesReferencedBy(ElementSave element, List<string> listToFill, ProjectOrDisk projectOrDisk)
        {
            TopLevelOrRecursive topLevelOrRecursive = TopLevelOrRecursive.TopLevel;
            if (!string.IsNullOrEmpty(element.FileName) && projectOrDisk == ProjectOrDisk.Disk)
            {
                var fileWithoutExtension = FileManager.RemoveExtension(element.FileName);

                var potentialAnimationName = fileWithoutExtension +
                    ElementAnimationsSave.GetFileNameSuffix(AppState.Self.IsJsonProject);

                if(System.IO.File.Exists(potentialAnimationName))
                {
                    listToFill.Add(potentialAnimationName);
                }
            }

            // Use AllStates so that we get stuff referenced in categorized states too
            foreach (var state in element.AllStates)
            {

                state.ParentContainer = element;

                TryGetFontReferences(topLevelOrRecursive, listToFill, state, false);

                GetRegularVariableFileReferences(listToFill, state, element.Instances, projectOrDisk);

                foreach (var variableList in state.VariableLists)
                {
                    if (variableList.IsFile)
                    {
                        throw new NotImplementedException();
                    }
                }
            }

            foreach (var instance in element.Instances)
            {
                var type = instance.BaseType;

                // find the element.
                var referencedElement = AppState.Self.GetElementSave(type);



                if (referencedElement != null)
                {
                    AddElementFileFor(listToFill, referencedElement, projectOrDisk);

                    if (topLevelOrRecursive == TopLevelOrRecursive.Recursive)
                    {
                        GetFilesReferencedBy(referencedElement, listToFill, projectOrDisk);
                    }
                }
            }

            StringFunctions.RemoveDuplicates(listToFill);
        }

        private void GetRegularVariableFileReferences(List<string> listToFill, Gum.DataTypes.Variables.StateSave state, IList<InstanceSave> instances, ProjectOrDisk projectOrDisk)
        {
            var fileVariables = state.Variables
                .Where(item => item.IsFile &&  !string.IsNullOrEmpty(item.Value as string))
                .ToArray();

            foreach (var variable in fileVariables)
            {
                bool isGraphicFile = FileManager.IsGraphicFile(variable.Value as string);

                bool shouldConsider = !UseAtlases || !isGraphicFile || projectOrDisk == ProjectOrDisk.Disk;

                var instanceName = variable.SourceObject;

                if(shouldConsider && !string.IsNullOrEmpty(instanceName))
                {
                    // make sure this isn't a left-over variable reference 
                    var foundInstance = instances.FirstOrDefault(item => item.Name == instanceName);

                    shouldConsider = foundInstance != null;
                }

                if (shouldConsider)
                {

                    if (IsNineSliceSource(variable, state))
                    {
                        string variableValue = variable.Value as string;
                        var shouldUsePattern = NineSliceExtensions.GetIfShouldUsePattern(variableValue);

                        if (shouldUsePattern)
                        {
                            string extension = FileManager.GetExtension(variableValue);

                            string variableWithoutExtension = FileManager.RemoveExtension(variableValue);

                            string bareTexture = NineSliceExtensions.GetBareTextureForNineSliceTexture(
                                variableValue);

                            foreach (var side in NineSliceExtensions.PossibleNineSliceEndings)
                            {
                                listToFill.Add(FileManager.RelativeDirectory + bareTexture + side + "." + extension);
                            }
                        }
                        else
                        {
                            listToFill.Add(FileManager.RelativeDirectory + variableValue);
                        }
                    }
                    else
                    {
                        string absoluteFileName = FileManager.RelativeDirectory + variable.Value as string;
                        absoluteFileName = FileManager.RemoveDotDotSlash(absoluteFileName);

                        listToFill.Add(absoluteFileName);
                    }
                }
            }
        }

        private static bool IsNineSliceSource(Gum.DataTypes.Variables.VariableSave variable, Gum.DataTypes.Variables.StateSave state)
        {
            if (variable.GetRootName() == "SourceFile")
            {
                ElementSave rootElementSave = null;
                if (string.IsNullOrEmpty(variable.SourceObject))
                {
                    rootElementSave = ObjectFinder.Self.GetRootStandardElementSave(state.ParentContainer);
                }
                else
                {
                    string instanceName = variable.SourceObject;

                    var instance = state.ParentContainer.GetInstance(variable.SourceObject);
                    if(instance != null)
                    {
                        rootElementSave = ObjectFinder.Self.GetElementSave(instance.BaseType);
                    }
                }

                return rootElementSave is StandardElementSave && rootElementSave.Name == "NineSlice";
            }

            return false;

        }

        static HashSet<string> fontTags = new HashSet<string>(StringComparer.InvariantCultureIgnoreCase)
        {
            "font",
            "fontsize",
            "outlinethickness",
            "isitalic",
            "isbold",
            "usefontsmoothing",
        };

        private static void TryGetFontReferences(TopLevelOrRecursive topLevelOrRecursive, List<string> listToFill, Gum.DataTypes.Variables.StateSave state, bool includeReferenceInfo)
        {

            Gum.DataTypes.RecursiveVariableFinder rvf = new RecursiveVariableFinder(state);

            var element = state.ParentContainer;
            var isParentElementText = false;
            if(element is StandardElementSave && element.Name == "Text")
            {
                isParentElementText = true;
            }
            else
            {
                var baseStandardElement = ObjectFinder.Self.GetRootStandardElementSave(element);
                isParentElementText = baseStandardElement?.Name == "Text";
            }

            var fontVariables = state.Variables.Where(item =>
            {
                if(item.Value == null)
                {
                    return false;
                }
                var rootName = item.GetRootName();

                var toReturn = rootName == "Font" ||
                    rootName == "FontSize" ||
                    rootName == "OutlineThickness" ||
                    rootName == "IsItalic" ||
                    rootName == "IsBold" ||
                    rootName == "UseFontSmoothing";

                return toReturn;
            });

            foreach (var variable in fontVariables)
            {
                string prefix = null;

                // Just because this has a variable for Font or FontSize or whatever doesn't
                // necessarily mean that this is a text object - it could have been an instance
                // that at one time was a text object, but was later converted to a different type
                // which no longer uses fonts. 

                var isTextObject = false;


                if (variable.Name.Contains('.'))
                {
                    var instanceName = FileManager.RemoveExtension(variable.Name);

                    prefix = FileManager.RemoveExtension(variable.Name) + ".";

                    var instance = state.ParentContainer.GetInstance(instanceName);

                    if(instance != null)
                    {
                        var basicElement = ObjectFinder.Self.GetRootStandardElementSave( instance.GetBaseElementSave());

                        isTextObject = basicElement?.Name == "Text";
                    }
                    else
                    {
                        // This code is used to
                        // determine whether a referenced
                        // file is necessary in the project.
                        // Since the instance doesn't exist, we
                        // won't actually use the variable for the
                        // instance, so we don't want to track the file.
                        // We can do this by marking isTextObject as false.
                        isTextObject = false; 
                    }
                }
                else
                {
                    isTextObject = isParentElementText;
                }


                if(isTextObject)
                {
                    bool useCustomFont = rvf.GetValue<bool>(prefix + "UseCustomFont");
                    if (!useCustomFont)
                    {
                        var fontSizeVariableName = prefix + "FontSize";
                        var fontNameVariableName = prefix + "Font";
                        var fontOutlineVariableName = prefix + "OutlineThickness";
                        var fontSmoothingVariableName = prefix + "UseFontSmoothing";
                        var isBoldVariableName = prefix + "IsBold";
                        var isItalicVariableName = prefix + "IsItalic";


                        int fontSizeValue = rvf.GetValue<int>(fontSizeVariableName);
                        string fontNameValue = rvf.GetValue<string>(fontNameVariableName);
                        int outlineThickness = rvf.GetValue<int>(fontOutlineVariableName);
                        bool useFontSmoothing = rvf.GetValue<bool>(fontSmoothingVariableName);
                        
                        bool isBold = rvf.GetValue<bool>(isBoldVariableName);
                        bool isItalic = rvf.GetValue<bool>(isItalicVariableName);

                        string additionalInfo = null;
                        if(includeReferenceInfo)
                        {
                            additionalInfo = $" by {variable} in {state}";
                        }

                        TryAddFontFromSizeAndName(topLevelOrRecursive, listToFill, fontSizeValue, fontNameValue, outlineThickness, useFontSmoothing, isBold, isItalic, additionalInfo);
                    }
                }
            }

            if(GlueState.Self.CurrentGlueProject.FileVersion >= (int)GluxVersions.GumTextSupportsBbCode)
            {
                var textVariables = state.Variables.Where(item => (item.Value as string)?.Contains("[") == true && item.GetRootName() == "Text");
                foreach(var variable in textVariables)
                {
                    var prefix = String.Empty;
                    var isTextObject = false;

                    if (variable.Name.Contains('.'))
                    {
                        var instanceName = FileManager.RemoveExtension(variable.Name);

                        prefix = FileManager.RemoveExtension(variable.Name) + ".";

                        var instance = state.ParentContainer.GetInstance(instanceName);

                        if (instance != null)
                        {
                            var basicElement = ObjectFinder.Self.GetRootStandardElementSave(instance.GetBaseElementSave());

                            isTextObject = basicElement?.Name == "Text";
                        }
                        else
                        {
                            // This code is used to
                            // determine whether a referenced
                            // file is necessary in the project.
                            // Since the instance doesn't exist, we
                            // won't actually use the variable for the
                            // instance, so we don't want to track the file.
                            // We can do this by marking isTextObject as false.
                            isTextObject = false;
                        }
                    }
                    else
                    {
                        isTextObject = isParentElementText;
                    }

                    var foundTags = BbCodeParser.Parse(variable.Value as string, fontTags);

                    if(foundTags.Count > 0)
                    {
                        foreach(var tag in foundTags)
                        {
                            // todo - Vic says - this is complicated and I'm not going to worry about it yet. Maybe in the future when someone reports it.
                        }
                    }

                }

            }
        }

        private static void TryAddFontFromSizeAndName(TopLevelOrRecursive topLevelOrRecursive, List<string> listToFill, 
            int fontSizeValue, string fontNameValue, int outlineThickness, bool useFontSmoothing, bool isBold, bool isItalic,  string suffix)
        {
            if (!string.IsNullOrEmpty(fontNameValue))
            {
                // copy this to get rid of XNA nonsense, will need to update this if we ever add more font support
                string fontFileName = GetFontCacheFileNameFor(fontSizeValue, fontNameValue, outlineThickness, useFontSmoothing,  isItalic, isBold);

                fontFileName = FileManager.RelativeDirectory + fontFileName;

                listToFill.Add(fontFileName);

                if (topLevelOrRecursive == TopLevelOrRecursive.Recursive)
                {
                    // gumcli may be writing this font right now.
                    FlatRedBall.Glue.IO.ExternalFileWrites.WaitIfInTask();
                }

                if (topLevelOrRecursive == TopLevelOrRecursive.Recursive && System.IO.File.Exists(fontFileName))
                {
                    string fontDirectory = FileManager.GetDirectory(fontFileName);

                    string fontContents = FileManager.FromFileText(fontFileName);

                    string[] texturesToLoad = BitmapFont.GetSourceTextures(fontContents);

                    foreach (var referencedTexture in texturesToLoad)
                    {
                        string absoluteFileName = fontDirectory + referencedTexture;

                        listToFill.Add(absoluteFileName + suffix);
                    }

                }
            }
        }

        static string GetFontCacheFileNameFor(int fontSize, string fontName, int outline, bool useFontSmoothing, bool isItalic, bool isBold)
        {
            string fileName = null;


            // don't allow some charactersin the file name:
            fontName = fontName.Replace(' ', '_');

            fileName = "Font" + fontSize + fontName;
            if (outline != 0)
            {
                fileName = "Font" + fontSize + fontName + "_o" + outline;
            }

            if (useFontSmoothing == false)
            {
                fileName += "_noSmooth";
            }

            if (isItalic)
            {
                fileName += "_Italic";
            }

            if (isBold)
            {
                fileName += "_Bold";
            }

            fileName += ".fnt";

            fileName = System.IO.Path.Combine("FontCache", fileName);

            return fileName;
        }


        string GetGumxDirectory(string possibleGumx)
        {
            string argumentExtension = GumFileExtensions.Normalize(FileManager.GetExtension(possibleGumx));

            if (argumentExtension == GumProjectSave.ProjectExtension)
            {
                return FileManager.GetDirectory(possibleGumx);
            }
            else if (AppState.Self.GumProjectSave != null)
            {
                return FileManager.GetDirectory(AppState.Self.GumProjectSave.FullFileName);
            }
            else if (argumentExtension == GumProjectSave.ScreenExtension || argumentExtension == GumProjectSave.StandardExtension ||
                argumentExtension == GumProjectSave.ComponentExtension)
            {
                // go up one directory, look for the gumx there
                string directory = FileManager.GetDirectory(FileManager.GetDirectory(possibleGumx));

                

                return directory;

            }
            else
            {
                return null;
            }
        }

        public void HandleGetFilesNeededOnDiskBy(string fileName, List<string> listToFill)
        {
            string oldRelativeDirectory = FileManager.RelativeDirectory;
            ProjectOrDisk projectOrDisk = ProjectOrDisk.Disk;
            // We aways only look at TopLevel, 
            // This can sometimes crash if it is run multiple times (like if the user clicks to 
            // refresh files quickly:
            try
            {
                GetReferencesInProjectOrDisk(fileName, listToFill, projectOrDisk);
            }
            catch(Exception e)
            {
                PluginManager.ReceiveError("Non-critical error: " + e.Message);
                FileManager.RelativeDirectory = oldRelativeDirectory;
            }
        }
        
        internal GeneralResponse HandleFillWithReferencedFiles(FilePath filePath, HashSet<FilePath> listToFill)
        {
            ProjectOrDisk projectOrDisk = ProjectOrDisk.Project;

            List<string> stringListToFill = new List<string>();

            var respnse = GetReferencesInProjectOrDisk(filePath,
                stringListToFill, projectOrDisk);

            listToFill.AddRange(stringListToFill
                .Select(item => new FilePath(item)));

            return respnse;
        }

        private GeneralResponse GetReferencesInProjectOrDisk(FilePath filePath, List<string> listToFill, ProjectOrDisk projectOrDisk)
        {
            GeneralResponse generalResponse = GeneralResponse.SuccessfulResponse;

            var fileName = filePath.StandardizedCaseSensitive;

            if (CanTrackDependenciesOn(fileName))
            {
                string extension = GumFileExtensions.Normalize(filePath.Extension);

                string oldRelative = FileManager.RelativeDirectory;

                FileManager.RelativeDirectory = GetGumxDirectory(fileName);
                LoadGumxIfNecessaryFromDirectory(FileManager.RelativeDirectory);

                string absoluteFileName = fileName;
                if (FileManager.IsRelative(absoluteFileName))
                {
                    absoluteFileName = FileManager.RelativeDirectory + absoluteFileName;
                }
                var topLevelOrRecursive = TopLevelOrRecursive.TopLevel;
                string errors = null;
                if (System.IO.File.Exists(absoluteFileName))
                {
                    switch (extension)
                    {
                        case "gumx":
                            {
                                try
                                {
                                    LoadGumxIfNecessaryFromDirectory(FileManager.RelativeDirectory, force:true, skipForcedReloadIfUnchanged:true);

                                    var gumProject = Gum.Managers.ObjectFinder.Self.GumProjectSave;
                                    if(gumProject != null)
                                    {
                                        GetFilesReferencedBy(gumProject, topLevelOrRecursive, listToFill, projectOrDisk);
                                    }
                                }
                                catch(Exception e)
                                {
                                    errors =
                                        "Error tracking Gum references for " + absoluteFileName + "\n" + e.ToString();
                                }
                            }
                            break;
                        case "gucx":
                            {
                                ComponentSave gumComponentSave = null;
                                try
                                {
                                    gumComponentSave = GumElementFileReader.ReadElement<ComponentSave>(absoluteFileName, ObjectFinder.Self.GumProjectSave?.Version ?? int.MaxValue);
                                    gumComponentSave.FileName = absoluteFileName;
                                    // See an explanation for this in LoadGumxIfNecessaryFromDirectory
                                    gumComponentSave.Initialize(gumComponentSave.DefaultState);
                                    GetFilesReferencedBy(gumComponentSave, listToFill, projectOrDisk);
                                }
                                catch (Exception e)
                                {
                                    errors =
                                        "Error tracking Gum references for " + absoluteFileName + "\n" + e.ToString();
                                }
                            }
                            break;
                        case "gusx":
                            {
                                ScreenSave gumScreenSave = null;
                                try
                                {
                                    gumScreenSave = GumElementFileReader.ReadElement<ScreenSave>(absoluteFileName, ObjectFinder.Self.GumProjectSave?.Version ?? int.MaxValue);
                                    gumScreenSave.FileName = absoluteFileName;
                                    // See an explanation for this in LoadGumxIfNecessaryFromDirectory
                                    gumScreenSave.Initialize(gumScreenSave.DefaultState);

                                    GetFilesReferencedBy(gumScreenSave, listToFill, projectOrDisk);
                                }
                                catch (Exception e)
                                {
                                    errors =
                                        "Error tracking Gum references for " + absoluteFileName + "\n" + e.ToString();
                                }
                            }
                            break;
                        case "gutx":
                            {
                                StandardElementSave standardElementSave = null;
                                try
                                {
                                    standardElementSave = GumElementFileReader.ReadElement<StandardElementSave>(absoluteFileName, ObjectFinder.Self.GumProjectSave?.Version ?? int.MaxValue);
                                    standardElementSave.FileName = absoluteFileName;
                                    // See an explanation for this in LoadGumxIfNecessaryFromDirectory
                                    standardElementSave.Initialize(standardElementSave.DefaultState);

                                    GetFilesReferencedBy(standardElementSave, listToFill, projectOrDisk);
                                }
                                catch (Exception e)
                                {
                                    errors =
                                        "Error tracking Gum references for " + absoluteFileName + "\n" + e.ToString();
                                }
                            }
                            break;
                    }
                }

                if(errors != null)
                {
                    generalResponse = new GeneralResponse
                    {
                        Succeeded = false,
                        Message = errors
                    };
                }

                FileManager.RelativeDirectory = oldRelative;

            }

            return generalResponse;
        }

        // The project file and the stamp of the Gum data files on disk as of the last load through
        // LoadGumxIfNecessaryFromDirectory. Lets a lookup skip a reload when nothing changed.
        string lastLoadedGumxFile;
        int lastLoadedGumxStamp;

        static readonly HashSet<string> GumDataExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".gumx", ".gusx", ".gucx", ".gutx", ".behx", ".ganx",
            ".gumj", ".gusj", ".gucj", ".gutj", ".behj", ".ganj",
        };

        /// <summary>
        /// A value that changes whenever a Gum project, element, behavior, or animation file under the
        /// directory is added, removed, or rewritten.
        /// </summary>
        internal static int GetGumDataStamp(string gumxDirectory)
        {
            var hash = new HashCode();
            foreach (var file in System.IO.Directory.EnumerateFiles(gumxDirectory, "*", System.IO.SearchOption.AllDirectories)
                .Where(item => GumDataExtensions.Contains(System.IO.Path.GetExtension(item)))
                .OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
            {
                var info = new System.IO.FileInfo(file);
                hash.Add(file, StringComparer.OrdinalIgnoreCase);
                hash.Add(info.LastWriteTimeUtc.Ticks);
                hash.Add(info.Length);
            }
            return hash.ToHashCode();
        }

        /// <summary>
        /// Loads the Gum project if none is loaded, or reloads it from disk when force is true.
        /// </summary>
        /// <param name="skipForcedReloadIfUnchanged">When force is true, keeps the already-loaded project if it came
        /// from this same file and no Gum data file under the directory has changed since. For lookups that force a
        /// reload only to be sure they see the disk's state, which a full reload of a large project makes expensive.</param>
        public void LoadGumxIfNecessaryFromDirectory(string gumxDirectory, bool force = false, bool skipForcedReloadIfUnchanged = false)
        {
            lock(this)
            {
                if (Gum.Managers.ObjectFinder.Self.GumProjectSave == null || force)
                {

                    string gumxFile = GetGumProjectFile(gumxDirectory);

                    // Taken before the load so an edit made during the load is seen as a change next time.
                    int stamp = 0;
                    if (!string.IsNullOrEmpty(gumxFile))
                    {
                        stamp = GetGumDataStamp(gumxDirectory);

                        if (force && skipForcedReloadIfUnchanged &&
                            Gum.Managers.ObjectFinder.Self.GumProjectSave != null &&
                            string.Equals(lastLoadedGumxFile, gumxFile, StringComparison.OrdinalIgnoreCase) &&
                            lastLoadedGumxStamp == stamp)
                        {
                            return;
                        }
                    }

                    // This can occur if the user has added a gumx file, then removed it, but the project still
                    // references gum files like gum screens or components.  This is an invalid setup, but we're
                    // going to handle it more gracefully than throwing exceptions.
                    if (!string.IsNullOrEmpty(gumxFile))
                    {

                        if (Prefetch?.TryTake(gumxFile, stamp, out var prefetched, out var result) == true)
                        {
                            Gum.Managers.ObjectFinder.Self.GumProjectSave = prefetched;
                        }
                        else
                        {
                            Gum.Managers.ObjectFinder.Self.GumProjectSave =
                                GumProjectSave.Load(gumxFile, out result);
                        }

                        if(!string.IsNullOrWhiteSpace(result?.ErrorMessage))
                        {
                            GlueCommands.Self.PrintError(result.ErrorMessage);
                        }

                        lastLoadedGumxFile = gumxFile;
                        lastLoadedGumxStamp = stamp;
                    }
                    if(Gum.Managers.ObjectFinder.Self.GumProjectSave != null)
                    {
                        ObjectFinder.Self.ForceResetCache();
                    }
                    InitializeElements();
                }

                // this used to be in the if-block above, but we want this
                // to always run because an already-loaded glux may have new
                // variables which are enums.
                // Update: If the .glux is loaded, we'll initialize the whole thing.
                // If an individual element changes (or we're looking for its references),
                // then we'll initialize that element specifically in the switch
                //InitializeElements();
            }
        }

        private static string GetGumProjectFile(string gumxDirectory)
        {
            var files = System.IO.Directory.GetFiles(gumxDirectory)
                .Where(item => GumFileExtensions.IsProject(item))
                .ToArray();

            bool multipleGumxFilesExist = files.Length > 1;

            string toReturn;

            if(files.Length > 1)
            {
                // Let's limit it to any files in the project.
                var gumxInProject = GlueState.Self.CurrentGlueProject.GetAllReferencedFiles().Where(item => GumFileExtensions.IsProject(item.Name));

                var absoluteFiles = gumxInProject.Select(item => GlueCommands.Self.GetAbsoluteFileName(item));

                toReturn = files.FirstOrDefault(item => absoluteFiles.Contains(item, StringComparer.InvariantCultureIgnoreCase));
            }
            else
            {
                toReturn = files.FirstOrDefault();
            }

            return toReturn;
        }

        private static void InitializeElements()
        {
            var project = Gum.Managers.ObjectFinder.Self.GumProjectSave;

            if (project != null)
            {
                // The Gum tool does a lot more init than this, but we're going to only do a subset of initialization for performance
                // reasons:
                foreach (var item in Gum.Managers.ObjectFinder.Self.GumProjectSave.Screens)
                {
                    item.Initialize(item.DefaultState);
                }
                foreach (var item in Gum.Managers.ObjectFinder.Self.GumProjectSave.Components)
                {
                    item.Initialize(item.DefaultState);
                }
                foreach (var item in Gum.Managers.ObjectFinder.Self.GumProjectSave.StandardElements)
                {
                    item.Initialize(item.DefaultState);
                }
            }
        }

        internal void RemoveUnreferencedFilesFromVsProject()
        {
            var gumProject = ObjectFinder.Self.GumProjectSave;

            if (gumProject != null && FileManager.FileExists(gumProject.FullFileName) && GlueState.Self.CurrentGlueProject != null)
            {

                var codeProject = GlueState.Self.CurrentMainProject;
                var contentProject = GlueState.Self.CurrentMainContentProject;
                bool shouldSave = false;

                bool wasAnythingChanged = RemoveUnreferencedCodeAndContentFilesFromProjects(gumProject, codeProject, contentProject);
                shouldSave |= wasAnythingChanged;

                foreach(VisualStudioProject syncedProject in GlueState.Self.SyncedProjects)
                {
                    wasAnythingChanged = RemoveUnreferencedCodeAndContentFilesFromProjects(gumProject, syncedProject,
                        (VisualStudioProject)syncedProject.ContentProject);
                    shouldSave |= wasAnythingChanged;
                }


                if (shouldSave)
                {
                    GlueCommands.Self.ProjectCommands.SaveProjects();
                }
            }
        }

        private static bool RemoveUnreferencedCodeAndContentFilesFromProjects(GumProjectSave gumProject, VisualStudioProject codeProject, VisualStudioProject contentProject)
        {
            List<ProjectItem> toRemove = new List<ProjectItem>();

            FillWithContentBuildItemsToRemove(gumProject, toRemove, contentProject);
            bool wasAnythingChanged = false;

            if (toRemove.Count != 0)
            {
                foreach (var buildItem in toRemove)
                {
                    contentProject.RemoveItem(buildItem);
                }

                wasAnythingChanged = true;
            }

            toRemove.Clear();
            FillWithCodeBuildItemsToRemove(gumProject, toRemove, codeProject, GlueState.Self.CurrentGlueProjectDirectory);
            if (toRemove.Count != 0)
            {
                foreach (var buildItem in toRemove)
                {
                    codeProject.RemoveItem(buildItem);
                }

                DeleteGeneratedFilesOf(toRemove, codeProject);

                wasAnythingChanged = true;
            }
            return wasAnythingChanged;
        }

        /// <summary>
        /// Deletes the .Generated.cs files behind the removed items. They are build output Glue writes again
        /// for any element that still exists. The custom partials stay on disk because they hold user code.
        /// </summary>
        internal static void DeleteGeneratedFilesOf(IEnumerable<ProjectItem> removedItems, VisualStudioProject project)
        {
            foreach (var item in removedItems)
            {
                if (item.EvaluatedInclude.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase))
                {
                    FilePath file = project.Directory + item.EvaluatedInclude;
                    if (file.Exists())
                    {
                        GlueCommands.Self.TryMultipleTimes(() => System.IO.File.Delete(file.FullPath));
                    }
                }
            }
        }

        /// <summary>
        /// Fills <paramref name="toRemove"/> with the project's GumRuntimes and Forms code items (generated
        /// and custom) whose Gum element no longer exists in <paramref name="gumProject"/>.
        /// </summary>
        internal static void FillWithCodeBuildItemsToRemove(GumProjectSave gumProject, List<ProjectItem> toRemove,
            VisualStudioProject project, string glueProjectDirectory)
        {
            var allElementNames = gumProject.Components.OfType<ElementSave>().Concat(
                gumProject.StandardElements.OfType<ElementSave>()).Concat(
                gumProject.Screens.OfType<ElementSave>())
                .Select(item => item.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var gumRuntimeFolder = new FilePath(glueProjectDirectory + "GumRuntimes/");
            var formsFolder = new FilePath(glueProjectDirectory + "Forms/");

            static string TrimSuffix(string value, string suffix) =>
                value.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
                    ? value.Substring(0, value.Length - suffix.Length)
                    : null;

            // The element name a GumRuntimes or Forms file belongs to, or null if the file isn't one of them.
            string GetElementName(FilePath file)
            {
                if (gumRuntimeFolder.IsRootOf(file))
                {
                    // GumRuntimes/<ElementName>Runtime[.Generated].cs - no type folder.
                    var relative = FileManager.MakeRelative(file.StandardizedCaseSensitive, gumRuntimeFolder.StandardizedCaseSensitive);
                    return TrimSuffix(relative, "Runtime.Generated.cs") ?? TrimSuffix(relative, "Runtime.cs");
                }
                if (formsFolder.IsRootOf(file))
                {
                    // Forms/<Screens|Components|Standard>/<ElementName>Forms[.Generated].cs
                    var relative = FileManager.MakeRelative(file.StandardizedCaseSensitive, formsFolder.StandardizedCaseSensitive);
                    var firstSlash = relative.IndexOf('/');
                    if (firstSlash < 0)
                    {
                        return null;
                    }
                    relative = relative.Substring(firstSlash + 1);
                    return TrimSuffix(relative, "Forms.Generated.cs") ?? TrimSuffix(relative, "Forms.cs");
                }
                return null;
            }

            foreach (var buildItem in project.EvaluatedItems.Where(item => item.ItemType == "Compile").ToArray())
            {
                FilePath file = project.Directory + buildItem.EvaluatedInclude;

                var elementName = GetElementName(file);

                if (!string.IsNullOrEmpty(elementName) && !allElementNames.Contains(elementName))
                {
                    toRemove.Add(buildItem);
                }
            }
        }

        /// <summary>
        /// Obtains a list of files which can be removed from the Gum project. These include:
        ///  - Gum screens
        ///  - Gum components
        ///  - Gum standard elements
        ///  - Gum fonts
        ///  - Gum referenced files (so long as the .gumx file is in its own dedicated folder)
        /// </summary>
        /// <param name="gumProject">The Gum project to check.</param>
        /// <param name="toRemove">A list of which files to remove. The method populates this.</param>
        /// <param name="contentProject">The content project to check inside of for orphan references.</param>
        private static void FillWithContentBuildItemsToRemove(GumProjectSave gumProject, List<ProjectItem> toRemove, VisualStudioProject contentProject)

        {
            string fontCacheFolder = FileManager.GetDirectory(gumProject.FullFileName) + "FontCache/";

            // FontCache items are kept or removed based on the fonts on disk, which gumcli may be writing.
            FlatRedBall.Glue.IO.ExternalFileWrites.WaitIfInTask();

            string[] referencedGumFiles = null;

            bool hadMissingFile = false;

            try
            {
                referencedGumFiles = GlueCommands.Self.FileCommands.GetFilesReferencedBy(gumProject.FullFileName, TopLevelOrRecursive.Recursive)
                    .Select(item=>FileManager.Standardize(item.FullPath))
                    .Distinct()
                    .ToArray();
            }
            catch(FileNotFoundException e)
            {
                // If an exception occurred here  becaus a file is missing from disk, just spit some output and leave it at that
                PluginManager.ReceiveError(e.Message);
                hadMissingFile = true;
            }

            if(!hadMissingFile)
            {
                var gumProjectFolder = FileManager.GetDirectory(gumProject.FullFileName);
                var glueContentFolder = FileManager.GetDirectory(contentProject.FullFileName.FullPath);
                var gumFolderRelative = FileManager.MakeRelative(gumProjectFolder, glueContentFolder);

                bool isGumProjectInOwnFolder = glueContentFolder != gumProjectFolder && FileManager.MakeRelative(gumProjectFolder, glueContentFolder).Contains("..") == false;

                foreach (var buildItem in contentProject.EvaluatedItems)
                {

                    bool shouldRemove = GetIfShouldRemoveFontFile(toRemove, buildItem, fontCacheFolder, contentProject, referencedGumFiles);

                    if(!shouldRemove && isGumProjectInOwnFolder)
                    {
                        shouldRemove = GetIfShouldRemoveGumRelativeFile(gumProject, buildItem, glueContentFolder, referencedGumFiles);
                    }

                    if(!shouldRemove)
                    {
                        shouldRemove = GetIfShouldRemoveStandardElement(gumProject, toRemove, buildItem, gumFolderRelative);
                    }

                    if(!shouldRemove)
                    {
                        shouldRemove = GetIfShouldRemoveComponent(gumProject, buildItem, gumFolderRelative);
                    }

                    if(!shouldRemove)
                    {
                        shouldRemove = GetIfShouldRemoveScreen(gumProject, buildItem, gumFolderRelative);
                    }

                    if (shouldRemove)
                    {
                        toRemove.Add(buildItem);
                    }
                }
            }
        }

        private static bool GetIfShouldRemoveGumRelativeFile(GumProjectSave gumProject, ProjectItem buildItem, string glueContentFolder, string[] referencedGumFiles)
        {
            string contentFullFileName = FileManager.Standardize(glueContentFolder + buildItem.UnevaluatedInclude);

            return ShouldRemoveGumRelativeFile(contentFullFileName, gumProject.FullFileName, referencedGumFiles);
        }

        /// <summary>
        /// Whether a file in the content project that lives under the Gum project's folder is no longer
        /// needed. The loaded project file itself is always kept; any other Gum project file (such as the
        /// .gumx left behind after converting to .gumj) is only kept while something references it.
        /// </summary>
        internal static bool ShouldRemoveGumRelativeFile(string contentFullFileName, string gumProjectFullFileName, string[] referencedGumFiles)
        {
            string gumFolder = FileManager.GetDirectory(gumProjectFullFileName);

            string fileRelativeToGum = FileManager.MakeRelative(contentFullFileName, gumFolder);

            bool isFileInGumContent = fileRelativeToGum.Contains("..") == false;

            bool isLoadedProjectFile = FileManager.Standardize(contentFullFileName) == FileManager.Standardize(gumProjectFullFileName);

            return isFileInGumContent && !referencedGumFiles.Contains(contentFullFileName) && !isLoadedProjectFile;
        }

        private static bool GetIfShouldRemoveFontFile(List<ProjectItem> toRemove, ProjectItem buildItem, string fontCacheFolder, ProjectBase contentProject, string[] fileReferencedByGumx)
        {
            string contentFullFileName = FileManager.GetDirectory(contentProject.FullFileName.FullPath) + buildItem.UnevaluatedInclude;

            contentFullFileName = FileManager.RemoveDotDotSlash(contentFullFileName);

            bool isFontCacheFile = FileManager.IsRelativeTo(contentFullFileName, fontCacheFolder);

            if(isFontCacheFile)
            {
                var invariant = FileManager.Standardize(contentFullFileName);

                bool isReferenced = fileReferencedByGumx.Contains(invariant);

                return !isReferenced;

            }

            return false;
        }

        private static bool GetIfShouldRemoveStandardElement(GumProjectSave gumProject, List<ProjectItem> toRemove, ProjectItem buildItem, string gumFolderRelative)
        {
            bool shouldRemove = false;

            string extension = GumFileExtensions.Normalize(FileManager.GetExtension(buildItem.UnevaluatedInclude));

            if (extension == GumProjectSave.StandardExtension)
            {
                var standardFolder = gumFolderRelative + ElementReference.StandardSubfolder + "/";

                string elementName = FileManager.RemoveExtension(FileManager.MakeRelative(buildItem.UnevaluatedInclude, standardFolder))
                    .Replace("/", "\\");

                bool exists = gumProject.StandardElements.Any(item => item.Name.Replace("/", "\\").Equals(elementName, StringComparison.InvariantCultureIgnoreCase));

                if (!exists)
                {
                    toRemove.Add(buildItem);
                }
            }

            return shouldRemove;
        }

        private static bool GetIfShouldRemoveComponent(GumProjectSave gumProject, ProjectItem buildItem, string gumFolderRelative)
        {
            bool shouldRemove = false;

            string extension = GumFileExtensions.Normalize(FileManager.GetExtension(buildItem.UnevaluatedInclude));

            if (extension == GumProjectSave.ComponentExtension)
            {
                var componentFolder = gumFolderRelative + ElementReference.ComponentSubfolder + "/";

                string elementName = FileManager.RemoveExtension(FileManager.MakeRelative(buildItem.UnevaluatedInclude, componentFolder))
                    .Replace("/", "\\");

                bool exists = gumProject.Components.Any(item => item.Name.Replace("/", "\\").Equals(elementName, StringComparison.InvariantCultureIgnoreCase));

                if (!exists)
                {
                    shouldRemove = true;
                }
            }

            return shouldRemove;
        }

        private static bool GetIfShouldRemoveScreen(GumProjectSave gumProject, ProjectItem buildItem, string gumFolderRelative)
        {
            bool shouldRemove = false;

            string extension = GumFileExtensions.Normalize(FileManager.GetExtension(buildItem.UnevaluatedInclude));

            if (extension == GumProjectSave.ScreenExtension)
            {
                var screenFolder = gumFolderRelative + ElementReference.ScreenSubfolder + "/";

                string elementName = FileManager.RemoveExtension(FileManager.MakeRelative(buildItem.UnevaluatedInclude, screenFolder))
                    .Replace("\\", "/");

                bool exists = gumProject.Screens.Any(item => item.Name.Equals(elementName, StringComparison.InvariantCultureIgnoreCase));

                shouldRemove = !exists;

            }

            return shouldRemove;
        }
    }
}
