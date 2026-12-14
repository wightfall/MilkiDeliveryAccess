using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using MilkiDeliveryAccess.Core.Edition;
using MilkiDeliveryAccess.Core.Serialization;

namespace MilkiDeliveryAccess.Core.Updating
{
    /// <summary>
    /// Queries GitHub Releases API (or parses release JSON directly for offline testing)
    /// and selects matching release assets (.zip mod packages for Demo/Full, and single-file .exe
    /// preferred over legacy .zip for Installer updates).
    /// </summary>
    public sealed class GitHubUpdateChecker : IDisposable
    {
        public const string UserAgent = "MilkiDeliveryAccess-Updater/" + ModInfo.Version;

        private readonly string _owner;
        private readonly string _repo;
        private readonly HttpClient _http;
        private readonly bool _ownsHttpClient;

        public GitHubUpdateChecker(
            string owner = ModInfo.GitHubOwner,
            string repo = ModInfo.GitHubRepo,
            HttpClient? httpClient = null)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            _repo = repo ?? throw new ArgumentNullException(nameof(repo));
            _ownsHttpClient = httpClient == null;
            _http = httpClient ?? CreateDefaultHttpClient();
        }

        public void Dispose()
        {
            if (_ownsHttpClient)
            {
                _http.Dispose();
            }
        }

        public string ReleasesApiUrl => $"https://api.github.com/repos/{_owner}/{_repo}/releases";

        public async Task<UpdateCheckResult> CheckForUpdateAsync(
            SemVer currentVersion,
            GameEdition targetEdition,
            bool includePreReleases = false,
            CancellationToken cancellationToken = default)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, ReleasesApiUrl);
                request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
                request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
                request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");

                using HttpResponseMessage response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    int code = (int)response.StatusCode;
                    if ((code == 403 || code == 429) &&
                        response.Headers.TryGetValues("X-RateLimit-Remaining", out var remVals))
                    {
                        foreach (string rem in remVals)
                        {
                            if (string.Equals(rem?.Trim(), "0", StringComparison.Ordinal))
                            {
                                return UpdateCheckResult.Fail(currentVersion, $"GitHub API rate limit exceeded (HTTP {code}).");
                            }
                        }
                    }
                    return UpdateCheckResult.Fail(currentVersion, $"GitHub API returned HTTP {code}.");
                }

                string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                var releases = ParseReleasesJson(json);
                var latest = SelectLatestRelease(releases, includePreReleases);
                var asset = latest?.FindAssetForEdition(targetEdition);
                return UpdateCheckResult.Ok(currentVersion, latest, asset);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                return UpdateCheckResult.Fail(currentVersion, ex.Message);
            }
        }

        public static List<GitHubReleaseInfo> ParseReleasesJson(string json)
        {
            var parsed = SimpleJson.Parse(json);
            var results = new List<GitHubReleaseInfo>();

            if (parsed is List<object?> list)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] is Dictionary<string, object?> obj && TryParseSingleRelease(obj, out var release))
                    {
                        results.Add(release!);
                    }
                }
            }
            else if (parsed is Dictionary<string, object?> singleObj && TryParseSingleRelease(singleObj, out var singleRelease))
            {
                results.Add(singleRelease!);
            }

            return results;
        }

        public static GitHubReleaseInfo? SelectLatestRelease(IEnumerable<GitHubReleaseInfo> releases, bool includePreReleases = false)
        {
            if (releases == null) return null;

            GitHubReleaseInfo? best = null;
            foreach (var release in releases)
            {
                if (release.IsDraft) continue;
                if (!includePreReleases && (release.IsPreRelease || release.Version.IsPreRelease)) continue;

                if (best == null || release.Version > best.Version)
                {
                    best = release;
                }
            }
            return best;
        }

        public static GitHubReleaseAsset? FindDemoAsset(GitHubReleaseInfo? release) =>
            release?.FindDemoAsset();

        public static GitHubReleaseAsset? FindFullAsset(GitHubReleaseInfo? release) =>
            release?.FindFullAsset();

        public static GitHubReleaseAsset? FindInstallerAsset(GitHubReleaseInfo? release) =>
            release?.FindInstallerAsset();

        private static bool TryParseSingleRelease(Dictionary<string, object?> obj, out GitHubReleaseInfo? release)
        {
            release = null;
            string tag = GetString(obj, "tag_name");
            if (!SemVer.TryParse(tag, out SemVer version))
            {
                return false;
            }

            string name = GetString(obj, "name");
            string htmlUrl = GetString(obj, "html_url");
            string body = GetString(obj, "body");
            bool prerelease = GetBool(obj, "prerelease");
            bool draft = GetBool(obj, "draft");
            string publishedAt = GetString(obj, "published_at");

            var assets = new List<GitHubReleaseAsset>();
            if (obj.TryGetValue("assets", out object? assetsObj) && assetsObj is List<object?> assetList)
            {
                for (int i = 0; i < assetList.Count; i++)
                {
                    if (assetList[i] is Dictionary<string, object?> assetDict)
                    {
                        string assetName = GetString(assetDict, "name");
                        string url = GetString(assetDict, "browser_download_url");
                        long size = GetLong(assetDict, "size");
                        if (!string.IsNullOrEmpty(assetName) && !string.IsNullOrEmpty(url))
                        {
                            assets.Add(new GitHubReleaseAsset(assetName, url, size));
                        }
                    }
                }
            }

            release = new GitHubReleaseInfo(tag, version, name, htmlUrl, body, prerelease, draft, publishedAt, assets);
            return true;
        }

        private static string GetString(Dictionary<string, object?> obj, string key) =>
            obj.TryGetValue(key, out object? val) && val != null ? val.ToString() ?? string.Empty : string.Empty;

        private static bool GetBool(Dictionary<string, object?> obj, string key) =>
            obj.TryGetValue(key, out object? val) && val is bool b && b;

        private static long GetLong(Dictionary<string, object?> obj, string key)
        {
            if (!obj.TryGetValue(key, out object? val) || val == null) return 0L;
            if (val is long l) return l;
            if (val is double d) return (long)d;
            return long.TryParse(val.ToString(), out long parsed) ? parsed : 0L;
        }

        private static HttpClient CreateDefaultHttpClient()
        {
            var client = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(20)
            };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
            return client;
        }
    }
}
