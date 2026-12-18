using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization.Formatters.Binary;
using FlatRedBall.Glue.Elements;
using FlatRedBall.Glue.IO;
using FlatRedBall.Glue.Managers;
using FlatRedBall.Glue.Plugins;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using FlatRedBall.Glue.SaveClasses;
using FlatRedBall.IO;
using Gum.DataTypes;
using Newtonsoft.Json;

namespace FlatRedBall.Glue.SaveClasses;

public static class GlueProjectSaveExtensions
{
    public static void TestSave(this GlueProjectSave glueProjectSave, string tag)
    {
        string serializedToString;

        GlueProjectSave whatToSave = null;
        GlueCommands.Self.TryMultipleTimes(() =>
        {
            whatToSave = glueProjectSave.ConvertToPartial(tag);

            if(whatToSave != null)
            {
                if(glueProjectSave.FileVersion >= (int)GlueProjectSave.GluxVersions.GlueSavedToJson)
                {
                    // The settings really don't matter, but let's simulate the real save here by using the same settings
                    JsonSerializerSettings settings = new JsonSerializerSettings();
                    settings.NullValueHandling = NullValueHandling.Ignore;
                    settings.DefaultValueHandling = DefaultValueHandling.IgnoreAndPopulate;
                    serializedToString = JsonConvert.SerializeObject(glueProjectSave, Formatting.Indented, settings);
                }
                else
                {
                    FileManager.XmlSerialize(whatToSave, out serializedToString);
                }
            }
        });
    }

    public static List<FilePath> GetAllSerializedFiles(this GlueProjectSave glueProjectSave, FilePath target,
        Func<string, bool> shouldSaveElement = null)
    {
        var files = new List<FilePath>();
        files.Add(target);

        if(glueProjectSave.FileVersion >= (int)GlueProjectSave.GluxVersions.SeparateJsonFilesForElements)
        {
            var directory = target.GetDirectoryContainingThis();

            foreach(var screen in glueProjectSave.Screens.Where(item => shouldSaveElement?.Invoke(item.Name) != false))
            {
                files.Add(directory + screen.Name + "." + GlueProjectSave.ScreenExtension);
            }
            foreach(var entity in glueProjectSave.Entities.Where(item => shouldSaveElement?.Invoke(item.Name) != false))
            {
                files.Add(directory + entity.Name + "." + GlueProjectSave.EntityExtension);
            }
        }

        return files;
    }

    /// <param name="shouldSaveElement">Given an element name, whether to write its .glsj/.glej file. Null writes every element.</param>
    public static bool Save(this GlueProjectSave glueProjectSave, string tag, string fileName, out Exception lastException,
        Func<string, bool> shouldSaveElement = null)
    {
        int failures = 0;
        // This gives Glue 2 chances to save....but not like weekend sales at RC Willey
        // whoa actually 3!
        const int maxFailures = 3;

        bool succeeded = false;
        lastException = null;

        while (failures < maxFailures)
        {
            try
            {
                glueProjectSave.SaveMainAndElementsToFile(fileName, tag, shouldSaveElement);

                succeeded = true;
                break;
            }
            catch (IOException ioe)
            {
                lastException = ioe;
                System.Threading.Thread.Sleep(200);
                failures++;
            }
            catch (UnauthorizedAccessException uae)
            {
                lastException = uae;
                System.Threading.Thread.Sleep(200);
                failures++;
            }
        }

        return succeeded;
    }

