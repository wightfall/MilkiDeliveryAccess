using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using MilkiDeliveryAccess.Core.Edition;
using MilkiDeliveryAccess.Core.Serialization;

namespace MilkiDeliveryAccess.Core.Updating
{
    public sealed class InstallManifest
    {
        public string Version { get; }
        public GameEdition Edition { get; }
        public string InstalledAtUtc { get; }
        public IReadOnlyList<string> InstalledFiles { get; }

        public InstallManifest(string version, GameEdition edition, string installedAtUtc, IReadOnlyList<string> installedFiles)
        {
            Version = version ?? string.Empty;
            Edition = edition;
            InstalledAtUtc = installedAtUtc ?? string.Empty;
            InstalledFiles = installedFiles ?? Array.Empty<string>();
        }
    }

    public sealed class InstallProgress
    {
        public int Percent { get; }
        public string StageKey { get; }
        public string Detail { get; }

        public InstallProgress(int percent, string stageKey, string detail = "")
        {
            Percent = Math.Max(0, Math.Min(100, percent));
            StageKey = stageKey ?? string.Empty;
            Detail = detail ?? string.Empty;
        }
    }

    public sealed class InstallOperationResult
    {
        public bool Success { get; }
        public string? InstalledVersion { get; }
        public int FilesWritten { get; }
        public int FilesRemoved { get; }
        public string? ErrorMessage { get; }

        /// <summary>Other mods that made an uninstall keep the BepInEx loader. Empty when the loader was not kept for them.</summary>
        public IReadOnlyList<string> LoaderKeptForMods { get; }

        /// <summary>True when an install was refused, before any change, because the zip does not hold this mod.</summary>
        public bool NotAModPackage { get; private set; }

        private InstallOperationResult(
            bool success,
            string? installedVersion,
            int filesWritten,
            int filesRemoved,
            string? errorMessage,
            IReadOnlyList<string>? loaderKeptForMods = null)
        {
            Success = success;
            InstalledVersion = installedVersion;
            FilesWritten = filesWritten;
            FilesRemoved = filesRemoved;
            ErrorMessage = errorMessage;
            LoaderKeptForMods = loaderKeptForMods ?? Array.Empty<string>();
        }

        public static InstallOperationResult Ok(
            string? version,
            int written,
            int removed,
            IReadOnlyList<string>? loaderKeptForMods = null) =>
            new InstallOperationResult(true, version, written, removed, null, loaderKeptForMods);

        public static InstallOperationResult Fail(string error) =>
            new InstallOperationResult(false, null, 0, 0, error);

        public static InstallOperationResult FailNotAModPackage(string error) =>
            new InstallOperationResult(false, null, 0, 0, error) { NotAModPackage = true };
    }

    /// <summary>
    /// Installs, updates, repairs, and cleanly uninstalls MilkiDeliveryAccess mod archives into a game directory.
    /// Protects against Zip Slip path traversal, preserves BepInEx\config user settings, and tracks files via install-manifest.json.
    /// </summary>
    public static class ModInstallerEngine
    {
        private const string PluginFolderName = "MilkiDeliveryAccess";
        private const string CoreDllName = "MilkiDeliveryAccess.Core.dll";
        public const string PluginRelativeFolder = @"BepInEx\plugins\MilkiDeliveryAccess";
        public const string ManifestRelativePath = @"BepInEx\plugins\MilkiDeliveryAccess\install-manifest.json";

        private static readonly string[] BepInExCoreFiles =
        {
            "winhttp.dll",
            "doorstop_config.ini",
            ".doorstop_version",
            "changelog.txt"
        };

        private static readonly string[] ModRuntimeConfigFiles =
        {
            @"BepInEx\config\com.milkideliveryaccess.demo.cfg",
            @"BepInEx\config\com.milkideliveryaccess.full.cfg",
            @"BepInEx\config\BepInEx.cfg.recommended"
        };

        /// <summary>
        /// Checks whether <c>MilkiDelivery.exe</c> is currently running (scoped to <paramref name="gameDir"/> when provided).
        /// </summary>
        public static bool IsGameRunning(string? gameDir = null)
        {
            string? expectedExe = null;
            bool isTempFixture = false;
            if (!string.IsNullOrWhiteSpace(gameDir))
            {
                try
                {
                    string fullDir = Path.GetFullPath(gameDir!).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    expectedExe = Path.Combine(fullDir, EditionMetadata.Demo.ExecutableName);
                    string tempRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    isTempFixture = (fullDir + Path.DirectorySeparatorChar).StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase);
                }
                catch
                {
                    expectedExe = null;
                }
            }

