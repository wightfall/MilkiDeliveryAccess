using System;
using MilkiDeliveryAccess.Core.Input;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Text;

namespace MilkiDeliveryAccess.Core.Help
{
    /// <summary>
    /// Provides localized screen names and F1 context-sensitive help text for all verified screens.
    /// </summary>
    public static class HelpRegistry
    {
        public static string GetScreenName(ScreenId screen, LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return TextSanitizer.NormalizeForSpeech(loc.T(GetScreenNameKey(screen)), loc.CurrentLanguage);
        }

        public static string GetContextHelp(ScreenId screen, LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return GetContextHelp(screen, loc, loc.ActiveInputMode);
        }

        public static string GetContextHelp(ScreenId screen, LocalizationManager loc, InputMode mode)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            string screenName = GetScreenName(screen, loc);
            string body = TextSanitizer.NormalizeForSpeech(loc.TForMode(mode, GetHelpBodyKey(screen)), loc.CurrentLanguage);
            return TextSanitizer.JoinSentences(loc.CurrentLanguage, screenName, body);
        }

        public static string GetScreenNameKey(ScreenId screen) => screen switch
        {
            ScreenId.SceneTransition => "screen.SceneTransition.name",
            ScreenId.MainMenu => "screen.MainMenu.name",
            ScreenId.Settings => "screen.Settings.name",
            ScreenId.SaveResetModal => "screen.SaveResetModal.name",
            ScreenId.Credits => "screen.Credits.name",
            ScreenId.DemoLetters => "screen.DemoLetters.name",
            ScreenId.IntroCutscene => "screen.IntroCutscene.name",
            ScreenId.GameplayStopped => "screen.GameplayStopped.name",
            ScreenId.GameplayTraveling => "screen.GameplayTraveling.name",
            ScreenId.GameplayActionSequence => "screen.GameplayActionSequence.name",
            ScreenId.Inventory => "screen.Inventory.name",
            ScreenId.Map => "screen.Map.name",
            ScreenId.Quests => "screen.Quests.name",
            ScreenId.InGamePauseSettings => "screen.InGamePauseSettings.name",
            ScreenId.Upgrades => "screen.Upgrades.name",
            ScreenId.Shop => "screen.Shop.name",
            ScreenId.InteractionPopup => "screen.InteractionPopup.name",
            ScreenId.Dialogue => "screen.Dialogue.name",
            ScreenId.FarmCow => "screen.FarmCow.name",
            ScreenId.DeliveryReceipt => "screen.DeliveryReceipt.name",
            ScreenId.NightSummary => "screen.NightSummary.name",
            ScreenId.HelpBrowser => "screen.HelpBrowser.name",
            ScreenId.ModSettings => "screen.ModSettings.name",
            ScreenId.WorldScanner => "screen.WorldScanner.name",
            ScreenId.MenuTransition => "screen.MenuTransition.name",
            _ => "screen.Unknown.name"
        };

        public static string GetHelpBodyKey(ScreenId screen) => screen switch
        {
            ScreenId.SceneTransition => "screen.SceneTransition.help",
            ScreenId.MainMenu => "screen.MainMenu.help",
            ScreenId.Settings => "screen.Settings.help",
            ScreenId.SaveResetModal => "screen.SaveResetModal.help",
            ScreenId.Credits => "screen.Credits.help",
            ScreenId.DemoLetters => "screen.DemoLetters.help",
            ScreenId.IntroCutscene => "screen.IntroCutscene.help",
            ScreenId.GameplayStopped => "screen.GameplayStopped.help",
            ScreenId.GameplayTraveling => "screen.GameplayTraveling.help",
            ScreenId.GameplayActionSequence => "screen.GameplayActionSequence.help",
            ScreenId.Inventory => "screen.Inventory.help",
            ScreenId.Map => "screen.Map.help",
            ScreenId.Quests => "screen.Quests.help",
            ScreenId.InGamePauseSettings => "screen.InGamePauseSettings.help",
            ScreenId.Upgrades => "screen.Upgrades.help",
            ScreenId.Shop => "screen.Shop.help",
            ScreenId.InteractionPopup => "screen.InteractionPopup.help",
            ScreenId.Dialogue => "screen.Dialogue.help",
            ScreenId.FarmCow => "screen.FarmCow.help",
            ScreenId.DeliveryReceipt => "screen.DeliveryReceipt.help",
            ScreenId.NightSummary => "screen.NightSummary.help",
            ScreenId.HelpBrowser => "screen.HelpBrowser.help",
            ScreenId.ModSettings => "screen.ModSettings.help",
            ScreenId.WorldScanner => "screen.WorldScanner.help",
            ScreenId.MenuTransition => "screen.MenuTransition.help",
            _ => "screen.Unknown.help"
        };
    }
}
