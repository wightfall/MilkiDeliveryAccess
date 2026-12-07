using System;
using System.IO;
using System.Windows.Forms;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Speech;

namespace MilkiDeliveryAccess.Installer
{
    internal static class Program
    {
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

            using var speech = new PrismSpeechService();
            speech.LanguageCode = localization.CurrentLanguage;
            speech.Initialize(AppContext.BaseDirectory);

            Application.Run(new MainForm(
                localization,
                speech,
                autoCheckUpdates: !disableStartupCheck,
                focusWhatsNewOnFreshInstall: explicitCheckUpdates));
        }
    }
}
