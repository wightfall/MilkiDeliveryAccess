using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MilkiDeliveryAccess.Core;
using MilkiDeliveryAccess.Core.Edition;
using MilkiDeliveryAccess.Core.Updating;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class SemVerTests
    {
        [Theory]
        [InlineData("1.0.0", 1, 0, 0, "", "")]
        [InlineData("v1.2.3", 1, 2, 3, "", "")]
        [InlineData("V2.0.1-beta.1", 2, 0, 1, "beta.1", "")]
        [InlineData("1.0.0-rc.1+build.42", 1, 0, 0, "rc.1", "build.42")]
        [InlineData("0.18.4", 0, 18, 4, "", "")]
        public void Parse_ValidVersions_ExtractsComponents(
            string input, int major, int minor, int patch, string pre, string build)
        {
            Assert.True(SemVer.TryParse(input, out var v));
            Assert.Equal(major, v.Major);
            Assert.Equal(minor, v.Minor);
            Assert.Equal(patch, v.Patch);
            Assert.Equal(pre, v.PreRelease);
            Assert.Equal(build, v.BuildMetadata);
            Assert.Equal(!string.IsNullOrEmpty(pre), v.IsPreRelease);
            Assert.Equal(v, SemVer.Parse(input));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("1.0")]
        [InlineData("01.0.0")]
        [InlineData("1.0.0.0")]
        [InlineData("abc")]
        [InlineData("v1.2.-3")]
        public void TryParse_InvalidVersions_ReturnsFalseAndParseThrows(string? input)
        {
            Assert.False(SemVer.TryParse(input, out _));
            if (input != null)
            {
                Assert.Throws<FormatException>(() => SemVer.Parse(input));
            }
        }

        [Fact]
        public void Comparison_FollowsSemVer2PrecedenceRules()
        {
            var ordered = new[]
            {
                SemVer.Parse("1.0.0-alpha"),
                SemVer.Parse("1.0.0-alpha.1"),
                SemVer.Parse("1.0.0-alpha.beta"),
                SemVer.Parse("1.0.0-beta"),
                SemVer.Parse("1.0.0-beta.2"),
                SemVer.Parse("1.0.0-beta.11"),
                SemVer.Parse("1.0.0-rc.1"),
                SemVer.Parse("v1.0.0"),
                SemVer.Parse("1.0.1"),
                SemVer.Parse("1.1.0"),
                SemVer.Parse("2.0.0-alpha.1"),
                SemVer.Parse("2.0.0")
            };

            for (int i = 0; i < ordered.Length; i++)
            {
                for (int j = i + 1; j < ordered.Length; j++)
                {
                    Assert.True(ordered[i] < ordered[j], $"Expected {ordered[i]} < {ordered[j]}");
                    Assert.True(ordered[j] > ordered[i], $"Expected {ordered[j]} > {ordered[i]}");
                    Assert.True(ordered[i] <= ordered[j]);
                    Assert.True(ordered[j] >= ordered[i]);
                    Assert.True(ordered[i] != ordered[j]);
                }
            }

            // Build metadata does not affect precedence
            var a = SemVer.Parse("1.0.0+exp.sha.5114f85");
            var b = SemVer.Parse("1.0.0+20130313144700");
            Assert.True(a == b);
            Assert.Equal(0, a.CompareTo(b));
            Assert.Equal("1.0.0+exp.sha.5114f85", a.ToString());
        }
    }

    public sealed class GitHubUpdateCheckerTests
    {
        private const string SampleReleasesJson = @"[
  {
    ""tag_name"": ""v1.2.0-beta.1"",
    ""name"": ""v1.2.0 Beta 1"",
    ""html_url"": ""https://github.com/wightfall/MilkiDeliveryAccess/releases/tag/v1.2.0-beta.1"",
    ""body"": ""Beta notes"",
    ""prerelease"": true,
    ""draft"": false,
    ""published_at"": ""2026-12-08T00:00:00Z"",
    ""assets"": [
      { ""name"": ""MilkiDeliveryAccess-Demo-1.2.0-beta.1.zip"", ""browser_download_url"": ""https://example.invalid/demo-beta.zip"", ""size"": 1024 }
    ]
  },
  {
    ""tag_name"": ""v2.0.0"",
    ""name"": ""Draft Release"",
    ""html_url"": ""https://github.com/wightfall/MilkiDeliveryAccess/releases/tag/v2.0.0"",
    ""body"": ""Draft"",
    ""prerelease"": false,
    ""draft"": true,
    ""published_at"": ""2026-12-09T00:00:00Z"",
    ""assets"": []
  },
  {
    ""tag_name"": ""v1.1.0"",
    ""name"": ""v1.1.0 Stable"",
    ""html_url"": ""https://github.com/wightfall/MilkiDeliveryAccess/releases/tag/v1.1.0"",
    ""body"": ""Stable notes"",
    ""prerelease"": false,
    ""draft"": false,
    ""published_at"": ""2026-12-07T10:00:00Z"",
    ""assets"": [
      { ""name"": ""MilkiDeliveryAccess-Demo-1.1.0.zip"", ""browser_download_url"": ""https://example.invalid/demo-1.1.0.zip"", ""size"": 2048 },
      { ""name"": ""MilkiDeliveryAccess-Full-1.1.0.zip"", ""browser_download_url"": ""https://example.invalid/full-1.1.0.zip"", ""size"": 4096 },
      { ""name"": ""MilkiDeliveryAccess-Installer-1.1.0.zip"", ""browser_download_url"": ""https://example.invalid/installer-1.1.0.zip"", ""size"": 8192 },
      { ""name"": ""SHA256SUMS.txt"", ""browser_download_url"": ""https://example.invalid/SHA256SUMS.txt"", ""size"": 256 }
    ]
  },
  {
    ""tag_name"": ""v1.0.0"",
    ""name"": ""Initial Release"",
    ""html_url"": ""https://github.com/wightfall/MilkiDeliveryAccess/releases/tag/v1.0.0"",
    ""body"": ""Initial"",
    ""prerelease"": false,
    ""draft"": false,
    ""published_at"": ""2026-12-01T00:00:00Z"",
    ""assets"": []
  },
  {
    ""tag_name"": ""not-a-semver"",
    ""name"": ""Ignored"",
    ""prerelease"": false,
    ""draft"": false,
    ""assets"": []
  }
]";

        private sealed class FakeHttpHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
            public FakeHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) => _responder = responder;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                return Task.FromResult(_responder(request));
            }
        }

        [Fact]
        public void ParseAndSelectLatest_FiltersDraftsAndPrereleasesAndSelectsEditionAssets()
        {
            var releases = GitHubUpdateChecker.ParseReleasesJson(SampleReleasesJson);
            Assert.Equal(4, releases.Count); // "not-a-semver" skipped

            // Stable selection ignores draft v2.0.0 and prerelease v1.2.0-beta.1
            var stable = GitHubUpdateChecker.SelectLatestRelease(releases, includePreReleases: false);
            Assert.NotNull(stable);
            Assert.Equal(SemVer.Parse("1.1.0"), stable!.Version);
            Assert.Equal("v1.1.0", stable.TagName);

            var demoAsset = stable.FindAssetForEdition(GameEdition.Demo);
            var fullAsset = stable.FindAssetForEdition(GameEdition.Full);
            var installerAsset = stable.FindInstallerAsset();
            var checksumsAsset = stable.FindChecksumsAsset();

            Assert.NotNull(demoAsset);
            Assert.Equal("MilkiDeliveryAccess-Demo-1.1.0.zip", demoAsset!.Name);
            Assert.Equal(2048L, demoAsset.SizeBytes);

            Assert.NotNull(fullAsset);
            Assert.Equal("MilkiDeliveryAccess-Full-1.1.0.zip", fullAsset!.Name);

            Assert.NotNull(installerAsset);
            Assert.Equal("MilkiDeliveryAccess-Installer-1.1.0.zip", installerAsset!.Name);

            Assert.NotNull(checksumsAsset);
            Assert.Equal("SHA256SUMS.txt", checksumsAsset!.Name);

            // Including prereleases selects v1.2.0-beta.1 (still skipping draft v2.0.0)
            var withPre = GitHubUpdateChecker.SelectLatestRelease(releases, includePreReleases: true);
            Assert.NotNull(withPre);
            Assert.Equal(SemVer.Parse("1.2.0-beta.1"), withPre!.Version);

            // Single release object JSON (as returned by /releases/latest) also parses cleanly
            string singleJson = @"{ ""tag_name"": ""v1.3.0"", ""name"": ""Latest"", ""prerelease"": false, ""draft"": false, ""assets"": [] }";
            var singleList = GitHubUpdateChecker.ParseReleasesJson(singleJson);
            Assert.Single(singleList);
            Assert.Equal(SemVer.Parse("1.3.0"), singleList[0].Version);
        }

        [Fact]
        public async Task CheckForUpdateAsync_HandlesUpdateAvailableUpToDateAndHttpErrors()
        {
            using var okClient = new HttpClient(new FakeHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(SampleReleasesJson, Encoding.UTF8, "application/json")
            }));

            var checker = new GitHubUpdateChecker(ModInfo.GitHubOwner, ModInfo.GitHubRepo, okClient);
            Assert.Equal("https://api.github.com/repos/wightfall/MilkiDeliveryAccess/releases", checker.ReleasesApiUrl);

            // 1.0.0 -> 1.1.0 update available
            var updateResult = await checker.CheckForUpdateAsync(SemVer.Parse("1.0.0"), GameEdition.Demo);
            Assert.True(updateResult.Success);
            Assert.True(updateResult.UpdateAvailable);
            Assert.Equal(SemVer.Parse("1.1.0"), updateResult.LatestRelease!.Version);
            Assert.Equal("MilkiDeliveryAccess-Demo-1.1.0.zip", updateResult.MatchingAsset!.Name);

            // 1.1.0 -> up to date
            var upToDateResult = await checker.CheckForUpdateAsync(SemVer.Parse("1.1.0"), GameEdition.Demo);
            Assert.True(upToDateResult.Success);
            Assert.False(upToDateResult.UpdateAvailable);

            // HTTP 503 failure
            using var errClient = new HttpClient(new FakeHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
            var errChecker = new GitHubUpdateChecker("wightfall", "MilkiDeliveryAccess", errClient);
            var failResult = await errChecker.CheckForUpdateAsync(SemVer.Parse("1.0.0"), GameEdition.Demo);
            Assert.False(failResult.Success);
            Assert.False(failResult.UpdateAvailable);
            Assert.Contains("503", failResult.ErrorMessage);
        }

        [Fact]
        public void FindInstallerDemoAndFullAssets_PrefersSingleFileExeWithZipFallback_AndStrictlySelectsZipForMods()
        {
            // 1. When both .zip and .exe installer assets exist (even with .zip listed first), .exe wins!
            var bothRelease = new GitHubReleaseInfo(
                "v1.3.0",
                SemVer.Parse("1.3.0"),
                "v1.3.0",
                "https://example.com/v1.3.0",
                "Notes",
                isPreRelease: false,
                isDraft: false,
                "2026-12-07T00:00:00Z",
                new[]
                {
                    new GitHubReleaseAsset("MilkiDeliveryAccess-Installer-v1.3.0-win-x64.exe.sha256", "https://example.com/sha", 64),
                    new GitHubReleaseAsset("MilkiDeliveryAccess-Installer-v1.3.0-win-x64.zip", "https://example.com/inst.zip", 1000),
                    new GitHubReleaseAsset("MilkiDeliveryAccess-Installer-v1.3.0.exe", "https://example.com/inst-generic.exe", 2000),
                    new GitHubReleaseAsset("MilkiDeliveryAccess-Installer-v1.3.0-win-x64.exe", "https://example.com/inst.exe", 3000),
                    new GitHubReleaseAsset("MilkiDeliveryAccess-Demo-v1.3.0-win-x64.exe", "https://example.com/demo.exe", 4000),
                    new GitHubReleaseAsset("MilkiDeliveryAccess-Demo-v1.3.0-win-x64.zip", "https://example.com/demo.zip", 5000),
                    new GitHubReleaseAsset("MilkiDeliveryAccess-Full-v1.3.0-win-x64.exe", "https://example.com/full.exe", 6000)
                });

            Assert.Equal("MilkiDeliveryAccess-Installer-v1.3.0-win-x64.exe", bothRelease.FindInstallerAsset()?.Name);
            Assert.Equal("MilkiDeliveryAccess-Installer-v1.3.0-win-x64.exe", GitHubUpdateChecker.FindInstallerAsset(bothRelease)?.Name);
            Assert.Equal("MilkiDeliveryAccess-Demo-v1.3.0-win-x64.zip", bothRelease.FindDemoAsset()?.Name);
            Assert.Equal("MilkiDeliveryAccess-Demo-v1.3.0-win-x64.zip", GitHubUpdateChecker.FindDemoAsset(bothRelease)?.Name);
            Assert.Equal("MilkiDeliveryAccess-Demo-v1.3.0-win-x64.zip", bothRelease.FindAssetForEdition(GameEdition.Demo)?.Name);
            // Full only has .exe (no .zip) -> strictly returns null!
            Assert.Null(bothRelease.FindFullAsset());
            Assert.Null(GitHubUpdateChecker.FindFullAsset(bothRelease));
            Assert.Null(bothRelease.FindAssetForEdition(GameEdition.Full));

            // 2. Fallback to .zip installer when no .exe is published
            var zipOnlyRelease = new GitHubReleaseInfo(
                "v1.2.0",
                SemVer.Parse("1.2.0"),
                "v1.2.0",
                "https://example.com/v1.2.0",
                "Legacy",
                isPreRelease: false,
                isDraft: false,
                "2026-12-05T00:00:00Z",
                new[]
                {
                    new GitHubReleaseAsset("MilkiDeliveryAccess-Installer-v1.2.0-win-x64.zip", "https://example.com/v12-inst.zip", 1500),
                    new GitHubReleaseAsset("MilkiDeliveryAccess-Full-v1.2.0-win-x64.zip", "https://example.com/v12-full.zip", 2500)
                });

            Assert.Equal("MilkiDeliveryAccess-Installer-v1.2.0-win-x64.zip", zipOnlyRelease.FindInstallerAsset()?.Name);
            Assert.Equal("MilkiDeliveryAccess-Full-v1.2.0-win-x64.zip", zipOnlyRelease.FindFullAsset()?.Name);
            Assert.Null(GitHubUpdateChecker.FindInstallerAsset(null));
        }
    }

    public sealed class SteamGameLocatorAndInstallerTests
    {
        [Fact]
        public void ParseLibraryFoldersVdf_ParsesModernAndLegacyFormatsAndDeduplicates()
        {
            string vdf = @"
""libraryfolders""
{
    ""0""
    {
        ""path""        ""C:\\Program Files (x86)\\Steam""
    }
    ""1""
    {
        ""path""        ""D:\\SteamLibrary""
    }
    ""2""       ""E:\\LegacySteam""
    ""3""       ""D:\\SteamLibrary""
}";

            var paths = SteamGameLocator.ParseLibraryFoldersVdf(vdf);
            Assert.Equal(3, paths.Count);
            Assert.Equal(@"C:\Program Files (x86)\Steam", paths[0]);
            Assert.Equal(@"D:\SteamLibrary", paths[1]);
            Assert.Equal(@"E:\LegacySteam", paths[2]);

            Assert.Empty(SteamGameLocator.ParseLibraryFoldersVdf(""));
        }

        [Fact]
        public void SteamGameLocator_TempFixture_DiscoversBothDemoAndFullInstalls()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "mdaccess-steam-" + Guid.NewGuid().ToString("N"));
            try
            {
                string steamRoot1 = Path.Combine(tempRoot, "SteamMain");
                string steamRoot2 = Path.Combine(tempRoot, "SteamLib2");
                string demoDir = Path.Combine(steamRoot1, "steamapps", "common", "Milki Delivery Demo");
                string fullDir = Path.Combine(steamRoot2, "steamapps", "common", "Milki Delivery");

                CreateFakeGameInstall(demoDir, withBepInEx: true, appId: ModInfo.DemoSteamAppId);
                CreateFakeGameInstall(fullDir, withBepInEx: false, appId: ModInfo.FullSteamAppId);

                // Write libraryfolders.vdf in steamRoot1 pointing to steamRoot2
                string vdfDir = Path.Combine(steamRoot1, "steamapps");
                Directory.CreateDirectory(vdfDir);
                string escapedLib2 = steamRoot2.Replace("\\", "\\\\");
                File.WriteAllText(
                    Path.Combine(vdfDir, "libraryfolders.vdf"),
                    $"\"libraryfolders\"\n{{\n  \"0\" {{ \"path\" \"{escapedLib2}\" }}\n}}\n",
                    Encoding.UTF8);

                Assert.True(SteamGameLocator.IsValidGameDirectory(demoDir));
                Assert.True(SteamGameLocator.IsValidGameDirectory(fullDir));
                Assert.False(SteamGameLocator.IsValidGameDirectory(tempRoot));
                Assert.Equal(GameEdition.Demo, SteamGameLocator.DetectEdition(demoDir));
                Assert.Equal(GameEdition.Full, SteamGameLocator.DetectEdition(fullDir));

                var found = SteamGameLocator.DiscoverInstallations(extraSteamRoots: new[] { steamRoot1 });
                var detectedDemo = found.Find(i => string.Equals(i.GameDirectory, Path.GetFullPath(demoDir), StringComparison.OrdinalIgnoreCase));
                var detectedFull = found.Find(i => string.Equals(i.GameDirectory, Path.GetFullPath(fullDir), StringComparison.OrdinalIgnoreCase));

                Assert.NotNull(detectedDemo);
                Assert.Equal(GameEdition.Demo, detectedDemo!.Edition);
                Assert.True(detectedDemo.HasBepInEx);
                Assert.Null(detectedDemo.InstalledModVersion);

                Assert.NotNull(detectedFull);
                Assert.Equal(GameEdition.Full, detectedFull!.Edition);
                Assert.False(detectedFull.HasBepInEx);
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
        }

        [Fact]
        public void ModInstallerEngine_InstallUpdatePreserveConfigRepairAndUninstall_EndToEnd()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "mdaccess-inst-" + Guid.NewGuid().ToString("N"));
            try
            {
                string gameDir = Path.Combine(tempRoot, "Milki Delivery Demo");
                CreateFakeGameInstall(gameDir, withBepInEx: false, appId: ModInfo.DemoSteamAppId);

                string zipV1 = Path.Combine(tempRoot, "MilkiDeliveryAccess-Demo-1.0.0.zip");
                CreateTestZip(zipV1, new Dictionary<string, string>
                {
                    ["winhttp.dll"] = "doorstop-v1",
                    ["doorstop_config.ini"] = "[General]\nenabled=true",
                    ["BepInEx/core/BepInEx.dll"] = "bepinex-core",
                    ["BepInEx/config/com.milkideliveryaccess.demo.cfg"] = "Language = en",
                    ["BepInEx/plugins/MilkiDeliveryAccess/MilkiDeliveryAccess.Demo.dll"] = "mod-v1",
                    ["BepInEx/plugins/MilkiDeliveryAccess/obsolete-v1.txt"] = "old-only"
                });

                // 1. Fresh install v1.0.0
                var progressLog = new List<InstallProgress>();
                var syncProgress = new SyncProgress<InstallProgress>(progressLog.Add);
                var installRes = ModInstallerEngine.InstallFromZip(
                    zipV1, gameDir, "1.0.0", GameEdition.Demo, preserveExistingConfig: true, progress: syncProgress);

                Assert.True(installRes.Success, installRes.ErrorMessage);
                Assert.Equal("1.0.0", installRes.InstalledVersion);
                Assert.Equal(6, installRes.FilesWritten);
                Assert.Equal(0, installRes.FilesRemoved);
                Assert.Contains(progressLog, p => p.Percent == 100);

                var manifest1 = ModInstallerEngine.ReadInstallManifest(gameDir);
                Assert.NotNull(manifest1);
                Assert.Equal("1.0.0", manifest1!.Version);
                Assert.Equal(GameEdition.Demo, manifest1.Edition);
                Assert.Equal(6, manifest1.InstalledFiles.Count);
                Assert.True(File.Exists(Path.Combine(gameDir, "BepInEx", "plugins", "MilkiDeliveryAccess", "obsolete-v1.txt")));

                // Simulate user customizing BepInEx\config
                string cfgPath = Path.Combine(gameDir, "BepInEx", "config", "com.milkideliveryaccess.demo.cfg");
                File.WriteAllText(cfgPath, "Language = th\nBeaconVolume = 0.8", Encoding.UTF8);

                // 2. Update to v1.1.0: preserves user config, removes obsolete-v1.txt, updates plugin DLL
                string zipV2 = Path.Combine(tempRoot, "MilkiDeliveryAccess-Demo-1.1.0.zip");
                CreateTestZip(zipV2, new Dictionary<string, string>
                {
                    ["winhttp.dll"] = "doorstop-v1",
                    ["doorstop_config.ini"] = "[General]\nenabled=true",
                    ["BepInEx/core/BepInEx.dll"] = "bepinex-core",
                    ["BepInEx/config/com.milkideliveryaccess.demo.cfg"] = "Language = en",
                    ["BepInEx/plugins/MilkiDeliveryAccess/MilkiDeliveryAccess.Demo.dll"] = "mod-v2",
                    ["BepInEx/plugins/MilkiDeliveryAccess/locales/game_th.json"] = "{}"
                });

                var updateRes = ModInstallerEngine.InstallFromZip(
                    zipV2, gameDir, "1.1.0", GameEdition.Demo, preserveExistingConfig: true);

                Assert.True(updateRes.Success, updateRes.ErrorMessage);
                Assert.Equal("1.1.0", updateRes.InstalledVersion);
                Assert.Equal(1, updateRes.FilesRemoved); // obsolete-v1.txt cleaned up
                Assert.False(File.Exists(Path.Combine(gameDir, "BepInEx", "plugins", "MilkiDeliveryAccess", "obsolete-v1.txt")));
                Assert.Equal("mod-v2", File.ReadAllText(Path.Combine(gameDir, "BepInEx", "plugins", "MilkiDeliveryAccess", "MilkiDeliveryAccess.Demo.dll")));
                Assert.Equal("Language = th\nBeaconVolume = 0.8", File.ReadAllText(cfgPath)); // preserved!

                // 3. Repair: delete plugin DLL and re-install v1.1.0 -> restored while preserving user config
                string pluginDll = Path.Combine(gameDir, "BepInEx", "plugins", "MilkiDeliveryAccess", "MilkiDeliveryAccess.Demo.dll");
                File.Delete(pluginDll);
                Assert.False(File.Exists(pluginDll));

                var repairRes = ModInstallerEngine.InstallFromZip(
                    zipV2, gameDir, "1.1.0", GameEdition.Demo, preserveExistingConfig: true);
                Assert.True(repairRes.Success);
                Assert.True(File.Exists(pluginDll));
                Assert.Equal("Language = th\nBeaconVolume = 0.8", File.ReadAllText(cfgPath));

                // 4. Uninstall mod only (keeps BepInEx core + user config)
                var uninstallModRes = ModInstallerEngine.Uninstall(gameDir, removeBepInEx: false, removeUserConfig: false);
                Assert.True(uninstallModRes.Success);
                Assert.True(uninstallModRes.FilesRemoved > 0);
                Assert.False(Directory.Exists(Path.Combine(gameDir, ModInstallerEngine.PluginRelativeFolder)));
                Assert.Null(ModInstallerEngine.ReadInstallManifest(gameDir));
                Assert.True(File.Exists(Path.Combine(gameDir, "winhttp.dll")));
                Assert.True(File.Exists(cfgPath));

                // 5. Reinstall then uninstall with removeBepInEx=true, removeUserConfig=false -> keeps config, removes BepInEx
                Assert.True(ModInstallerEngine.InstallFromZip(zipV2, gameDir, "1.1.0", GameEdition.Demo, preserveExistingConfig: true).Success);
                var uninstallBepRes = ModInstallerEngine.Uninstall(gameDir, removeBepInEx: true, removeUserConfig: false);
                Assert.True(uninstallBepRes.Success);
                Assert.False(File.Exists(Path.Combine(gameDir, "winhttp.dll")));
                Assert.False(Directory.Exists(Path.Combine(gameDir, "BepInEx", "core")));
                Assert.True(File.Exists(cfgPath));

                // 6. Full clean uninstall including user config
                var uninstallAllRes = ModInstallerEngine.Uninstall(gameDir, removeBepInEx: true, removeUserConfig: true);
                Assert.True(uninstallAllRes.Success);
                Assert.False(Directory.Exists(Path.Combine(gameDir, "BepInEx")));
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
        }

        [Theory]
        [InlineData("../../evil.txt")]
        [InlineData("..\\..\\evil.txt")]
        [InlineData("BepInEx/../../../escape.dll")]
        public void ModInstallerEngine_RejectsZipSlipPathTraversal(string maliciousEntryPath)
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "mdaccess-zipslip-" + Guid.NewGuid().ToString("N"));
            try
            {
                string gameDir = Path.Combine(tempRoot, "sub", "Milki Delivery Demo");
                CreateFakeGameInstall(gameDir, withBepInEx: false, appId: ModInfo.DemoSteamAppId);

                string maliciousZip = Path.Combine(tempRoot, "evil.zip");
                CreateTestZip(maliciousZip, new Dictionary<string, string>
                {
                    [maliciousEntryPath] = "pwned"
                });

                var res = ModInstallerEngine.InstallFromZip(maliciousZip, gameDir, "1.0.0", GameEdition.Demo);
                Assert.False(res.Success);
                Assert.Contains("Unsafe archive path", res.ErrorMessage);
                Assert.False(File.Exists(Path.Combine(tempRoot, "evil.txt")));
                Assert.False(File.Exists(Path.Combine(tempRoot, "escape.dll")));
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
        }

        [Fact]
        public void ModInstallerEngine_MissingZipOrGameDir_FailsGracefully()
        {
            string missing = Path.Combine(Path.GetTempPath(), "mdaccess-missing-" + Guid.NewGuid().ToString("N"));
            var res1 = ModInstallerEngine.InstallFromZip(missing + ".zip", missing, "1.0.0", GameEdition.Demo);
            Assert.False(res1.Success);

            var res2 = ModInstallerEngine.Uninstall(missing);
            Assert.False(res2.Success);
            Assert.Null(ModInstallerEngine.ReadInstallManifest(missing));
        }

        [Fact]
        public void SemVer_RejectsLeadingZeroNumericPrerelease_AndHashCodeConsistent()
        {
            Assert.False(SemVer.TryParse("1.0.0-01", out _));
            Assert.False(SemVer.TryParse("1.0.0-alpha.01", out _));
            Assert.False(SemVer.TryParse("1.0.0-00", out _));

            Assert.True(SemVer.TryParse("1.0.0-0", out var zeroPre));
            Assert.True(SemVer.TryParse("1.0.0-0alpha", out var alphaNumPre));
            Assert.Equal("0", zeroPre.PreRelease);
            Assert.Equal("0alpha", alphaNumPre.PreRelease);

            var a = SemVer.Parse("1.4.1");
            var b = new SemVer(1, 4, 1);
            Assert.Equal(a, b);
            Assert.Equal(a.GetHashCode(), b.GetHashCode());
        }

        [Fact]
        public void GitHubReleaseInfo_UnknownEditionReturnsNull_AndChecksumsAssetDetected()
        {
            var release = new GitHubReleaseInfo(
                "v1.4.1",
                SemVer.Parse("1.4.1"),
                "v1.4.1",
                "https://example.com/v1.4.1",
                "Notes",
                isPreRelease: false,
                isDraft: false,
                "2026-12-14T00:00:00Z",
                new[]
                {
                    new GitHubReleaseAsset("MilkiDeliveryAccess-Demo-v1.4.1-win-x64.zip", "https://example.com/demo.zip", 1024),
                    new GitHubReleaseAsset("SHA256SUMS.txt", "https://example.com/SHA256SUMS.txt", 128)
                });

            Assert.Null(release.FindAssetForEdition(GameEdition.Unknown));
            Assert.Equal("SHA256SUMS.txt", release.FindChecksumsAsset()?.Name);
        }

        [Fact]
        public async Task GitHubUpdateChecker_CancellationPropagates_AndRateLimitDetected()
        {
            // 1. CancellationToken cancellation propagates OperationCanceledException
            using var cancelClient = new HttpClient(new StubHttpHandler((_, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
            }));
            using var cancelChecker = new GitHubUpdateChecker("owner", "repo", cancelClient);
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                cancelChecker.CheckForUpdateAsync(SemVer.Parse("1.0.0"), GameEdition.Demo, cancellationToken: cts.Token));

            // 2. HTTP 403 with X-RateLimit-Remaining: 0 reports rate limit cleanly
            using var rateLimitClient = new HttpClient(new StubHttpHandler((_, _) =>
            {
                var resp = new HttpResponseMessage(HttpStatusCode.Forbidden);
                resp.Headers.TryAddWithoutValidation("X-RateLimit-Remaining", "0");
                return Task.FromResult(resp);
            }));
            using var rateChecker = new GitHubUpdateChecker("owner", "repo", rateLimitClient);
            var rateRes = await rateChecker.CheckForUpdateAsync(SemVer.Parse("1.0.0"), GameEdition.Demo);
            Assert.False(rateRes.Success);
            Assert.Contains("rate limit", rateRes.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void ModInstallerEngine_Sha256ParseAndVerify_AndTwoPassZipSlipAndConfigUninstall()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "mdaccess-hardening-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                // 1. SHA-256 parse & verify
                string sampleFile = Path.Combine(tempRoot, "MilkiDeliveryAccess-Demo-v1.4.1-win-x64.zip");
                File.WriteAllText(sampleFile, "verified-payload", new UTF8Encoding(false));
                string computed = ModInstallerEngine.ComputeFileSha256Hex(sampleFile);
                Assert.Equal(64, computed.Length);

                string sumsContent = $"{computed}  MilkiDeliveryAccess-Demo-v1.4.1-win-x64.zip\n" +
                                     $"{new string('a', 64)} *OtherAsset.exe\n";
                Assert.Equal(computed, ModInstallerEngine.ParseExpectedSha256(sumsContent, "MilkiDeliveryAccess-Demo-v1.4.1-win-x64.zip"));
                Assert.True(ModInstallerEngine.VerifyFileSha256(sampleFile, computed.ToUpperInvariant()));
                Assert.False(ModInstallerEngine.VerifyFileSha256(sampleFile, new string('0', 64)));

                // 2. Two-pass Zip Slip writes ZERO files when entry 2 is malicious
                string gameDir = Path.Combine(tempRoot, "sub", "Milki Delivery Demo");
                CreateFakeGameInstall(gameDir, withBepInEx: false, appId: ModInfo.DemoSteamAppId);

                string mixedMaliciousZip = Path.Combine(tempRoot, "mixed_evil.zip");
                CreateTestZip(mixedMaliciousZip, new Dictionary<string, string>
                {
                    ["BepInEx/plugins/MilkiDeliveryAccess/good.dll"] = "should-not-be-written",
                    ["../../evil_second.txt"] = "pwned"
                });
                var zipRes = ModInstallerEngine.InstallFromZip(mixedMaliciousZip, gameDir, "1.4.1", GameEdition.Demo);
                Assert.False(zipRes.Success);
                Assert.False(File.Exists(Path.Combine(gameDir, "BepInEx", "plugins", "MilkiDeliveryAccess", "good.dll")));
                Assert.False(File.Exists(Path.Combine(tempRoot, "evil_second.txt")));

                // 3. Uninstall(removeBepInEx: false, removeUserConfig: true) removes runtime mod config while keeping BepInEx
                string cleanZip = Path.Combine(tempRoot, "clean.zip");
                CreateTestZip(cleanZip, new Dictionary<string, string>
                {
                    ["winhttp.dll"] = "doorstop",
                    ["BepInEx/core/BepInEx.dll"] = "core",
                    ["BepInEx/config/BepInEx.cfg.recommended"] = "rec",
                    ["BepInEx/plugins/MilkiDeliveryAccess/MilkiDeliveryAccess.Demo.dll"] = "mod"
                });
                Assert.True(ModInstallerEngine.InstallFromZip(cleanZip, gameDir, "1.4.1", GameEdition.Demo).Success);
                string runtimeCfg = Path.Combine(gameDir, "BepInEx", "config", "com.milkideliveryaccess.demo.cfg");
                File.WriteAllText(runtimeCfg, "Language = th", Encoding.UTF8);

                var uninstRes = ModInstallerEngine.Uninstall(gameDir, removeBepInEx: false, removeUserConfig: true);
                Assert.True(uninstRes.Success);
                Assert.True(File.Exists(Path.Combine(gameDir, "winhttp.dll")));
                Assert.False(File.Exists(runtimeCfg));
                Assert.False(File.Exists(Path.Combine(gameDir, "BepInEx", "config", "BepInEx.cfg.recommended")));
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
        }

        [Fact]
        public void SteamGameLocator_DetectEdition_ReadsAcfInstallDirAccurately()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "mdaccess-acf-" + Guid.NewGuid().ToString("N"));
            try
            {
                string steamApps = Path.Combine(tempRoot, "steamapps");
                string customDemoDir = Path.Combine(steamApps, "common", "CustomMilkDir");
                string otherDir = Path.Combine(steamApps, "common", "UnrelatedMilkDir");
                Directory.CreateDirectory(Path.Combine(customDemoDir, "MilkiDelivery_Data", "Managed"));
                File.WriteAllText(Path.Combine(customDemoDir, "MilkiDelivery.exe"), "exe");
                File.WriteAllText(Path.Combine(customDemoDir, "MilkiDelivery_Data", "Managed", "Assembly-CSharp.dll"), "dll");

                Directory.CreateDirectory(Path.Combine(otherDir, "MilkiDelivery_Data", "Managed"));
                File.WriteAllText(Path.Combine(otherDir, "MilkiDelivery.exe"), "exe");
                File.WriteAllText(Path.Combine(otherDir, "MilkiDelivery_Data", "Managed", "Assembly-CSharp.dll"), "dll");

                File.WriteAllText(
                    Path.Combine(steamApps, $"appmanifest_{ModInfo.DemoSteamAppId}.acf"),
                    "\"AppState\"\n{\n  \"appid\" \"4694360\"\n  \"installdir\" \"CustomMilkDir\"\n}\n",
                    Encoding.UTF8);

                Assert.Equal(GameEdition.Demo, SteamGameLocator.DetectEdition(customDemoDir));
                // Nothing tells which edition otherDir holds, so it must be taken for neither the Demo nor the full game
                Assert.Equal(GameEdition.Unknown, SteamGameLocator.DetectEdition(otherDir));
                Assert.Equal(GameEdition.Unknown, SteamGameLocator.DetectEdition(tempRoot));
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
        }

        [Fact]
        public void SteamGameLocator_FullGameInFirstLibrary_ListsDemoFirst()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "mdaccess-order-" + Guid.NewGuid().ToString("N"));
            try
            {
                string lib1 = Path.Combine(tempRoot, "Lib1");
                string lib2 = Path.Combine(tempRoot, "Lib2");
                CreateFakeGameInstall(Path.Combine(lib1, "steamapps", "common", "Milki Delivery"), false, ModInfo.FullSteamAppId);
                CreateFakeGameInstall(Path.Combine(lib2, "steamapps", "common", "Milki Delivery Demo"), false, ModInfo.DemoSteamAppId);

                // Real installs on the test machine are left out, so only the two above are compared.
                var editions = SteamGameLocator.DiscoverInstallations(new[] { lib1, lib2 })
                    .FindAll(i => i.GameDirectory.StartsWith(Path.GetFullPath(tempRoot), StringComparison.OrdinalIgnoreCase))
                    .ConvertAll(i => i.Edition);
                Assert.Equal(2, editions.Count);
                Assert.Equal(GameEdition.Demo, editions[0]);
                Assert.Equal(GameEdition.Full, editions[1]);
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        }

        [Theory]
        [InlineData("plugins", "OtherMod", true)]
        [InlineData("plugins", "", true)]
        [InlineData("patchers", "", false)]
        public void Uninstall_WithOtherMods_KeepsLoaderAndTheirFiles(string sub, string folder, bool removeUserConfig)
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "mdaccess-other-" + Guid.NewGuid().ToString("N"));
            try
            {
                string gameDir = Path.Combine(tempRoot, "Milki Delivery Demo");
                CreateFakeGameInstall(gameDir, withBepInEx: true, appId: ModInfo.DemoSteamAppId);
                string bepInEx = Path.Combine(gameDir, "BepInEx");
                string otherMod = Path.Combine(bepInEx, sub, folder, "OtherMod.dll");
                string otherConfig = Path.Combine(bepInEx, "config", "other.cfg");
                string ownMod = Path.Combine(bepInEx, "plugins", "MilkiDeliveryAccess", "MilkiDeliveryAccess.Demo.dll");
                foreach (string file in new[] { otherMod, otherConfig, ownMod, Path.Combine(gameDir, "winhttp.dll") })
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    File.WriteAllText(file, "x");
                }

                var result = ModInstallerEngine.Uninstall(gameDir, removeBepInEx: true, removeUserConfig: removeUserConfig);

                Assert.True(result.Success, result.ErrorMessage);
                Assert.Equal(1, result.LoaderKeptForMods.Count);
                Assert.Equal(folder.Length > 0 ? folder : "OtherMod.dll", result.LoaderKeptForMods[0]);
                Assert.True(File.Exists(otherMod));
                Assert.True(File.Exists(otherConfig));
                Assert.True(File.Exists(Path.Combine(gameDir, "winhttp.dll")));
                Assert.True(File.Exists(Path.Combine(bepInEx, "core", "BepInEx.dll")));
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void Uninstall_LinkedLocalesFolder_LeavesThePlayersFilesAlone(bool removeBepInEx, bool removeUserConfig)
        {
            if (!OperatingSystem.IsWindows()) return;

            string tempRoot = Path.Combine(Path.GetTempPath(), "mdaccess-link-" + Guid.NewGuid().ToString("N"));
            string link = string.Empty;
            try
            {
                string gameDir = Path.Combine(tempRoot, "Milki Delivery Demo");
                CreateFakeGameInstall(gameDir, withBepInEx: true, appId: ModInfo.DemoSteamAppId);
                string own = Path.Combine(tempRoot, "MyTranslation");
                Directory.CreateDirectory(Path.Combine(own, "notes"));
                string[] files = { "mod_en.txt", "mod_fr.txt", "letter.docx", Path.Combine("notes", "todo.txt") };
                foreach (string name in files) File.WriteAllText(Path.Combine(own, name), "a = b");

                string plugin = Path.Combine(gameDir, "BepInEx", "plugins", "MilkiDeliveryAccess");
                Directory.CreateDirectory(plugin);
                File.WriteAllText(Path.Combine(plugin, "MilkiDeliveryAccess.Demo.dll"), "x");
                link = Path.Combine(plugin, "locales");
                using (var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                    "cmd.exe", $"/c mklink /J \"{link}\" \"{own}\"") { CreateNoWindow = true, UseShellExecute = false }))
                {
                    mklink!.WaitForExit();
                }
                Assert.True(File.Exists(Path.Combine(link, "mod_fr.txt")));

                var result = ModInstallerEngine.Uninstall(gameDir, removeBepInEx, removeUserConfig);

                Assert.True(result.Success, result.ErrorMessage);
                foreach (string name in files) Assert.True(File.Exists(Path.Combine(own, name)), name);
                Assert.False(File.Exists(Path.Combine(plugin, "MilkiDeliveryAccess.Demo.dll")));
                Assert.Equal(!removeUserConfig, Directory.Exists(link));
            }
            finally
            {
                if (link.Length > 0 && Directory.Exists(link)) Directory.Delete(link);
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        }

        [Fact]
        public void Uninstall_WithOnlyThisModAndEmptyFolders_RemovesLoader()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "mdaccess-only-" + Guid.NewGuid().ToString("N"));
            try
            {
                string gameDir = Path.Combine(tempRoot, "Milki Delivery Demo");
                CreateFakeGameInstall(gameDir, withBepInEx: true, appId: ModInfo.DemoSteamAppId);
                Directory.CreateDirectory(Path.Combine(gameDir, "BepInEx", "patchers"));
                Directory.CreateDirectory(Path.Combine(gameDir, "BepInEx", "plugins", "EmptyLeftover"));
                File.WriteAllText(Path.Combine(gameDir, "BepInEx", "plugins", "desktop.ini"), "x");

                var result = ModInstallerEngine.Uninstall(gameDir, removeBepInEx: true, removeUserConfig: false);

                Assert.True(result.Success, result.ErrorMessage);
                Assert.Equal(0, result.LoaderKeptForMods.Count);
                Assert.False(Directory.Exists(Path.Combine(gameDir, "BepInEx", "core")));
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        }

        [Theory]
        [InlineData("MilkiDeliveryAccess-1.4.2/README.md")]
        [InlineData("MilkiDeliveryAccess-Demo-v1.4.2-win-x64/BepInEx/plugins/MilkiDeliveryAccess/MilkiDeliveryAccess.Demo.dll")]
        [InlineData("BepInEx/plugins/OtherMod/OtherMod.dll")]
        public void InstallFromZip_NotThisMod_IsRefusedAndKeepsTheInstalledMod(string entry)
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "mdaccess-wrongzip-" + Guid.NewGuid().ToString("N"));
            try
            {
                string gameDir = Path.Combine(tempRoot, "Milki Delivery Demo");
                CreateFakeGameInstall(gameDir, withBepInEx: true, appId: ModInfo.DemoSteamAppId);
                string goodZip = Path.Combine(tempRoot, "good.zip");
                CreateTestZip(goodZip, new Dictionary<string, string>
                {
                    ["BepInEx/plugins/MilkiDeliveryAccess/MilkiDeliveryAccess.Demo.dll"] = "mod"
                });
                Assert.True(ModInstallerEngine.InstallFromZip(goodZip, gameDir, "1.4.2", GameEdition.Demo).Success);

                string wrongZip = Path.Combine(tempRoot, "wrong.zip");
                CreateTestZip(wrongZip, new Dictionary<string, string> { [entry] = "x" });
                var result = ModInstallerEngine.InstallFromZip(wrongZip, gameDir, "9.9.9", GameEdition.Demo);

                Assert.False(result.Success);
                Assert.True(result.NotAModPackage);
                Assert.True(File.Exists(Path.Combine(gameDir, "BepInEx", "plugins", "MilkiDeliveryAccess", "MilkiDeliveryAccess.Demo.dll")));
                Assert.Equal("1.4.2", ModInstallerEngine.ReadInstallManifest(gameDir)!.Version);
                Assert.False(File.Exists(Path.Combine(gameDir, entry)));
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        }

        [Fact]
        public void InstallFromZip_StoppedPartway_DoesNotShowTheNewVersion()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "mdaccess-partway-" + Guid.NewGuid().ToString("N"));
            try
            {
                string gameDir = Path.Combine(tempRoot, "Milki Delivery Demo");
                CreateFakeGameInstall(gameDir, withBepInEx: true, appId: ModInfo.DemoSteamAppId);
                string pluginDir = Path.Combine(gameDir, "BepInEx", "plugins", "MilkiDeliveryAccess");
                Directory.CreateDirectory(pluginDir);
                string coreDll = Path.Combine(pluginDir, "MilkiDeliveryAccess.Core.dll");
                string prism = Path.Combine(pluginDir, "prism.dll");
                File.WriteAllText(coreDll, "old-core");
                File.WriteAllText(prism, "old-prism");

                string zip = Path.Combine(tempRoot, "new.zip");
                CreateTestZip(zip, new Dictionary<string, string>
                {
                    ["BepInEx/plugins/MilkiDeliveryAccess/MilkiDeliveryAccess.Core.dll"] = "new-core",
                    ["BepInEx/plugins/MilkiDeliveryAccess/MilkiDeliveryAccess.Demo.dll"] = "new-demo",
                    ["BepInEx/plugins/MilkiDeliveryAccess/prism.dll"] = "new-prism"
                });

                using (File.Open(prism, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Assert.False(ModInstallerEngine.InstallFromZip(zip, gameDir, "9.9.9", GameEdition.Demo).Success);
                }
                Assert.Equal("old-core", File.ReadAllText(coreDll));

                Assert.True(ModInstallerEngine.InstallFromZip(zip, gameDir, "9.9.9", GameEdition.Demo).Success);
                Assert.Equal("new-core", File.ReadAllText(coreDll));
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        }

        [Theory]
        [InlineData(false, false, true)]
        [InlineData(true, false, true)]
        [InlineData(false, true, false)]
        [InlineData(true, true, false)]
        [InlineData(false, false, true, true)]
        public void Uninstall_KeepsLanguageFilesThePlayerAdded_WhenKeepingSettings(bool removeBepInEx, bool removeUserConfig, bool kept, bool forwardSlashes = false)
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "mdaccess-locales-" + Guid.NewGuid().ToString("N"));
            try
            {
                string gameDir = Path.Combine(tempRoot, "Milki Delivery Demo");
                CreateFakeGameInstall(gameDir, withBepInEx: true, appId: ModInfo.DemoSteamAppId);
                string locales = Path.Combine(gameDir, "BepInEx", "plugins", "MilkiDeliveryAccess", "locales");
                Directory.CreateDirectory(locales);
                foreach (string name in new[] { "mod_en.txt", "mod_th.txt", "game_th.txt", "mod_ja.txt" })
                {
                    File.WriteAllText(Path.Combine(locales, name), "a = b");
                }

                string typedDir = forwardSlashes ? gameDir.Replace('\\', '/') : gameDir;
                Assert.True(ModInstallerEngine.Uninstall(typedDir, removeBepInEx, removeUserConfig).Success);

                Assert.Equal(kept, File.Exists(Path.Combine(locales, "mod_ja.txt")));
                Assert.False(File.Exists(Path.Combine(locales, "mod_en.txt")));
                Assert.Equal(!removeBepInEx, Directory.Exists(Path.Combine(gameDir, "BepInEx", "core")));
                Assert.Null(ModInstallerEngine.ReadInstalledVersion(gameDir));
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        }

        [Fact]
        public void ReadInstalledVersion_ModUnpackedByHand_ReadsTheDll()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "mdaccess-byhand-" + Guid.NewGuid().ToString("N"));
            try
            {
                string gameDir = Path.Combine(tempRoot, "Milki Delivery Demo");
                CreateFakeGameInstall(gameDir, withBepInEx: true, appId: ModInfo.DemoSteamAppId);
                Assert.Null(ModInstallerEngine.ReadInstalledVersion(gameDir));

                string pluginDir = Path.Combine(gameDir, "BepInEx", "plugins", "MilkiDeliveryAccess");
                Directory.CreateDirectory(pluginDir);
                File.Copy(typeof(ModInfo).Assembly.Location, Path.Combine(pluginDir, "MilkiDeliveryAccess.Core.dll"));
                Assert.Equal(ModInfo.Version, ModInstallerEngine.ReadInstalledVersion(gameDir));

                // A manifest of an older version, left there before the new files were unpacked over it
                string manifest = Path.Combine(gameDir, ModInstallerEngine.ManifestRelativePath);
                File.WriteAllText(manifest, "{\"version\":\"1.0.0\",\"edition\":\"Demo\",\"installedFiles\":[]}");
                Assert.Equal(ModInfo.Version, ModInstallerEngine.ReadInstalledVersion(gameDir));

                // The same version with a suffix keeps the suffix
                File.WriteAllText(manifest, "{\"version\":\"" + ModInfo.Version + "-beta\",\"edition\":\"Demo\",\"installedFiles\":[]}");
                Assert.Equal(ModInfo.Version + "-beta", ModInstallerEngine.ReadInstalledVersion(gameDir));
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        }

        [Fact]
        public async Task IdleTimeout_SilentStep_ThrowsTimeout_AndCancelStaysCancel()
        {
            static async Task<int> Silent(CancellationToken token)
            {
                await Task.Delay(Timeout.Infinite, token);
                return 0;
            }

            Assert.Equal(7, await IdleTimeout.RunAsync(_ => Task.FromResult(7), TimeSpan.FromSeconds(5)));

            bool timedOut = false;
            try { await IdleTimeout.RunAsync(Silent, TimeSpan.FromMilliseconds(50)); }
            catch (TimeoutException) { timedOut = true; }
            Assert.True(timedOut);

            bool canceled = false;
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
            try { await IdleTimeout.RunAsync(Silent, TimeSpan.FromSeconds(30), cts.Token); }
            catch (OperationCanceledException) { canceled = true; }
            Assert.True(canceled);
        }

        private sealed class StubHttpHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;
            public StubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) => _handler = handler;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                _handler(request, cancellationToken);
        }

        private static void CreateFakeGameInstall(string dir, bool withBepInEx, string appId)
        {
            Directory.CreateDirectory(Path.Combine(dir, "MilkiDelivery_Data", "Managed"));
            File.WriteAllText(Path.Combine(dir, "MilkiDelivery.exe"), "fake-exe", Encoding.UTF8);
            File.WriteAllText(Path.Combine(dir, "MilkiDelivery_Data", "Managed", "Assembly-CSharp.dll"), "fake-managed", Encoding.UTF8);
            File.WriteAllText(Path.Combine(dir, "steam_appid.txt"), appId, Encoding.UTF8);

            if (withBepInEx)
            {
                Directory.CreateDirectory(Path.Combine(dir, "BepInEx", "core"));
                File.WriteAllText(Path.Combine(dir, "BepInEx", "core", "BepInEx.dll"), "fake-bepinex", Encoding.UTF8);
            }
        }

        private static void CreateTestZip(string zipPath, IDictionary<string, string> entries)
        {
            using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
            foreach (var kvp in entries)
            {
                var entry = archive.CreateEntry(kvp.Key);
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                writer.Write(kvp.Value);
            }
        }

        private sealed class SyncProgress<T> : IProgress<T>
        {
            private readonly Action<T> _handler;
            public SyncProgress(Action<T> handler) => _handler = handler;
            public void Report(T value) => _handler(value);
        }
    }
}
