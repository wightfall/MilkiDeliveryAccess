using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MilkiDeliveryAccess.Core.Edition;
using MilkiDeliveryAccess.Core.Localization;

namespace MilkiDeliveryAccess.Installer
{
    /// <summary>
    /// Bilingual EN/TH UI text helper for the Installer.
    /// Delegates standard keys to LocalizationManager (mod_en.txt / mod_th.txt) and provides
    /// clean bilingual labels/mnemonics for Installer-specific controls and dialogs.
    /// </summary>
    internal sealed class InstallerUiText
    {
        private readonly LocalizationManager _loc;

        public InstallerUiText(LocalizationManager loc)
        {
            _loc = loc ?? throw new ArgumentNullException(nameof(loc));
        }

        public LocalizationManager Manager => _loc;
        public bool IsThai => string.Equals(_loc.CurrentLanguage, "th", StringComparison.OrdinalIgnoreCase);

        public string T(string key, params object[] args) => _loc.T(key, args);

        public string JoinSentences(params string?[]? parts) => _loc.JoinSentences(parts);

        public string NormalizeForSpeech(string? text) => _loc.NormalizeForSpeech(text);

        public string Bi(string en, string th, params object[] args)
        {
            string template = IsThai ? th : en;
            if (args == null || args.Length == 0)
            {
                return template;
            }
            return string.Format(CultureInfo.InvariantCulture, template, args);
        }

        public string EditionLabel(GameEdition edition) => edition switch
        {
            GameEdition.Demo => T("installer.edition.demo"),
            GameEdition.Full => T("installer.edition.full"),
            _ => T("installer.edition.unknown")
        };

        public string FormatDetectedInstall(Core.Updating.DetectedGameInstall install)
        {
            string editionName = EditionLabel(install.Edition);
            string modPart = string.IsNullOrEmpty(install.InstalledModVersion)
                ? T("installer.detected.not_installed")
                : $"v{install.InstalledModVersion}";
            return $"{editionName} ({modPart}) \u2014 {install.GameDirectory}";
        }

        public string WindowTitle => $"{T("installer.title")} v{Core.ModInfo.Version}";
        public string EditionFieldLabel => Bi("&Edition:", "เวอร์ชันเกม (&E):");
        public string DetectedFieldLabel => Bi("De&tected Installations:", "เกมที่ตรวจพบ (&T):");
        public string GameFolderLabel => Bi("Game &Folder:", "โฟลเดอร์เกม (&F):");
        public string LanguageFieldLabel => Bi("&Language:", "ภาษา (&L):");
        public string StatusGroupTitle => Bi("Installation Status", "สถานะการติดตั้ง");
        public string OptionsGroupTitle => Bi("Options", "ตัวเลือก");
        public string ActionsGroupTitle => Bi("Actions", "คำสั่ง");
        public string LogGroupTitle => Bi("Activity Log (Navigable)", "บันทึกการทำงาน (เลื่อนอ่านได้)");

        public string BtnDetect => Bi("&Detect Games", "ค้นหาเกมอัตโนมัติ (&D)");
        public string BtnBrowse => Bi("&Browse...", "เลือกโฟลเดอร์ (&B)...");
        public string BtnCheckUpdates => Bi("&Check for Updates", "ตรวจสอบอัปเดต (&C)");
        public string BtnInstall => Bi("&Install / Update Mod", "ติดตั้ง / อัปเดตม็อด (&I)");
        public string BtnInstallZip => Bi("Install from Local &Zip...", "ติดตั้งจากไฟล์ซิปในเครื่อง (&Z)...");
        public string BtnUninstall => Bi("&Uninstall Mod", "ถอนการติดตั้งม็อด (&U)");
        public string BtnLaunch => Bi("Launch &Game", "เปิดเกม (&G)");
        public string BtnHelp => Bi("&Help (F1)", "ช่วยเหลือ (&H / F1)");
        public string BtnClose => Bi("Cl&ose", "ปิด (&O)");