    public static void SaveGlujFile(this GlueProjectSave glueProjectSave, string tag, FilePath filePath)
    {
        if(glueProjectSave.FileVersion < (int)GlueProjectSave.GluxVersions.SeparateJsonFilesForElements)
        {
            throw new ArgumentException("The GlueProjectSave must have SeparateJsonFilesForElements version or greater");
        }

        GlueProjectSave clone = null;

        GlueCommands.Self.TryMultipleTimes(() => clone = glueProjectSave.ConvertToPartial(tag));

        PrepareWildcardsForSaving(filePath, clone);

        clone.EntityReferences = clone.Entities.Select(item => new GlueElementFileReference { Name = item.Name }).ToList();
        clone.ScreenReferences = clone.Screens.Select(item => new GlueElementFileReference { Name = item.Name }).ToList();

        clone.Entities.Clear();
        clone.Screens.Clear();

        JsonSerializerSettings settings = new JsonSerializerSettings();
        settings.NullValueHandling = NullValueHandling.Ignore;
        settings.DefaultValueHandling = DefaultValueHandling.IgnoreAndPopulate;
        var serialized = JsonConvert.SerializeObject(clone, Formatting.Indented, settings);
        if (!GlueFileBaseline.CanWrite(filePath))
        {
            return;
        }
        PluginManager.ReactToGlueJsonSaveAsync(serialized);

        GlueFileBaseline.Write(filePath, serialized);
    }

    public static void SaveMainAndElementsToFile(this GlueProjectSave glueProjectSave, FilePath filePath, string tag,
        Func<string, bool> shouldSaveElement = null)
    {
        GlueProjectSave clone = null;
        
        GlueCommands.Self.TryMultipleTimes(() => clone = glueProjectSave.ConvertToPartial(tag));

        if(clone.FileVersion >= (int)GlueProjectSave.GluxVersions.SeparateJsonFilesForElements)
        {
            PrepareWildcardsForSaving(filePath, clone);

            if(clone.FileVersion >= (int)GlueProjectSave.GluxVersions.RemoveRedundantDerivedData)
            {
                RemoveRedundantDerivedData(clone);
            }
            
            RemoveAndSaveElements(filePath, clone, shouldSaveElement);
        }

        var fileName = filePath.FullPath;

        string convertedFileName = fileName.ConvertToPartialName(tag);
        if(glueProjectSave.FileVersion >= (int)GlueProjectSave.GluxVersions.GlueSavedToJson)
        {
            JsonSerializerSettings settings = new JsonSerializerSettings();
            settings.NullValueHandling = NullValueHandling.Ignore;
            settings.DefaultValueHandling = DefaultValueHandling.IgnoreAndPopulate;
            var serialized = JsonConvert.SerializeObject(clone, Formatting.Indented, settings);
            if (GlueFileBaseline.CanWrite(filePath))
            {
                PluginManager.ReactToGlueJsonSaveAsync(serialized);
                GlueFileBaseline.Write(filePath, serialized);
            }

        }
        else
        {
            FileManager.XmlSerialize(clone, convertedFileName);
        }
    }

    private static void PrepareWildcardsForSaving(FilePath filePath, GlueProjectSave clone)
    {
        clone.GlobalFiles.RemoveAll(item => item.IsCreatedByWildcard);
        clone.GlobalFiles.AddRange(clone.GlobalFileWildcards);
        //clone.GlobalFileWildcards.Clear();
        // if we null it, it won't show up, right?
        clone.GlobalFileWildcards = null;

        foreach (var screen in clone.Screens)
        {
            // add wildcards here...
        }
        foreach (var entity in clone.Entities)
        {
            // add wildcards here...
        }
    }

    private static void RemoveRedundantDerivedData(GlueProjectSave clone)
    {
        foreach(var entity in clone.Entities)
        {
            if(!string.IsNullOrEmpty(entity.BaseEntity ))
            {
                var baseElements = ObjectFinder.Self.GetAllBaseElementsRecursively(entity);
                if(baseElements.Count > 0)
                {
                    RemoveRedundantDerivedData(entity, baseElements);
                }

            }
        }
        foreach(var screen in clone.Screens)
        {
            if(!string.IsNullOrEmpty( screen.BaseScreen ))
            {
                var baseElements = ObjectFinder.Self.GetAllBaseElementsRecursively(screen);
                if(baseElements.Count > 0)
                {
                    RemoveRedundantDerivedData(screen, baseElements);
                }

            }
        }
    }

