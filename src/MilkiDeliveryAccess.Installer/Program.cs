using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows.Forms;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Speech;

namespace MilkiDeliveryAccess.Installer
{
    internal static class Program
    {
        private const string EmbeddedPrismResourceName = "MilkiDeliveryAccess.Installer.prism.dll";
        private const string PrismCacheVersionFolder = "prism-0.18.4";

        [STAThread]
        private static void Main(string[] args)
        {
            ApplicationConfiguration.Initialize();

            bool explicitCheckUpdates = false;
            bool disableStartupCheck = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--check-updates", StringComparison.OrdinalIgnoreCase))
                    {
                        explicitCheckUpdates = true;
                    }
                    else if (string.Equals(args[i], "--no-update-check", StringComparison.OrdinalIgnoreCase))
                    {
                        disableStartupCheck = true;
                    }
                }
            }

            var localization = new LocalizationManager(loadEmbeddedResources: true);
            string localesDir = Path.Combine(AppContext.BaseDirectory, "locales");
            localization.LoadExternalLocales(localesDir);

            string nativeDir = EnsureEmbeddedPrismExtracted();
            using var speech = new PrismSpeechService();
            speech.LanguageCode = localization.CurrentLanguage;
            speech.Initialize(nativeDir);

            Application.Run(new MainForm(
                localization,
                speech,
                autoCheckUpdates: !disableStartupCheck,
                focusWhatsNewOnFreshInstall: explicitCheckUpdates));
        }

        /// <summary>
        /// Extracts the embedded <c>prism.dll</c> resource (bundled inside single-file standalone builds)
        /// once into <c>%LOCALAPPDATA%\MilkiDeliveryAccess\native\prism-0.18.4\prism.dll</c>.
        /// Skips rewriting when an existing copy matches length and SHA-256 (avoiding locked-file errors)
        /// and safely falls back to <see cref="AppContext.BaseDirectory"/> on any failure.
        /// </summary>
        private static string EnsureEmbeddedPrismExtracted()
        {
            string fallbackDir = AppContext.BaseDirectory;
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using Stream? resourceStream = asm.GetManifestResourceStream(EmbeddedPrismResourceName);
                if (resourceStream == null)
                {
                    return fallbackDir;
                }

                byte[] embeddedBytes;
                using (var ms = new MemoryStream())
                {
                    resourceStream.CopyTo(ms);
                    embeddedBytes = ms.ToArray();
                }

                if (embeddedBytes.Length == 0)
                {
                    return fallbackDir;
                }

                string rootBase = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrWhiteSpace(rootBase))
                {
                    rootBase = Path.GetTempPath();
                }

                string targetDir = Path.Combine(rootBase, "MilkiDeliveryAccess", "native", PrismCacheVersionFolder);
                string targetPath = Path.Combine(targetDir, "prism.dll");
                byte[] expectedHash = SHA256.HashData(embeddedBytes);

                if (FileMatchesHash(targetPath, embeddedBytes.Length, expectedHash))
                {
                    return targetDir;
                }

                Directory.CreateDirectory(targetDir);
                string tempPath = Path.Combine(targetDir, $"prism.{Guid.NewGuid():N}.tmp");
                try
                {
                    File.WriteAllBytes(tempPath, embeddedBytes);
                    File.Move(tempPath, targetPath, overwrite: true);
                    return targetDir;
                }
                catch
                {
                    TryDeleteQuietly(tempPath);
                    // Another concurrent instance may have extracted/locked the identical DLL right before File.Move.
                    if (FileMatchesHash(targetPath, embeddedBytes.Length, expectedHash))
                    {
                        return targetDir;
                    }
                    return fallbackDir;
                }
            }
            catch
            {
                return fallbackDir;
            }
        }

        private static bool FileMatchesHash(string path, int expectedLength, byte[] expectedHash)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length != expectedLength)
                {
                    return false;
                }

                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sha = SHA256.Create();
                byte[] actualHash = sha.ComputeHash(fs);
                return actualHash.SequenceEqual(expectedHash);
            }
            catch
            {
                return false;
            }
        }

        private static void TryDeleteQuietly(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // Ignore temp cleanup errors
            }
        }
    }
}
