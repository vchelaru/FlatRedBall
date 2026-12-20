using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Serialization;
using GlueSaveClasses;

//using System.Windows.Forms;

using System.Collections;
using Newtonsoft.Json;

namespace FlatRedBall.Glue.SaveClasses
{
    #region ResolutionValues Class
    public class ResolutionValues
    {
        public string Name;
        public int Width;
        public int Height;
    }
    #endregion

    #region GlueBookmark Class

    public class GlueBookmark
    {
        public string Name { get; set; }
        public string ImageSource { get; set; }
    }

    #endregion

    public class GlueProjectSave
    {
        #region Constants

        public const string ScreenExtension = "glsj";
        public const string EntityExtension = "glej";

        #endregion

        #region Glux Version

        // Version 0/1 didn't exist
        // Version 2 introduces a partial game class
        // Version 3 has lists associated with factory
        // This is documented here: https://flatredball.com/documentation/tools/glue-reference/glujglux/
        public enum GluxVersions
        {
            PreVersion = 1,
            HasFormsObject = 1, // Not sure if this is exact, but it should be maybe around here. This will make old projects work. It's before 4.
            AddedGeneratedGame1 = 2,
            ListsHaveAssociateWithFactoryBool = 3,
            GumGueHasGetAnimation = 4,
            // Nope, this isn't v4, I checked and it's actually version 14
            //GumHasMIsLayoutSuspendedPublic = 4,
            CsvInheritanceSupport = 5,
            IPositionedSizedObjectInEngine = 5,
            NugetPackageInCsproj = 6,
            // Actually the TileShapeCollection had a CollideAgainstClosest, but the ShapeManager didn't get it until v 17+, so moving this down:
            //ShapeManagerCollideAgainstClosest = 6,
            SupportsEditMode = 7,
            SupportsShapeCollectionAddToManagerMakeAutomaticallyUpdated = 7,
            // this was added late summer 2021
            // There should have been another version
            // inbetween 7 and 8, but there wasn't, and 
            // this introduced a problem found late February '22
            // with collision relationship subcollision generation.
            // Therefore, we'll duplicate ScreensHaveActivityEditMode as a
            // file version for supporting named subcollisions.
            ScreensHaveActivityEditMode = 8,
            SupportsNamedSubcollisions = 8,

            // This was added 5/5/2021, 
            TimeManagerHasDelaySeconds = 8,

            // Added 8/24/2021
            GumTextHasIsBold = 8,

            GlueSavedToJson = 9,
            IEntityInFrb = 10,
            SeparateJsonFilesForElements = 11,
            // This was added long ago, but a new version 
            // is being created here to not surprise existing
            // games with a double-animation call
            GumSupportsAchxAnimation = 12,
            // Added Feb 28, 2022
            StartupInGeneratedGame = 13,
            RemoveAutoLocalizationOfVariables = 14,
            GumHasMIsLayoutSuspendedPublic = 14, // not exact, but close enough. Was added March 3, 2022
            SpriteHasUseAnimationTextureFlip = 15,
            RemoveIsScrollableEntityList = 16,
            // Not exact, but close enough to help address issues:
            HasGetGridLine = 17,
            // also not exact, but close enough:
            HasScreenManagerAfterScreenDestroyed = 17,
            ScreenManagerHasPersistentPolygons = 17,
            ShapeManagerCollideAgainstClosest = 17,

            SpriteHasTolerateMissingAnimations = 18,
            AnimationLayerHasName = 19,
            IPlatformer = 19,
            GumDefaults2 = 20,
            IStackableInEngine = 21,
            ICollidableHasItemsCollidedAgainst = 22,
            CollisionRelationshipManualPhysics = 23,
            GumSupportsStackSpacing = 24,
            CollisionRelationshipsSupportMoveSoft = 25,
            GeneratedCameraSetupFile = 26,
            ShapeCollectionHasMaxAxisAlignedRectanglesRadiusX = 27,
            AutoNameCollisionListsAsSingle = 28,

            // Added retroactively to address problem with project template:
            GumHasIgnoredByParentSize = 29,