        public string ChkKeepConfig => Bi("&Preserve user configuration files", "เก็บไฟล์การตั้งค่าของผู้ใช้ไว้ (&P)");
        public string ChkRemoveBepInEx => Bi("&Also remove BepInEx loader on uninstall", "ลบตัวโหลด BepInEx ออกด้วยเมื่อถอนการติดตั้ง (&A)");

        public string FullEditionNotYetSupported => Bi(
            "Milki Delivery (Full, AppID 4259360) mod edition is coming soon. You can still select a Demo folder or use Install from Local Zip for future builds.",
            "ม็อดสำหรับ Milki Delivery เวอร์ชันเต็ม (AppID 4259360) กำลังจะมาเร็วๆ นี้ คุณยังสามารถเลือกโฟลเดอร์เวอร์ชัน Demo หรือใช้ติดตั้งจากไฟล์ซิปในเครื่องได้");

        public string LatestReleaseNotChecked => Bi("Latest GitHub release: Not checked yet", "เวอร์ชันล่าสุดบน GitHub: ยังไม่ได้ตรวจสอบ");
        public string LatestReleaseAvailable(string ver) => Bi("Latest GitHub release: v{0}", "เวอร์ชันล่าสุดบน GitHub: v{0}", ver);
        public string LatestReleaseNone => Bi("Latest GitHub release: No published release yet (use Install from Local Zip)", "เวอร์ชันล่าสุดบน GitHub: ยังไม่มีรุ่นเผยแพร่ (สามารถใช้ติดตั้งจากไฟล์ซิปในเครื่องได้)");

        public string BepInExStatus(bool present) => present
            ? Bi("BepInEx: Installed", "BepInEx: ติดตั้งแล้ว")
            : Bi("BepInEx: Not installed yet (will be installed automatically)", "BepInEx: ยังไม่ได้ติดตั้ง (จะติดตั้งให้อัตโนมัติ)");

        public string DownloadingRelease(string assetName) => Bi("Downloading {0} from GitHub...", "กำลังดาวน์โหลด {0} จาก GitHub...", assetName);
        public string DownloadingProgress(int percent) => Bi("Downloading update: {0}%", "กำลังดาวน์โหลดอัปเดต: {0}%", percent);
        public string NoMatchingAssetForEdition(string editionName) => Bi(
            "No downloadable release zip was found on GitHub for {0}. You can install from a local zip package instead.",
            "ไม่พบไฟล์ซิปสำหรับ {0} บน GitHub คุณสามารถติดตั้งจากไฟล์ซิปในเครื่องแทนได้",
            editionName);

        public string ConfirmUninstallTitle => Bi("Confirm Uninstall", "ยืนยันการถอนการติดตั้ง");
        public string ConfirmUninstallMessage(string gameDir, bool removeBepInEx, bool keepConfig, IReadOnlyList<string> otherMods) => Bi(
            "Uninstall Milki Delivery Access from:\n{0}\n\nYour game saves will NOT be touched.\nPreserve user config: {1}\nRemove BepInEx loader: {2}",
            "ต้องการถอนการติดตั้ง Milki Delivery Access จาก:\n{0}\n\nไฟล์เซฟเกมของคุณจะไม่ถูกลบ\nเก็บไฟล์การตั้งค่าไว้: {1}\nลบตัวโหลด BepInEx ด้วย: {2}",
            gameDir,
            keepConfig ? Bi("Yes", "ใช่") : Bi("No", "ไม่"),
            !removeBepInEx ? Bi("No", "ไม่")
                : otherMods.Count == 0 ? Bi("Yes", "ใช่")
                : Bi("No, because other mods need it: {0}", "ไม่ เพราะม็อดอื่นยังต้องใช้: {0}", ShortList(otherMods)));