    public static void RemoveRedundantDerivedData(GlueElement element, List<GlueElement> baseElements)
    {
        var nosList = element.NamedObjects;

        for (int i = nosList.Count-1; i > -1; i--)
        {
            var nos = nosList[i];
            bool shouldStrip = DetermineIfShouldStripNos(baseElements, nos);

            if (shouldStrip)
            {
                nosList.RemoveAt(i);
            }
        }

        for(int i = element.CustomVariables.Count-1; i > -1; i--)
        {
            var variable = element.CustomVariables[i];
            var shouldStrip = DetermineIfShouldStripCustomVariable(baseElements, variable);

            if(shouldStrip)
            {
                element.CustomVariables.RemoveAt(i);
            }
        }
    }

    private static bool DetermineIfShouldStripNos(List<GlueElement> baseElements, NamedObjectSave nos)
    {
        var shouldStrip = true;
        if (!nos.DefinedByBase)
        {
            shouldStrip = false;
        }

        if (shouldStrip)
        {
            if (nos.InstructionSaves.Count > 0)
            {
                shouldStrip = false;
            }
        }

        if (shouldStrip)
        {
            if (nos.ContainedObjects.Count > 0)
            {
                shouldStrip = false;
            }
        }

        // If
        // * objectInDerived.DefinedByBase = true
        // -- and --
        // * objectByBase.SetByDerived = true
        // Then in most cases the derived will have its SetByDerived = false because
        // there is a simple base/derived relationship. But if the inheritance chain
        // is 3 long, then the middle one will have both DefinedByBase = true *and* SetByDerived = true.
        // This differs from the most common case, and ElementCommands.cs assumes the default case 
        // the derived is to have SetByDerived = false;
        if(shouldStrip)
        {
            if(nos.SetByDerived == true)
            {
                shouldStrip = false;
            }
        }


        if(shouldStrip)
        { 
            // see if any properties differ from the base
            var allBaseNamedObjects = baseElements
                .SelectMany(item => item.NamedObjects)
                .Where(item => (item.ExposedInDerived || item.SetByDerived) && item.InstanceName == nos.InstanceName);

            foreach (var baseNos in allBaseNamedObjects)
            {
                if (DoPropertiesDiffer(nos.Properties, baseNos.Properties))
                {
                    shouldStrip = false;
                    break;
                }

                if (DoNativePropertiesDiffer(nos, baseNos))
                {
                    shouldStrip = false;
                    break;
                }

            }
        }

        return shouldStrip;
    }

    private static bool DetermineIfShouldStripCustomVariable(List<GlueElement> baseElements, CustomVariable customVariable)
    {
        var shouldStrip = true;

        if(!customVariable.DefinedByBase || customVariable.DefaultValue != null)
        {
            shouldStrip = false;
        }

        if(shouldStrip)
        {
            var allBaseCustomVariables = baseElements
                .SelectMany(item => item.CustomVariables)
                .Where(item => item.SetByDerived && item.Name == customVariable.Name);

            foreach(var baseVariable in allBaseCustomVariables)
            {
                if(DoPropertiesDiffer(customVariable.Properties, baseVariable.Properties))
                {
                    shouldStrip = false;
                    break;
                }

                if(DoNativePropertiesDiffer(customVariable, baseVariable))
                {
                    shouldStrip = false;
                    break;
                }
            }
        }

        return shouldStrip;
    }

    private static bool DoNativePropertiesDiffer(NamedObjectSave nos1, NamedObjectSave nos2)
    {
        var differ = nos1.SourceClassType != nos2.SourceClassType ||
            nos1.SourceType != nos2.SourceType ||
            nos1.SourceFile != nos2.SourceFile ||
            nos1.SourceClassGenericType != nos2.SourceClassGenericType ||
            nos1.AddToManagers != nos2.AddToManagers ||
            nos1.IncludeInICollidable != nos2.IncludeInICollidable ||
            nos1.IncludeInIClickable != nos2.IncludeInIClickable ||
            nos1.SourceName != nos2.SourceName ||
            nos1.HasPublicProperty != nos2.HasPublicProperty;

        return differ;
    }

