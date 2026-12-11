using System.IO;
using GlueCli;
using GlueUnitTests.TestSupport;
using Shouldly;
using Xunit;

namespace GlueUnitTests.Cli;

public class InstalledPluginsHostTests
{
    [Fact]
    public void DescribeMissingPlugins_ShouldNameTheFolder_WhenThereIsNoPluginsFolder()
    {
        using var exeFolder = new TempDir();

        var message = InstalledPluginsHost.DescribeMissingPlugins(exeFolder.Root);

        message.ShouldNotBeNull();
        message.ShouldContain(Path.Combine(exeFolder.Root, "Plugins"), Case.Sensitive);
        message.ShouldContain("Build-GlueCli.ps1", Case.Sensitive);
    }

    [Fact]
    public void DescribeMissingPlugins_ShouldReturnNull_WhenThePluginsFolderHasPlugins()
    {
        using var exeFolder = new TempDir();
        var plugin = Path.Combine(exeFolder.Root, "Plugins", "SomePlugin", "SomePlugin.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(plugin)!);
        File.WriteAllBytes(plugin, new byte[] { 0 });

        InstalledPluginsHost.DescribeMissingPlugins(exeFolder.Root).ShouldBeNull();
    }
}
