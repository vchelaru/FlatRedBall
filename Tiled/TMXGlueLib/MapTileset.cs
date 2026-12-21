using System.Collections.Generic;
using System.Xml.Serialization;
using System.Threading.Tasks;
using System.Collections.Concurrent;
using FlatRedBall.IO;
using System.IO;
using System.Linq;

namespace TMXGlueLib
{
    /// <remarks/>
    [XmlType(AnonymousType = true)]
// ReSharper disable InconsistentNaming
    [XmlRoot("mapTileset")]
    public class Tileset
// ReSharper restore InconsistentNaming
    {
        #region Fields/Properties

        /// <remarks/>
        [XmlElement("image")]
        public TilesetImage[] Images
        {
            get
            {
                return this._imageField;
            }
            set
            {
                if (this._imageField == null || this._imageField.Length == 0)
                {
                    this._imageField = value;
                }
            }
        }
        public bool ShouldSerializeImage()
        {
            return string.IsNullOrEmpty(this.Source);
        }



        private TilesetImage[] _imageField;

        private mapTilesetTileOffset[] _tileOffsetField;

        [XmlAttribute("version")]
        public string Version { get; set; }

        [XmlAttribute("tiledversion")]
        public string TiledVersion { get; set; }

        [XmlAttribute("tilecount")]
        public int TileCount { get; set; }


        [XmlAttribute("columns")]
        public int Columns { get; set; }

        private string _sourceField;

        [XmlIgnore]
        public string SourceDirectory
        {
            get
            {
                if (_sourceField != null && _sourceField.Contains("\\"))
                {
                    // add 1 to include the ending directory
                    return _sourceField.Substring(0, _sourceField.LastIndexOf('\\') + 1);
                }
                else
                {
                    return ".";
                }
            }
        }

        public static bool ShouldLoadValuesFromSource = true;

        /// <summary>
        /// Whether a missing/unreadable shared tsx file should throw a FileNotFoundException (the default,
        /// existing behavior - some callers want to surface this as a real error) or be tolerated by leaving
        /// this one Tileset's values (Tiles, Images, etc.) at their defaults and continuing. Only consulted
        /// when <see cref="ShouldLoadValuesFromSource"/> is true - unlike that flag, this does not skip
        /// loading every tileset, only degrades the specific one whose source could not be found.
        /// </summary>
        public static bool ShouldThrowOnMissingSource = true;

        [XmlAttribute("source")]
        public string Source
        {
            get
            {
                return _sourceField;
            }
            set
            {
                this._sourceField = value;

                if (ShouldLoadValuesFromSource)
                {
                    LoadValuesFromSource();
                }
            }
        }

        [XmlIgnore]
        public bool IsShared
        {
            get
            {
                return !string.IsNullOrEmpty(Source);
            }
        }

        /// <summary>
        /// Combines a directory with a file path read from a .tmx or .tsx. Tiled usually writes these relative
        /// to the referencing file, but they can be absolute, in which case the directory is ignored.
        /// </summary>
        public static string CombineWithDirectory(string directory, string filePath)
        {
            return FileManager.IsRelative(filePath) ? directory + filePath : filePath;
        }

        /// <summary>
        /// The path of this tileset's .tsx, given the directory of the .tmx referencing it. Null if the tileset is embedded.
        /// </summary>
        public string GetSourceFilePath(string tmxDirectory)
        {
            return IsShared ? CombineWithDirectory(tmxDirectory, Source) : null;
        }

        /// <summary>
        /// The directory this tileset's image sources are relative to: the .tsx's directory for a shared tileset,
        /// otherwise the .tmx's directory.
        /// </summary>
        public string GetImageDirectory(string tmxDirectory)
        {
            if (!IsShared)
            {
                return tmxDirectory;
            }
            var sourceFile = GetSourceFilePath(tmxDirectory);
            var lastSlash = System.Math.Max(sourceFile.LastIndexOf('/'), sourceFile.LastIndexOf('\\'));
            return lastSlash == -1 ? "" : sourceFile.Substring(0, lastSlash + 1);
        }

        /// <summary>
        /// The path of this tileset's first image, given the directory of the .tmx referencing it.
        /// </summary>
        public string GetImageFilePath(string tmxDirectory)
        {
            return CombineWithDirectory(GetImageDirectory(tmxDirectory), Images[0].Source);
        }


        /// <remarks/>
        [XmlElement("tileoffset")]
        public mapTilesetTileOffset[] Tileoffset
        {
            get
            {
                return this._tileOffsetField;
            }
            set
            {
                if (this._tileOffsetField == null || this._tileOffsetField.Length == 0)
                {
                    this._tileOffsetField = value;
                }
            }
        }


        [XmlArray("terraintypes")]
        public List<mapTilesetTerrain> terraintypes = new List<mapTilesetTerrain>();

        public bool ShouldSerializeterraintypes()
        {
            return string.IsNullOrEmpty(this.Source);
        }

        [XmlElement("tile")]
        public List<mapTilesetTile> Tiles = new List<mapTilesetTile>();
        public bool ShouldSerializeTiles()
        {
            return string.IsNullOrEmpty(this.Source);
        }
        //{
        //    get
        //    {
        //        return this.tileField;
        //    }
        //    set
        //    {
        //        if (this.tileField != null && this.tileField.Length > 0)
        //        {
        //            return;
        //        }
        //        else
        //        {
        //            this.tileField = value;
        //        }
        //    }
        //}

        public void RefreshTileDictionary()
        {
            _tileDictionaryField = null;
        }


        private IDictionary<uint, mapTilesetTile> _tileDictionaryField;

        /// <summary>
        /// Dictionary containing the tiles where the key is the tile.id. This makes searching
        /// for tiles by id faster than a .Where call.
        /// </summary>
        [XmlIgnore]
        public IDictionary<uint, mapTilesetTile> TileDictionary
        {
            get
            {
                lock (this)
                {
                    if (_tileDictionaryField == null)
                    {
                        _tileDictionaryField = new ConcurrentDictionary<uint, mapTilesetTile>();

                        if (Tiles != null)
                        {
                            //Parallel.ForEach(tile, (t) =>
                            //            {
                            //                if (t != null && !tileDictionaryField.ContainsKey((uint)t.id + 1))
                            //                {
                            //                    tileDictionaryField.Add((uint)t.id + 1, t);
                            //                }
                            //            });

                            foreach (var t in Tiles)
                            {

                                // November 11, 2017 - why is this "+1"?
                                // That's confusing. Is it because in the old days 
                                // it was hardcoded to be the ID of the tile including the offset?
                                // for multiple tilesets the offset won't be 1...
                                //uint key = (uint)t.id + 1;
                                uint key = (uint)t.id;
                                if (!_tileDictionaryField.ContainsKey(key))
                                {
                                    _tileDictionaryField.Add(key, t);
                                }
                            }
                        }

                        return _tileDictionaryField;

                    }
                    else
                    {
                        return _tileDictionaryField;
                    }
                }

            }
        }



        /// <remarks/>
        [XmlAttribute("firstgid")]
        public uint Firstgid
        {
            get;
            set;
        }

        /// <remarks/>
        [XmlAttribute("name")]
        public string Name
        {
            get;
            set;
        }

        public bool ShouldSerializeName()
        {
            return string.IsNullOrEmpty(this.Source);
        }

        /// <remarks/>
        [XmlAttribute("tilewidth")]
        public int Tilewidth
        {
            get;
            set;
        }

        public bool ShouldSerializeTilewidth()
        {
            return string.IsNullOrEmpty(this.Source);
        }

        /// <remarks/>
        [XmlAttribute("tileheight")]
        public int Tileheight
        {
            get;
            set;
        }

        public bool ShouldSerializeTileheight()
        {
            return string.IsNullOrEmpty(this.Source);
        }

        /// <remarks/>
        [XmlAttribute("spacing")]
        public int Spacing
        {
            get;
            set;
        }

        public bool ShouldSerializeSpacing()
        {
            return string.IsNullOrEmpty(this.Source);
        }

        /// <remarks/>
        [XmlAttribute("margin")]
        public int Margin
        {
            get;
            set;
        }

        public bool ShouldSerializeMargin()
        {
            return string.IsNullOrEmpty(this.Source);
        }

        public List<wangset> wangsets { get; set; } = new List<wangset>();


        #endregion

        private void LoadValuesFromSource()
        {
            if (!string.IsNullOrEmpty(this._sourceField))
            {
                _sourceField = _sourceField.Replace("/", "\\");

                tileset xts = null;

                if(_sourceField.EndsWith(".json"))
                {
                    throw new System.InvalidOperationException(
                        $"Could not load tileset {_sourceField} because it uses the .json format which is currently not supported. Try saving your tileset as tsx instead of json.");
                }
                string fileAttemptedToLoad = _sourceField;
                if (FileManager.IsRelative(_sourceField))
                {
                    fileAttemptedToLoad = FileManager.RemoveDotDotSlash( FileManager.RelativeDirectory + _sourceField);
                }

                try
                {

                    xts = LoadTilesetWithRetryOnTransientParseFailure(fileAttemptedToLoad);
                }
                catch (FileNotFoundException)
                {
                    if (!ShouldThrowOnMissingSource)
                    {
                        // Leave this Tileset's values (Tiles, Images, etc.) at their defaults and move on -
                        // one map can reference several tilesets, and a caller that opted into this should
                        // still get everything from the tilesets that did load.
                        return;
                    }

                    string message = "Could not find the shared tsx file \n" + fileAttemptedToLoad +
                        "\nIf this is a relative file name, then the loader will use " +
                        "the FileManager's RelativeDirectory to make the file absolute.  Therefore, be sure to set the FileManger's RelativeDirectory to the file represented by " +
                        "this fileset before setting this property if setting this property manually.\n\nIf you are loading this TMX in a tool and you do not want to recursively" +
                        "load all content, then set Tileset.ShouldLoadValuesFromSource to false prior to loading.";


                    throw new FileNotFoundException(message);
                }

                if (xts.image != null)
                {

                    Images = new TilesetImage[xts.image.Length];

                    Parallel.For(0, xts.image.Length, count =>
                    {
                        this.Images[count] = new TilesetImage
                        {
                            Source = xts.image[count].source,
                            height = xts.image[count].height != 0 ? xts.image[count].height : xts.tileheight,
                            width = xts.image[count].width != 0 ? xts.image[count].width : xts.tilewidth
                        };
                    });
                }
                this.Name = xts.name;
                this.Margin = xts.margin;
                this.Spacing = xts.spacing;
                this.Tileheight = xts.tileheight;
                this.Tilewidth = xts.tilewidth;
                this.Tiles = xts.tile;

                this.Version = xts.Version;
                this.TiledVersion = xts.TiledVersion;
                this.Columns = xts.Columns;
                this.TileCount = xts.TileCount;

                this.wangsets = xts.wangsets;
            }
        }

        /// <summary>
        /// Glue's file watcher (and the runtime's own file-watch hot reload) can react to a .tsx changing
        /// on disk and re-read it while an external tool (e.g. an editor) is still mid-write. A truncated
        /// or momentarily-empty read fails XML parsing (XmlException wrapped in InvalidOperationException)
        /// even though the file is about to become valid, so a short bounded retry is given before treating
        /// the parse failure as permanent.
        /// </summary>
        private static tileset LoadTilesetWithRetryOnTransientParseFailure(string fileName)
        {
            const int maxAttempts = 5;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    if (TiledMapSave.ManualDeserialization)
                    {
                        return TiledManualDeserializer.LoadTileset(fileName);
                    }

                    return DeserializeWithXmlSerializer(fileName);
                }
                catch (System.InvalidOperationException e) when (attempt < maxAttempts && e.InnerException is System.Xml.XmlException)
                {
                    System.Threading.Thread.Sleep(100);
                }
            }
        }

        // Only reached when TiledMapSave.ManualDeserialization is false, which is never the default where
        // XmlSerializer would fail (Native AOT), so the trim/AOT warnings it raises are suppressed here.
#if NET
        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026",
            Justification = "XmlSerializer is only used when ManualDeserialization is false; it defaults to true under Native AOT.")]
        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050",
            Justification = "XmlSerializer is only used when ManualDeserialization is false; it defaults to true under Native AOT.")]
#endif
        private static tileset DeserializeWithXmlSerializer(string fileName)
        {
            return FileManager.XmlDeserialize<tileset>(fileName);
        }

        public override string ToString()
        {
            string toReturn = this.Name;

            if (!string.IsNullOrEmpty(Source))
            {
                string sourceWithoutPath = FileManager.RemovePath(Source);
                toReturn += " (" + sourceWithoutPath + ")";
            }

            return toReturn;
        }
    }



    public class mapTilesetTerrain
    {
        public string name { get; set; }
        public int tile { get; set; }
    }
}