            GumTextObjectsUpdateTextWith0ChildDepth = 29,
            HasFrameworkElementManager = 30,
            HasGumSkiaElements = 31,
            ITiledTileMetadataInFrb = 32,
            DamageableHasHealth = 33,
            HasGame1GenerateEarly = 34,
            ICollidableHasObjectsCollidedAgainst = 35,
            HasIRepeatPressableInput = 36,
            AllTiledFilesGenerated = 37,
            RemoveRedundantDerivedData = 38,
            GraphicalUiElementProtectedAnimationProperties = 39,
            GraphicalUiElementINotifyPropertyChanged = 40,
            GumTextObjectsHaveTextOverflowProperties = 41,

            // introduced June 17, 2023
            // TileShapeCollectionIsICollidable
            // is being added retroactively to support
            // TileShapeCollections included in ICollidable
            TileShapeCollectionIsICollidable = 42,
            TileShapeCollectionAddToLayerSupportsAutomaticallyUpdated = 42,
            ISongInFrb = 43,
            RendererHasExternalEffectManager = 44,
            SpriteHasSetCollisionFromAnimation = 45,
            HasIGumScreenOwner = 46,
            ScreenIsINameable = 47,
            SpriteManagerHasInsertLayer = 48,
            GumUsesSystemTypes = 49,
            // Technically this isn't referencing GumCommon project, but it's referencing code from GumCommon
            GumCommonCodeReferencing = 50,
            GumTextSupportsBbCode = 51,
            DamageDealingToggles = 52,

            VariantsInsteadOfTypes = 53,
            
            // February 23, 2023
            ITopDownEntity = 54,

            // March 23, 2024
            CaseSensitiveLoading = 55,

            // April 8, 2024
            ScreensHaveDefaultLayer = 56,

            // August 10, 2024
            HasFrbServicesGraphicsDeviceManager = 57,

            // August 17, 2024
            ShapeCollectionHasLastCollisionCallDeepCheckCount = 58,

            // August 25, 2024
            ScreenHasCancellationToken = 59,

            // August 29, 2024
            GameCanStartInEditMode = 60,

            // November 16, 2024
            // Gum RenderingLibrary has RenderableCloneLogic
            GumHasRenderableCloneLogic = 61,

            // November 26, 2024
            ShapeCollectionHasIsPointOnOrInside = 62,

            // March 9, 2025
            AudioManagerStopSongTakesBool = 63,
            // Also December 27, 2024
            GraphicalUiElementRemoveFromManagersIsVirtual = 63,

            // Feburary 2, but added as a version on May 19, 2025
            GumVisualHasRenderTarget = 64,
            // Added around April 4, 2025, so adding this as the same version:
            GumNineSliceHasAnimate = 64,
            // and also March 15, 2025
            ObsoleteGumDimensionUnitTypes = 64,

            // October 10, 2025
            GumHasIRenderTargetTextureReferencer = 65,

            // January 29, 2026
            GumHasGueVirtualIsPointInside = 66,
            // January 17, 2026 - shipped before version 66 was cut, but missed being gated.
            // Added retroactively at the same version so upgrading to 66 brings both changes in.
            PositionedNodeHasTag = 66,

            // March 15, 2026
            NineSliceHasTilingMiddleSections = 67,

            // July 26, 2026 - Gum's CustomSetPropertyOnRenderable.cs declares FRB-only
            // ISpriteRuntime/INineSliceRuntime/IContainerRuntime/IPolygonRuntime interfaces
            // (#3731) that Glue's generated Sprite/NineSlice/Container/Polygon runtimes can
            // now implement.
            GumHasFrbRuntimeInterfaces = 68,

            // August 20, 2026 - AnimationChainList has ReplaceValues, which the .achx global-content
            // reload codegen now calls to update an existing instance in place (instead of reassigning
            // the field to a new instance, which live objects like Sprites had already grabbed a
            // reference away from).
            AnimationChainListHasReplaceValues = 69,

            // August 25, 2026 - Platformer collision relationships (PlatformerSolidCollision/
            // PlatformerCloudCollision) generate a CollisionFunction that references the relationship's
            // new ApplyPhysics delegate (Func<First,Second,bool>), letting user code decide per-collision
            // whether platformer physics is applied. Gated because ApplyPhysics is a new engine-side
            // property on the Delegate*Relationship classes.
            PlatformerCollisionSupportsApplyPhysicsDelegate = 70,