    private static bool DoNativePropertiesDiffer(CustomVariable derivedVar, CustomVariable baseVar)
    {
        var differ =
            derivedVar.Summary != baseVar.Summary && derivedVar != null;

        if(!differ)
        {
            differ = Differ(derivedVar.SourceFile, baseVar.SourceFile) ||
                derivedVar.FulfillsRequirement != baseVar.FulfillsRequirement ||
                derivedVar.SetByDerived != baseVar.SetByDerived ||
                derivedVar.IsShared != baseVar.IsShared ||
                derivedVar.SourceObject != baseVar.SourceObject ||
                derivedVar.SourceObjectProperty != baseVar.SourceObjectProperty ||
                derivedVar.CreatesEvent != baseVar.CreatesEvent ||
                derivedVar.PreferredDisplayerTypeName != baseVar.PreferredDisplayerTypeName;
        }


        return differ;
    }

    private static bool Differ(ReferencedFileReference sourceFile1, ReferencedFileReference sourceFile2)
    {
        if(sourceFile1 == null && sourceFile2 == null)
        {
            return false;
        }
        else if(sourceFile1 == null || sourceFile2 == null)
        {
            return true;
        }
        else
        {
            return sourceFile1.RfsName != sourceFile2.RfsName ||
                sourceFile1.ContainerName != sourceFile2.ContainerName;
        }
    }

    private static bool DoPropertiesDiffer(List<PropertySave> properties1, List<PropertySave> properties2)
    {
        if(properties1.Count != properties2.Count)
        {
            return true;
        }

        for(int i = 0; i < properties1.Count; i++)
        {
            var first = properties1[i];
            var second = properties2[i];

            if(first.Name != second.Name || first.Type != second.Type || !object.Equals( first.Value, second.Value))
            {
                return true;
            }
        }

        return false;
    }

    private static void RemoveAndSaveElements(FilePath filePath, GlueProjectSave clone, Func<string, bool> shouldSaveElement)
    {
        clone.EntityReferences = clone.Entities.Select(item => new GlueElementFileReference { Name = item.Name }).ToList();
        clone.ScreenReferences = clone.Screens.Select(item => new GlueElementFileReference { Name = item.Name }).ToList();

        var glueDirectory = filePath.GetDirectoryContainingThis();

        JsonSerializerSettings settings = new JsonSerializerSettings();
        settings.Formatting = Formatting.Indented;
        settings.DefaultValueHandling = DefaultValueHandling.Ignore;

        // Ignoring defaults will make the json much smaller, but is it okay?

        foreach (var entity in clone.Entities)
        {
            if (shouldSaveElement?.Invoke(entity.Name) == false)
            {
                continue;
            }
            var serialized = JsonConvert.SerializeObject(entity, settings);

            var locationToSave = new FilePath(glueDirectory + entity.Name + "." + GlueProjectSave.EntityExtension);
            if (!GlueFileBaseline.CanWrite(locationToSave))
            {
                continue;
            }

            PluginManager.ReactToEntityJsonSaveAsync(entity.Name, serialized);
            GlueFileBaseline.Write(locationToSave, serialized);
        }

        foreach (var screen in clone.Screens)
        {
            if (shouldSaveElement?.Invoke(screen.Name) == false)
            {
                continue;
            }
            var serialized = JsonConvert.SerializeObject(screen, settings);

            var locationToSave = new FilePath(glueDirectory + screen.Name + "." + GlueProjectSave.ScreenExtension);
            if (!GlueFileBaseline.CanWrite(locationToSave))
            {
                continue;
            }

            PluginManager.ReactToScreenJsonSaveAsync(screen.Name, serialized);
            GlueCommands.Self.TryMultipleTimes(() => GlueFileBaseline.Write(locationToSave, serialized));
        }

        clone.Entities.Clear();
        clone.Screens.Clear();
    }

