using System;
using System.IO;

using System.Collections.Generic;
using System.Text;

using System.Runtime.Serialization;
using Microsoft.Xna.Framework.Graphics;

using System.Text.Json;
using System.Xml;
using System.Xml.Serialization;

using FlatRedBall;

using AnimationFrame = FlatRedBall.Graphics.Animation.AnimationFrame;

using AnimationChainList = FlatRedBall.Graphics.Animation.AnimationChainList;
using FileManager = FlatRedBall.IO.FileManager;
using FlatRedBall.IO;
using FlatRedBall.Graphics.Texture;
using FlatRedBall.Graphics;



namespace FlatRedBall.Content.AnimationChain
{
    [XmlType("AnimationChainArraySave")]
    public class AnimationChainListSave
    {
#if ANDROID || IOS
        public static bool ManualDeserialization = true;
#else
        // XmlSerializer needs runtime code generation or reflection over members the trimmer removes, so
        // under Native AOT (#2365) .achx loads through the hand-written XElement path instead. This is only
        // the default; assigning the field still overrides it.
        public static bool ManualDeserialization = !System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported;
#endif

        #region Fields

        private List<string> mToRuntimeErrors = new List<string>();

        [XmlIgnore]
        public string FileName
        {
            set { mFileName = value; }
            get { return mFileName; }
        }

        #endregion

        #region Properties

        /// <summary>
        /// The relative master project file that this is a part of. For exxample, the Glue (.glux) file.
        /// This can be used by tools to provide additional functionality.
        /// </summary>
        public string ProjectFile { get; set; }

        [XmlIgnore]
        public List<string> ToRuntimeErrors
        {
            get { return mToRuntimeErrors; }
        }

        [XmlIgnore]
        protected string mFileName;

        /// <summary>
        /// Whether files (usually image files) referenced by this object (and .achx) are
        /// relative to the .achx itself. If false, then file references will be stored as absolute. 
        /// If true, then file reference,s will be stored relative to the .achx itself. This value should
        /// be true so that a .achx can be moved to a different file system or computer and still
        /// have valid references.
        /// </summary>
        public bool FileRelativeTextures = true;

        public FlatRedBall.TimeMeasurementUnit TimeMeasurementUnit;
        public FlatRedBall.Graphics.TextureCoordinateType CoordinateType = Graphics.TextureCoordinateType.UV;

        [XmlElementAttribute("AnimationChain")]
        public List<AnimationChainSave> AnimationChains;

        #endregion

        #region Methods

        #region Constructor

        public AnimationChainListSave() 
        {
            AnimationChains = new List<AnimationChainSave>();
        }

        #endregion