            // September 11, 2026 - the existing "Set Collision From Animation" checkbox now also works on
            // non-ICollidable entities. At this version, Glue calls the new Sprite.SyncShapesFromAnimation
            // instead of Sprite.SetCollisionFromAnimation: an existing shape (matched by name) only has its
            // values updated - Collision membership is never touched, since that's already controlled by
            // the shape's own IncludeInICollidable setting - and a newly-created shape is added to Collision
            // only when the entity is ICollidable, same as the old method's behavior. Gated because it's a
            // new engine-side Sprite method.
            SpriteHasSyncShapesFromAnimation = 72,
            // ScreenManager.ScreenLoadExceptionOccurred (subscribed to by the embedded GlueControlManager.cs)
            // landed after the engine's version-70 bump without a bump of its own, so an engine reporting 70
            // may or may not have it. 72 is the first syntax version guaranteed to.
            ScreenManagerHasScreenLoadExceptionOccurred = 72,
            // September 15, 2026 - PositionedObjectGueWrapper.GetOrCreateEntityAttachmentZoomLayer (in
            // GumCore.*.dll) is what the embedded CameraLogic.cs zooms entity-attached Gum content through in
            // edit mode. Gated because it's a new engine-side member: a project on an older GumCore dll fails
            // with CS0117 on CameraLogic.Generated.cs otherwise.
            GumWrapperHasEntityAttachmentZoomLayer = 73,
            // September 21, 2026 - GumIdb.Generated.cs registers component-to-Forms associations through
            // FrameworkElement.DefaultFormsTemplates (a VisualTemplate per control) instead of the
            // [Obsolete] DefaultFormsComponents dictionary, which warned CS0618 in every generated project
            // (#2332). DefaultFormsTemplates has been in Gum since March 2025, so no new version is needed;
            // sharing 73 keeps the old line for projects that haven't upgraded yet.
            GumFrameworkElementHasDefaultFormsTemplates = 73,

            // October 9, 2026 - AnimationChainListSave.FromFile reads .achj (the JSON twin of .achx written by
            // the FlatRedBall Animation Editor), so FlatRedBallServices.Load<AnimationChainList> can load one.
            // Gated because the generated load code is unchanged: on an older engine an .achj fails at runtime
            // with an XML parse error instead of at edit time, so Glue only treats .achj as an
            // AnimationChainList file at or above this version.
            AchjAnimationFiles = 74,

            // October 13, 2026 - the Gum runtime reads JSON Gum projects (.gumj with .gusj/.gucj/.gutj/.behj/.ganj
            // elements). Gated because the generated load code is unchanged: on an older Gum runtime a .gumj fails
            // at startup with an XML parse error instead of at edit time, so Glue only treats the JSON Gum
            // extensions as Gum files at or above this version.
            GumJsonProjects = 75,

            // October 18, 2026 - ScreenManager.RegisterScreenFactory exists, and Game1.Generated.cs registers a
            // factory for every non-abstract screen so screens are created by name without reflection (Native AOT
            // and trimming remove constructors that only Assembly.GetType + Activator reach). Gated because it
            // is a new engine member: a project on an older engine dll fails with CS0117 on Game1.Generated.cs.
            ScreenManagerHasRegisterScreenFactory = 76,

            // October 18, 2026 - TreeViewLogic looks up FrameworkElement.DefaultFormsTemplates[typeof(TreeViewItem)]
            // before the obsolete DefaultFormsComponents, so GumIdb.Generated.cs registers TreeViewItem through
            // a VisualTemplate like every other control. Folded into 76 (not yet released) rather than adding 77.
            // Gated because an older engine dll's TreeViewLogic only reads DefaultFormsComponents for its item
            // type, so a template-only registration would throw "does not have an entry for TreeViewItem".
            GumTreeViewItemHasDefaultFormsTemplate = 76,

            // October 18, 2026 - Entity factories carry a [DynamicDependency] that keeps the entity's public fields
            // and properties (TileEntityInstantiator assigns Tiled object properties to them by name through
            // LateBinder, which Native AOT and trimming otherwise remove). Gated because the attribute needs .NET 5
            // or newer: a project on an older target framework fails with CS0234 in the factory.
            FactoriesKeepEntityMembers = 77,