    private static GlueProjectSave ConvertToPartial(this GlueProjectSave glueProjectSave, string tag)
    {
        GlueProjectSave returnValue;
        if (tag == "GLUE")
        {
            //Remove other elements
            if(glueProjectSave.FileVersion >= (int)GlueProjectSave.GluxVersions.GlueSavedToJson)
            {
                var serialized = JsonConvert.SerializeObject(glueProjectSave);
                returnValue = JsonConvert.DeserializeObject<GlueProjectSave>(serialized);
            }
            else
            {
                returnValue = glueProjectSave.Clone();
            }

            //Entities
            returnValue.Entities.RemoveAll(t => !t.Tags.Contains(tag) && t.Tags.Count != 0);

            //Screens
            returnValue.Screens.RemoveAll(t => !t.Tags.Contains(tag) && t.Tags.Count != 0);
        }
        else
        {
            returnValue = new GlueProjectSave();


            throw new NotImplementedException("Need to add, not remove. I believe the following code is wrong:");

            ////Entities
            //returnValue.Entities.RemoveAll(t => !t.Tags.Contains(tag));

            ////Screens
            //returnValue.Screens.RemoveAll(t => !t.Tags.Contains(tag));
        }

        return returnValue;


    }

    private static string ConvertToPartialName(this string fileName, string tag)
    {
        if (tag == "GLUE")
            return fileName;

        var newFileName = fileName.Remove(fileName.Length - 5);
        newFileName += "." + tag + ".Generated.glux";

        return newFileName;
    }

    /// <summary>
    /// A .gluj and its screen and entity files, read and deserialized ahead of <see cref="Load"/>. It holds only
    /// what reading the files produces: no plugin is notified and nothing global is touched, so it can run on
    /// another thread while the .csproj is evaluated.
    /// </summary>
    public class PrefetchedGlueProject
    {
        internal FilePath File;
        internal string MainText;
        internal GlueProjectSave Main;
        internal List<(string Name, string Text, ScreenSave Screen)> Screens = new();
        internal List<(string Name, string Text, EntitySave Entity)> Entities = new();
        // Every file the prefetch looked at, with its write time before it was read (MinValue if missing).
        internal List<(string Path, DateTime LastWriteTimeUtc)> FilesRead = new();

        internal static DateTime Stamp(string path) =>
            System.IO.File.Exists(path) ? System.IO.File.GetLastWriteTimeUtc(path) : DateTime.MinValue;

        /// <summary>
        /// Whether no file the prefetch read (or found missing) has been written, created or deleted since.
        /// </summary>
        public bool IsUnchangedOnDisk() => FilesRead.All(file => Stamp(file.Path) == file.LastWriteTimeUtc);
    }

    /// <summary>
    /// Reads <paramref name="glujFile"/> and its element files for a later <see cref="Load"/>, or returns null
    /// if there is no such .gluj.
    /// </summary>
    public static PrefetchedGlueProject Prefetch(FilePath glujFile)
    {
        if (glujFile.Extension != "gluj" || !glujFile.Exists())
        {
            return null;
        }

        var prefetched = new PrefetchedGlueProject { File = glujFile };
        prefetched.FilesRead.Add((glujFile.FullPath, PrefetchedGlueProject.Stamp(glujFile.FullPath)));
        prefetched.MainText = System.IO.File.ReadAllText(glujFile.FullPath);
        prefetched.Main = JsonConvert.DeserializeObject<GlueProjectSave>(prefetched.MainText);

        if (prefetched.Main.FileVersion >= (int)GlueProjectSave.GluxVersions.SeparateJsonFilesForElements)
        {
            var glueDirectory = glujFile.GetDirectoryContainingThis();
            foreach (var screenReference in prefetched.Main.ScreenReferences)
            {
                var path = new FilePath(glueDirectory + screenReference.Name + "." + GlueProjectSave.ScreenExtension);
                prefetched.FilesRead.Add((path.FullPath, PrefetchedGlueProject.Stamp(path.FullPath)));
                if (path.Exists())
                {
                    var text = System.IO.File.ReadAllText(path.FullPath);
                    prefetched.Screens.Add((screenReference.Name, text, JsonConvert.DeserializeObject<ScreenSave>(text)));
                }
            }
            foreach (var entityReference in prefetched.Main.EntityReferences)
            {
                var path = new FilePath(glueDirectory + entityReference.Name + "." + GlueProjectSave.EntityExtension);
                prefetched.FilesRead.Add((path.FullPath, PrefetchedGlueProject.Stamp(path.FullPath)));
                if (path.Exists())
                {
                    var text = System.IO.File.ReadAllText(path.FullPath);
                    prefetched.Entities.Add((entityReference.Name, text, JsonConvert.DeserializeObject<EntitySave>(text)));
                }
            }
        }

        return prefetched;
    }