        // The XmlSerializer branch is only taken when ManualDeserialization is false, which is never the
        // default where it would fail (Native AOT), so the trim/AOT warnings it raises are suppressed here.
        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026",
            Justification = "XmlSerializer is only used when ManualDeserialization is false; it defaults to true under Native AOT.")]
        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050",
            Justification = "XmlSerializer is only used when ManualDeserialization is false; it defaults to true under Native AOT.")]
        public static AnimationChainListSave FromFile(string fileName)
        {
            AnimationChainListSave toReturn = null;

            if (IsJsonFileName(fileName))
            {
                // JsonNode parsing does no reflection, so it works the same on Android/iOS
                // (ManualDeserialization) as anywhere else.
                using (Stream stream = FileManager.GetStreamForFile(fileName))
                {
                    toReturn = ParseJson(stream);
                }
            }
            else if (ManualDeserialization)
            {
                toReturn = DeserializeManually(fileName);
            }
            else
            {
                toReturn =
                    FileManager.XmlDeserialize<AnimationChainListSave>(fileName);
            }

            if (FileManager.IsRelative(fileName))
                fileName = FileManager.MakeAbsolute(fileName);

            toReturn.mFileName = fileName;

            return toReturn;
        }

        /// <summary>
        /// Create a "save" object from a regular animation chain list
        /// </summary>
        public static AnimationChainListSave FromAnimationChainList(AnimationChainList chainList)
        {
            AnimationChainListSave achlist = new AnimationChainListSave();
            achlist.FileRelativeTextures = chainList.FileRelativeTextures;
            achlist.TimeMeasurementUnit = chainList.TimeMeasurementUnit;
            achlist.mFileName = chainList.Name;

            List<AnimationChainSave> newChains = new List<AnimationChainSave>(chainList.Count);
            for (int i = 0; i < chainList.Count; i++)
            {
                AnimationChainSave ach = AnimationChainSave.FromAnimationChain(chainList[i], achlist.TimeMeasurementUnit);
                newChains.Add(ach);
                
            }
            achlist.AnimationChains = newChains;

            return achlist;
        }


		public List<string> GetReferencedFiles(RelativeType relativeType)
		{
            
			List<string> referencedFiles = new List<string>();

			foreach (AnimationChainSave acs in this.AnimationChains)
			{

                foreach (AnimationFrameSave afs in acs.Frames)
                {
                    string texture = FileManager.Standardize( afs.TextureName, null, false );

                    if (FileManager.GetExtension(texture).StartsWith("gif"))
                    {
                        texture = FileManager.RemoveExtension(texture) + ".gif";
                    }

                    if (!string.IsNullOrEmpty(texture) && !referencedFiles.Contains(texture))
                    {
                        referencedFiles.Add(texture);
                    }
                }
			}


			if (relativeType == RelativeType.Absolute)
			{
				string directory = FileManager.GetDirectory(FileName);

				for (int i = 0; i < referencedFiles.Count; i++)
				{
					referencedFiles[i] = directory + referencedFiles[i];
				}
			}

			return referencedFiles;
		}


        public void Save(string fileName)
        {           
            

            if (FileRelativeTextures)
            {
                MakeRelative(fileName);
            }

            FileManager.XmlSerialize(this, fileName);
        }


        public AnimationChainList ToAnimationChainList(string contentManagerName)
        {

            return ToAnimationChainList(contentManagerName, true);
        }


        public AnimationChainList ToAnimationChainList(string contentManagerName, bool throwError)
        {
            mToRuntimeErrors.Clear();

            AnimationChainList list = new AnimationChainList();

            list.FileRelativeTextures = FileRelativeTextures;
            list.TimeMeasurementUnit = TimeMeasurementUnit;
            list.Name = mFileName;

            string oldRelativeDirectory = FileManager.RelativeDirectory;

            // Frames nearly always share one texture, and FlatRedBallServices.Load does path
            // standardization and a cache lookup on every call, so load each texture name once.
            var framesGivenTexture = new List<AnimationFrameSave>();

            try
            {
                if (this.FileRelativeTextures)
                {
                    FileManager.RelativeDirectory = FileManager.GetDirectory(mFileName);
                }

                var texturesByName = new Dictionary<string, Texture2D>();
                foreach (AnimationChainSave animationChain in this.AnimationChains)
                {
                    foreach (AnimationFrameSave frameSave in animationChain.Frames)
                    {
                        if (frameSave.mTextureInstance == null && !string.IsNullOrEmpty(frameSave.TextureName))
                        {
                            if (!texturesByName.TryGetValue(frameSave.TextureName, out Texture2D texture))
                            {
                                // A failed load is left to the per-chain conversion below, which reports it.
                                try { texture = FlatRedBallServices.Load<Texture2D>(frameSave.TextureName, contentManagerName); }
                                catch { texture = null; }
                                texturesByName[frameSave.TextureName] = texture;
                            }
                            if (texture != null)
                            {
                                frameSave.mTextureInstance = texture;
                                framesGivenTexture.Add(frameSave);
                            }
                        }
                    }
                }

                foreach (AnimationChainSave animationChain in this.AnimationChains)
                {
                    try
                    {
                        FlatRedBall.Graphics.Animation.AnimationChain newChain = null;

                        newChain = animationChain.ToAnimationChain(contentManagerName, this.TimeMeasurementUnit, this.CoordinateType);

                        newChain.mIndexInLoadedAchx = list.Count;

                        newChain.ParentAchxFileName = mFileName;

                        list.Add(newChain);

                    }
                    catch (Exception e)
                    {
                        mToRuntimeErrors.Add(e.ToString());
                        if (throwError)
                        {
                            throw new Exception("Error loading AnimationChain", e);
                        }
                    }
                }
            }
            finally
            {
                FileManager.RelativeDirectory = oldRelativeDirectory;
                // The save can be converted again for another content manager, so don't keep these.
                foreach (AnimationFrameSave frameSave in framesGivenTexture)
                {
                    frameSave.mTextureInstance = null;
                }
            }

            return list;
        }


        //AnimationChainList ToAnimationChainList(string contentManagerName, TextureAtlas textureAtlas, bool throwError)
        //{
        //    mToRuntimeErrors.Clear();

        //    AnimationChainList list = new AnimationChainList();

        //    list.FileRelativeTextures = FileRelativeTextures;
        //    list.TimeMeasurementUnit = TimeMeasurementUnit;
        //    list.Name = mFileName;

        //    string oldRelativeDirectory = FileManager.RelativeDirectory;

        //    try
        //    {
        //        if (this.FileRelativeTextures)
        //        {
        //            FileManager.RelativeDirectory = FileManager.GetDirectory(mFileName);
        //        }

        //        foreach (AnimationChainSave animationChain in this.AnimationChains)
        //        {
        //            try
        //            {
        //                FlatRedBall.Graphics.Animation.AnimationChain newChain = null;

        //                if (textureAtlas == null)
        //                {
        //                    newChain = animationChain.ToAnimationChain(contentManagerName, this.TimeMeasurementUnit, this.CoordinateType);
        //                }
        //                else
        //                {
        //                    newChain = animationChain.ToAnimationChain(textureAtlas, this.TimeMeasurementUnit);
        //                }
        //                newChain.mIndexInLoadedAchx = list.Count;

        //                newChain.ParentAchxFileName = mFileName;

        //                list.Add(newChain);

        //            }
        //            catch (Exception e)
        //            {
        //                mToRuntimeErrors.Add(e.ToString());
        //                if (throwError)
        //                {
        //                    throw new Exception("Error loading AnimationChain", e);
        //                }
        //            }
        //        }
        //    }
        //    finally
        //    {
        //        FileManager.RelativeDirectory = oldRelativeDirectory;
        //    }

        //    return list;


        //}


        //public AnimationChainList ToAnimationChainList(Graphics.Texture.TextureAtlas textureAtlas)
        //{
        //    return ToAnimationChainList(null, textureAtlas, true);
        //}


        private void MakeRelative(string fileName)
        {
            string oldRelativeDirectory = FileManager.RelativeDirectory;

            string newRelativeDirectory = FileManager.GetDirectory(fileName);
            FileManager.RelativeDirectory = newRelativeDirectory;

            foreach (AnimationChainSave acs in AnimationChains)
            {
                acs.MakeRelative();

            }

            FileManager.RelativeDirectory = oldRelativeDirectory;
        }


        #region JSON (.achj)

        private static bool IsJsonFileName(string fileName) =>
            fileName.EndsWith(".achj", StringComparison.OrdinalIgnoreCase);

        private static readonly byte[] Utf8Bom = { 0xEF, 0xBB, 0xBF };

        private static AnimationChainListSave ParseJson(Stream stream)
        {
            ReadOnlySpan<byte> bytes;
            if (stream is MemoryStream memoryStream && memoryStream.TryGetBuffer(out ArraySegment<byte> buffer))
            {
                bytes = buffer.AsSpan().Slice((int)memoryStream.Position);
            }
            else
            {
                var copy = new MemoryStream();
                stream.CopyTo(copy);
                bytes = copy.GetBuffer().AsSpan(0, (int)copy.Length);
            }
            return ParseJson(bytes);
        }

        // Read with a forward-only Utf8JsonReader rather than a JsonNode tree: building the tree and then
        // looking keys up in it took most of an .achj load, which adds up to seconds in WebAssembly.
        //
        // Property names and defaults match the FlatRedBall Animation Editor's .achj writer (camelCase,
        // AnimationChain.Common in the FlatRedBall2 repo). Keys this class doesn't model (chain "locked") are
        // skipped. A chain's "loop" is read as data only; Sprite playback always loops. A missing or null key,
        // or one holding an object/array where a value is expected, falls back to the same default the XML path uses.
        private static AnimationChainListSave ParseJson(ReadOnlySpan<byte> json)
        {
            if (json.StartsWith(Utf8Bom))
            {
                json = json.Slice(Utf8Bom.Length);
            }

            var reader = new Utf8JsonReader(json);
            reader.Read();
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw new System.Text.Json.JsonException("An .achj file must contain a JSON object.");
            }

            AnimationChainListSave result = new AnimationChainListSave();

            while (NextProperty(ref reader, out string name))
            {
                switch (name)
                {
                    case "fileRelativeTextures":
                        if (IsValue(ref reader)) result.FileRelativeTextures = reader.GetBoolean();
                        break;
                    case "timeMeasurementUnit":
                        if (IsValue(ref reader)) result.TimeMeasurementUnit = (FlatRedBall.TimeMeasurementUnit)Enum.Parse(
                            typeof(FlatRedBall.TimeMeasurementUnit), reader.GetString());
                        break;
                    case "coordinateType":
                        if (IsValue(ref reader)) result.CoordinateType = (TextureCoordinateType)Enum.Parse(
                            typeof(TextureCoordinateType), reader.GetString());
                        break;
                    case "projectFile":
                        if (IsValue(ref reader)) result.ProjectFile = reader.GetString();
                        break;
                    case "animationChains":
                        if (IsArray(ref reader))
                        {
                            while (NextObjectInArray(ref reader))
                            {
                                result.AnimationChains.Add(ParseChainJson(ref reader));
                            }
                        }
                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }

            return result;
        }

        private static AnimationChainSave ParseChainJson(ref Utf8JsonReader reader)
        {
            AnimationChainSave chain = new AnimationChainSave();
            chain.Name = string.Empty;
            chain.PingPong = false;
            chain.Reverse = false;
            // Loop defaults to true, so only an explicit false turns it off.
            chain.Loop = true;

            while (NextProperty(ref reader, out string name))
            {
                switch (name)
                {
                    case "name": chain.Name = ReadString(ref reader) ?? string.Empty; break;
                    case "pingPong": if (IsValue(ref reader)) chain.PingPong = reader.GetBoolean(); break;
                    case "reverse": if (IsValue(ref reader)) chain.Reverse = reader.GetBoolean(); break;
                    case "loop": if (IsValue(ref reader)) chain.Loop = reader.GetBoolean(); break;
                    case "frames":
                        if (IsArray(ref reader))
                        {
                            while (NextObjectInArray(ref reader))
                            {
                                chain.Frames.Add(ParseFrameJson(ref reader));
                            }
                        }
                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }

            return chain;
        }

        private static AnimationFrameSave ParseFrameJson(ref Utf8JsonReader reader)
        {
            AnimationFrameSave frame = new AnimationFrameSave();

            frame.TextureName = string.Empty;
            frame.FrameLength = 0;
            frame.LeftCoordinate = 0;
            frame.RightCoordinate = 1;
            frame.TopCoordinate = 0;
            frame.BottomCoordinate = 1;
            frame.FlipHorizontal = false;
            frame.FlipVertical = false;
            frame.FlipDiagonal = false;
            frame.RelativeX = 0;
            frame.RelativeY = 0;
            frame.Red = null;
            frame.Green = null;
            frame.Blue = null;
            frame.Alpha = null;
            frame.SkipOffsetKeyframe = false;
            frame.SkipColorKeyframe = false;
            frame.OffsetInterpolation = null;
            frame.OffsetEasing = null;
            frame.ColorInterpolation = null;
            frame.ColorEasing = null;
            frame.ScaleX = 1;
            frame.ScaleY = 1;
            frame.SkipScaleKeyframe = false;
            frame.ScaleInterpolation = null;
            frame.ScaleEasing = null;

            while (NextProperty(ref reader, out string name))
            {
                switch (name)
                {
                    case "textureName": frame.TextureName = ReadString(ref reader) ?? string.Empty; break;
                    case "frameLength": if (IsValue(ref reader)) frame.FrameLength = reader.GetSingle(); break;
                    case "leftCoordinate": if (IsValue(ref reader)) frame.LeftCoordinate = reader.GetSingle(); break;
                    case "rightCoordinate": if (IsValue(ref reader)) frame.RightCoordinate = reader.GetSingle(); break;
                    case "topCoordinate": if (IsValue(ref reader)) frame.TopCoordinate = reader.GetSingle(); break;
                    case "bottomCoordinate": if (IsValue(ref reader)) frame.BottomCoordinate = reader.GetSingle(); break;
                    case "flipHorizontal": if (IsValue(ref reader)) frame.FlipHorizontal = reader.GetBoolean(); break;
                    case "flipVertical": if (IsValue(ref reader)) frame.FlipVertical = reader.GetBoolean(); break;
                    case "flipDiagonal": if (IsValue(ref reader)) frame.FlipDiagonal = reader.GetBoolean(); break;
                    case "relativeX": if (IsValue(ref reader)) frame.RelativeX = reader.GetSingle(); break;
                    case "relativeY": if (IsValue(ref reader)) frame.RelativeY = reader.GetSingle(); break;
                    // Stored as signed ints on purpose: negative values subtract under the Add operation.
                    case "red": if (IsValue(ref reader)) frame.Red = reader.GetInt32(); break;
                    case "green": if (IsValue(ref reader)) frame.Green = reader.GetInt32(); break;
                    case "blue": if (IsValue(ref reader)) frame.Blue = reader.GetInt32(); break;
                    case "alpha": if (IsValue(ref reader)) frame.Alpha = reader.GetInt32(); break;
                    case "colorOperation":
                        if (IsValue(ref reader)) frame.ColorOperation = (AnimationFrameColorOperation)Enum.Parse(
                            typeof(AnimationFrameColorOperation), reader.GetString());
                        break;
                    // Keyframe interpolation: curve names are kept as the raw strings so unknown names survive a save.
                    case "skipOffsetKeyframe": if (IsValue(ref reader)) frame.SkipOffsetKeyframe = reader.GetBoolean(); break;
                    case "skipColorKeyframe": if (IsValue(ref reader)) frame.SkipColorKeyframe = reader.GetBoolean(); break;
                    case "offsetInterpolation": frame.OffsetInterpolation = ReadString(ref reader); break;
                    case "offsetEasing": frame.OffsetEasing = ReadString(ref reader); break;
                    case "colorInterpolation": frame.ColorInterpolation = ReadString(ref reader); break;
                    case "colorEasing": frame.ColorEasing = ReadString(ref reader); break;
                    case "scaleX": if (IsValue(ref reader)) frame.ScaleX = reader.GetSingle(); break;
                    case "scaleY": if (IsValue(ref reader)) frame.ScaleY = reader.GetSingle(); break;
                    case "skipScaleKeyframe": if (IsValue(ref reader)) frame.SkipScaleKeyframe = reader.GetBoolean(); break;
                    case "scaleInterpolation": frame.ScaleInterpolation = ReadString(ref reader); break;
                    case "scaleEasing": frame.ScaleEasing = ReadString(ref reader); break;
                    case "shapes":
                        if (reader.TokenType == JsonTokenType.StartObject)
                        {
                            frame.ShapeCollectionSave = ParseShapesJson(ref reader);
                        }
                        else
                        {
                            reader.Skip();
                        }
                        break;
                    case "events":
                        if (IsArray(ref reader))
                        {
                            while (NextObjectInArray(ref reader))
                            {
                                var frameEvent = new FlatRedBall.Graphics.Animation.AnimationFrameEvent { Name = string.Empty };
                                while (NextProperty(ref reader, out string eventPropertyName))
                                {
                                    switch (eventPropertyName)
                                    {
                                        case "name": frameEvent.Name = ReadString(ref reader) ?? string.Empty; break;
                                        case "data": frameEvent.Data = ReadString(ref reader); break;
                                        default: reader.Skip(); break;
                                    }
                                }
                                frame.Events.Add(frameEvent);
                            }
                        }
                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }

            return frame;
        }

        private static global::FlatRedBall.Content.Math.Geometry.ShapeCollectionSave ParseShapesJson(ref Utf8JsonReader reader)
        {
            var shapes = new global::FlatRedBall.Content.Math.Geometry.ShapeCollectionSave();

            while (NextProperty(ref reader, out string name))
            {
                switch (name)
                {
                    case "rectangles":
                        if (IsArray(ref reader))
                        {
                            while (NextObjectInArray(ref reader))
                            {
                                shapes.AxisAlignedRectangleSaves.Add(ParseRectangleJson(ref reader));
                            }
                        }
                        break;
                    case "circles":
                        if (IsArray(ref reader))
                        {
                            while (NextObjectInArray(ref reader))
                            {
                                shapes.CircleSaves.Add(ParseCircleJson(ref reader));
                            }
                        }
                        break;
                    case "polygons":
                        if (IsArray(ref reader))
                        {
                            while (NextObjectInArray(ref reader))
                            {
                                shapes.PolygonSaves.Add(ParsePolygonJson(ref reader));
                            }
                        }
                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }

            return shapes;
        }

        private static global::FlatRedBall.Content.Math.Geometry.AxisAlignedRectangleSave ParseRectangleJson(ref Utf8JsonReader reader)
        {
            var rectangle = new global::FlatRedBall.Content.Math.Geometry.AxisAlignedRectangleSave();
            rectangle.Name = string.Empty;
            rectangle.X = 0;
            rectangle.Y = 0;
            rectangle.Z = 0;
            rectangle.ScaleX = 16;
            rectangle.ScaleY = 16;
            rectangle.Alpha = 1;
            rectangle.Red = 1;
            rectangle.Green = 1;
            rectangle.Blue = 1;
            rectangle.SkipOffsetKeyframe = false;
            rectangle.OffsetInterpolation = null;
            rectangle.OffsetEasing = null;
            rectangle.SkipSizeKeyframe = false;
            rectangle.SizeInterpolation = null;
            rectangle.SizeEasing = null;

            while (NextProperty(ref reader, out string name))
            {
                switch (name)
                {
                    case "name": rectangle.Name = ReadString(ref reader) ?? string.Empty; break;
                    case "x": if (IsValue(ref reader)) rectangle.X = reader.GetSingle(); break;
                    case "y": if (IsValue(ref reader)) rectangle.Y = reader.GetSingle(); break;
                    case "z": if (IsValue(ref reader)) rectangle.Z = reader.GetSingle(); break;
                    case "scaleX": if (IsValue(ref reader)) rectangle.ScaleX = reader.GetSingle(); break;
                    case "scaleY": if (IsValue(ref reader)) rectangle.ScaleY = reader.GetSingle(); break;
                    case "alpha": if (IsValue(ref reader)) rectangle.Alpha = reader.GetSingle(); break;
                    case "red": if (IsValue(ref reader)) rectangle.Red = reader.GetSingle(); break;
                    case "green": if (IsValue(ref reader)) rectangle.Green = reader.GetSingle(); break;
                    case "blue": if (IsValue(ref reader)) rectangle.Blue = reader.GetSingle(); break;
                    case "skipOffsetKeyframe": if (IsValue(ref reader)) rectangle.SkipOffsetKeyframe = reader.GetBoolean(); break;
                    case "offsetInterpolation": rectangle.OffsetInterpolation = ReadString(ref reader); break;
                    case "offsetEasing": rectangle.OffsetEasing = ReadString(ref reader); break;
                    case "skipSizeKeyframe": if (IsValue(ref reader)) rectangle.SkipSizeKeyframe = reader.GetBoolean(); break;
                    case "sizeInterpolation": rectangle.SizeInterpolation = ReadString(ref reader); break;
                    case "sizeEasing": rectangle.SizeEasing = ReadString(ref reader); break;
                    default: reader.Skip(); break;
                }
            }

            return rectangle;
        }

        private static global::FlatRedBall.Content.Math.Geometry.CircleSave ParseCircleJson(ref Utf8JsonReader reader)
        {
            var circle = new global::FlatRedBall.Content.Math.Geometry.CircleSave();
            circle.Name = string.Empty;
            circle.X = 0;
            circle.Y = 0;
            circle.Z = 0;
            circle.Radius = 16;
            circle.Alpha = 1;
            circle.Red = 1;
            circle.Green = 1;
            circle.Blue = 1;
            circle.SkipOffsetKeyframe = false;
            circle.OffsetInterpolation = null;
            circle.OffsetEasing = null;
            circle.SkipSizeKeyframe = false;
            circle.SizeInterpolation = null;
            circle.SizeEasing = null;

            while (NextProperty(ref reader, out string name))
            {
                switch (name)
                {
                    case "name": circle.Name = ReadString(ref reader) ?? string.Empty; break;
                    case "x": if (IsValue(ref reader)) circle.X = reader.GetSingle(); break;
                    case "y": if (IsValue(ref reader)) circle.Y = reader.GetSingle(); break;
                    case "z": if (IsValue(ref reader)) circle.Z = reader.GetSingle(); break;
                    case "radius": if (IsValue(ref reader)) circle.Radius = reader.GetSingle(); break;
                    case "alpha": if (IsValue(ref reader)) circle.Alpha = reader.GetSingle(); break;
                    case "red": if (IsValue(ref reader)) circle.Red = reader.GetSingle(); break;
                    case "green": if (IsValue(ref reader)) circle.Green = reader.GetSingle(); break;
                    case "blue": if (IsValue(ref reader)) circle.Blue = reader.GetSingle(); break;
                    case "skipOffsetKeyframe": if (IsValue(ref reader)) circle.SkipOffsetKeyframe = reader.GetBoolean(); break;
                    case "offsetInterpolation": circle.OffsetInterpolation = ReadString(ref reader); break;
                    case "offsetEasing": circle.OffsetEasing = ReadString(ref reader); break;
                    case "skipSizeKeyframe": if (IsValue(ref reader)) circle.SkipSizeKeyframe = reader.GetBoolean(); break;
                    case "sizeInterpolation": circle.SizeInterpolation = ReadString(ref reader); break;
                    case "sizeEasing": circle.SizeEasing = ReadString(ref reader); break;
                    default: reader.Skip(); break;
                }
            }

            return circle;
        }

        private static global::FlatRedBall.Content.Polygon.PolygonSave ParsePolygonJson(ref Utf8JsonReader reader)
        {
            var polygon = new global::FlatRedBall.Content.Polygon.PolygonSave();
            polygon.Name = string.Empty;
            polygon.X = 0;
            polygon.Y = 0;
            polygon.Z = 0;
            polygon.Alpha = 1;
            polygon.Red = 1;
            polygon.Green = 1;
            polygon.Blue = 1;
            polygon.SkipOffsetKeyframe = false;
            polygon.OffsetInterpolation = null;
            polygon.OffsetEasing = null;
            polygon.SkipPointsKeyframe = false;
            polygon.PointsInterpolation = null;
            polygon.PointsEasing = null;

            var points = new List<global::FlatRedBall.Math.Geometry.Point>();

            while (NextProperty(ref reader, out string name))
            {
                switch (name)
                {
                    case "name": polygon.Name = ReadString(ref reader) ?? string.Empty; break;
                    case "x": if (IsValue(ref reader)) polygon.X = reader.GetSingle(); break;
                    case "y": if (IsValue(ref reader)) polygon.Y = reader.GetSingle(); break;
                    case "z": if (IsValue(ref reader)) polygon.Z = reader.GetSingle(); break;
                    case "alpha": if (IsValue(ref reader)) polygon.Alpha = reader.GetSingle(); break;
                    case "red": if (IsValue(ref reader)) polygon.Red = reader.GetSingle(); break;
                    case "green": if (IsValue(ref reader)) polygon.Green = reader.GetSingle(); break;
                    case "blue": if (IsValue(ref reader)) polygon.Blue = reader.GetSingle(); break;
                    case "skipOffsetKeyframe": if (IsValue(ref reader)) polygon.SkipOffsetKeyframe = reader.GetBoolean(); break;
                    case "offsetInterpolation": polygon.OffsetInterpolation = ReadString(ref reader); break;
                    case "offsetEasing": polygon.OffsetEasing = ReadString(ref reader); break;
                    case "skipPointsKeyframe": if (IsValue(ref reader)) polygon.SkipPointsKeyframe = reader.GetBoolean(); break;
                    case "pointsInterpolation": polygon.PointsInterpolation = ReadString(ref reader); break;
                    case "pointsEasing": polygon.PointsEasing = ReadString(ref reader); break;
                    case "points":
                        if (IsArray(ref reader))
                        {
                            while (NextObjectInArray(ref reader))
                            {
                                float x = 0;
                                float y = 0;
                                while (NextProperty(ref reader, out string pointPropertyName))
                                {
                                    switch (pointPropertyName)
                                    {
                                        case "x": if (IsValue(ref reader)) x = reader.GetSingle(); break;
                                        case "y": if (IsValue(ref reader)) y = reader.GetSingle(); break;
                                        default: reader.Skip(); break;
                                    }
                                }
                                points.Add(new global::FlatRedBall.Math.Geometry.Point(x, y));
                            }
                        }
                        break;
                    default: reader.Skip(); break;
                }
            }

            polygon.Points = points.ToArray();
            return polygon;
        }

        /// <summary>
        /// Advances to the value of the current object's next non-null property. Returns false at the end of the object.
        /// </summary>
        private static bool NextProperty(ref Utf8JsonReader reader, out string name)
        {
            while (true)
            {
                reader.Read();
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    name = null;
                    return false;
                }
                name = reader.GetString();
                reader.Read();
                if (reader.TokenType != JsonTokenType.Null)
                {
                    return true;
                }
            }
        }

        /// <summary>
        /// Advances to the next object in the current array, skipping anything that isn't an object.
        /// Returns false at the end of the array.
        /// </summary>
        private static bool NextObjectInArray(ref Utf8JsonReader reader)
        {
            while (true)
            {
                reader.Read();
                if (reader.TokenType == JsonTokenType.EndArray)
                {
                    return false;
                }
                if (reader.TokenType == JsonTokenType.StartObject)
                {
                    return true;
                }
                reader.Skip();
            }
        }

        /// <summary>
        /// True if the reader is on an array. Otherwise skips the value and returns false.
        /// </summary>
        private static bool IsArray(ref Utf8JsonReader reader)
        {
            if (reader.TokenType == JsonTokenType.StartArray)
            {
                return true;
            }
            reader.Skip();
            return false;
        }

        /// <summary>
        /// True if the reader is on a single value. An object or array is skipped and treated as absent.
        /// </summary>
        private static bool IsValue(ref Utf8JsonReader reader)
        {
            if (reader.TokenType == JsonTokenType.StartObject || reader.TokenType == JsonTokenType.StartArray)
            {
                reader.Skip();
                return false;
            }
            return true;
        }

        // A non-string value is treated as absent rather than throwing, matching how an unrecognized name plays back (snap).
        private static string ReadString(ref Utf8JsonReader reader) =>
            IsValue(ref reader) && reader.TokenType == JsonTokenType.String ? reader.GetString() : null;

        #endregion

        private static AnimationChainListSave DeserializeManually(string fileName)
        {
            AnimationChainListSave toReturn = new AnimationChainListSave();
            System.Xml.Linq.XDocument xDocument = null;

            using (var stream = FileManager.GetStreamForFile(fileName))
            {
                xDocument = System.Xml.Linq.XDocument.Load(stream);
            }

            System.Xml.Linq.XElement foundElement = null;

            foreach (var element in xDocument.Elements())
            {
                if (element.Name.LocalName == "AnimationChainArraySave")
                {
                    foundElement = element;
                    break;
                }
            }

            LoadFromElement(toReturn, foundElement);

            return toReturn;
        }



        private static void LoadFromElement(AnimationChainListSave toReturn, System.Xml.Linq.XElement element)
        {
            foreach (var subElement in element.Elements())
            {
                switch (subElement.Name.LocalName)
                {
                    case "ProjectFile":
                        toReturn.ProjectFile = subElement.Value;
                        break;
                    case "FileRelativeTextures":
                        toReturn.FileRelativeTextures = AsBool(subElement);
                        break;
                    case "TimeMeasurementUnit":
                        toReturn.TimeMeasurementUnit =
                            (TimeMeasurementUnit)Enum.Parse(typeof(TimeMeasurementUnit), subElement.Value, true);
                        break;


                    case "CoordinateType":
                        toReturn.CoordinateType =
                            (TextureCoordinateType)Enum.Parse(typeof(TextureCoordinateType), subElement.Value, true);
                        break;
                    case "AnimationChain":
                        toReturn.AnimationChains.Add(AnimationChainSave.FromXElement(subElement));
                        break;

                }
            }
        }

        internal static bool AsBool(System.Xml.Linq.XElement subElement)
        {
            return bool.Parse(subElement.Value);
        }

        #endregion
    }
}
