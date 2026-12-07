using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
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

        private InstallOperationResult(bool success, string? installedVersion, int filesWritten, int filesRemoved, string? errorMessage)
        {
            Success = success;
            InstalledVersion = installedVersion;
            FilesWritten = filesWritten;
            FilesRemoved = filesRemoved;
            ErrorMessage = errorMessage;
        }

        public static InstallOperationResult Ok(string? version, int written, int removed) =>
            new InstallOperationResult(true, version, written, removed, null);

        public static InstallOperationResult Fail(string error) =>
            new InstallOperationResult(false, null, 0, 0, error);
    }

    /// <summary>
    /// Installs, updates, repairs, and cleanly uninstalls MilkiDeliveryAccess mod archives into a game directory.
    /// Protects against Zip Slip path traversal, preserves BepInEx\config user settings, and tracks files via install-manifest.json.
    /// </summary>
    public static class ModInstallerEngine
    {
        public const string PluginRelativeFolder = @"BepInEx\plugins\MilkiDeliveryAccess";
        public const string ManifestRelativePath = @"BepInEx\plugins\MilkiDeliveryAccess\install-manifest.json";

        private static readonly string[] BepInExCoreFiles =
        {
            "winhttp.dll",
            "doorstop_config.ini",
            ".doorstop_version"
        };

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
                    int totalEntries = archive.Entries.Count;
                    int processed = 0;

                    foreach (var entry in archive.Entries)
                    {
                        processed++;
                        // Skip directory entries
                        if (string.IsNullOrEmpty(entry.Name))
                        {
                            continue;
                        }

                        string relativePath = entry.FullName.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
                        string destinationPath = Path.GetFullPath(Path.Combine(gameDir, relativePath));

                        // Guard against Zip Slip path traversal
                        if (!destinationPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
                        {
                            return InstallOperationResult.Fail($"Unsafe archive path detected: {entry.FullName}");
                        }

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

                        int pct = 10 + (int)((processed / (double)Math.Max(1, totalEntries)) * 75.0);
                        progress?.Report(new InstallProgress(pct, "installer.stage.extracting", relativePath));
                    }
                }

                // Clean up obsolete mod-plugin files from a previous version that are no longer in the new archive
                if (previousManifest != null)
                {
                    var newSet = new HashSet<string>(writtenRelativePaths, StringComparer.OrdinalIgnoreCase);
                    foreach (string oldRel in previousManifest.InstalledFiles)
                    {
                        if (!oldRel.StartsWith(PluginRelativeFolder, StringComparison.OrdinalIgnoreCase))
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

                var manifest = ReadInstallManifest(gameDir);
                if (manifest != null)
                {
                    foreach (string relPath in manifest.InstalledFiles)
                    {
                        if (!removeBepInEx && !relPath.StartsWith(PluginRelativeFolder, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        if (!removeUserConfig && IsUserConfigPath(relPath))
                        {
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

                // Remove plugin directory (and manifest) cleanly
                string pluginDir = Path.Combine(gameDir, PluginRelativeFolder);
                if (Directory.Exists(pluginDir))
                {
                    foreach (string f in Directory.GetFiles(pluginDir, "*", SearchOption.AllDirectories))
                    {
                        File.Delete(f);
                        removed++;
                    }
                    Directory.Delete(pluginDir, recursive: true);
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
                            Directory.Delete(bepDir, recursive: true);
                        }
                        else
                        {
                            // Preserve BepInEx\config while removing core/plugins/cache/patchers/LogOutput.log
                            foreach (string sub in new[] { "core", "plugins", "cache", "patchers" })
                            {
                                string subPath = Path.Combine(bepDir, sub);
                                if (Directory.Exists(subPath))
                                {
                                    Directory.Delete(subPath, recursive: true);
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
                return InstallOperationResult.Ok(null, 0, removed);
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

        private static bool IsUserConfigPath(string relativePath)
        {
            string norm = relativePath.Replace('/', '\\');
            return norm.StartsWith(@"BepInEx\config\", StringComparison.OrdinalIgnoreCase);
        }
    }
}
