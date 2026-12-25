using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using MilkiDeliveryAccess.Core.Edition;

namespace MilkiDeliveryAccess.Core.Updating
{
    public sealed class DetectedGameInstall
    {
        public string GameDirectory { get; }
        public GameEdition Edition { get; }
        public bool HasBepInEx { get; }
        public string? InstalledModVersion { get; }

        public DetectedGameInstall(string gameDirectory, GameEdition edition, bool hasBepInEx, string? installedModVersion)
        {
            GameDirectory = gameDirectory ?? throw new ArgumentNullException(nameof(gameDirectory));
            Edition = edition;
            HasBepInEx = hasBepInEx;
            InstalledModVersion = installedModVersion;
        }

        public override string ToString()
        {
            string editionName = Edition == GameEdition.Demo ? EditionMetadata.Demo.DisplayName :
                                 Edition == GameEdition.Full ? EditionMetadata.Full.DisplayName : "Milki Delivery";
            string modPart = string.IsNullOrEmpty(InstalledModVersion) ? "Not installed" : $"v{InstalledModVersion}";
            return $"{editionName} ({modPart}) — {GameDirectory}";
        }
    }

    /// <summary>
    /// Locates Milki Delivery Demo and Full installations across Steam library folders and custom directories.
    /// </summary>
    public static class SteamGameLocator
    {
        private static readonly Regex VdfPathRegex = new Regex(
            @"""path""\s+""([^""]+)""",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex VdfLegacyPathRegex = new Regex(
            @"""\d+""\s+""([A-Za-z]:\\\\[^""]+|/[^""]+)""",
            RegexOptions.Compiled);

        private static readonly Regex AcfInstallDirRegex = new Regex(
            @"""installdir""\s+""([^""]+)""",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>
        /// Parses Steam's libraryfolders.vdf text (supports both modern "path" format and legacy numbered entries).
        /// </summary>
        public static List<string> ParseLibraryFoldersVdf(string vdfContent)
        {
            var results = new List<string>();
            if (string.IsNullOrWhiteSpace(vdfContent))
            {
                return results;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (Match m in VdfPathRegex.Matches(vdfContent))
            {
                string path = UnescapeVdfPath(m.Groups[1].Value);
                if (!string.IsNullOrWhiteSpace(path) && seen.Add(path))
                {
                    results.Add(path);
                }
            }

            foreach (Match m in VdfLegacyPathRegex.Matches(vdfContent))
            {
                string path = UnescapeVdfPath(m.Groups[1].Value);
                if (!string.IsNullOrWhiteSpace(path) && seen.Add(path))
                {
                    results.Add(path);
                }
            }

            return results;
        }

        /// <summary>
        /// Validates whether a directory is a genuine Milki Delivery (Demo or Full) installation.
        /// </summary>
        public static bool IsValidGameDirectory(string? directory)
        {
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                return false;
            }

            string exe = Path.Combine(directory!, EditionMetadata.Demo.ExecutableName);
            string managed = Path.Combine(directory!, EditionMetadata.Demo.DataFolderName, "Managed", "Assembly-CSharp.dll");
            return File.Exists(exe) && File.Exists(managed);
        }

        /// <summary>
        /// Infers whether a game directory is the Demo or Full edition. Returns <see cref="GameEdition.Unknown"/>
        /// when nothing there tells them apart, for example in a renamed or copied folder.
        /// </summary>
        public static GameEdition DetectEdition(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                return GameEdition.Unknown;
            }

            // 1. Check steam_appid.txt if present
            string appIdFile = Path.Combine(directory, "steam_appid.txt");
            if (File.Exists(appIdFile))
            {
                try
                {
                    string id = File.ReadAllText(appIdFile).Trim();
                    if (id == ModInfo.DemoSteamAppId) return GameEdition.Demo;
                    if (id == ModInfo.FullSteamAppId) return GameEdition.Full;
                }
                catch
                {
                    // Fall through to folder heuristics
                }
            }

            // 2. Check folder name
            string folderName = Path.GetFileName(directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (folderName.IndexOf("Demo", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return GameEdition.Demo;
            }

            if (string.Equals(folderName, EditionMetadata.Full.DefaultSteamFolderName, StringComparison.OrdinalIgnoreCase))
            {
                return GameEdition.Full;
            }

            // 3. Check Steam appmanifest files in parent steamapps directory by matching "installdir"
            try
            {
                string? commonDir = Path.GetDirectoryName(directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                string? steamAppsDir = commonDir != null ? Path.GetDirectoryName(commonDir) : null;
                if (!string.IsNullOrEmpty(steamAppsDir))
                {
                    if (AcfMatchesInstallDir(Path.Combine(steamAppsDir!, $"appmanifest_{ModInfo.DemoSteamAppId}.acf"), folderName))
                    {
                        return GameEdition.Demo;
                    }
                    if (AcfMatchesInstallDir(Path.Combine(steamAppsDir!, $"appmanifest_{ModInfo.FullSteamAppId}.acf"), folderName))
                    {
                        return GameEdition.Full;
                    }
                }
            }
            catch
            {
                // Ignore path inspection errors
            }

            return GameEdition.Unknown;
        }

        /// <summary>
        /// Scans default Steam root folders, libraryfolders.vdf entries, and optional extra candidate paths.
        /// Demo installs come first, whichever library they are in, because they are the ones the mod supports.
        /// </summary>
        public static List<DetectedGameInstall> DiscoverInstallations(IEnumerable<string>? extraSteamRoots = null, IEnumerable<string>? extraGameDirs = null)
        {
            var found = new List<DetectedGameInstall>();
            var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var steamLibraries = new List<string>();
            var seenLibraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddSteamLibrary(string path)
            {
                if (!string.IsNullOrWhiteSpace(path) && seenLibraries.Add(path))
                {
                    steamLibraries.Add(path);
                }
            }

            // Standard Windows Steam locations
            string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrEmpty(programFilesX86)) AddSteamLibrary(Path.Combine(programFilesX86, "Steam"));
            if (!string.IsNullOrEmpty(programFiles)) AddSteamLibrary(Path.Combine(programFiles, "Steam"));

            if (extraSteamRoots != null)
            {
                foreach (string root in extraSteamRoots)
                {
                    AddSteamLibrary(root);
                }
            }

            // Expand libraryfolders.vdf from discovered Steam roots
            int initialCount = steamLibraries.Count;
            for (int i = 0; i < initialCount; i++)
            {
                string vdfPath = Path.Combine(steamLibraries[i], "steamapps", "libraryfolders.vdf");
                if (File.Exists(vdfPath))
                {
                    try
                    {
                        string vdfText = File.ReadAllText(vdfPath);
                        foreach (string libPath in ParseLibraryFoldersVdf(vdfText))
                        {
                            AddSteamLibrary(libPath);
                        }
                    }
                    catch
                    {
                        // Skip unreadable VDF
                    }
                }
            }

            void InspectCandidate(string candidateDir)
            {
                if (string.IsNullOrWhiteSpace(candidateDir)) return;
                string fullPath;
                try
                {
                    fullPath = Path.GetFullPath(candidateDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                }
                catch
                {
                    return;
                }

                if (!seenDirs.Add(fullPath) || !IsValidGameDirectory(fullPath))
                {
                    return;
                }

                var edition = DetectEdition(fullPath);
                bool hasBepInEx = File.Exists(Path.Combine(fullPath, "BepInEx", "core", "BepInEx.dll"));
                found.Add(new DetectedGameInstall(fullPath, edition, hasBepInEx, ModInstallerEngine.ReadInstalledVersion(fullPath)));
            }

            for (int i = 0; i < steamLibraries.Count; i++)
            {
                string commonDir = Path.Combine(steamLibraries[i], "steamapps", "common");
                for (int e = 0; e < EditionMetadata.All.Length; e++)
                {
                    InspectCandidate(Path.Combine(commonDir, EditionMetadata.All[e].DefaultSteamFolderName));
                }
            }

            if (extraGameDirs != null)
            {
                foreach (string dir in extraGameDirs)
                {
                    InspectCandidate(dir);
                }
            }

            return found.OrderBy(i => i.Edition == GameEdition.Demo ? 0 : 1).ToList();
        }

        private static bool AcfMatchesInstallDir(string acfPath, string folderName)
        {
            if (!File.Exists(acfPath) || string.IsNullOrWhiteSpace(folderName))
            {
                return false;
            }

            try
            {
                string content = File.ReadAllText(acfPath);
                var m = AcfInstallDirRegex.Match(content);
                if (m.Success)
                {
                    string installDir = m.Groups[1].Value.Trim();
                    return string.Equals(installDir, folderName, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch
            {
                // Ignore unreadable manifest
            }

            return false;
        }

        private static string UnescapeVdfPath(string raw)
        {
            return raw.Replace("\\\\", "\\").Trim();
        }
    }
}
