using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using MilkiDeliveryAccess.Core.Diagnostics;
using UnityEngine;

namespace MilkiDeliveryAccess.Demo.Patches
{
    /// <summary>
    /// Applies every Harmony hook individually inside its own try/catch so a renamed, changed, or
    /// removed method in a future Demo or Full-version game update never aborts patching unrelated hooks.
    /// Records every hook result into <see cref="PatchHealthReport"/> and provides rate-limited
    /// runtime exception logging for patch callbacks.
    /// </summary>
    internal static class ResilientPatcher
    {
        private const float ErrorThrottleSeconds = 5f;

        private sealed class ErrorThrottleState
        {
            public float LastLoggedTime = -999f;
            public int SuppressedCount;
        }

        private static readonly Dictionary<string, ErrorThrottleState> _errorStates =
            new Dictionary<string, ErrorThrottleState>(StringComparer.Ordinal);

        /// <summary>
        /// Applies all mod Harmony hook groups individually and returns the populated health report.
        /// </summary>
        internal static PatchHealthReport ApplyAll(Harmony harmony, ManualLogSource? logger)
        {
            var report = new PatchHealthReport();
            if (harmony == null)
            {
                report.RecordFailure("Core", "HarmonyInit", "Harmony", "Harmony instance was null.");
                return report;
            }

            SafeRegisterGroup("FocusPatches", () => FocusPatches.Register(harmony, report, logger), report, logger);
            SafeRegisterGroup("DialogueAndPopupPatches", () => DialogueAndPopupPatches.Register(harmony, report, logger), report, logger);
            SafeRegisterGroup("GameplayPatches", () => GameplayPatches.Register(harmony, report, logger), report, logger);

            return report;
        }

