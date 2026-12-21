using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FlatRedBall.Glue.Elements;
using FlatRedBall.Glue.SaveClasses;
using FlatRedBall.IO;
using GlueUnitTests.TestSupport;
using Shouldly;
using TileGraphicsPlugin.Managers;
using TMXGlueLib;
using TMXGlueLib.DataTypes;
using Xunit;

namespace GlueUnitTests.Tiled;

/// <summary>
/// Tiled can write a tileset's .tsx source, and a tileset's image source, as absolute paths. Those must be
/// used as-is instead of being prefixed with the directory of the referencing .tmx/.tsx.
/// </summary>
public class AbsoluteTilesetPathTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "AbsoluteTilesetPathTests_" + Guid.NewGuid().ToString("N")) + "\\";
    readonly string mapDirectory;
    readonly string sharedDirectory;
    readonly string imagesDirectory;
    readonly string originalRelativeDirectory = FileManager.RelativeDirectory;
    readonly bool originalShouldLoadValuesFromSource = Tileset.ShouldLoadValuesFromSource;
    readonly GlueProjectSave originalProject;

    public AbsoluteTilesetPathTests()
    {
        GlueTestBootstrap.EnsureInitialized();
        originalProject = ObjectFinder.Self.GlueProject;
        ObjectFinder.Self.GlueProject = new GlueProjectSave();

        mapDirectory = root + "Maps\\";
        sharedDirectory = root + "Shared\\";
        imagesDirectory = root + "Images\\";
        Directory.CreateDirectory(mapDirectory);
        Directory.CreateDirectory(sharedDirectory);
        Directory.CreateDirectory(imagesDirectory);
        Tileset.ShouldLoadValuesFromSource = true;
    }

    public void Dispose()
    {
        FileManager.RelativeDirectory = originalRelativeDirectory;
        Tileset.ShouldLoadValuesFromSource = originalShouldLoadValuesFromSource;
        ObjectFinder.Self.GlueProject = originalProject;
        try { Directory.Delete(root, recursive: true); } catch (Exception) { }
    }

    [Fact]
    public void ReducedTileMapInfo_ShouldUseAbsoluteTsxDirectory_ForTilesetImage()
    {
        var tsxPath = WriteTsx(sharedDirectory + "Tiles.tsx", "tiles.png");
        var tmxPath = WriteTmx(TilesetReference(tsxPath));

        var texture = LoadLayerTexture(tmxPath);

        new FilePath(texture).ShouldBe(new FilePath(sharedDirectory + "tiles.png"));
    }

    [Fact]
    public void ReducedTileMapInfo_ShouldUseAbsoluteImageSource_FromRelativeTsx()
    {
        var imagePath = imagesDirectory + "tiles.png";
        WriteTsx(sharedDirectory + "Tiles.tsx", imagePath);
        var tmxPath = WriteTmx(TilesetReference("../Shared/Tiles.tsx"));

        var texture = LoadLayerTexture(tmxPath);

        new FilePath(texture).ShouldBe(new FilePath(imagePath));
    }

    [Fact]
    public void ReducedTileMapInfo_ShouldUseAbsoluteImageSource_FromEmbeddedTileset()
    {
        var imagePath = imagesDirectory + "tiles.png";
        var tmxPath = WriteTmx(EmbeddedTileset(imagePath));

        var texture = LoadLayerTexture(tmxPath);

        new FilePath(texture).ShouldBe(new FilePath(imagePath));
    }

    [Fact]
    public void ReducedTileMapInfo_ShouldUseAbsoluteImageLayerSource()
    {
        var imagePath = imagesDirectory + "background.png";
        var tmxPath = WriteTmx(EmbeddedTileset("tiles.png"),
            $" <imagelayer id=\"2\" name=\"Background\">\n  <image source=\"{imagePath}\" width=\"32\" height=\"32\"/>\n </imagelayer>\n");

        var tms = TiledMapSave.FromFile(tmxPath);
        var rtmi = ReducedTileMapInfo.FromTiledMapSave(tms, 1, 0, mapDirectory, FileReferenceType.Absolute);

        rtmi.Layers.Select(item => new FilePath(item.Texture)).ShouldContain(new FilePath(imagePath));
    }

    [Fact]
    public void ToSceneSave_ShouldUseAbsoluteTsxDirectory_ForTilesetImage()
    {
        var tsxPath = WriteTsx(sharedDirectory + "Tiles.tsx", "tiles.png");
        var tmxPath = WriteTmx(TilesetReference(tsxPath));

        var sceneSave = TiledMapSave.FromFile(tmxPath).ToSceneSave(1, FileReferenceType.Absolute);

        new FilePath(sceneSave.SpriteList.Single().Texture).ShouldBe(new FilePath(sharedDirectory + "tiles.png"));
    }

    [Fact]
    public void Tileset_ShouldResolveAbsoluteTsx_ForSourceFileAndImage()
    {
        var tsxPath = WriteTsx(sharedDirectory + "Tiles.tsx", "tiles.png");
        var tileset = TiledMapSave.FromFile(WriteTmx(TilesetReference(tsxPath))).Tilesets.Single();

        new FilePath(tileset.GetSourceFilePath(mapDirectory)).ShouldBe(new FilePath(tsxPath));
        new FilePath(tileset.GetImageFilePath(mapDirectory)).ShouldBe(new FilePath(sharedDirectory + "tiles.png"));
    }

    [Fact]
    public void CorrectImageSizes_ShouldReadImage_NextToAbsoluteTsx()
    {
        var tsxPath = WriteTsx(sharedDirectory + "Tiles.tsx", "tiles.png");
        WritePngHeader(sharedDirectory + "tiles.png", width: 48, height: 24);
        var tms = TiledMapSave.FromFile(WriteTmx(TilesetReference(tsxPath)));

        tms.CorrectImageSizes(mapDirectory);

        tms.Tilesets.Single().Images[0].width.ShouldBe(48);
    }

    [Fact]
    public void GlueTmxFileReferences_ShouldContainAbsoluteTsxUnchanged()
    {
        var tsxPath = WriteTsx(sharedDirectory + "Tiles.tsx", "tiles.png");
        var tmxPath = WriteTmx(TilesetReference(tsxPath));

        var referenced = new HashSet<FilePath>();
        FileReferenceManager.Self.HandleGetFilesReferencedBy(new FilePath(tmxPath), referenced);

        referenced.ShouldContain(new FilePath(tsxPath));
    }

    [Fact]
    public void GlueTsxFileReferences_ShouldContainAbsoluteImageUnchanged()
    {
        var imagePath = imagesDirectory + "tiles.png";
        var tsxPath = WriteTsx(sharedDirectory + "Tiles.tsx", imagePath);

        var referenced = new HashSet<FilePath>();
        FileReferenceManager.Self.HandleGetFilesReferencedBy(new FilePath(tsxPath), referenced);

        referenced.ShouldContain(new FilePath(imagePath));
    }

    [Fact]
    public void GlueReferencingTsxAndPng_ShouldFindMap_ThatReferencesAbsoluteTsx()
    {
        var tsxPath = WriteTsx(sharedDirectory + "Tiles.tsx", "tiles.png");
        var tmxPath = WriteTmx(TilesetReference(tsxPath));
        var screen = new ScreenSave { Name = "Screens\\MapScreen" };
        var rfs = new ReferencedFileSave { Name = tmxPath, FilePath = new FilePath(tmxPath) };
        screen.ReferencedFiles.Add(rfs);
        ObjectFinder.Self.GlueProject.Screens.Add(screen);

        FileReferenceManager.Self.GetReferencedFileSavesReferencingTsx(new FilePath(tsxPath)).ShouldContain(rfs);
        FileReferenceManager.Self.GetReferencedFileSavesReferencingPng(new FilePath(sharedDirectory + "tiles.png")).ShouldContain(rfs);
    }

    string LoadLayerTexture(string tmxPath)
    {
        var tms = TiledMapSave.FromFile(tmxPath);
        var rtmi = ReducedTileMapInfo.FromTiledMapSave(tms, 1, 0, mapDirectory, FileReferenceType.Absolute);
        return rtmi.Layers.Single().Texture;
    }

    static string TilesetReference(string source) => $" <tileset firstgid=\"1\" source=\"{source}\"/>\n";

    static string EmbeddedTileset(string imageSource) =>
        " <tileset firstgid=\"1\" name=\"Embedded\" tilewidth=\"16\" tileheight=\"16\" tilecount=\"1\" columns=\"1\">\n" +
        $"  <image source=\"{imageSource}\" width=\"16\" height=\"16\"/>\n" +
        " </tileset>\n";

    static string WriteTsx(string path, string imageSource)
    {
        File.WriteAllText(path,
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
            "<tileset name=\"Tiles\" tilewidth=\"16\" tileheight=\"16\" tilecount=\"1\" columns=\"1\">\n" +
            $" <image source=\"{imageSource}\" width=\"16\" height=\"16\"/>\n" +
            "</tileset>");
        return path;
    }

    string WriteTmx(string tilesetXml, string extraLayers = "")
    {
        var path = mapDirectory + "Map.tmx";
        File.WriteAllText(path,
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
            "<map version=\"1.4\" tiledversion=\"1.4.3\" orientation=\"orthogonal\" renderorder=\"right-down\" " +
            "width=\"1\" height=\"1\" tilewidth=\"16\" tileheight=\"16\" infinite=\"0\" nextlayerid=\"3\" nextobjectid=\"1\">\n" +
            tilesetXml +
            " <layer id=\"1\" name=\"Ground\" width=\"1\" height=\"1\">\n" +
            "  <data encoding=\"csv\">1</data>\n" +
            " </layer>\n" +
            extraLayers +
            "</map>");
        return path;
    }

    // Only the PNG signature and IHDR dimensions, which is all ImageHeader reads.
    static void WritePngHeader(string path, int width, int height)
    {
        var bytes = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' };
        bytes.AddRange(BigEndian(width));
        bytes.AddRange(BigEndian(height));
        bytes.AddRange(new byte[] { 8, 6, 0, 0, 0 });
        File.WriteAllBytes(path, bytes.ToArray());
    }

    static byte[] BigEndian(int value) =>
        new[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value };
}