        public string LoaderKeptForMods(IReadOnlyList<string> otherMods) => Bi(
            "BepInEx was kept because other mods need it: {0}.",
            "เก็บ BepInEx ไว้เพราะม็อดอื่นยังต้องใช้: {0}",
            ShortList(otherMods));

        private string ShortList(IReadOnlyList<string> names)
        {
            const int max = 5;
            string shown = string.Join(", ", names.Take(max));
            return names.Count <= max ? shown : Bi("{0} and {1} more", "{0} และอีก {1} รายการ", shown, names.Count - max);
        }

        public string EditionCheckTitle => Bi("Check the Game Edition", "ตรวจสอบเวอร์ชันเกม");
        public string ConfirmUnclearEdition => Bi(
            "The installer cannot tell whether this folder holds the Demo or the full game. The mod works only with the Demo.\n\nInstall it here anyway?",
            "ตัวติดตั้งแยกไม่ออกว่าโฟลเดอร์นี้เป็นเกม Demo หรือเวอร์ชันเต็ม ม็อดนี้ใช้ได้กับ Demo เท่านั้น\n\nต้องการติดตั้งในโฟลเดอร์นี้หรือไม่");
        public string ConfirmFullEdition => Bi(
            "This folder looks like the full game. The mod is made for the Demo and may not work here.\n\nInstall it here anyway?",
            "โฟลเดอร์นี้น่าจะเป็นเกมเวอร์ชันเต็ม ม็อดนี้ทำมาสำหรับ Demo และอาจใช้ที่นี่ไม่ได้\n\nต้องการติดตั้งในโฟลเดอร์นี้หรือไม่");

        public string UnverifiedDownloadTitle => Bi("Download Not Verified", "ยังไม่ได้ตรวจสอบไฟล์ที่ดาวน์โหลด");
        public string ConfirmUnverifiedDownload(string assetName) => Bi(
            "{0} could not be verified, because this release has no SHA-256 checksum for it.\n\nInstall it anyway?",
            "ตรวจสอบ {0} ไม่ได้ เพราะรุ่นนี้ไม่มีค่า SHA-256 ของไฟล์นี้\n\nต้องการติดตั้งต่อหรือไม่",
            assetName);

        public string InstallCanceled => Bi("Installation canceled. Nothing was changed.", "ยกเลิกการติดตั้งแล้ว ไม่มีการเปลี่ยนแปลงใดๆ");
        public string GitHubHttpError(string code) =>
            Bi("GitHub answered with error {0}. Please try again later.", "GitHub ตอบกลับด้วยข้อผิดพลาด {0} กรุณาลองใหม่ภายหลัง", code);

        public string NotAModPackage => Bi(
            "This zip is not a Milki Delivery Access package, so nothing was changed. Choose the file whose name starts with MilkiDeliveryAccess-Demo.",
            "ไฟล์ซิปนี้ไม่ใช่ชุดติดตั้ง Milki Delivery Access จึงไม่มีการเปลี่ยนแปลงใดๆ กรุณาเลือกไฟล์ที่ชื่อขึ้นต้นด้วย MilkiDeliveryAccess-Demo");
        public string ConnectionFailed => Bi(
            "GitHub could not be reached or the connection was lost. Check your internet connection and try again.",
            "เชื่อมต่อ GitHub ไม่ได้หรือการเชื่อมต่อหลุด กรุณาตรวจสอบอินเทอร์เน็ตแล้วลองใหม่อีกครั้ง");
        public string ErrorDetails(string details) => Bi("Technical details: ", "รายละเอียดทางเทคนิค: ") + details;
        public string DownloadStalled => Bi(
            "The download stopped responding. Check your internet connection and try again.",
            "การดาวน์โหลดหยุดตอบสนอง กรุณาตรวจสอบอินเทอร์เน็ตแล้วลองใหม่อีกครั้ง");
        public string ConfirmCancelDownload => Bi(
            "A download is in progress. Cancel it and close the installer?",
            "กำลังดาวน์โหลดอยู่ ต้องการยกเลิกแล้วปิดตัวติดตั้งหรือไม่");