        /// <summary>
        /// Resolves a single target method by string type name (zero eager typeof() TypeLoadException risk)
        /// and applies its optional Prefix/Postfix inside an isolated try/catch.
        /// </summary>
        internal static bool ApplyHook(
            Harmony harmony,
            PatchHealthReport report,
            ManualLogSource? logger,
            string groupName,
            string patchName,
            string targetTypeName,
            string targetMethodName,
            Type patchClass,
            string? prefixMethodName = null,
            string? postfixMethodName = null,
            Type[]? parameterTypes = null)
        {
            string targetDesc = $"{targetTypeName}.{targetMethodName}";
            try
            {
                Type? targetType = AccessTools.TypeByName(targetTypeName);
                if (targetType == null)
                {
                    RecordHookFailure(report, logger, groupName, patchName, targetDesc, $"Target type '{targetTypeName}' not found.");
                    return false;
                }

                MethodBase? targetMethod = AccessTools.Method(targetType, targetMethodName, parameterTypes);
                if (targetMethod == null)
                {
                    RecordHookFailure(report, logger, groupName, patchName, targetDesc, $"Target method '{targetDesc}' not found.");
                    return false;
                }

                HarmonyMethod? prefix = null;
                if (!string.IsNullOrEmpty(prefixMethodName))
                {
                    MethodInfo? preInfo = AccessTools.Method(patchClass, prefixMethodName);
                    if (preInfo == null)
                    {
                        RecordHookFailure(report, logger, groupName, patchName, targetDesc, $"Prefix callback '{patchClass.Name}.{prefixMethodName}' not found.");
                        return false;
                    }
                    prefix = new HarmonyMethod(preInfo);
                }

                HarmonyMethod? postfix = null;
                if (!string.IsNullOrEmpty(postfixMethodName))
                {
                    MethodInfo? postInfo = AccessTools.Method(patchClass, postfixMethodName);
                    if (postInfo == null)
                    {
                        RecordHookFailure(report, logger, groupName, patchName, targetDesc, $"Postfix callback '{patchClass.Name}.{postfixMethodName}' not found.");
                        return false;
                    }
                    postfix = new HarmonyMethod(postInfo);
                }

                if (prefix == null && postfix == null)
                {
                    RecordHookFailure(report, logger, groupName, patchName, targetDesc, "Neither prefix nor postfix callback was provided.");
                    return false;
                }

                harmony.Patch(targetMethod, prefix: prefix, postfix: postfix);
                report.RecordSuccess(groupName, patchName, targetDesc);
                return true;
            }
            catch (Exception ex)
            {
                RecordHookFailure(report, logger, groupName, patchName, targetDesc, $"{ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Also supports applying individual attribute-decorated [HarmonyPatch] methods on a class
        /// inside per-method try/catch blocks.
        /// </summary>
        internal static void ApplyAttributedClass(Harmony harmony, Type patchClass, string groupName, PatchHealthReport report, ManualLogSource? logger)
        {
            MethodInfo[] methods;
            try
            {
                methods = patchClass.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            }
            catch (Exception ex)
            {
                RecordHookFailure(report, logger, groupName, patchClass.Name, patchClass.FullName ?? patchClass.Name, $"{ex.GetType().Name}: {ex.Message}");
                return;
            }

            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo method = methods[i];
                try
                {
                    var patchAttrs = HarmonyMethodExtensions.GetFromMethod(method);
                    if (patchAttrs == null || patchAttrs.Count == 0)
                    {
                        continue;
                    }

                    HarmonyMethod merged = HarmonyMethod.Merge(patchAttrs);
                    if (merged.declaringType == null || string.IsNullOrEmpty(merged.methodName))
                    {
                        continue;
                    }

                    string targetDesc = $"{merged.declaringType.Name}.{merged.methodName}";
                    MethodBase? target = AccessTools.Method(merged.declaringType, merged.methodName, merged.argumentTypes);
                    if (target == null)
                    {
                        RecordHookFailure(report, logger, groupName, method.Name, targetDesc, $"Target method '{targetDesc}' not found.");
                        continue;
                    }

                    bool isPrefix = method.GetCustomAttribute<HarmonyPrefix>() != null;
                    bool isPostfix = method.GetCustomAttribute<HarmonyPostfix>() != null;
                    if (!isPrefix && !isPostfix)
                    {
                        RecordHookFailure(report, logger, groupName, method.Name, targetDesc, "Neither [HarmonyPrefix] nor [HarmonyPostfix] found.");
                        continue;
                    }
                    harmony.Patch(
                        target,
                        prefix: isPrefix ? new HarmonyMethod(method) : null,
                        postfix: isPostfix ? new HarmonyMethod(method) : null);
                    report.RecordSuccess(groupName, method.Name, targetDesc);
                }
                catch (Exception ex)
                {
                    RecordHookFailure(report, logger, groupName, method.Name, $"{patchClass.Name}.{method.Name}", $"{ex.GetType().Name}: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Logs a runtime exception caught inside a Harmony callback, throttled per hook so a broken
        /// callback never floods LogOutput.log or crashes Unity's frame loop.
        /// </summary>
        internal static void LogPatchError(string hookName, Exception ex)
        {
            if (ex == null)
            {
                return;
            }

            float now = 0f;
            try
            {
                now = Time.unscaledTime;
            }
            catch
            {
                // Ignore if invoked outside main thread timing context
            }

            lock (_errorStates)
            {
                if (!_errorStates.TryGetValue(hookName, out var state))
                {
                    state = new ErrorThrottleState();
                    _errorStates[hookName] = state;
                }

                if (now - state.LastLoggedTime < ErrorThrottleSeconds)
                {
                    state.SuppressedCount++;
                    return;
                }

                int suppressed = state.SuppressedCount;
                state.SuppressedCount = 0;
                state.LastLoggedTime = now;

                string suffix = suppressed > 0 ? $" (+{suppressed} suppressed)" : string.Empty;
                MilkiDeliveryAccessPlugin.Log?.LogError($"Patch runtime error in {hookName}{suffix}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        internal static void ResetErrorThrottle()
        {
            lock (_errorStates)
            {
                _errorStates.Clear();
            }
        }

        private static void SafeRegisterGroup(string groupName, Action registerAction, PatchHealthReport report, ManualLogSource? logger)
        {
            try
            {
                registerAction();
            }
            catch (Exception ex)
            {
                RecordHookFailure(report, logger, groupName, $"{groupName}.Register", groupName, $"{ex.GetType().Name}: {ex.Message}");
            }
        }

        private static void RecordHookFailure(
            PatchHealthReport report,
            ManualLogSource? logger,
            string groupName,
            string patchName,
            string targetDescription,
            string errorMessage)
        {
            report.RecordFailure(groupName, patchName, targetDescription, errorMessage);
            logger?.LogWarning($"[PatchHealth] Hook failed [{groupName}] {patchName} -> {targetDescription}: {errorMessage}");
        }
    }
}