            // October 18, 2026 - Game1.Generated.cs registers every entity factory with FactoryManager.Register so
            // factories are found by entity name without reflection (Native AOT and trimming remove the constructors
            // and Self properties that Assembly.GetTypes + GetConstructor + GetProperty reach, so Tiled entities were
            // never created). FactoryManager is generated into the game project, not part of the engine. Gated so
            // older projects keep their existing generated output, and because the registry code uses attributes
            // that need .NET 5 or newer.
            EntityFactoryRegistry = 78,

            // November 21, 2026 - FlatRedBallServices.Load<SequenceList> reads a .seqj (named sequences that play
            // animation chains from .achx/.achj files on several sprites at once). Gated because the generated load
            // code names SequenceList, a type an older engine dll doesn't have: the project would fail to compile
            // (CS0234) instead of Glue refusing the file at edit time.
            SeqjSequenceFiles = 79,

            // December 20, 2026 - Every CSV-generated class gets a typed Clone() that copies its List<T> fields, so a
            // row can be copied without FileManager.CloneObject (an XmlSerializer round trip Native AOT can't run).
            // Folded into 79 (not yet released). Gated because a user partial that already defines Clone() would
            // stop compiling (CS0111).
            CsvClassesHaveClone = 79,

            // December 20, 2026 - Generated ContainerRuntime exposes RenderTargetRefreshMode and RefreshRenderTarget,
            // so a render-target container can cache its baked image instead of re-rendering its children every
            // frame. Gated because the generated code names RenderTargetRefreshMode, which older GumCore dlls lack.
            GumContainerRenderTargetRefreshMode = 80,

            // Stop! If adding an entry here, modify SyntaxVersionAttribute on FlatRedBallServices
            // and LatestVersion down below
            // and update the docs
        }

        #endregion

        #region Versions

        public const int LatestVersion = (int)GluxVersions.GumContainerRenderTargetRefreshMode;

        public int FileVersion { get; set; }

        // Clamps to the referenced engine dll's syntax version when it's older than LatestVersion.
        public static int GetFileVersionForNewProject(int? engineDllSyntaxVersion)
        {
            if (engineDllSyntaxVersion.HasValue && engineDllSyntaxVersion.Value < LatestVersion)
            {
                return engineDllSyntaxVersion.Value;
            }
            return LatestVersion;
        }

        #endregion

        #region Camera Fields
        // April 2017 - adding replacement for these, eventually should get removed:
        public bool In2D = true;
        public bool RunFullscreen = false;


        public bool SetResolution = false;
        public int ResolutionWidth = 800;
        public int ResolutionHeight = 600;

        public bool SetOrthogonalResolution = false;
        public int OrthogonalWidth = 800;
        public int OrthogonalHeight = 600;


        #endregion

        #region Screens / Entities

        public List<ScreenSave> Screens = new List<ScreenSave>();

        public List<EntitySave> Entities = new List<EntitySave>();

        public List<GlueElementFileReference> ScreenReferences { get; set; } = new List<GlueElementFileReference>();
        public List<GlueElementFileReference> EntityReferences { get; set; } = new List<GlueElementFileReference>();

        #endregion

        #region Global Files

        public List<ReferencedFileSave> GlobalFiles = new List<ReferencedFileSave>();

        // Even though these never appear in the saved json on disk, they need to be serialized
        // so that the clone can be properly created, so it an't be ignored.
        // [JsonIgnore]
        /// <summary>
        /// A temporary storage of wildcard patterns. When a file is saved to disk, wildcard patterns
        /// are saved as regular files, but when the file is loaded, these patterns are stored in this list
        /// and the resolved files are stored in GlobalFiles.
        /// </summary>
        public List<ReferencedFileSave> GlobalFileWildcards = new List<ReferencedFileSave>();

        public GlobalContentSettingsSave GlobalContentSettingsSave = new GlobalContentSettingsSave();

        #endregion

        #region Bookmarks

        public List<GlueBookmark> Bookmarks { get; set; } = new List<GlueBookmark>();


        #endregion

        #region FlatRedBall 2

        /// <summary>
        /// Whether Glue generates code for this project. Only meaningful for FlatRedBall 2 projects -
        /// FRB1 code generation is mandatory and always ignores this. Off by default: an FRB2 game runs
        /// entirely from this JSON via runtime reflection, so a project only needs this once it wants
        /// typed accessors instead of string-based lookups.
        /// </summary>
        public bool GenerateCode { get; set; }

        #endregion

        #region Fields / Properties