        public string LaunchFailed(string reason) => Bi("Could not launch MilkiDelivery.exe: {0}", "ไม่สามารถเปิด MilkiDelivery.exe ได้: {0}", reason);
        public string LaunchingGame => Bi("Launching Milki Delivery...", "กำลังเปิดเกม Milki Delivery...");

        public string HelpDialogTitle => Bi("Installer Help & Keyboard Shortcuts", "คู่มือและปุ่มลัดของตัวติดตั้ง");
        public string HelpDialogBody => Bi(
            "Milki Delivery Access Installer — Keyboard Shortcuts & Accessibility Guide\r\n" +
            "========================================================================\r\n\r\n" +
            "Navigation:\r\n" +
            "  Tab / Shift+Tab   Move focus forward and backward through all controls.\r\n" +
            "  Arrow Keys        Move inside dropdown lists and read What's New or Activity Log line by line.\r\n" +
            "  Enter / Space     Activate buttons or toggle checkboxes.\r\n" +
            "  Escape            Close dialogs.\r\n\r\n" +
            "Installer Shortcuts:\r\n" +
            "  F1 / Alt+H        Open this Help dialog.\r\n" +
            "  F2                Repeat the last screen reader announcement.\r\n" +
            "  Control           Stop current speech immediately.\r\n" +
            "  Alt+L             Switch focus to Language selector (English / Thai).\r\n" +
            "  Alt+E             Switch focus to Game Edition selector.\r\n" +
            "  Alt+T             Switch focus to Detected Installations list.\r\n" +
            "  Alt+D             Detect Steam installations automatically.\r\n" +
            "  Alt+F             Switch focus to the Game Folder path box.\r\n" +
            "  Alt+B             Browse for a custom or DRM-free game folder.\r\n" +
            "  Alt+V             View full formatted release notes & detected links.\r\n" +
            "  Alt+P             Toggle Preserve user configuration files.\r\n" +
            "  Alt+A             Toggle Also remove BepInEx loader on uninstall.\r\n" +
            "  Alt+C             Check GitHub for the latest mod release.\r\n" +
            "  Alt+I             Download, verify SHA-256, and install/update the mod from GitHub.\r\n" +
            "  Alt+Z             Install or repair from a local release .zip file.\r\n" +
            "  Alt+U             Uninstall the mod safely (preserves game saves).\r\n" +
            "  Alt+G             Launch Milki Delivery.\r\n" +
            "  Alt+O             Close this help or the release notes window.\r\n" +
            "  In the release notes window: Alt+R opens the release page, Alt+L opens the selected link, Alt+C copies it.\r\n\r\n" +
            "Good to know:\r\n" +
            "  - A .zip file that is not this mod is refused, and nothing is changed.\r\n" +
            "  - BepInEx stays when other mods still need it. The installer names them.\r\n" +
            "  - Language files you added stay when you keep your settings.\r\n\r\n" +
            "In-Game Quick Start (Keyboard & Controller):\r\n" +
            "  - Help for current screen:  F1 (Keyboard) / Select or L3+R3 (Controller)\r\n" +
            "  - Controls & Sound Cues:    Shift+F1 (Keyboard) / LT+Select (Controller)\r\n" +
            "  - Mod Settings Menu:        F6 (Keyboard) / RT+Select (Controller)\r\n" +
            "  - World Scanner:            F7 (Keyboard) / X while stopped at a location (Controller)\r\n" +
            "  - Prompts adapt automatically between Keyboard and Controller as you play.\r\n\r\n" +
            "Startup Focus & What's New:\r\n" +
            "  - Opens directly in the Game Folder textbox so you can verify or edit your path.\r\n" +
            "  - When a newer update is detected, focus moves automatically into the What's New panel.\r\n\r\n" +
            "Editions:\r\n" +
            "  - Milki Delivery Demo (Steam AppID 4694360): Supported.\r\n" +
            "  - Milki Delivery Full (Steam AppID 4259360): Ready for future release.\r\n\r\n" +
            "Locales:\r\n" +
            "  Installed plain-text UTF-8 locale files live in BepInEx\\plugins\\MilkiDeliveryAccess\\locales\\\r\n" +
            "  (mod_en.txt, mod_th.txt, game_th.txt). Drop custom mod_<code>.txt / game_<code>.txt files\r\n" +
            "  there to add community languages.\r\n",
            "คู่มือการใช้งานและปุ่มลัด — ตัวติดตั้ง Milki Delivery Access\r\n" +
            "========================================================================\r\n\r\n" +
            "การเลื่อนโฟกัส:\r\n" +
            "  Tab / Shift+Tab   เลื่อนโฟกัสไปข้างหน้าและย้อนกลับครบทุกปุ่มและช่องข้อมูล\r\n" +
            "  ปุ่มลูกศร         เลือกค่าในรายการเลื่อนลง และเลื่อนอ่านแผงมีอะไรใหม่หรือบันทึกการทำงานทีละบรรทัด\r\n" +
            "  Enter / Space     กดปุ่ม หรือสลับช่องทำเครื่องหมาย\r\n" +
            "  Escape            ปิดหน้าต่างป๊อปอัป\r\n\r\n" +
            "ปุ่มลัดในตัวติดตั้ง:\r\n" +
            "  F1 / Alt+H        เปิดหน้าต่างคู่มือนี้\r\n" +
            "  F2                ฟังข้อความประกาศล่าสุดซ้ำ\r\n" +
            "  Control           หยุดเสียงอ่านทันที\r\n" +
            "  Alt+L             เลือกภาษา (ภาษาไทย / ภาษาอังกฤษ)\r\n" +
            "  Alt+E             เลือกเวอร์ชันเกม (Demo / Full)\r\n" +
            "  Alt+T             เลื่อนโฟกัสไปรายการเกมที่ตรวจพบ\r\n" +
            "  Alt+D             ค้นหาโฟลเดอร์เกมจาก Steam อัตโนมัติ\r\n" +
            "  Alt+F             เลื่อนโฟกัสไปช่องพาธโฟลเดอร์เกม\r\n" +
            "  Alt+B             เลือกโฟลเดอร์เกมด้วยตนเอง\r\n" +
            "  Alt+V             อ่านรายละเอียดเวอร์ชันแบบจัดรูปแบบและลิงก์ที่ตรวจพบ\r\n" +
            "  Alt+P             สลับตัวเลือกเก็บไฟล์การตั้งค่าของผู้ใช้ไว้\r\n" +
            "  Alt+A             สลับตัวเลือกลบตัวโหลด BepInEx ออกด้วยเมื่อถอนการติดตั้ง\r\n" +
            "  Alt+C             ตรวจสอบอัปเดตล่าสุดจาก GitHub\r\n" +
            "  Alt+I             ดาวน์โหลด ตรวจสอบค่าแฮช SHA-256 และติดตั้งหรืออัปเดตม็อดจาก GitHub\r\n" +
            "  Alt+Z             ติดตั้งหรือซ่อมแซมจากไฟล์ .zip ในเครื่อง\r\n" +
            "  Alt+U             ถอนการติดตั้งม็อดอย่างปลอดภัย (ไม่ลบไฟล์เซฟเกม)\r\n" +
            "  Alt+G             เปิดเกม Milki Delivery\r\n" +
            "  Alt+O             ปิดหน้าต่างคู่มือหรือหน้าต่างรายละเอียดเวอร์ชัน\r\n" +
            "  ในหน้าต่างรายละเอียดเวอร์ชัน: Alt+R เปิดหน้า Release, Alt+L เปิดลิงก์ที่เลือก, Alt+C คัดลอกลิงก์\r\n\r\n" +
            "ข้อควรรู้:\r\n" +
            "  - ไฟล์ .zip ที่ไม่ใช่ม็อดนี้จะถูกปฏิเสธ และไม่มีการเปลี่ยนแปลงใดๆ\r\n" +
            "  - BepInEx จะยังอยู่หากม็อดอื่นต้องใช้ โดยตัวติดตั้งจะบอกชื่อม็อดเหล่านั้น\r\n" +
            "  - ไฟล์ภาษาที่คุณเพิ่มเองจะยังอยู่เมื่อเลือกเก็บการตั้งค่า\r\n\r\n" +
            "เริ่มต้นใช้งานในเกม (คีย์บอร์ดและคอนโทรลเลอร์):\r\n" +
            "  - คู่มือหน้าจอปัจจุบัน:     F1 (คีย์บอร์ด) / Select หรือ L3+R3 (คอนโทรลเลอร์)\r\n" +
            "  - รายการปุ่มและเสียงสัญญาณ: Shift+F1 (คีย์บอร์ด) / LT+Select (คอนโทรลเลอร์)\r\n" +
            "  - เมนูตั้งค่าม็อด:           F6 (คีย์บอร์ด) / RT+Select (คอนโทรลเลอร์)\r\n" +
            "  - เครื่องสแกนวัตถุรอบตัว:    F7 (คีย์บอร์ด) / X (คอนโทรลเลอร์) ขณะจอดอยู่ตามสถานที่ต่างๆ\r\n" +
            "  - คำแนะนำและปุ่มลัดจะสลับระหว่างคีย์บอร์ดกับคอนโทรลเลอร์โดยอัตโนมัติขณะเล่น\r\n\r\n" +
            "โฟกัสเริ่มต้นและแผงมีอะไรใหม่:\r\n" +
            "  - เมื่อเปิดโปรแกรม โฟกัสจะอยู่ที่ช่องโฟลเดอร์เกมทันทีเพื่อตรวจสอบหรือแก้ไขได้สะดวก\r\n" +
            "  - เมื่อตรวจพบอัปเดตเวอร์ชันใหม่ โฟกัสจะเลื่อนไปยังแผงมีอะไรใหม่ให้อัตโนมัติ\r\n\r\n" +
            "เวอร์ชันที่รองรับ:\r\n" +
            "  - Milki Delivery Demo (Steam AppID 4694360): รองรับแล้ว\r\n" +
            "  - Milki Delivery เวอร์ชันเต็ม (Steam AppID 4259360): เตรียมพร้อมสำหรับรุ่นถัดไป\r\n\r\n" +
            "ไฟล์ภาษา (Locales):\r\n" +
            "  ไฟล์ภาษาข้อความธรรมดา UTF-8 ที่ติดตั้งแล้วอยู่ในโฟลเดอร์ BepInEx\\plugins\\MilkiDeliveryAccess\\locales\\\r\n" +
            "  (mod_en.txt, mod_th.txt, game_th.txt) สามารถวางไฟล์ mod_<รหัส>.txt และ game_<รหัส>.txt\r\n" +
            "  เพื่อเพิ่มภาษาเพิ่มเติมได้\r\n");

        public string WhatsNewGroupTitle => T("installer.group.whats_new");
        public string WhatsNewSummaryLabel => T("installer.label.whats_new_summary").TrimEnd(':');
        public string BtnViewFullNotes => Bi("&View Full Release Notes", "ดูรายละเอียดเวอร์ชันทั้งหมด (&V)");
        public string ReleaseNotesTitle => T("installer.notes.title");
        public string BtnOpenGitHub => Bi("Open &Release Page in Browser", "เปิดหน้า Release ในเบราว์เซอร์ (&R)");
        public string BtnOpenSelectedLink => Bi("Open Selected &Link", "เปิดลิงก์ที่เลือก (&L)");
        public string BtnCopySelectedLink => Bi("&Copy Selected Link", "คัดลอกลิงก์ที่เลือก (&C)");
    }
}