    /// <param name="prefetched">The result of <see cref="Prefetch"/>. Used only if it read
    /// <paramref name="fileName"/>; otherwise the files are read here.</param>
    public static GlueProjectSave Load(FilePath fileName, PrefetchedGlueProject prefetched = null)
    {
        if (prefetched != null && prefetched.File != fileName)
        {
            prefetched = null;
        }

        WildcardReferencedFileSaveLogic wildcardSaveLogic = new WildcardReferencedFileSaveLogic(
            GlueCommands.Self,
            GlueCommands.Self.FileCommands);

        GlueProjectSave mainGlueProjectSave = null;
        if (prefetched != null)
        {
            PluginManager.ReactToGlueJsonLoadAsync(prefetched.MainText);
            GlueFileBaseline.RecordRead(fileName, prefetched.MainText);
            mainGlueProjectSave = prefetched.Main;
        }
        else if(fileName.Extension == "glux")
        {
            mainGlueProjectSave = FileManager.XmlDeserialize<GlueProjectSave>(fileName.FullPath);
        }
        else if(fileName.Extension == "gluj")
        {
            // During the conversion, there may still be XML files using version 9, so check for that:
            if(fileName.Exists())
            {
                var text = System.IO.File.ReadAllText(fileName.FullPath);
                GlueFileBaseline.RecordRead(fileName, text);
                PluginManager.ReactToGlueJsonLoadAsync(text);
                mainGlueProjectSave = JsonConvert.DeserializeObject<GlueProjectSave>(text);
            }
            else if(System.IO.File.Exists( fileName.RemoveExtension() + ".glux"))
            {
                mainGlueProjectSave = FileManager.XmlDeserialize<GlueProjectSave>(fileName.RemoveExtension() + ".glux");
            }
        }
        mainGlueProjectSave = mainGlueProjectSave.MarkTags("GLUE"); 

        var files =
            Directory.GetFiles(fileName.GetDirectoryContainingThis() + @"\");



        foreach (var file in files.Where(item=>item.EndsWith(".generated.glux", StringComparison.OrdinalIgnoreCase) || item.EndsWith(".generated.gluj", StringComparison.OrdinalIgnoreCase)))
        {
            string withoutExtension = FileManager.RemoveExtension(file);
            string withoutGenerated = FileManager.RemoveExtension(withoutExtension);

            if (withoutGenerated == null) continue;
            var tag = FileManager.GetExtension(withoutGenerated);

            mainGlueProjectSave.Merge(FileManager.XmlDeserialize<GlueProjectSave>(file).MarkTags(tag));
        }

        if(mainGlueProjectSave.FileVersion >= (int)GlueProjectSave.GluxVersions.SeparateJsonFilesForElements)
        {
            if (prefetched != null)
            {
                AddPrefetchedScreensAndEntities(prefetched, mainGlueProjectSave);
            }
            else
            {
                LoadReferencedScreensAndEntities(fileName, mainGlueProjectSave);
            }

            wildcardSaveLogic.LoadWildcardReferencedFiles(fileName, mainGlueProjectSave);
        }

        return mainGlueProjectSave;
    }

    // Same order, plugin notifications and null checks as LoadReferencedScreensAndEntities.
    private static void AddPrefetchedScreensAndEntities(PrefetchedGlueProject prefetched, GlueProjectSave main)
    {
        var glueDirectory = prefetched.File.GetDirectoryContainingThis();
        foreach (var (name, text, screen) in prefetched.Screens)
        {
            GlueFileBaseline.RecordRead(glueDirectory + name + "." + GlueProjectSave.ScreenExtension, text);
            PluginManager.ReactToScreenJsonLoadAsync(name, text);
            if (screen != null)
            {
                main.Screens.Add(screen);
            }
        }
        foreach (var (name, text, entity) in prefetched.Entities)
        {
            GlueFileBaseline.RecordRead(glueDirectory + name + "." + GlueProjectSave.EntityExtension, text);
            PluginManager.ReactToEntityJsonLoadAsync(name, text);
            if (entity != null)
            {
                main.Entities.Add(entity);
            }
        }

        main.ScreenReferences.Clear();
        main.EntityReferences.Clear();
    }

    private static void LoadReferencedScreensAndEntities(FilePath glujFilePath, GlueProjectSave main)
    {
        var glueDirectory = glujFilePath.GetDirectoryContainingThis();
        foreach (var screenReference in main.ScreenReferences)
        {
            var path = new FilePath(glueDirectory + screenReference.Name + "." + GlueProjectSave.ScreenExtension);

            if (path.Exists())
            {
                var fileContents = System.IO.File.ReadAllText(path.FullPath);
                GlueFileBaseline.RecordRead(path, fileContents);
                PluginManager.ReactToScreenJsonLoadAsync(screenReference.Name, fileContents);
                var deserialized = JsonConvert.DeserializeObject<ScreenSave>(fileContents);

                // This can happen due to a file corruption
                // by having a null check we at least protect
                // against the entire Glue project not loading
                // due to a single corrupt file
                if(deserialized != null)
                {
                    main.Screens.Add(deserialized);
                }
            }
        }

        foreach (var entityReference in main.EntityReferences)
        {
            var path = new FilePath(glueDirectory + entityReference.Name + "." + GlueProjectSave.EntityExtension);

            if (path.Exists())
            {
                var fileContents = System.IO.File.ReadAllText(path.FullPath);
                GlueFileBaseline.RecordRead(path, fileContents);
                PluginManager.ReactToEntityJsonLoadAsync(entityReference.Name, fileContents);
                var deserialized = JsonConvert.DeserializeObject<EntitySave>(fileContents);

                // see above for why we have a null check here:
                if(deserialized != null)
                {
                    main.Entities.Add(deserialized);
                }

            }
        }

        main.ScreenReferences.Clear();
        main.EntityReferences.Clear();
    }





    public static void Save(this GlueProjectSave glueprojectsave, string tag, string fileName)
    {
        glueprojectsave.SaveMainAndElementsToFile(fileName, tag);
    }

    private static GlueProjectSave Clone(this GlueProjectSave obj)
    {
        var toReturn = FileManager.CloneObject(obj);

        return toReturn;
    }

    private static void Merge(this GlueProjectSave origSave, GlueProjectSave newSave)
    {
        //Entities
        foreach (var entitySave in newSave.Entities)
        {
            var save = entitySave;
            if (origSave.Entities.All(t => t.Name != save.Name))
            {
                origSave.Entities.Add(save);
            }
            else
            {

                //Do stuff for when it already exists
            }
        }

        foreach(var entityReference in newSave.EntityReferences)
        {
            var contains = origSave.EntityReferences.Any(item => item.Name == entityReference.Name);
            if(!contains)
            {
                origSave.EntityReferences.Add(entityReference);
            }
        }

        //Screens
        foreach (var screenSave in newSave.Screens)
        {
            var save = screenSave;
            if (origSave.Screens.All(t => t.Name != save.Name))
            {
                origSave.Screens.Add(save);
            }
            else
            {
                //Do stuff for when it already exists
            }
        }

        foreach(var screenReference in newSave.ScreenReferences)
        {
            var contains = origSave.ScreenReferences.Any(item => item.Name == screenReference.Name);
            if(!contains)
            {
                origSave.ScreenReferences.Add(screenReference);
            }
        }
    }

    private static GlueProjectSave MarkTags(this GlueProjectSave origSave, string tag)
    {
        //Entities
        foreach (var entitySave in origSave.Entities)
        {
            entitySave.Source = tag;
            entitySave.Tags.Clear();
            entitySave.Tags.Add(tag);

            // Eventually need to add this
            //foreach (var rfs in entitySave.ReferencedFiles)
            //{
            //    rfs.Tags.Clear();
            //    rfs.Tags.Add(tag);
            //}
        }

        //Screens
        foreach (var screenSave in origSave.Screens)
        {
            screenSave.Source = tag;
            screenSave.Tags.Clear();
            screenSave.Tags.Add(tag);
        }

        return origSave;
    }
}
