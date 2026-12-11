using System;
using System.IO;
using System.Linq;
using FlatRedBall.Glue.VSHelpers.Projects;
using GlueUnitTests.TestSupport;
using Microsoft.CodeAnalysis.CSharp;
using NAudioPlugin.Managers;
using Shouldly;
using Xunit;

namespace GlueUnitTests.NAudioPluginTests;

// A game targeting net9.0 or newer gets NAudio 3 (plays on Windows, macOS and Linux); older games keep
// NAudio 2.1 and the Windows-only code. The embedded NAudio_Song picks its branch with the compiler's own
// NET9_0_OR_GREATER symbol, so the packages the plugin adds and the code that compiles always agree.
public class NAudioSongTests
{
    static string EmbeddedSong()
    {
        var assembly = typeof(NAudioPackageManager).Assembly;
        using var stream = assembly.GetManifestResourceStream("NAudioPlugin.Embedded.NAudio_Song.Generated.cs");
        stream.ShouldNotBeNull();
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Replace("$GLUE_VERSIONS$", "");
    }

    // A token inside a false #if region is disabled-text trivia, not a token.
    static string[] ActiveIdentifiers(params string[] symbols)
    {
        var tree = CSharpSyntaxTree.ParseText(EmbeddedSong(), new CSharpParseOptions(preprocessorSymbols: symbols));
        return tree.GetRoot().DescendantTokens().Select(token => token.Text).ToArray();
    }

    [Fact]
    public void EmbeddedSong_BeforeNet9_UsesNAudio2WindowsTypes()
    {
        var identifiers = ActiveIdentifiers();

        identifiers.ShouldContain("AudioFileReader");
        identifiers.ShouldContain("WaveOutEvent");
        identifiers.ShouldNotContain("SoundFileReader");
        identifiers.ShouldNotContain("CoreAudioPlayer");
        identifiers.ShouldNotContain("AlsaOut");
    }

    [Fact]
    public void EmbeddedSong_Net9_PicksDeviceAndReaderPerOs()
    {
        var identifiers = ActiveIdentifiers("NET9_0_OR_GREATER");

        identifiers.ShouldNotContain("AudioFileReader");
        // NAudio 3 renamed WaveOutEvent to WaveOut and marks the old name obsolete.
        identifiers.ShouldNotContain("WaveOutEvent");
        identifiers.ShouldContain("WaveOut");
        identifiers.ShouldContain("CoreAudioPlayer");
        identifiers.ShouldContain("AlsaOut");
        identifiers.ShouldContain("AcmMp3FrameDecompressor");
        identifiers.ShouldContain("ExtendedAudioFileReaderFromURL");
        // Linux decodes with managed NLayer: SoundFile needs a libsndfile the player would have to install.
        identifiers.ShouldContain("Mp3FrameDecompressor");
        identifiers.ShouldNotContain("SoundFileReader");
        // Gapless looping still goes through LoopStream.
        identifiers.ShouldContain("LoopStream");
    }

    [Fact]
    public void EmbeddedSong_OnWeb_HasNoNAudioCode()
    {
        ActiveIdentifiers("WEB", "NET9_0_OR_GREATER").ShouldNotContain("NAudio_Song");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("6.0")]
    [InlineData("8.0")]
    public void GetPackagesToAdd_BeforeNet9_AddsNAudio2MetaPackage(string? dotNetVersion)
    {
        var packages = NAudioPackageManager.GetPackagesToAdd(dotNetVersion == null ? null : new Version(dotNetVersion));

        packages.ShouldBe(new[] { ("NAudio", "2.1.0") });
    }

    [Theory]
    [InlineData("9.0")]
    [InlineData("10.0")]
    public void GetPackagesToAdd_Net9OrNewer_AddsNAudio3CoreAndBackends(string dotNetVersion)
    {
        var packages = NAudioPackageManager.GetPackagesToAdd(new Version(dotNetVersion));

        packages.Select(item => item.Name).ShouldBe(
            new[] { "NAudio.Core", "NAudio.WinMM", "NAudio.MacOS", "NAudio.Alsa", "NLayer.NAudioSupport" },
            ignoreOrder: true);
        packages.Where(item => item.Name.StartsWith("NAudio.") && item.Name != "NAudio.MacOS")
            .ShouldAllBe(item => item.Version == "3.3.0");
        packages.Single(item => item.Name == "NAudio.MacOS").Version.ShouldStartWith("3.3.0-");
    }

    [Theory]
    [InlineData("2.1.0", false)]
    [InlineData("3.3.0", true)]
    public void RemoveLegacyPackage_RemovesOnlyNAudio2(string existingVersion, bool expectKept)
    {
        var project = TestVisualStudioProjectFactory.CreateInNewTempDirectory(out var directory);
        try
        {
            project.AddNugetPackage("NAudio", existingVersion);
            project.AddNugetPackage("Newtonsoft.Json", "13.0.3");

            NAudioPackageManager.RemoveLegacyPackage(project);

            project.HasPackage("NAudio").ShouldBe(expectKept);
            project.HasPackage("Newtonsoft.Json").ShouldBeTrue();
        }
        finally
        {
            try { Directory.Delete(directory, recursive: true); } catch { }
        }
    }

    // Each project gets the packages for its own framework: a net9 game can sync a net8 project, and a web
    // project compiles NAudio_Song out entirely (#if !WEB), so it needs no NAudio package.
    [Fact]
    public void AddPackages_SyncedProjects_FollowTheirOwnFramework()
    {
        var directories = new System.Collections.Generic.List<string>();
        VisualStudioProject Create(string dotNetVersion, bool isWeb)
        {
            var project = TestVisualStudioProjectFactory.CreateInNewTempDirectory(out var directory,
                extraPropertyGroupXml: $"<TargetFrameworkVersion>v{dotNetVersion}</TargetFrameworkVersion>");
            directories.Add(directory);
            return isWeb ? new KniWebProject(project.Project) : project;
        }

        try
        {
            var main = Create("9.0", isWeb: false);
            var desktopNet8 = Create("8.0", isWeb: false);
            var web = Create("9.0", isWeb: true);
            main.AddNugetPackage("NAudio", "2.1.0");
            desktopNet8.AddNugetPackage("NAudio", "2.1.0");

            NAudioPackageManager.AddPackages(new[] { main, desktopNet8, web });

            main.HasPackage("NAudio").ShouldBeFalse();
            main.HasPackage("NAudio.Core").ShouldBeTrue();
            main.HasPackage("NLayer.NAudioSupport").ShouldBeTrue();

            desktopNet8.HasPackage("NAudio").ShouldBeTrue();
            desktopNet8.HasPackage("NAudio.Core").ShouldBeFalse();

            web.HasPackage("NAudio").ShouldBeFalse();
            web.HasPackage("NAudio.Core").ShouldBeFalse();
        }
        finally
        {
            foreach (var directory in directories)
            {
                try { Directory.Delete(directory, recursive: true); } catch { }
            }
        }
    }
}