            Process[] procs;
            try
            {
                procs = Process.GetProcessesByName("MilkiDelivery");
            }
            catch
            {
                return false;
            }

            bool found = false;
            for (int i = 0; i < procs.Length; i++)
            {
                using (procs[i])
                {
                    if (found) continue;
                    if (string.IsNullOrEmpty(expectedExe))
                    {
                        found = true;
                        continue;
                    }

                    try
                    {
                        string? procPath = procs[i].MainModule?.FileName;
                        if (!string.IsNullOrEmpty(procPath) &&
                            string.Equals(Path.GetFullPath(procPath!), expectedExe, StringComparison.OrdinalIgnoreCase))
                        {
                            found = true;
                        }
                    }
                    catch
                    {
                        // Cannot inspect elevated process path: assume running unless operating on an isolated temp test fixture.
                        if (!isTempFixture)
                        {
                            found = true;
                        }
                    }
                }
            }

            return found;
        }

        /// <summary>
        /// Parses a <c>SHA256SUMS.txt</c> file (<c>&lt;64-hex&gt;  &lt;filename&gt;</c>) and returns the expected SHA-256 hex digest for <paramref name="assetFileName"/>.
        /// </summary>
        public static string? ParseExpectedSha256(string? checksumsContent, string? assetFileName)
        {
            if (string.IsNullOrWhiteSpace(checksumsContent) || string.IsNullOrWhiteSpace(assetFileName))
            {
                return null;
            }

            string targetName = Path.GetFileName(assetFileName!.Trim());
            string[] lines = checksumsContent!.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length < 66 || line.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                int spaceIdx = line.IndexOfAny(new[] { ' ', '\t' });
                if (spaceIdx != 64)
                {
                    continue;
                }

                string hex = line.Substring(0, 64);
                bool validHex = true;
                for (int h = 0; h < 64; h++)
                {
                    char c = hex[h];
                    if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
                    {
                        validHex = false;
                        break;
                    }
                }
                if (!validHex) continue;

                string filePart = line.Substring(spaceIdx).Trim().TrimStart('*');
                string candidateName = Path.GetFileName(filePart);
                if (string.Equals(candidateName, targetName, StringComparison.OrdinalIgnoreCase))
                {
                    return hex.ToLowerInvariant();
                }
            }

