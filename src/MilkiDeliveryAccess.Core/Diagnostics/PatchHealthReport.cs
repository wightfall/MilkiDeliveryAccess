using System;
using System.Collections.Generic;
using System.Text;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Text;

namespace MilkiDeliveryAccess.Core.Diagnostics
{
    /// <summary>
    /// Diagnostic record describing the result of applying an individual Harmony patch hook.
    /// </summary>
    public sealed class PatchHookStatus
    {
        public string GroupName { get; }
        public string PatchName { get; }
        public string TargetDescription { get; }
        public bool Succeeded { get; }
        public string? ErrorMessage { get; }

        public PatchHookStatus(
            string groupName,
            string patchName,
            string targetDescription,
            bool succeeded,
            string? errorMessage = null)
        {
            GroupName = groupName ?? string.Empty;
            PatchName = patchName ?? string.Empty;
            TargetDescription = targetDescription ?? string.Empty;
            Succeeded = succeeded;
            ErrorMessage = succeeded || string.IsNullOrWhiteSpace(errorMessage)
                ? null
                : errorMessage!.Trim();
        }

        public override string ToString()
        {
            string status = Succeeded ? "OK" : "FAIL";
            string target = TargetDescription.Length > 0 ? $" ({TargetDescription})" : string.Empty;
            if (Succeeded)
            {
                return $"[{status}] [{GroupName}] {PatchName}{target}";
            }

            string error = ErrorMessage ?? "Unknown error";
            return $"[{status}] [{GroupName}] {PatchName}{target}: {error}";
        }
    }

    /// <summary>
    /// Pure, testable tracker for per-hook isolated Harmony patching.
    /// Collects succeeded and failed hook statuses so partial game updates degrade gracefully
    /// instead of aborting the entire accessibility mod.
    /// </summary>
    public sealed class PatchHealthReport
    {
        private readonly List<PatchHookStatus> _allHooks = new List<PatchHookStatus>();
        private readonly List<PatchHookStatus> _failedHooks = new List<PatchHookStatus>();

        public int TotalCount => _allHooks.Count;
        public int SucceededCount => _allHooks.Count - _failedHooks.Count;
        public int FailedCount => _failedHooks.Count;
        public bool IsFullyHealthy => _failedHooks.Count == 0;
        public IReadOnlyList<PatchHookStatus> FailedHooks => _failedHooks;
        public IReadOnlyList<PatchHookStatus> AllHooks => _allHooks;

        public void RecordSuccess(string groupName, string patchName, string targetDescription)
        {
            _allHooks.Add(new PatchHookStatus(
                groupName,
                patchName,
                targetDescription,
                succeeded: true,
                errorMessage: null));
        }

        public void RecordFailure(string groupName, string patchName, string targetDescription, string? errorMessage)
        {
            var entry = new PatchHookStatus(
                groupName,
                patchName,
                targetDescription,
                succeeded: false,
                errorMessage: errorMessage);
            _allHooks.Add(entry);
            _failedHooks.Add(entry);
        }

        /// <summary>
        /// Formats a concise one-line English log summary of patch health counts.
        /// </summary>
        public string FormatSummary()
        {
            if (_allHooks.Count == 0)
            {
                return "Patch health: 0 hooks registered.";
            }

            if (IsFullyHealthy)
            {
                return $"Patch health: {SucceededCount}/{TotalCount} hooks succeeded (healthy).";
            }

            return $"Patch health: {SucceededCount}/{TotalCount} hooks succeeded, {FailedCount} failed.";
        }

        /// <summary>
        /// Formats a multi-line detail block describing every failed hook, or <see cref="string.Empty"/>
        /// when <see cref="IsFullyHealthy"/> is <c>true</c>.
        /// </summary>
        public string FormatFailedDetails()
        {
            if (_failedHooks.Count == 0)
            {
                return string.Empty;
            }

            var sb = new StringBuilder();
            for (int i = 0; i < _failedHooks.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append('\n');
                }

                PatchHookStatus hook = _failedHooks[i];
                sb.Append("- [").Append(hook.GroupName).Append("] ").Append(hook.PatchName);
                if (hook.TargetDescription.Length > 0)
                {
                    sb.Append(" (").Append(hook.TargetDescription).Append(')');
                }
                sb.Append(": ").Append(hook.ErrorMessage ?? "Unknown error");
            }

            return sb.ToString();
        }

        /// <summary>
        /// Formats a localized user-facing warning announcement when one or more hooks failed,
        /// or <see cref="string.Empty"/> when <see cref="IsFullyHealthy"/> is <c>true</c>.
        /// </summary>
        public string FormatWarningAnnouncement(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            if (IsFullyHealthy)
            {
                return string.Empty;
            }

            return TextSanitizer.NormalizeForSpeech(
                loc.T("mod.partial_patches_warning", FailedCount, TotalCount),
                loc.CurrentLanguage);
        }
    }
}