        public GluxPluginData PluginData
        {
            get;
            set;
        } = new GluxPluginData();

        public List<PropertySave> Properties = new List<PropertySave>();
        public bool ShouldSerializeProperties()
        {
            return Properties != null && Properties.Count != 0;
        }



        public List<string> SyncedProjects = new List<string>();

        public string StartUpScreen;

        public List<ResolutionValues> ResolutionPresets = new List<ResolutionValues>();


        public PerformanceSettingsSave PerformanceSettingsSave = new PerformanceSettingsSave();

        public List<string> IgnoredDirectories = new List<string>();


        public List<CustomClassSave> CustomClasses = new List<CustomClassSave>();

        public bool ApplyToFixedResolutionPlatforms = true;


        public string ExternallyBuiltFileDirectory = "../../";


        public string CustomGameClass;

        // This is a new class added in early 2017 to give more control over cameras.
        // But we don't want to automatically update all projects to this.
        // If this is null, then Glue knows to use the old settings. If this is not null,
        // Glue knows to use the new settings. Eventually we'll just "new" this right here, but
        // in the meantime, Glue code will new it in ProjectLoader.
        public DisplaySettings DisplaySettings { get; set; }

        public List<DisplaySettings> AllDisplaySettings { get; set; }
        = new List<DisplaySettings>();

        // As of March 18, 2022, this has been removed. It's very buggy and it should probably get removed from Glue altogether.
        // Old projects will still use it, but not new ones.
        public bool UsesTranslation { get; set; }

        /// <summary>
        /// Whether to generate the base Type class for all base screens and entities. If false, these will not be generated.
        /// </summary>
        public bool SuppressBaseTypeGeneration { get; set; }

        public bool IsSuppressingRefreshUnreferencedFiles { get; set; }

        public bool IsSuppressingAutomaticErrorChecking { get; set; }

        // Any new properties here must be added such that they are in their default state to preserve backwards compatabilty
        // For example, if adding a bool variable here, the value must be false so that old projects have the value set to false
        // Do not use a default value other than the default value of the type (false for bool, 0 for int, etc.) because the JSON
        // is serialized to omit defaults.

        #endregion

        #region Methods

        public List<ReferencedFileSave> GetAllReferencedFiles()
        {
            List<ReferencedFileSave> allFiles = new List<ReferencedFileSave>();

            for (int i = 0; i < Entities.Count; i++)
            {
                EntitySave entitySave = Entities[i];

                for (int j = 0; j < entitySave.ReferencedFiles.Count; j++)
                {
                    ReferencedFileSave rfs = entitySave.ReferencedFiles[j];
                    allFiles.Add(rfs);
                }
            }

            for (int i = 0; i < Screens.Count; i++)
            {
                ScreenSave screenSave = Screens[i];

                for (int j = 0; j < screenSave.ReferencedFiles.Count; j++)
                {
                    ReferencedFileSave rfs = screenSave.ReferencedFiles[j];
                    allFiles.Add(rfs);
                }
            }

            for (int i = 0; i < GlobalFiles.Count; i++)
            {
                ReferencedFileSave rfs = GlobalFiles[i];
                allFiles.Add(rfs);
            }

            return allFiles;

        }

        public GlueElement GetElement(string elementName)
        {
            GlueElement retval;

            retval = GetScreenSave(elementName);

            if (retval == null)
            {
                retval = GetEntitySave(elementName);
            }

            return retval;
        }

        public ScreenSave GetScreenSave(string screenName)
        {
            if (!string.IsNullOrEmpty(screenName))
            {
                // We don't know what project is using the Glue classes, and it may prefer
                // forward slashes or back slashes.  Therefore we should tolerate either when
                // making comparisons
                screenName = screenName.Replace('/', '\\');

                for (int i = 0; i < Screens.Count; i++)
                {
                    var screenSave = Screens[i];

                    if (screenSave.Name.Replace('/', '\\') == screenName)
                    {
                        return screenSave;
                    }
                }
            }
            return null;
        }

        public EntitySave GetEntitySave(string entityName)
        {
            if (!string.IsNullOrEmpty(entityName))
            {
                // We don't know what project is using the Glue classes, and it may prefer
                // forward slashes or back slashes.  Therefore we should tolerate either when
                // making comparisons
                entityName = entityName.Replace('/', '\\');

                for (int i = 0; i < Entities.Count; i++)
                {
                    EntitySave entitySave = Entities[i];

                    if (entitySave.Name.Replace('/', '\\') == entityName)
                    {
                        return entitySave;
                    }
                }
            }
            return null;
        }