            return null;
        }

        public static string ComputeFileSha256Hex(string filePath)
        {
            using var sha = SHA256.Create();
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] hash = sha.ComputeHash(fs);
            var sb = new StringBuilder(hash.Length * 2);
            for (int i = 0; i < hash.Length; i++)
            {
                sb.Append(hash[i].ToString("x2"));
            }
            return sb.ToString();
        }

        public static bool VerifyFileSha256(string filePath, string expectedHex)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath) || string.IsNullOrWhiteSpace(expectedHex))
            {
                return false;
            }
            string actual = ComputeFileSha256Hex(filePath);
            return string.Equals(actual, expectedHex.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        public static InstallManifest? ReadInstallManifest(string gameDir)
        {
            if (string.IsNullOrWhiteSpace(gameDir)) return null;
            string manifestPath = Path.Combine(gameDir, ManifestRelativePath);
            if (!File.Exists(manifestPath)) return null;

            try
            {
                string json = File.ReadAllText(manifestPath, Encoding.UTF8);
                var obj = SimpleJson.ParseObject(json);

                string version = obj.TryGetValue("version", out object? v) && v != null ? v.ToString() ?? string.Empty : string.Empty;
                string editionStr = obj.TryGetValue("edition", out object? e) && e != null ? e.ToString() ?? string.Empty : string.Empty;
                string installedAt = obj.TryGetValue("installedAtUtc", out object? t) && t != null ? t.ToString() ?? string.Empty : string.Empty;

                GameEdition edition = GameEdition.Unknown;
                if (Enum.TryParse<GameEdition>(editionStr, ignoreCase: true, out var parsedEdition))
                {
                    edition = parsedEdition;
                }

                var files = new List<string>();
                if (obj.TryGetValue("installedFiles", out object? fObj) && fObj is List<object?> list)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        string? item = list[i]?.ToString();
                        if (!string.IsNullOrWhiteSpace(item))
                        {
                            files.Add(item!);
                        }
                    }
                }

                return new InstallManifest(version, edition, installedAt, files);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Version of the mod in <paramref name="gameDir"/>, or <c>null</c> when it is not installed.
        /// Reads the mod's own DLL as well as the manifest, because a mod unpacked by hand from the release zip has
        /// no manifest, or still has the one of an older version.
        /// </summary>
        public static string? ReadInstalledVersion(string gameDir)
        {
            if (string.IsNullOrWhiteSpace(gameDir)) return null;

            string? manifestVersion = ReadInstallManifest(gameDir)?.Version;
            if (string.IsNullOrWhiteSpace(manifestVersion)) manifestVersion = null;

            string? dllVersion = ReadPluginDllVersion(gameDir);
            if (dllVersion == null) return manifestVersion;

            // The DLL holds numbers only, so keep the manifest's text when it is the same version with a suffix (1.5.0-beta).
            if (manifestVersion != null &&
                SemVer.TryParse(manifestVersion, out SemVer fromManifest) &&
                string.Equals($"{fromManifest.Major}.{fromManifest.Minor}.{fromManifest.Patch}", dllVersion, StringComparison.Ordinal))
            {
                return manifestVersion;
            }

            return dllVersion;
        }

        private static string? ReadPluginDllVersion(string gameDir)
        {
            try
            {
                string dll = Path.Combine(gameDir, "BepInEx", "plugins", PluginFolderName, CoreDllName);
                if (!File.Exists(dll)) return null;

                FileVersionInfo info = FileVersionInfo.GetVersionInfo(dll);
                return string.IsNullOrWhiteSpace(info.FileVersion)
                    ? null
                    : $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}";
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Names of files and folders in BepInEx's <c>plugins</c> and <c>patchers</c> that do not belong to this mod.
        /// Empty folders are left out.
        /// </summary>
        public static IReadOnlyList<string> FindOtherMods(string gameDir)
        {
            var names = new List<string>();
            if (string.IsNullOrWhiteSpace(gameDir)) return names;

            foreach (string sub in new[] { "plugins", "patchers" })
            {
                string dir = Path.Combine(gameDir, "BepInEx", sub);
                if (!Directory.Exists(dir)) continue;

                foreach (string file in Directory.GetFiles(dir))
                {
                    if (!IsSystemFile(file)) names.Add(Path.GetFileName(file));
                }
                foreach (string folder in Directory.GetDirectories(dir))
                {
                    string name = Path.GetFileName(folder);
                    if (string.Equals(name, PluginFolderName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (Array.Exists(Directory.GetFiles(folder, "*", SearchOption.AllDirectories), f => !IsSystemFile(f)))
                    {
                        names.Add(name);
                    }
                }
            }

            return names;
        }

        /// <summary>True for files that Windows or macOS put into folders by themselves.</summary>
        private static bool IsSystemFile(string file)
        {
            string name = Path.GetFileName(file);
            return string.Equals(name, "desktop.ini", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "Thumbs.db", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, ".DS_Store", StringComparison.OrdinalIgnoreCase);
        }

        public static InstallOperationResult InstallFromZip(
            string zipPath,
            string gameDir,
            string version,
            GameEdition edition,
            bool preserveExistingConfig = true,
            IProgress<InstallProgress>? progress = null)
        {
            if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            {
                return InstallOperationResult.Fail($"Release archive not found: {zipPath}");
            }

            if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
            {
                return InstallOperationResult.Fail($"Target game directory does not exist: {gameDir}");
            }

            string normalizedRoot = Path.GetFullPath(gameDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;

            var writtenRelativePaths = new List<string>();
            int removedObsolete = 0;

            try
            {
                progress?.Report(new InstallProgress(5, "installer.stage.reading_archive", Path.GetFileName(zipPath)));

                var previousManifest = ReadInstallManifest(gameDir);

                using (var archive = ZipFile.OpenRead(zipPath))
                {
                    // Pass 1 (read-only): validate ALL entries for Zip Slip before mutating gameDir.
                    var validatedEntries = new List<(ZipArchiveEntry Entry, string CanonicalRelative, string DestinationPath)>(archive.Entries.Count);
                    foreach (var entry in archive.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name))
                        {
                            continue;
                        }

                        string rawRelative = entry.FullName.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
                        string destinationPath = Path.GetFullPath(Path.Combine(gameDir, rawRelative));

                        if (!destinationPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
                        {
                            return InstallOperationResult.Fail($"Unsafe archive path detected: {entry.FullName}");
                        }

                        string canonicalRelative = destinationPath.Substring(normalizedRoot.Length);
                        validatedEntries.Add((entry, canonicalRelative, destinationPath));
                    }

                    // Any other zip (such as GitHub's "Source code") would leave its files in the game folder, and the
                    // clean-up below would then delete the installed mod.
                    if (!validatedEntries.Exists(e => IsModDll(e.CanonicalRelative)))
                    {
                        return InstallOperationResult.FailNotAModPackage($"Not a Milki Delivery Access package: {Path.GetFileName(zipPath)}");
                    }

                    // ReadInstalledVersion reads the Core DLL, so it goes last: an install that stops partway must not
                    // show up as the new version.
                    int coreIndex = validatedEntries.FindIndex(e =>
                        string.Equals(e.CanonicalRelative, PluginRelativeFolder + @"\" + CoreDllName, StringComparison.OrdinalIgnoreCase));
                    if (coreIndex >= 0)
                    {
                        var coreEntry = validatedEntries[coreIndex];
                        validatedEntries.RemoveAt(coreIndex);
                        validatedEntries.Add(coreEntry);
                    }

                    // Pass 2: extract validated entries.
                    int totalEntries = validatedEntries.Count;
                    for (int i = 0; i < totalEntries; i++)
                    {
                        var (entry, relativePath, destinationPath) = validatedEntries[i];

                        // Preserve user config files on update/repair if requested
                        if (preserveExistingConfig &&
                            IsUserConfigPath(relativePath) &&
                            File.Exists(destinationPath))
                        {
                            writtenRelativePaths.Add(relativePath);
                            continue;
                        }

                        string? destDir = Path.GetDirectoryName(destinationPath);
                        if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                        {
                            Directory.CreateDirectory(destDir!);
                        }

                        entry.ExtractToFile(destinationPath, overwrite: true);
                        writtenRelativePaths.Add(relativePath);

                        int pct = 10 + (int)(((i + 1) / (double)Math.Max(1, totalEntries)) * 75.0);
                        progress?.Report(new InstallProgress(pct, "installer.stage.extracting", relativePath));
                    }
                }

                // Clean up obsolete mod-plugin files from a previous version that are no longer in the new archive
                if (previousManifest != null)
                {
                    var newSet = new HashSet<string>(writtenRelativePaths, StringComparer.OrdinalIgnoreCase);
                    foreach (string oldRel in previousManifest.InstalledFiles)
                    {
                        if (!IsInsidePluginFolder(oldRel))
                        {
                            continue;
                        }
                        if (newSet.Contains(oldRel))
                        {
                            continue;
                        }

                        string oldFull = Path.GetFullPath(Path.Combine(gameDir, oldRel));
                        if (oldFull.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase) && File.Exists(oldFull))
                        {
                            File.Delete(oldFull);
                            removedObsolete++;
                        }
                    }
                }

                // Seed minimal BepInEx.cfg enabling WriteUnityLog on fresh installs without overwriting existing user config.
                SeedDefaultBepInExLoggingConfigIfMissing(gameDir);

                // Write updated install-manifest.json
                progress?.Report(new InstallProgress(92, "installer.stage.writing_manifest", ManifestRelativePath));
                WriteInstallManifest(gameDir, version, edition, writtenRelativePaths);

                progress?.Report(new InstallProgress(100, "installer.stage.complete", version));
                return InstallOperationResult.Ok(version, writtenRelativePaths.Count, removedObsolete);
            }
            catch (Exception ex)
            {
                return InstallOperationResult.Fail(ex.Message);
            }
        }

        /// <summary>
        /// Removes the mod. With <paramref name="removeBepInEx"/> the loader goes too, unless other mods are installed:
        /// then it stays, together with their settings, and the result names them in
        /// <see cref="InstallOperationResult.LoaderKeptForMods"/>.
        /// </summary>
        public static InstallOperationResult Uninstall(
            string gameDir,
            bool removeBepInEx = false,
            bool removeUserConfig = false,
            IProgress<InstallProgress>? progress = null)
        {
            if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
            {
                return InstallOperationResult.Fail($"Target game directory does not exist: {gameDir}");
            }

            string normalizedRoot = Path.GetFullPath(gameDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;

            int removed = 0;
            try
            {
                progress?.Report(new InstallProgress(10, "installer.stage.uninstalling", gameDir));

                IReadOnlyList<string> otherMods = removeBepInEx ? FindOtherMods(gameDir) : Array.Empty<string>();
                if (otherMods.Count > 0)
                {
                    removeBepInEx = false;
                }

                var manifest = ReadInstallManifest(gameDir);
                if (manifest != null)
                {
                    foreach (string relPath in manifest.InstalledFiles)
                    {
                        bool isPluginFile = IsInsidePluginFolder(relPath);
                        bool isConfigFile = IsUserConfigPath(relPath);

                        if (!removeBepInEx && !isPluginFile && !(removeUserConfig && isConfigFile))
                        {
                            continue;
                        }
                        if (!removeUserConfig && isConfigFile)
                        {
                            continue;
                        }
                        if (isPluginFile)
                        {
                            // Removed with the plugin folder below, which leaves folders alone that are only links.
                            continue;
                        }

                        string fullPath = Path.GetFullPath(Path.Combine(gameDir, relPath));
                        if (fullPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase) && File.Exists(fullPath))
                        {
                            File.Delete(fullPath);
                            removed++;
                        }
                    }
                }

                // When removeUserConfig is requested without removing BepInEx, also remove runtime-generated mod config files.
                if (removeUserConfig && !removeBepInEx)
                {
                    for (int i = 0; i < ModRuntimeConfigFiles.Length; i++)
                    {
                        string cfgFull = Path.GetFullPath(Path.Combine(gameDir, ModRuntimeConfigFiles[i]));
                        if (cfgFull.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase) && File.Exists(cfgFull))
                        {
                            File.Delete(cfgFull);
                            removed++;
                        }
                    }
                }

                // Remove plugin directory (and manifest) cleanly
                string pluginDir = Path.Combine(gameDir, PluginRelativeFolder);
                bool keptPlayerLocales = false;
                if (Directory.Exists(pluginDir))
                {
                    removed += DeleteTree(pluginDir, removeUserConfig ? null : f => IsPlayerLocaleFile(pluginDir, f));
                    keptPlayerLocales = Directory.Exists(pluginDir);
                }

                if (removeBepInEx)
                {
                    progress?.Report(new InstallProgress(70, "installer.stage.removing_bepinex", string.Empty));
                    for (int i = 0; i < BepInExCoreFiles.Length; i++)
                    {
                        string p = Path.Combine(gameDir, BepInExCoreFiles[i]);
                        if (File.Exists(p))
                        {
                            File.Delete(p);
                            removed++;
                        }
                    }

                    string bepDir = Path.Combine(gameDir, "BepInEx");
                    if (Directory.Exists(bepDir))
                    {
                        if (removeUserConfig)
                        {
                            removed += DeleteTree(bepDir);
                        }
                        else
                        {
                            // Preserve BepInEx\config while removing core/plugins/cache/patchers/LogOutput.log
                            foreach (string sub in new[] { "core", "plugins", "cache", "patchers" })
                            {
                                if (sub == "plugins" && keptPlayerLocales) continue;
                                string subPath = Path.Combine(bepDir, sub);
                                if (Directory.Exists(subPath))
                                {
                                    removed += DeleteTree(subPath);
                                }
                            }
                            string logFile = Path.Combine(bepDir, "LogOutput.log");
                            if (File.Exists(logFile))
                            {
                                File.Delete(logFile);
                                removed++;
                            }
                        }
                    }
                }

                progress?.Report(new InstallProgress(100, "installer.stage.complete", string.Empty));
                return InstallOperationResult.Ok(null, 0, removed, otherMods);
            }
            catch (Exception ex)
            {
                return InstallOperationResult.Fail(ex.Message);
            }
        }

        private static void WriteInstallManifest(string gameDir, string version, GameEdition edition, List<string> installedFiles)
        {
            string manifestPath = Path.Combine(gameDir, ManifestRelativePath);
            string? dir = Path.GetDirectoryName(manifestPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir!);
            }

            var payload = new Dictionary<string, object?>
            {
                ["version"] = version,
                ["edition"] = edition.ToString(),
                ["installedAtUtc"] = DateTime.UtcNow.ToString("O"),
                ["installedFiles"] = installedFiles
            };

            string json = SimpleJson.Serialize(payload, indented: true);
            File.WriteAllText(manifestPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        private static void SeedDefaultBepInExLoggingConfigIfMissing(string gameDir)
        {
            string bepInExDir = Path.Combine(gameDir, "BepInEx");
            if (!Directory.Exists(bepInExDir))
            {
                return;
            }

            string configDir = Path.Combine(bepInExDir, "config");
            string cfgPath = Path.Combine(configDir, "BepInEx.cfg");
            if (File.Exists(cfgPath))
            {
                return;
            }

            if (!Directory.Exists(configDir))
            {
                Directory.CreateDirectory(configDir);
            }

            const string minimalConfig = "[Logging.Disk]\r\nEnabled = true\r\nWriteUnityLog = true\r\n";
            File.WriteAllText(cfgPath, minimalConfig, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        private static bool IsInsidePluginFolder(string relativePath)
        {
            string norm = relativePath.Replace('/', '\\').TrimStart('\\');
            return norm.Equals(PluginRelativeFolder, StringComparison.OrdinalIgnoreCase) ||
                   norm.StartsWith(PluginRelativeFolder + @"\", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsModDll(string relativePath)
        {
            string norm = relativePath.Replace('/', '\\').TrimStart('\\');
            string prefix = PluginRelativeFolder + @"\";
            if (!norm.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;

            string name = norm.Substring(prefix.Length);
            return string.Equals(name, "MilkiDeliveryAccess.Demo.dll", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "MilkiDeliveryAccess.Full.dll", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True for a language file that the player added to the mod's <c>locales</c> folder.</summary>
        private static bool IsPlayerLocaleFile(string pluginDir, string file)
        {
            // The player may have typed the game folder with forward slashes.
            string localesDir = Path.GetFullPath(Path.Combine(pluginDir, "locales"));
            if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(file)), localesDir, StringComparison.OrdinalIgnoreCase)) return false;

            string name = Path.GetFileNameWithoutExtension(file);
            foreach (string shipped in new[] { "mod_en", "mod_th", "game_th" })
            {
                if (string.Equals(name, shipped, StringComparison.OrdinalIgnoreCase)) return false;
            }

            string ext = Path.GetExtension(file);
            return (name.StartsWith("mod_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("game_", StringComparison.OrdinalIgnoreCase)) &&
                   (string.Equals(ext, ".txt", StringComparison.OrdinalIgnoreCase) || string.Equals(ext, ".json", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Deletes a folder with everything in it and returns the number of deleted files. A folder that is only a link to
        /// another place (a junction, for example one a translator made for <c>locales</c>) is removed as a link: the files
        /// it points to belong to the player.
        /// </summary>
        /// <param name="keep">Files to leave in place, together with the folders that hold them.</param>
        private static int DeleteTree(string dir, Predicate<string>? keep = null)
        {
            if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
            {
                if (keep == null || !HoldsFile(dir, keep)) Directory.Delete(dir);
                return 0;
            }

            int removed = 0;
            foreach (string file in Directory.GetFiles(dir))
            {
                if (keep != null && keep(file)) continue;
                File.Delete(file);
                removed++;
            }
            foreach (string folder in Directory.GetDirectories(dir))
            {
                removed += DeleteTree(folder, keep);
            }

            if (Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir);
            return removed;
        }

        private static bool HoldsFile(string linkedDir, Predicate<string> match)
        {
            try
            {
                return Array.Exists(Directory.GetFiles(linkedDir), match);
            }
            catch (IOException)
            {
                // The place the link points to no longer exists.
                return false;
            }
        }

        private static bool IsUserConfigPath(string relativePath)
        {
            string norm = relativePath.Replace('/', '\\').TrimStart('\\');
            return norm.StartsWith(@"BepInEx\config\", StringComparison.OrdinalIgnoreCase);
        }
    }
}
