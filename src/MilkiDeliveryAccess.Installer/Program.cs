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
        private static void Main()
        {
            ApplicationConfiguration.Initialize();

            var localization = new LocalizationManager(loadEmbeddedResources: true);
            string localesDir = Path.Combine(AppContext.BaseDirectory, "locales");
            localization.LoadExternalLocales(localesDir);

            using var speech = new PrismSpeechService();
            speech.LanguageCode = localization.CurrentLanguage;
            speech.Initialize(AppContext.BaseDirectory);

            Application.Run(new MainForm(localization, speech));
        }
    }
}
