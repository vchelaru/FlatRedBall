using FlatRedBall.Glue.VSHelpers.Projects;
using System;
using System.Collections.Generic;

namespace NAudioPlugin.Managers
{
    /// <summary>
    /// Picks the NAudio packages a game needs. NAudio 3 targets net9.0 and is what plays on macOS and Linux,
    /// so a game opts in by targeting net9.0 or newer; older games keep the NAudio 2.1 meta-package.
    /// </summary>
    public static class NAudioPackageManager
    {
        public const string LegacyPackageName = "NAudio";
        public const string LegacyPackageVersion = "2.1.0";

        public const string NAudio3Version = "3.3.0";
        // NAudio.MacOS has no stable release yet. This preview depends on NAudio.Core 3.3.0.
        public const string NAudioMacOSVersion = "3.3.0-preview.34";
        // Fully managed mp3 decoder for Linux, so players install nothing.
        public const string NLayerVersion = "3.0.1";

        public static bool UsesNAudio3(Version dotNetVersion) => dotNetVersion?.Major >= 9;

        public static IReadOnlyList<(string Name, string Version)> GetPackagesToAdd(Version dotNetVersion)
        {
            if (!UsesNAudio3(dotNetVersion))
            {
                return new[] { (LegacyPackageName, LegacyPackageVersion) };
            }

            return new[]
            {
                ("NAudio.Core", NAudio3Version),
                ("NAudio.WinMM", NAudio3Version),
                ("NAudio.MacOS", NAudioMacOSVersion),
                ("NAudio.Alsa", NAudio3Version),
                ("NLayer.NAudioSupport", NLayerVersion),
            };
        }

        /// <summary>
        /// Removes the NAudio 2.x meta-package that this plugin added before the game moved to net9.0.
        /// Left in place, it pulls NAudio.Core 2.x types in next to NAudio.Core 3.
        /// </summary>
        public static bool RemoveLegacyPackage(VisualStudioProject project)
        {
            if (project.HasPackage(LegacyPackageName, out var version) && GetMajorVersion(version) < 3)
            {
                project.RemoveNugetPackage(LegacyPackageName);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Gives each project (the main project and its synced projects) the packages for its own framework.
        /// Web projects get none: NAudio_Song is compiled out under WEB. Returns whether anything changed.
        /// </summary>
        public static bool AddPackages(IEnumerable<VisualStudioProject> projects)
        {
            var changed = false;
            foreach (var project in projects)
            {
                if (project is KniWebProject)
                {
                    continue;
                }

                var dotNetVersion = project.DotNetVersion;
                if (UsesNAudio3(dotNetVersion))
                {
                    changed |= RemoveLegacyPackage(project);
                }

                foreach (var (name, version) in GetPackagesToAdd(dotNetVersion))
                {
                    if (!project.HasPackage(name))
                    {
                        project.AddNugetPackage(name, version);
                        changed = true;
                    }
                }
            }
            return changed;
        }

        static int GetMajorVersion(string version)
        {
            var majorText = version?.Split('.', '-')[0];
            return int.TryParse(majorText, out var major) ? major : 0;
        }
    }
}
