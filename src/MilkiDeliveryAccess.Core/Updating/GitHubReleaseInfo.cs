using System;
using System.Collections.Generic;
using MilkiDeliveryAccess.Core.Edition;

namespace MilkiDeliveryAccess.Core.Updating
{
    public sealed class GitHubReleaseAsset
    {
        public string Name { get; }
        public string DownloadUrl { get; }
        public long SizeBytes { get; }

        public GitHubReleaseAsset(string name, string downloadUrl, long sizeBytes)
        {
            Name = name ?? string.Empty;
            DownloadUrl = downloadUrl ?? string.Empty;
            SizeBytes = sizeBytes;
        }
    }

    public sealed class GitHubReleaseInfo
    {
        public string TagName { get; }
        public SemVer Version { get; }
        public string Name { get; }
        public string HtmlUrl { get; }
        public string Body { get; }
        public bool IsPreRelease { get; }
        public bool IsDraft { get; }
        public string PublishedAt { get; }
        public IReadOnlyList<GitHubReleaseAsset> Assets { get; }

        public GitHubReleaseInfo(
            string tagName,
            SemVer version,
            string name,
            string htmlUrl,
            string body,
            bool isPreRelease,
            bool isDraft,
            string publishedAt,
            IReadOnlyList<GitHubReleaseAsset> assets)
        {
            TagName = tagName ?? string.Empty;
            Version = version;
            Name = name ?? string.Empty;
            HtmlUrl = htmlUrl ?? string.Empty;
            Body = body ?? string.Empty;
            IsPreRelease = isPreRelease;
            IsDraft = isDraft;
            PublishedAt = publishedAt ?? string.Empty;
            Assets = assets ?? Array.Empty<GitHubReleaseAsset>();
        }

        public GitHubReleaseAsset? FindAssetForEdition(GameEdition edition)
        {
            string? prefix = edition switch
            {
                GameEdition.Demo => EditionMetadata.Demo.ReleaseAssetPrefix,
                GameEdition.Full => EditionMetadata.Full.ReleaseAssetPrefix,
                _ => null
            };

            return prefix != null ? FindZipAssetByPrefix(prefix) : null;
        }

        public GitHubReleaseAsset? FindDemoAsset() =>
            FindAssetForEdition(GameEdition.Demo);

        public GitHubReleaseAsset? FindFullAsset() =>
            FindAssetForEdition(GameEdition.Full);

        /// <summary>
        /// Finds the installer release asset, preferring single-file <c>.exe</c> packages
        /// (<c>MilkiDeliveryAccess-Installer-v*-win-x64.exe</c>) when present and falling back to
        /// legacy <c>.zip</c> installer archives (<c>MilkiDeliveryAccess-Installer-*.zip</c>).
        /// </summary>
        public GitHubReleaseAsset? FindInstallerAsset()
        {
            const string prefix = "MilkiDeliveryAccess-Installer-";

            return FindAssetByPrefixAndSuffix(prefix, "-win-x64.exe")
                ?? FindAssetByPrefixAndSuffix(prefix, ".exe")
                ?? FindAssetByPrefixAndSuffix(prefix, "-win-x64.zip")
                ?? FindAssetByPrefixAndSuffix(prefix, ".zip");
        }

        public GitHubReleaseAsset? FindChecksumsAsset()
        {
            for (int i = 0; i < Assets.Count; i++)
            {
                if (string.Equals(Assets[i].Name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                {
                    return Assets[i];
                }
            }
            return null;
        }

        private GitHubReleaseAsset? FindZipAssetByPrefix(string prefix) =>
            FindAssetByPrefixAndSuffix(prefix, ".zip");

        private GitHubReleaseAsset? FindAssetByPrefixAndSuffix(string prefix, string suffix)
        {
            for (int i = 0; i < Assets.Count; i++)
            {
                var asset = Assets[i];
                if (asset.Name.Length >= prefix.Length + suffix.Length &&
                    asset.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                    asset.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    return asset;
                }
            }
            return null;
        }
    }

    public sealed class UpdateCheckResult
    {
        public bool Success { get; }
        public bool UpdateAvailable { get; }
        public SemVer CurrentVersion { get; }
        public GitHubReleaseInfo? LatestRelease { get; }
        public GitHubReleaseAsset? MatchingAsset { get; }
        public string? ErrorMessage { get; }

        /// <summary>True when GitHub could not be reached or the connection was lost.</summary>
        public bool ConnectionFailed { get; private set; }

        /// <summary>The error with its causes in the system's own words, or <c>null</c> when there is nothing to add.</summary>
        public string? ErrorDetails { get; private set; }

        private UpdateCheckResult(
            bool success,
            bool updateAvailable,
            SemVer currentVersion,
            GitHubReleaseInfo? latestRelease,
            GitHubReleaseAsset? matchingAsset,
            string? errorMessage)
        {
            Success = success;
            UpdateAvailable = updateAvailable;
            CurrentVersion = currentVersion;
            LatestRelease = latestRelease;
            MatchingAsset = matchingAsset;
            ErrorMessage = errorMessage;
        }

        public static UpdateCheckResult Ok(SemVer current, GitHubReleaseInfo? latest, GitHubReleaseAsset? asset)
        {
            bool hasUpdate = latest != null && latest.Version > current;
            return new UpdateCheckResult(true, hasUpdate, current, latest, asset, null);
        }

        public static UpdateCheckResult Fail(SemVer current, string error) =>
            new UpdateCheckResult(false, false, current, null, null, error);

        public static UpdateCheckResult Fail(SemVer current, Exception error)
        {
            UpdateCheckResult result = Fail(current, error.Message);
            result.ConnectionFailed = ConnectionProblem.Is(error);
            result.ErrorDetails = ConnectionProblem.Describe(error);
            return result;
        }
    }
}
