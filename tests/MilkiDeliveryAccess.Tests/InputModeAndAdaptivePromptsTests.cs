using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Input;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Settings;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class InputModeAndAdaptivePromptsTests
    {
        private static readonly Regex AccidentalDoublePeriodRegex = new Regex(@"(?<!\.)\.\.(?!\.)", RegexOptions.Compiled);
        private static readonly Regex RedundantPeriodAfterPunctRegex = new Regex(@"[!?:;,]\s*\.(?!\.)", RegexOptions.Compiled);
        private static readonly Regex StrayThaiPeriodRegex = new Regex(@"(?<!\.)(?<!\sน)(?<!^น)\.(?=\s|$)", RegexOptions.Compiled);

        [Fact]
        public void InputModeTracker_ConnectDisconnectDeduplicationAndModeSwitching_WorkDeterministically()
        {
            var tracker = new InputModeTracker();
            var modeHistory = new List<InputMode>();
            tracker.ModeChanged += m => modeHistory.Add(m);

            // Initial state: Keyboard, 0 connected controllers
            Assert.Equal(InputMode.Keyboard, tracker.ActiveMode);
            Assert.Equal(0, tracker.ConnectedControllerCount);
            Assert.False(tracker.HasConnectedController);

            // Seeded controller at startup stays in Keyboard mode and does not emit duplicate connect on Added
            tracker.SeedConnectedController(10, "XInputControllerWindows");
            Assert.Equal(InputMode.Keyboard, tracker.ActiveMode);
            Assert.Equal(1, tracker.ConnectedControllerCount);
            Assert.True(tracker.HasConnectedController);
            Assert.Empty(modeHistory);
            Assert.False(tracker.TryHandleControllerConnected(10, "XInputControllerWindows", null, out _));

            // Deliberate controller input switches to Controller; any keyboard key switches immediately back
            Assert.True(tracker.NotifyControllerInput());
            Assert.False(tracker.NotifyControllerInput()); // idempotent
            Assert.Equal(InputMode.Controller, tracker.ActiveMode);

            Assert.True(tracker.NotifyKeyboardInput());
            Assert.False(tracker.NotifyKeyboardInput()); // idempotent
            Assert.Equal(InputMode.Keyboard, tracker.ActiveMode);

            // Hot-plugging a second controller emits once, deduplicates Reconnected, and switches to Controller mode
            Assert.True(tracker.TryHandleControllerConnected(20, "DualSenseGamepadHID", null, out string conn20));
            Assert.Equal("DualSense Controller", conn20);
            Assert.Equal(2, tracker.ConnectedControllerCount);
            Assert.Equal(InputMode.Controller, tracker.ActiveMode);
            Assert.False(tracker.TryHandleControllerConnected(20, "DualSenseGamepadHID", null, out _));

            // Disconnecting one controller while another remains connected keeps Controller mode & deduplicates Removed
            Assert.True(tracker.TryHandleControllerDisconnected(20, null, null, out string disc20));
            Assert.Equal("DualSense Controller", disc20); // falls back to cached name!
            Assert.Equal(1, tracker.ConnectedControllerCount);
            Assert.Equal(InputMode.Controller, tracker.ActiveMode);
            Assert.False(tracker.TryHandleControllerDisconnected(20, null, null, out _));

            // Disconnecting the last controller emits once and falls back automatically to Keyboard mode
            Assert.True(tracker.TryHandleControllerDisconnected(10, "", null, out string disc10));
            Assert.Equal("Xbox Controller", disc10);
            Assert.Equal(0, tracker.ConnectedControllerCount);
            Assert.False(tracker.HasConnectedController);
            Assert.Equal(InputMode.Keyboard, tracker.ActiveMode);
            Assert.False(tracker.TryHandleControllerDisconnected(10, "", null, out _));

            Assert.Equal(
                new[] { InputMode.Controller, InputMode.Keyboard, InputMode.Controller, InputMode.Keyboard },
                modeHistory);
        }

        [Theory]
        [InlineData("XInputControllerWindows", null, "Xbox Controller")]
        [InlineData("XInputController", null, "Xbox Controller")]
        [InlineData("DualSenseGamepadHID", null, "DualSense Controller")]
        [InlineData("DualShock4GamepadHID", null, "DualShock 4 Controller")]
        [InlineData("DualShock3GamepadHID", null, "DualShock 3 Controller")]
        [InlineData("SwitchProControllerHID", null, "Switch Pro Controller")]
        [InlineData("Xbox Wireless Controller", null, "Xbox Wireless Controller")]
        [InlineData("Gamepad", "Pro Pad", "Pro Pad")]
        [InlineData("Gamepad", null, "")]
        [InlineData("Controller", "", "")]
        [InlineData("", null, "")]
        public void FormatControllerName_CleansRawUnityNamesAndGenericPlaceholders(string display, string? product, string expected)
        {
            Assert.Equal(expected, InputModeTracker.FormatControllerName(display, product));
        }

        [Theory]
        [InlineData("en", true, "Xbox Wireless Controller", "Controller connected: Xbox Wireless Controller.")]
        [InlineData("en", false, "Xbox Wireless Controller", "Controller disconnected: Xbox Wireless Controller.")]
        [InlineData("en", true, "", "Controller connected.")]
        [InlineData("en", false, "Gamepad", "Controller disconnected.")]
        [InlineData("th", true, "Xbox Wireless Controller", "เชื่อมต่อจอยเกมแล้ว: Xbox Wireless Controller")]
        [InlineData("th", false, "Xbox Wireless Controller", "ตัดการเชื่อมต่อจอยเกมแล้ว: Xbox Wireless Controller")]
        [InlineData("th", true, "", "เชื่อมต่อจอยเกมแล้ว")]
        [InlineData("th", false, "Controller", "ตัดการเชื่อมต่อจอยเกมแล้ว")]
        public void FormatConnectionAnnouncement_EnAndTh_NamedAndGeneric_AreClean(
            string lang,
            bool connected,
            string rawName,
            string expected)
        {
            var loc = new LocalizationManager();
            Assert.True(loc.SetLanguage(lang));

            string actual = InputModeTracker.FormatConnectionAnnouncement(loc, connected, rawName);
            Assert.Equal(expected, actual);
            AssertCleanSpeech(actual, lang, $"conn {connected} '{rawName}'");
        }

        [Theory]
        [InlineData("en")]
        [InlineData("th")]
        public void AdaptivePrompts_SwitchBetweenKeyboardAndControllerSeamlessly(string lang)
        {
            var loc = new LocalizationManager();
            Assert.True(loc.SetLanguage(lang));

            // Keyboard mode (default)
            Assert.Equal(InputMode.Keyboard, loc.ActiveInputMode);
            string kbLoaded = loc.T("mod.loaded");
            string kbReceipt = loc.T("mod.ui.delivery_receipt", 3, 5, 15);
            string kbNight = loc.T("mod.ui.night_summary", 2, 4, 20, 50, "100m");
            string kbMilk = loc.T("mod.ui.cow_milk_results", "2 Milk");
            string kbTent = loc.T("mod.visual.tent_unlocked");

            Assert.Contains("F1", kbLoaded, StringComparison.Ordinal);
            Assert.Contains("Enter", kbReceipt, StringComparison.Ordinal);
            Assert.Contains("Enter", kbNight, StringComparison.Ordinal);
            Assert.Contains("Enter", kbMilk, StringComparison.Ordinal);
            Assert.Contains("N", kbTent, StringComparison.Ordinal);

            // Switch to Controller mode
            loc.ActiveInputMode = InputMode.Controller;
            string gpLoaded = loc.T("mod.loaded");
            string gpReceipt = loc.T("mod.ui.delivery_receipt", 3, 5, 15);
            string gpNight = loc.T("mod.ui.night_summary", 2, 4, 20, 50, "100m");
            string gpMilk = loc.T("mod.ui.cow_milk_results", "2 Milk");
            string gpTent = loc.T("mod.visual.tent_unlocked");

            Assert.Contains("Select", gpLoaded, StringComparison.Ordinal);
            Assert.DoesNotContain("F1", gpLoaded, StringComparison.Ordinal);
            Assert.Contains("LT+Select", gpLoaded, StringComparison.Ordinal);
            Assert.Contains("RT+Select", gpLoaded, StringComparison.Ordinal);
            Assert.DoesNotContain("Enter", gpReceipt, StringComparison.Ordinal);
            Assert.Contains("A", gpReceipt, StringComparison.Ordinal);
            Assert.DoesNotContain("Enter", gpNight, StringComparison.Ordinal);
            Assert.Contains("A", gpNight, StringComparison.Ordinal);
            Assert.DoesNotContain("Enter", gpMilk, StringComparison.Ordinal);
            Assert.Contains("A", gpMilk, StringComparison.Ordinal);
            Assert.Contains("RT+X", gpTent, StringComparison.Ordinal);

            AssertCleanSpeech(gpLoaded, lang, "mod.loaded.gamepad");
            AssertCleanSpeech(gpReceipt, lang, "mod.ui.delivery_receipt.gamepad");
            AssertCleanSpeech(gpNight, lang, "mod.ui.night_summary.gamepad");
            AssertCleanSpeech(gpMilk, lang, "mod.ui.cow_milk_results.gamepad");
            AssertCleanSpeech(gpTent, lang, "mod.visual.tent_unlocked.gamepad");

            // Explicit TForMode works regardless of ActiveInputMode
            Assert.Equal(kbLoaded, loc.TForMode(InputMode.Keyboard, "mod.loaded"));
            Assert.Equal(gpLoaded, loc.TForMode(InputMode.Controller, "mod.loaded"));

            // Switch back to Keyboard mode
            loc.ActiveInputMode = InputMode.Keyboard;
            Assert.Equal(kbLoaded, loc.T("mod.loaded"));
            Assert.Equal(kbReceipt, loc.T("mod.ui.delivery_receipt", 3, 5, 15));
        }

        [Fact]
        public void AdaptiveLocalization_CommunityLocaleWithoutGamepadKeys_PreservesCommunityLanguage()
        {
            var loc = new LocalizationManager();
            loc.LoadModCatalog("fr", new Dictionary<string, string>
            {
                ["lang.english_name"] = "French",
                ["lang.native_name"] = "Français",
                ["mod.loaded"] = "Milki Delivery Access chargé."
            });
            Assert.True(loc.SetLanguage("fr"));

            loc.ActiveInputMode = InputMode.Controller;
            // Preserves French base string rather than falling back to English .gamepad
            Assert.Equal("Milki Delivery Access chargé.", loc.T("mod.loaded"));
            // When French lacks the key completely, falls back to English .gamepad
            string fallbackCueHint = loc.T("help.browser.cue_hint");
            Assert.Equal("Press A to listen.", fallbackCueHint);
        }

        [Theory]
        [InlineData("en")]
        [InlineData("th")]
        public void All26Screens_ContextHelpInControllerMode_AreCleanAndUseControllerControls(string lang)
        {
            var loc = new LocalizationManager();
            Assert.True(loc.SetLanguage(lang));

            var allScreens = (ScreenId[])Enum.GetValues(typeof(ScreenId));
            Assert.Equal(26, allScreens.Length);

            var deviceNeutralScreens = new HashSet<ScreenId>
            {
                ScreenId.SceneTransition,
                ScreenId.MenuTransition,
                ScreenId.GameplayActionSequence
            };

            foreach (ScreenId screen in allScreens)
            {
                string kbHelp = HelpRegistry.GetContextHelp(screen, loc, InputMode.Keyboard);
                string gpHelp = HelpRegistry.GetContextHelp(screen, loc, InputMode.Controller);

                Assert.False(string.IsNullOrWhiteSpace(gpHelp), $"Blank controller help for {screen} ({lang})");
                AssertCleanSpeech(gpHelp, lang, $"ControllerHelp {screen}");

                if (!deviceNeutralScreens.Contains(screen))
                {
                    Assert.NotEqual(kbHelp, gpHelp);
                    Assert.DoesNotContain("F1", gpHelp, StringComparison.Ordinal);
                    Assert.DoesNotContain("F6", gpHelp, StringComparison.Ordinal);
                    Assert.DoesNotContain("F7", gpHelp, StringComparison.Ordinal);
                    Assert.DoesNotContain("Escape", gpHelp, StringComparison.Ordinal);
                }
            }

            // Verify ActiveInputMode automatically drives HelpRegistry.GetContextHelp(screen, loc)
            loc.ActiveInputMode = InputMode.Controller;
            Assert.Equal(
                HelpRegistry.GetContextHelp(ScreenId.MainMenu, loc, InputMode.Controller),
                HelpRegistry.GetContextHelp(ScreenId.MainMenu, loc));

            loc.ActiveInputMode = InputMode.Keyboard;
            Assert.Equal(
                HelpRegistry.GetContextHelp(ScreenId.MainMenu, loc, InputMode.Keyboard),
                HelpRegistry.GetContextHelp(ScreenId.MainMenu, loc));
        }

        [Theory]
        [InlineData("en")]
        [InlineData("th")]
        public void ReferenceBrowserAndModSettings_FullWalkInControllerMode_AreCleanAndAdapted(string lang)
        {
            var loc = new LocalizationManager();
            Assert.True(loc.SetLanguage(lang));
            loc.ActiveInputMode = InputMode.Controller;

            // 1. Reference Browser (LT+Select)
            var browser = new ReferenceBrowserModel();
            string bOpen = browser.Open(loc);
            AssertCleanSpeech(bOpen, lang, "Browser.Open controller");
            Assert.Contains("RB", bOpen, StringComparison.Ordinal);
            Assert.Contains("LT+Select", bOpen, StringComparison.Ordinal);
            Assert.DoesNotContain("Page Down", bOpen, StringComparison.Ordinal);

            string headingAct = browser.Activate(loc);
            AssertCleanSpeech(headingAct, lang, "Browser.HeadingActivate controller");
            Assert.Contains("D-Pad", headingAct, StringComparison.Ordinal);

            // Entry 0 of Group 0 (F1 -> Select)
            var firstItem = browser.MoveNext(loc);
            AssertCleanSpeech(firstItem.Announcement, lang, "Browser.FirstItem controller");
            Assert.Contains("Select", firstItem.Announcement, StringComparison.Ordinal);
            Assert.DoesNotContain("F1", firstItem.Announcement, StringComparison.Ordinal);

            // Walk every node in controller mode
            int totalBrowserNodes = browser.Groups.Count + browser.Groups.Sum(g => g.Entries.Count);
            for (int i = 0; i < totalBrowserNodes; i++)
            {
                string ann = browser.FormatCurrentAnnouncement(loc);
                Assert.False(string.IsNullOrWhiteSpace(ann));
                AssertCleanSpeech(ann, lang, $"Browser node ({browser.CurrentGroupIndex},{browser.CurrentEntryIndex}) controller");
                if (browser.CurrentEntry != null && browser.CurrentEntry.IsSoundCue)
                {
                    Assert.Contains(loc.T("help.browser.cue_hint"), ann, StringComparison.Ordinal);
                    Assert.DoesNotContain("Enter", ann, StringComparison.Ordinal);
                }
                browser.MoveNext();
            }

            // 2. Mod Settings (RT+Select)
            var settingsModel = new ModSettingsMenuModel();
            string sOpen = settingsModel.Open(loc);
            AssertCleanSpeech(sOpen, lang, "Settings.Open controller");
            Assert.Contains("RB", sOpen, StringComparison.Ordinal);
            Assert.Contains("RT+Select", sOpen, StringComparison.Ordinal);
            Assert.DoesNotContain("Page Down", sOpen, StringComparison.Ordinal);

            int totalSettingsNodes = settingsModel.Groups.Count + settingsModel.Groups.Sum(g => g.Items.Count);
            for (int i = 0; i < totalSettingsNodes; i++)
            {
                string ann = settingsModel.FormatCurrentAnnouncement(loc);
                Assert.False(string.IsNullOrWhiteSpace(ann));
                AssertCleanSpeech(ann, lang, $"Settings node ({settingsModel.CurrentGroupIndex},{settingsModel.CurrentEntryIndex}) controller");
                settingsModel.MoveNext(loc);
            }

            // Reset confirmation prompt uses A in controller mode
            settingsModel.Last(loc);
            var resetPrompt = settingsModel.Activate(loc);
            Assert.Contains("A", resetPrompt.Announcement, StringComparison.Ordinal);
            Assert.DoesNotContain("Enter", resetPrompt.Announcement, StringComparison.Ordinal);
            AssertCleanSpeech(resetPrompt.Announcement, lang, "Settings.ResetPrompt controller");
        }

        private static void AssertCleanSpeech(string text, string lang, string context)
        {
            Assert.False(AccidentalDoublePeriodRegex.IsMatch(text), $"Accidental double period in {lang} ({context}): '{text}'");
            Assert.False(RedundantPeriodAfterPunctRegex.IsMatch(text), $"Redundant period after punctuation in {lang} ({context}): '{text}'");
            if (lang == "th")
            {
                Assert.False(StrayThaiPeriodRegex.IsMatch(text), $"Stray ASCII period in TH ({context}): '{text}'");
            }
        }
    }
}
