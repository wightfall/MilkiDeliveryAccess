using System;

namespace MilkiDeliveryAccess.Core.Edition
{
    /// <summary>
    /// Verified metadata for Milki Delivery Demo (AppID 4694360) and Full version (AppID 4259360).
    /// </summary>
    public sealed class EditionMetadata
    {
        public GameEdition Edition { get; }
        public string SteamAppId { get; }
        public string DisplayName { get; }
        public string DefaultSteamFolderName { get; }
        public string ExecutableName { get; }
        public string DataFolderName { get; }
        public string ReleaseAssetPrefix { get; }
        public bool IsModSupported { get; }

        private EditionMetadata(
            GameEdition edition,
            string steamAppId,
            string displayName,
            string defaultSteamFolderName,
            string executableName,
            string dataFolderName,
            string releaseAssetPrefix,
            bool isModSupported)
        {
            Edition = edition;
            SteamAppId = steamAppId;
            DisplayName = displayName;
            DefaultSteamFolderName = defaultSteamFolderName;
            ExecutableName = executableName;
            DataFolderName = dataFolderName;
            ReleaseAssetPrefix = releaseAssetPrefix;
            IsModSupported = isModSupported;
        }

        public static EditionMetadata Demo { get; } = new EditionMetadata(
            edition: GameEdition.Demo,
            steamAppId: ModInfo.DemoSteamAppId,
            displayName: "Milki Delivery Demo",
            defaultSteamFolderName: "Milki Delivery Demo",
            executableName: "MilkiDelivery.exe",
            dataFolderName: "MilkiDelivery_Data",
            releaseAssetPrefix: "MilkiDeliveryAccess-Demo-",
            isModSupported: true);

        public static EditionMetadata Full { get; } = new EditionMetadata(
            edition: GameEdition.Full,
            steamAppId: ModInfo.FullSteamAppId,
            displayName: "Milki Delivery",
            defaultSteamFolderName: "Milki Delivery",
            executableName: "MilkiDelivery.exe",
            dataFolderName: "MilkiDelivery_Data",
            releaseAssetPrefix: "MilkiDeliveryAccess-Full-",
            isModSupported: false);

        public static EditionMetadata[] All { get; } = { Demo, Full };

        public static EditionMetadata Get(GameEdition edition) => edition switch
        {
            GameEdition.Demo => Demo,
            GameEdition.Full => Full,
            _ => throw new ArgumentOutOfRangeException(nameof(edition), edition, "Unsupported game edition.")
        };
    }
}