        public CustomClassSave GetCustomClass(string customClassName)
        {
            foreach (CustomClassSave ccs in CustomClasses)
            {
                if (ccs.Name == customClassName)
                {
                    return ccs;
                }
            }

            return null;
        }

        /// <summary>
        /// Gets the CustomClassSave referencing the argument file name - the file name will be
        /// the name of a ReferencedFileSave and not absolute.
        /// </summary>
        /// <param name="fileName">The file name, such as GlobalContent/File.csv</param>
        /// <returns>The found CustomClassSave, or null if no matches are found.</returns>
        public CustomClassSave GetCustomClassReferencingFile(string fileName)
        {

            foreach (CustomClassSave ccs in CustomClasses)
            {
                if (ccs.CsvFilesUsingThis.Contains(fileName))
                {
                    return ccs;
                }
            }

            return null;
        }

        public void FixBackSlashSourcefiles()
        {
            List<string> names = new List<string>();
            foreach (EntitySave entitySave in Entities)
            {
                foreach (NamedObjectSave nos in entitySave.NamedObjects)
                {
                    if (nos.SourceFile != null)
                    {
                        nos.SourceFile = nos.SourceFile.Replace('\\', '/');
                    }
                }
            }


            foreach (ScreenSave screenSave in Screens)
            {
                foreach (NamedObjectSave nos in screenSave.NamedObjects)
                {
                    if (nos.SourceFile != null)
                    {
                        nos.SourceFile = nos.SourceFile.Replace('\\', '/');
                    }
                }
            }
        }

        private void FixReferencedFileSaveBackSlashes()
        {
            foreach (EntitySave entitySave in Entities)
            {
                List<ReferencedFileSave> rfsList = entitySave.ReferencedFiles;

                FixReferencedFileBackSlash(rfsList);
            }

            foreach (ScreenSave screenSave in Screens)
            {
                List<ReferencedFileSave> rfsList = screenSave.ReferencedFiles;

                FixReferencedFileBackSlash(rfsList);
            }

            FixReferencedFileBackSlash(GlobalFiles);
        }

        public void FixReferencedFileBackSlash(List<ReferencedFileSave> rfsList)
        {
            System.Threading.Tasks.Parallel.ForEach(rfsList, (rfs) =>

            //foreach (ReferencedFileSave rfs in rfsList)
            {
                rfs.SetNameNoCall(rfs?.Name.Replace("\\", "/"));
            });
        }

        public void SortScreens()
        {
            Screens.Sort(CompareScreenSaves);
        }

        private static int CompareScreenSaves(ScreenSave ss1, ScreenSave ss2)
        {
            return ss1.Name.CompareTo(ss2.Name);
        }

        public void UpdateIfTranslationIsUsed()
        {
            // Update March 18, 2022
            // This is set to false because
            // there is no good control over
            // localization. There can be lots
            // of string variables in Glue, and
            // when a localization DB is added, the
            // string translation is unexpected, and 
            // very difficult to track. Instead, we should
            // just let it happen at the code and Gum level.
            UsesTranslation = false;
            if(this.FileVersion < (int)GluxVersions.RemoveAutoLocalizationOfVariables)
            {
                List<ReferencedFileSave> allReferencedFiles = GetAllReferencedFiles();
                foreach (ReferencedFileSave rfs in allReferencedFiles)
                {
                    if (rfs.IsDatabaseForLocalizing)
                    {
                        UsesTranslation = true;
                        break;
                    }
                }
            }
        }


        public GlueElement GetElementContaining(StateSave stateSave)
        {
            foreach (EntitySave entitySave in Entities)
            {
                foreach (StateSave containedStateSave in entitySave.AllStates)
                {
                    if (containedStateSave == stateSave)
                    {
                        return entitySave;
                    }
                }
            }


            foreach (ScreenSave screenSave in Screens)
            {
                foreach (StateSave containedStateSave in screenSave.AllStates)
                {
                    if (containedStateSave == stateSave)
                    {
                        return screenSave;
                    }
                }
            }

            return null;


        }

        #endregion
    }
}
