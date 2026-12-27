using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using MilkiDeliveryAccess.Core;
using MilkiDeliveryAccess.Core.Edition;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Core.Updating;

namespace MilkiDeliveryAccess.Installer
{
    public sealed class MainForm : Form
    {
        private static readonly TimeSpan DownloadIdleLimit = TimeSpan.FromSeconds(30);

        private readonly InstallerUiText _ui;
        private readonly ISpeechBackend _speech;
        private readonly GitHubUpdateChecker _updateChecker;
        private readonly HttpClient _downloadClient;
        private readonly CancellationTokenSource _lifetimeCts = new CancellationTokenSource();
        private CancellationTokenSource? _startupCheckCts;
        private readonly Font _baseFont;
        private readonly Font _titleFont;
        private readonly bool _autoCheckUpdates;
        private readonly bool _focusWhatsNewOnFreshInstall;

        private readonly List<DetectedGameInstall> _detectedInstalls = new List<DetectedGameInstall>();
        private GitHubReleaseInfo? _latestRelease;
        // Built when it is shown, so it follows the language of the window.
        private Func<string>? _lastUpdateError;
        private bool _noPublishedRelease;
        private bool _isBusy;
        private CancellationTokenSource? _downloadCts;
        private bool _closeAfterDownloadCancel;
        private TaskCompletionSource<bool>? _cancelDownloadQuestion;
        private bool _suppressSelectionEvents;
        private bool _userHasInteracted;
        private int _lastSpokenMilestone = -1;
        private string _initialStatusSummary = string.Empty;

        // Top bar
        private readonly Label _lblTitle;
        private readonly Label _lblLanguage;
        private readonly ComboBox _cmbLanguage;
        private readonly Button _btnHelp;

        // Game / Edition Selection
        private readonly Label _lblEdition;
        private readonly ComboBox _cmbEdition;
        private readonly Label _lblDetected;
        private readonly ComboBox _cmbDetected;
        private readonly Button _btnDetect;
        private readonly Label _lblFolder;
        private readonly TextBox _txtGamePath;
        private readonly Button _btnBrowse;

        // Status group
        private readonly GroupBox _grpStatus;
        private readonly Label _lblInstalledVersion;
        private readonly Label _lblBepInExStatus;
        private readonly Label _lblLatestRelease;

        // What's New & Update Status group
        private readonly GroupBox _grpWhatsNew;
        private readonly QuietRichTextBox _txtWhatsNew;
        private readonly Button _btnViewFullNotes;

        // Options group
        private readonly GroupBox _grpOptions;
        private readonly CheckBox _chkKeepConfig;
        private readonly CheckBox _chkRemoveBepInEx;

        // Action bar
        private readonly GroupBox _grpActions;
        private readonly Button _btnCheckUpdates;
        private readonly Button _btnInstall;
        private readonly Button _btnInstallZip;
        private readonly Button _btnUninstall;
        private readonly Button _btnLaunch;

        // Progress & Log
        private readonly ProgressBar _progressBar;
        private readonly Label _lblStatusLine;
        private readonly GroupBox _grpLog;
        private readonly TextBox _txtLog;

        private readonly Control[] _interactiveControls;

        public MainForm(
            LocalizationManager localization,
            ISpeechBackend speech,
            bool autoCheckUpdates = false,
            bool focusWhatsNewOnFreshInstall = false)
        {
            _ui = new InstallerUiText(localization ?? throw new ArgumentNullException(nameof(localization)));
            _speech = speech ?? throw new ArgumentNullException(nameof(speech));
            _autoCheckUpdates = autoCheckUpdates;
            _focusWhatsNewOnFreshInstall = focusWhatsNewOnFreshInstall;
            SyncSpeechLanguage();
            _ui.Manager.LanguageChanged += _ => SyncSpeechLanguage();

            _downloadClient = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            _downloadClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", GitHubUpdateChecker.UserAgent);
            _updateChecker = new GitHubUpdateChecker(ModInfo.GitHubOwner, ModInfo.GitHubRepo, _downloadClient);

            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(780, 740);
            MinimumSize = new Size(660, 620);
            _baseFont = new Font("Segoe UI", 10F, FontStyle.Regular);
            _titleFont = new Font("Segoe UI", 13F, FontStyle.Bold);
            Font = _baseFont;
            KeyPreview = true;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12),
                ColumnCount = 1,
                RowCount = 7,
                TabIndex = 0,
                TabStop = false
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // Row 0: Top bar
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // Row 1: Game selection
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // Row 2: Status
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 146F)); // Row 3: What's New & Update Status
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // Row 4: Options
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // Row 5: Actions
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));  // Row 6: Progress + Log

            // --- Row 0: Top Bar ---
            var topBar = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 4,
                RowCount = 1,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 8),
                TabIndex = 0,
                TabStop = false
            };
            topBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _lblTitle = new Label
            {
                AutoSize = true,
                Font = _titleFont,
                Anchor = AnchorStyles.Left,
                AccessibleRole = AccessibleRole.StaticText
            };

            _lblLanguage = new Label
            {
                AutoSize = true,
                Anchor = AnchorStyles.Right,
                Margin = new Padding(8, 6, 4, 0),
                TabIndex = 0
            };

            _cmbLanguage = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 135,
                Anchor = AnchorStyles.Right,
                Margin = new Padding(0, 2, 8, 0),
                TabIndex = 1
            };
            _cmbLanguage.SelectedIndexChanged += OnLanguageChanged;

            _btnHelp = new Button
            {
                AutoSize = true,
                MinimumSize = new Size(105, 32),
                Anchor = AnchorStyles.Right,
                TabIndex = 2
            };
            _btnHelp.Click += (_, _) =>
            {
                _userHasInteracted = true;
                ShowHelpDialog();
            };

            topBar.Controls.Add(_lblTitle, 0, 0);
            topBar.Controls.Add(_lblLanguage, 1, 0);
            topBar.Controls.Add(_cmbLanguage, 2, 0);
            topBar.Controls.Add(_btnHelp, 3, 0);
            root.Controls.Add(topBar, 0, 0);

            // --- Row 1: Game & Edition Selection ---
            var gamePanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 3,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 8),
                TabIndex = 1,
                TabStop = false
            };
            gamePanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            gamePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            gamePanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _lblEdition = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 4), TabIndex = 0 };
            _cmbEdition = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Margin = new Padding(0, 2, 8, 4), TabIndex = 1 };
            _cmbEdition.SelectedIndexChanged += OnEditionChanged;

            _lblDetected = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 4), TabIndex = 2 };
            _cmbDetected = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Margin = new Padding(0, 2, 8, 4), TabIndex = 3 };
            _cmbDetected.SelectedIndexChanged += OnDetectedInstallChanged;

            _btnDetect = new Button { AutoSize = true, MinimumSize = new Size(140, 32), Anchor = AnchorStyles.Right, Margin = new Padding(0, 0, 0, 4), TabIndex = 4 };
            _btnDetect.Click += (_, _) =>
            {
                _userHasInteracted = true;
                DetectInstallations(announce: true, logStatus: true);
            };

            _lblFolder = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 0), TabIndex = 5 };
            _txtGamePath = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 8, 0), TabIndex = 6 };
            _txtGamePath.TextChanged += OnFolderTextChanged;

            _btnBrowse = new Button { AutoSize = true, MinimumSize = new Size(140, 32), Anchor = AnchorStyles.Right, Margin = new Padding(0), TabIndex = 7 };
            _btnBrowse.Click += (_, _) =>
            {
                _userHasInteracted = true;
                BrowseForGameFolder();
            };

            gamePanel.Controls.Add(_lblEdition, 0, 0);
            gamePanel.Controls.Add(_cmbEdition, 1, 0);
            gamePanel.SetColumnSpan(_cmbEdition, 2);

            gamePanel.Controls.Add(_lblDetected, 0, 1);
            gamePanel.Controls.Add(_cmbDetected, 1, 1);
            gamePanel.Controls.Add(_btnDetect, 2, 1);

            gamePanel.Controls.Add(_lblFolder, 0, 2);
            gamePanel.Controls.Add(_txtGamePath, 1, 2);
            gamePanel.Controls.Add(_btnBrowse, 2, 2);

            root.Controls.Add(gamePanel, 0, 1);

            // --- Row 2: Status Group ---
            _grpStatus = new GroupBox
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                Padding = new Padding(10, 6, 10, 8),
                Margin = new Padding(0, 0, 0, 8),
                TabIndex = 2,
                TabStop = false
            };
            var statusStack = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                AutoSize = true,
                TabIndex = 0,
                TabStop = false
            };
            _lblInstalledVersion = new Label { AutoSize = true, Margin = new Padding(0, 2, 0, 2), AccessibleRole = AccessibleRole.StaticText };
            _lblBepInExStatus = new Label { AutoSize = true, Margin = new Padding(0, 2, 0, 2), AccessibleRole = AccessibleRole.StaticText };
            _lblLatestRelease = new Label { AutoSize = true, Margin = new Padding(0, 2, 0, 2), AccessibleRole = AccessibleRole.StaticText };
            statusStack.Controls.Add(_lblInstalledVersion, 0, 0);
            statusStack.Controls.Add(_lblBepInExStatus, 0, 1);
            statusStack.Controls.Add(_lblLatestRelease, 0, 2);
            _grpStatus.Controls.Add(statusStack);
            root.Controls.Add(_grpStatus, 0, 2);

            // --- Row 3: What's New & Update Status Group ---
            _grpWhatsNew = new GroupBox
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(10, 6, 10, 8),
                Margin = new Padding(0, 0, 0, 8),
                TabIndex = 3,
                TabStop = false
            };
            var whatsNewLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                TabIndex = 0,
                TabStop = false
            };
            whatsNewLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            whatsNewLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _txtWhatsNew = new QuietRichTextBox
            {
                ReadOnly = true,
                AcceptsTab = false,
                BorderStyle = BorderStyle.FixedSingle,
                ScrollBars = RichTextBoxScrollBars.Vertical,
                DetectUrls = false,
                WordWrap = true,
                ShortcutsEnabled = true,
                Dock = DockStyle.Fill,
                TabStop = true,
                TabIndex = 0,
                BackColor = SystemColors.Window,
                ForeColor = SystemColors.ControlText,
                Margin = new Padding(0, 0, 8, 0)
            };

            _btnViewFullNotes = new Button
            {
                AutoSize = true,
                MinimumSize = new Size(155, 34),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Enabled = false,
                TabIndex = 1,
                Margin = new Padding(0)
            };
            _btnViewFullNotes.Click += (_, _) =>
            {
                _userHasInteracted = true;
                ShowReleaseNotesDialog(_btnViewFullNotes);
            };

            whatsNewLayout.Controls.Add(_txtWhatsNew, 0, 0);
            whatsNewLayout.Controls.Add(_btnViewFullNotes, 1, 0);
            _grpWhatsNew.Controls.Add(whatsNewLayout);
            root.Controls.Add(_grpWhatsNew, 0, 3);

            // --- Row 4: Options Group ---
            _grpOptions = new GroupBox
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                Padding = new Padding(10, 6, 10, 8),
                Margin = new Padding(0, 0, 0, 8),
                TabIndex = 4,
                TabStop = false
            };
            var optPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                AutoSize = true,
                TabIndex = 0,
                TabStop = false
            };
            _chkKeepConfig = new CheckBox { AutoSize = true, Checked = true, Margin = new Padding(0, 2, 20, 2), TabIndex = 0 };
            _chkRemoveBepInEx = new CheckBox { AutoSize = true, Checked = false, Margin = new Padding(0, 2, 8, 2), TabIndex = 1 };
            _chkKeepConfig.CheckedChanged += (_, _) => _userHasInteracted = true;
            _chkRemoveBepInEx.CheckedChanged += (_, _) => _userHasInteracted = true;
            optPanel.Controls.Add(_chkKeepConfig);
            optPanel.Controls.Add(_chkRemoveBepInEx);
            _grpOptions.Controls.Add(optPanel);
            root.Controls.Add(_grpOptions, 0, 4);

            // --- Row 5: Action Buttons ---
            _grpActions = new GroupBox
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                Padding = new Padding(10, 6, 10, 8),
                Margin = new Padding(0, 0, 0, 8),
                TabIndex = 5,
                TabStop = false
            };
            var actionFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                AutoSize = true,
                TabIndex = 0,
                TabStop = false
            };

            _btnCheckUpdates = CreateActionButton(0);
            _btnCheckUpdates.Click += async (_, _) =>
            {
                _userHasInteracted = true;
                await CheckForUpdatesAsync(announceWhenUpToDate: true);
            };

            _btnInstall = CreateActionButton(1);
            _btnInstall.Click += async (_, _) =>
            {
                _userHasInteracted = true;
                await InstallOrUpdateFromGitHubAsync();
            };

            _btnInstallZip = CreateActionButton(2);
            _btnInstallZip.Click += async (_, _) =>
            {
                _userHasInteracted = true;
                await InstallFromLocalZipAsync();
            };

            _btnUninstall = CreateActionButton(3);
            _btnUninstall.Click += async (_, _) =>
            {
                _userHasInteracted = true;
                await UninstallModAsync();
            };

            _btnLaunch = CreateActionButton(4);
            _btnLaunch.Click += (_, _) =>
            {
                _userHasInteracted = true;
                LaunchGame();
            };

            actionFlow.Controls.AddRange(new Control[]
            {
                _btnCheckUpdates, _btnInstall, _btnInstallZip, _btnUninstall, _btnLaunch
            });
            _grpActions.Controls.Add(actionFlow);
            root.Controls.Add(_grpActions, 0, 5);

            // --- Row 6: Progress Bar + Live Status + Navigable Log ---
            var bottomPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                TabIndex = 6,
                TabStop = false
            };
            bottomPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            bottomPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            bottomPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            _progressBar = new ProgressBar
            {
                Dock = DockStyle.Fill,
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                Height = 22,
                Margin = new Padding(0, 0, 0, 4),
                TabIndex = 0,
                TabStop = false,
                AccessibleRole = AccessibleRole.ProgressBar
            };

            _lblStatusLine = new Label
            {
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 6),
                TabIndex = 1,
                TabStop = false,
                AccessibleRole = AccessibleRole.StaticText
            };

            _grpLog = new GroupBox
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(8, 4, 8, 8),
                TabIndex = 2,
                TabStop = false
            };
            _txtLog = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill,
                TabStop = true,
                TabIndex = 0,
                BackColor = SystemColors.Window
            };
            _grpLog.Controls.Add(_txtLog);

            bottomPanel.Controls.Add(_progressBar, 0, 0);
            bottomPanel.Controls.Add(_lblStatusLine, 0, 1);
            bottomPanel.Controls.Add(_grpLog, 0, 2);
            root.Controls.Add(bottomPanel, 0, 6);

            Controls.Add(root);

            // Note: _txtWhatsNew and _txtLog stay read-only & navigable even during busy operations.
            _interactiveControls = new Control[]
            {
                _cmbLanguage, _btnHelp, _cmbEdition, _cmbDetected, _btnDetect,
                _txtGamePath, _btnBrowse, _btnViewFullNotes, _chkKeepConfig, _chkRemoveBepInEx,
                _btnCheckUpdates, _btnInstall, _btnInstallZip,
                _btnUninstall, _btnLaunch
            };

            PopulateLanguageCombo();
            PopulateEditionCombo();
            ApplyLocalizedText();

            // Pre-populate detected Steam installs BEFORE the window is shown so startup lands straight on
            // the Game Folder path textbox with zero focus jump and zero duplicate/cutoff speech announcements.
            DetectInstallations(announce: false, logStatus: false);

            _initialStatusSummary = _detectedInstalls.Count > 0
                ? _ui.JoinSentences(_ui.T("installer.status.found_games", _detectedInstalls.Count), _lblInstalledVersion.Text)
                : _ui.T("installer.status.no_games_found");
            if (_detectedInstalls.Count > 0 && SelectedEdition == GameEdition.Full)
            {
                _initialStatusSummary = _ui.JoinSentences(_initialStatusSummary, _ui.FullEditionNotYetSupported);
            }
            SetStatus(_initialStatusSummary, speak: false);

            _txtGamePath.SelectionStart = 0;
            _txtGamePath.SelectionLength = 0;
            ActiveControl = _txtGamePath;

            KeyDown += OnMainFormKeyDown;
            Shown += OnMainFormShown;
            FormClosing += OnMainFormFormClosing;
            FormClosed += (_, _) =>
            {
                try { _startupCheckCts?.Cancel(); } catch { }
                _startupCheckCts?.Dispose();
                _startupCheckCts = null;
                try { _lifetimeCts.Cancel(); } catch { }
                _lifetimeCts.Dispose();
                _updateChecker.Dispose();
                _downloadClient.Dispose();
                _titleFont.Dispose();
                _baseFont.Dispose();
            };
        }

        private static Button CreateActionButton(int tabIndex)
        {
            return new Button
            {
                AutoSize = true,
                MinimumSize = new Size(130, 34),
                Margin = new Padding(0, 2, 8, 4),
                TabIndex = tabIndex
            };
        }

        private void PopulateLanguageCombo()
        {
            _suppressSelectionEvents = true;
            try
            {
                _cmbLanguage.Items.Clear();
                var langs = _ui.Manager.AvailableLanguages;
                int selectedIdx = 0;
                for (int i = 0; i < langs.Count; i++)
                {
                    _cmbLanguage.Items.Add(langs[i]);
                    if (string.Equals(langs[i].Code, _ui.Manager.CurrentLanguage, StringComparison.OrdinalIgnoreCase))
                    {
                        selectedIdx = i;
                    }
                }
                if (_cmbLanguage.Items.Count > 0)
                {
                    _cmbLanguage.SelectedIndex = selectedIdx;
                }
            }
            finally
            {
                _suppressSelectionEvents = false;
            }
        }

        private void PopulateEditionCombo()
        {
            _suppressSelectionEvents = true;
            try
            {
                int prevIdx = _cmbEdition.SelectedIndex;
                _cmbEdition.Items.Clear();
                _cmbEdition.Items.Add(_ui.EditionLabel(GameEdition.Demo));
                _cmbEdition.Items.Add(_ui.EditionLabel(GameEdition.Full));
                _cmbEdition.SelectedIndex = prevIdx >= 0 && prevIdx < _cmbEdition.Items.Count ? prevIdx : 0;
            }
            finally
            {
                _suppressSelectionEvents = false;
            }
        }

        private GameEdition SelectedEdition =>
            _cmbEdition.SelectedIndex == 1 ? GameEdition.Full : GameEdition.Demo;

        private void ApplyLocalizedText()
        {
            Text = _ui.WindowTitle;
            AccessibleName = _ui.WindowTitle;

            _lblTitle.Text = _ui.WindowTitle;
            _lblLanguage.Text = _ui.LanguageFieldLabel;
            _cmbLanguage.AccessibleName = _ui.T("installer.label.language").TrimEnd(':');
            _btnHelp.Text = _ui.BtnHelp;
            _btnHelp.AccessibleName = _ui.HelpDialogTitle;

            _lblEdition.Text = _ui.EditionFieldLabel;
            _cmbEdition.AccessibleName = _ui.Bi("Game Edition", "เวอร์ชันเกม");
            PopulateEditionCombo();

            _lblDetected.Text = _ui.DetectedFieldLabel;
            _cmbDetected.AccessibleName = _ui.T("installer.label.detected_installs").TrimEnd(':');
            _btnDetect.Text = _ui.BtnDetect;
            _btnDetect.AccessibleName = _ui.T("installer.btn.detect");

            _lblFolder.Text = _ui.GameFolderLabel;
            _txtGamePath.AccessibleName = _ui.T("installer.label.game_folder").TrimEnd(':');
            _btnBrowse.Text = _ui.BtnBrowse;
            _btnBrowse.AccessibleName = _ui.T("installer.btn.browse");

            _grpStatus.Text = _ui.StatusGroupTitle;

            _grpWhatsNew.Text = _ui.WhatsNewGroupTitle.Replace("&", "&&");
            _grpWhatsNew.AccessibleName = _ui.WhatsNewGroupTitle;
            _txtWhatsNew.AccessibleName = _ui.WhatsNewSummaryLabel;
            _txtWhatsNew.AccessibleDescription = _ui.Bi(
                "Formatted summary of the latest release. Use arrow keys to read line by line.",
                "สรุปรายละเอียดเวอร์ชันล่าสุดแบบจัดรูปแบบ ใช้ปุ่มลูกศรเพื่ออ่านทีละบรรทัด");
            _btnViewFullNotes.Text = _ui.BtnViewFullNotes;
            _btnViewFullNotes.AccessibleName = _ui.T("installer.btn.view_full_notes");

            _grpOptions.Text = _ui.OptionsGroupTitle;
            _chkKeepConfig.Text = _ui.ChkKeepConfig;
            _chkKeepConfig.AccessibleName = _ui.T("installer.chk.keep_config");
            _chkRemoveBepInEx.Text = _ui.ChkRemoveBepInEx;
            _chkRemoveBepInEx.AccessibleName = _ui.T("installer.chk.remove_bepinex");

            _grpActions.Text = _ui.ActionsGroupTitle;
            _btnCheckUpdates.Text = _ui.BtnCheckUpdates;
            _btnCheckUpdates.AccessibleName = _ui.T("installer.btn.check_updates");
            _btnInstall.Text = _ui.BtnInstall;
            _btnInstall.AccessibleName = _ui.T("installer.btn.install");
            _btnInstallZip.Text = _ui.BtnInstallZip;
            _btnInstallZip.AccessibleName = _ui.Bi("Install from Local Zip", "ติดตั้งจากไฟล์ซิปในเครื่อง");
            _btnUninstall.Text = _ui.BtnUninstall;
            _btnUninstall.AccessibleName = _ui.T("installer.btn.uninstall");
            _btnLaunch.Text = _ui.BtnLaunch;
            _btnLaunch.AccessibleName = _ui.T("installer.btn.launch");

            _grpLog.Text = _ui.LogGroupTitle;
            _txtLog.AccessibleName = _ui.LogGroupTitle;
            _progressBar.AccessibleName = _ui.Bi("Operation Progress", "ความคืบหน้าการทำงาน");

            RefreshDetectedComboItems();
            RefreshStatusLabelsAndButtons();
            RenderWhatsNewPanel();
        }

        private void OnMainFormShown(object? sender, EventArgs e)
        {
            SyncSpeechLanguage();
            // Re-probe Prism once the top-level window is visible so Windows Narrator (UIA) attaches cleanly
            // without interrupting an already-active dedicated screen reader backend.
            _speech.RefreshBackend(onlyIfUnavailableOrFallback: true);

            // Do NOT fire interrupt: true speech on Shown when a dedicated screen reader is active;
            // NVDA/JAWS/Narrator natively read the window title and initial focused Game Folder textbox.
            // Speak non-interrupting status only for TTS fallback (OneCore / SAPI) users.
            if (!_speech.IsScreenReaderBackend && !string.IsNullOrWhiteSpace(_initialStatusSummary))
            {
                string spoken = _ui.JoinSentences(_ui.WindowTitle, _initialStatusSummary);
                _speech.Output(spoken, interrupt: false);
            }

            if (_autoCheckUpdates)
            {
                _ = CheckForUpdatesInBackgroundAtStartupAsync();
            }
        }

        private void OnMainFormFormClosing(object? sender, FormClosingEventArgs e)
        {
            if (!_isBusy)
            {
                return;
            }

            CancellationTokenSource? download = _downloadCts;
            if (download != null && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                if (_cancelDownloadQuestion != null) return;

                // The download goes on behind the question, but the install waits for the answer.
                var question = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _cancelDownloadQuestion = question;
                try
                {
                    DialogResult answer = MessageBox.Show(
                        this,
                        _ui.ConfirmCancelDownload,
                        _ui.WindowTitle,
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question,
                        MessageBoxDefaultButton.Button2);

                    if (answer == DialogResult.Yes)
                    {
                        if (ReferenceEquals(download, _downloadCts))
                        {
                            _closeAfterDownloadCancel = true;
                            download.Cancel();
                        }
                        else
                        {
                            // The download failed while the question was open, so the window can close right away.
                            e.Cancel = _isBusy;
                        }
                    }
                }
                finally
                {
                    _cancelDownloadQuestion = null;
                    question.SetResult(true);
                }
                return;
            }

            e.Cancel = true;
            string warning = _ui.T("installer.status.busy_close_confirm");
            SetStatus(warning, speak: true, interrupt: false);
            MessageBox.Show(
                this,
                warning,
                _ui.WindowTitle,
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        private async Task CheckForUpdatesInBackgroundAtStartupAsync()
        {
            _startupCheckCts?.Dispose();
            var startupCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
            _startupCheckCts = startupCts;
            startupCts.CancelAfter(TimeSpan.FromSeconds(8));

            try
            {
                TryGetInstalledSemVer(out SemVer initialInstalledVer);
                var edition = SelectedEdition;
                var result = await _updateChecker.CheckForUpdateAsync(
                    initialInstalledVer,
                    edition,
                    includePreReleases: false,
                    cancellationToken: startupCts.Token);

                if (IsDisposed || _isBusy || _lifetimeCts.IsCancellationRequested || startupCts.IsCancellationRequested
                    || !result.Success || result.LatestRelease == null)
                {
                    // Offline/sandboxed, busy, or transient error: fail quietly without stealing focus from Game Folder.
                    return;
                }

                _latestRelease = result.LatestRelease;
                _lastUpdateError = null;
                _noPublishedRelease = false;
                RefreshStatusLabelsAndButtons();
                RenderWhatsNewPanel();

                // Re-read installed version after await in case the user changed folder/edition meanwhile.
                bool hasInstalled = TryGetInstalledSemVer(out SemVer installedVer);
                bool updateAvailable = _latestRelease.Version > installedVer;
                bool shouldFocusWhatsNew = updateAvailable && (hasInstalled || _focusWhatsNewOnFreshInstall);
                if (updateAvailable)
                {
                    string statusMsg = hasInstalled
                        ? _ui.T("installer.status.update_available", _latestRelease.Version, installedVer)
                        : _ui.T("installer.whats_new.header_not_installed", _latestRelease.Version).TrimEnd(':');

                    bool movedFocus = false;
                    if (shouldFocusWhatsNew && !_userHasInteracted && !_isBusy && Visible && ContainsFocus)
                    {
                        FocusGuard.RestoreFocusSafely(this, _txtWhatsNew, _txtGamePath);
                        movedFocus = ActiveControl == _txtWhatsNew || _txtWhatsNew.Focused;
                    }

                    bool speakNotice = shouldFocusWhatsNew && (!movedFocus || !_speech.IsScreenReaderBackend);
                    SetStatus(statusMsg, speak: speakNotice, interrupt: false);
                }
            }
            catch (OperationCanceledException)
            {
                // Startup timeout, busy operation started, or form closed — stay quiet and keep focus on Game Folder.
            }
            catch
            {
                // Keep offline/sandboxed startup fast and silent.
            }
        }

        private void OnMainFormKeyDown(object? sender, KeyEventArgs e)
        {
            _userHasInteracted = true;

            if (e.KeyCode == Keys.F1 && !e.Shift && !e.Control && !e.Alt)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                ShowHelpDialog();
            }
            else if (e.KeyCode == Keys.F2 && !e.Control && !e.Alt)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                _speech.RepeatLast();
            }
            else if (e.KeyCode == Keys.ControlKey)
            {
                _speech.Stop();
            }
        }

        private void OnLanguageChanged(object? sender, EventArgs e)
        {
            if (_suppressSelectionEvents) return;
            _userHasInteracted = true;
            if (_cmbLanguage.SelectedItem is LanguageInfo lang)
            {
                Control? activeBefore = FocusGuard.GetDeepestActiveControl(this);
                _ui.Manager.SetLanguage(lang.Code);
                SyncSpeechLanguage();
                ApplyLocalizedText();
                // Restore focus FIRST so EVENT_OBJECT_FOCUS doesn't cut off the confirmation speech.
                FocusGuard.RestoreFocusSafely(this, activeBefore, _cmbLanguage);
                SetStatus(_ui.T("lang.switched", lang.NativeName), speak: true, interrupt: false);
            }
        }

        private void OnEditionChanged(object? sender, EventArgs e)
        {
            if (_suppressSelectionEvents) return;
            _userHasInteracted = true;
            if (SelectedEdition == GameEdition.Full)
            {
                SetStatus(_ui.FullEditionNotYetSupported, speak: true, interrupt: false);
            }
            else
            {
                SetStatus(_ui.T("installer.status.ready"), speak: false);
            }
            RefreshStatusLabelsAndButtons();
        }

        private void OnDetectedInstallChanged(object? sender, EventArgs e)
        {
            if (_suppressSelectionEvents) return;
            _userHasInteracted = true;
            int idx = _cmbDetected.SelectedIndex;
            if (idx >= 0 && idx < _detectedInstalls.Count)
            {
                var install = _detectedInstalls[idx];
                _suppressSelectionEvents = true;
                try
                {
                    _txtGamePath.Text = install.GameDirectory;
                    _cmbEdition.SelectedIndex = install.Edition == GameEdition.Full ? 1 : 0;
                }
                finally
                {
                    _suppressSelectionEvents = false;
                }
                RefreshStatusLabelsAndButtons();
                RenderWhatsNewPanel();
                if (SelectedEdition == GameEdition.Full)
                {
                    SetStatus(_ui.FullEditionNotYetSupported, speak: true, interrupt: false);
                }
            }
        }

        private void OnFolderTextChanged(object? sender, EventArgs e)
        {
            if (_suppressSelectionEvents) return;
            _userHasInteracted = true;
            SyncEditionToFolder(_txtGamePath.Text.Trim());
            RefreshStatusLabelsAndButtons();
            if (_latestRelease != null)
            {
                RenderWhatsNewPanel();
            }
        }

        /// <summary>
        /// Selects the edition that <paramref name="gameDir"/> holds. An unclear folder counts as the Demo here,
        /// because installing there asks first.
        /// </summary>
        private void SyncEditionToFolder(string gameDir)
        {
            if (!SteamGameLocator.IsValidGameDirectory(gameDir)) return;

            int index = SteamGameLocator.DetectEdition(gameDir) == GameEdition.Full ? 1 : 0;
            if (index == _cmbEdition.SelectedIndex) return;

            bool previous = _suppressSelectionEvents;
            _suppressSelectionEvents = true;
            try
            {
                _cmbEdition.SelectedIndex = index;
            }
            finally
            {
                _suppressSelectionEvents = previous;
            }
        }

        private static List<string> GetRegistrySteamRoots()
        {
            var roots = new List<string>(2);
            void TryRead(RegistryHive hive, string subKey, string valueName)
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
                    using var key = baseKey.OpenSubKey(subKey);
                    if (key?.GetValue(valueName) is string path && !string.IsNullOrWhiteSpace(path))
                    {
                        roots.Add(path.Replace('/', Path.DirectorySeparatorChar));
                    }
                }
                catch
                {
                    // Ignore registry permission or platform errors
                }
            }

            TryRead(RegistryHive.CurrentUser, @"Software\Valve\Steam", "SteamPath");
            TryRead(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath");
            TryRead(RegistryHive.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath");
            return roots;
        }

        private void RefreshDetectedComboItems()
        {
            if (_cmbDetected == null || _cmbDetected.IsDisposed) return;

            _suppressSelectionEvents = true;
            try
            {
                string currentPath = _txtGamePath.Text.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                int selectedIdx = -1;
                _cmbDetected.Items.Clear();
                for (int i = 0; i < _detectedInstalls.Count; i++)
                {
                    var inst = _detectedInstalls[i];
                    bool hasBep = File.Exists(Path.Combine(inst.GameDirectory, "BepInEx", "core", "BepInEx.dll"));
                    var refreshed = new DetectedGameInstall(
                        inst.GameDirectory,
                        inst.Edition,
                        hasBep,
                        ModInstallerEngine.ReadInstalledVersion(inst.GameDirectory));
                    _detectedInstalls[i] = refreshed;
                    _cmbDetected.Items.Add(_ui.FormatDetectedInstall(refreshed));

                    string instNorm = inst.GameDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (selectedIdx < 0 && !string.IsNullOrEmpty(currentPath) &&
                        string.Equals(instNorm, currentPath, StringComparison.OrdinalIgnoreCase))
                    {
                        selectedIdx = i;
                    }
                }

                _cmbDetected.SelectedIndex = selectedIdx;
            }
            finally
            {
                _suppressSelectionEvents = false;
            }
        }

        private void DetectInstallations(bool announce, bool logStatus)
        {
            _detectedInstalls.Clear();
            var discovered = SteamGameLocator.DiscoverInstallations(extraSteamRoots: GetRegistrySteamRoots());
            _detectedInstalls.AddRange(discovered);

            _suppressSelectionEvents = true;
            try
            {
                _cmbDetected.Items.Clear();
                foreach (var inst in _detectedInstalls)
                {
                    _cmbDetected.Items.Add(_ui.FormatDetectedInstall(inst));
                }

                if (_detectedInstalls.Count > 0)
                {
                    _cmbDetected.SelectedIndex = 0;
                    _txtGamePath.Text = _detectedInstalls[0].GameDirectory;
                    _cmbEdition.SelectedIndex = _detectedInstalls[0].Edition == GameEdition.Full ? 1 : 0;
                }
            }
            finally
            {
                _suppressSelectionEvents = false;
            }

            RefreshStatusLabelsAndButtons();
            if (_latestRelease != null)
            {
                RenderWhatsNewPanel();
            }

            if (logStatus || announce)
            {
                string msg = _detectedInstalls.Count > 0
                    ? _ui.T("installer.status.found_games", _detectedInstalls.Count)
                    : _ui.T("installer.status.no_games_found");
                if (_detectedInstalls.Count > 0 && SelectedEdition == GameEdition.Full)
                {
                    msg = _ui.JoinSentences(msg, _ui.FullEditionNotYetSupported);
                }
                SetStatus(msg, speak: announce, interrupt: false);
            }
        }

        private void BrowseForGameFolder()
        {
            using var dialog = new FolderBrowserDialog
            {
                Description = _ui.T("installer.label.game_folder"),
                UseDescriptionForTitle = true,
                SelectedPath = Directory.Exists(_txtGamePath.Text) ? _txtGamePath.Text : string.Empty
            };

            DialogResult result = FocusGuard.RunModalWithFocusRestore(
                this,
                () => dialog.ShowDialog(this),
                fallback: _btnBrowse,
                explicitReturnTarget: _btnBrowse);

            if (result == DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
            {
                _suppressSelectionEvents = true;
                try
                {
                    _txtGamePath.Text = dialog.SelectedPath;
                    SyncEditionToFolder(dialog.SelectedPath);

                    string norm = dialog.SelectedPath.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    int matchedIdx = -1;
                    for (int i = 0; i < _detectedInstalls.Count; i++)
                    {
                        string instNorm = _detectedInstalls[i].GameDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                        if (string.Equals(instNorm, norm, StringComparison.OrdinalIgnoreCase))
                        {
                            matchedIdx = i;
                            break;
                        }
                    }
                    _cmbDetected.SelectedIndex = matchedIdx;
                }
                finally
                {
                    _suppressSelectionEvents = false;
                }

                RefreshStatusLabelsAndButtons();
                RenderWhatsNewPanel();

                if (SteamGameLocator.IsValidGameDirectory(dialog.SelectedPath))
                {
                    string found = $"{_ui.EditionLabel(SteamGameLocator.DetectEdition(dialog.SelectedPath))}: {_lblInstalledVersion.Text}";
                    if (SelectedEdition == GameEdition.Full)
                    {
                        found = _ui.JoinSentences(found, _ui.FullEditionNotYetSupported);
                    }
                    SetStatus(found, speak: true, interrupt: false);
                }
                else
                {
                    SetStatus(_ui.T("installer.status.invalid_folder"), speak: true, interrupt: false);
                }
            }
        }

        private void RefreshStatusLabelsAndButtons()
        {
            string gameDir = _txtGamePath.Text.Trim();
            bool validDir = SteamGameLocator.IsValidGameDirectory(gameDir);
            bool hasBepInEx = validDir && File.Exists(Path.Combine(gameDir, "BepInEx", "core", "BepInEx.dll"));
            string? installedVersion = validDir ? ModInstallerEngine.ReadInstalledVersion(gameDir) : null;

            if (!validDir)
            {
                _lblInstalledVersion.Text = _ui.T("installer.status.invalid_folder");
                _lblBepInExStatus.Text = _ui.BepInExStatus(false);
            }
            else
            {
                _lblInstalledVersion.Text = installedVersion != null
                    ? _ui.T("installer.status.installed_version", installedVersion)
                    : _ui.T("installer.status.not_installed");
                _lblBepInExStatus.Text = _ui.BepInExStatus(hasBepInEx);
            }

            if (_latestRelease != null)
            {
                _lblLatestRelease.Text = _ui.LatestReleaseAvailable(_latestRelease.Version.ToString());
            }
            else if (_noPublishedRelease)
            {
                _lblLatestRelease.Text = _ui.LatestReleaseNone;
            }
            else
            {
                _lblLatestRelease.Text = _ui.LatestReleaseNotChecked;
            }

            if (!_isBusy)
            {
                // Stays on for the full game too, so that pressing it says why nothing can be installed there.
                _btnInstall.Enabled = validDir;
                _btnInstallZip.Enabled = validDir;
                _btnViewFullNotes.Enabled = _latestRelease != null;
                _btnUninstall.Enabled = validDir && (installedVersion != null || hasBepInEx ||
                    Directory.Exists(Path.Combine(gameDir, ModInstallerEngine.PluginRelativeFolder)));
                _btnLaunch.Enabled = validDir;
            }
        }

        private void RenderWhatsNewPanel(bool isLoading = false)
        {
            if (_txtWhatsNew == null || _txtWhatsNew.IsDisposed) return;

            if (isLoading)
            {
                MarkdownRichTextRenderer.RenderPlainMessage(_txtWhatsNew, _ui.T("installer.whats_new.loading"), Font);
                return;
            }

            if (_latestRelease != null)
            {
                bool hasInstalled = TryGetInstalledSemVer(out SemVer installedVer);
                string header;
                if (!hasInstalled)
                {
                    header = _ui.T("installer.whats_new.header_not_installed", _latestRelease.Version);
                }
                else if (_latestRelease.Version > installedVer)
                {
                    header = _ui.T("installer.whats_new.header_update", _latestRelease.Version, installedVer);
                }
                else
                {
                    header = _ui.T("installer.whats_new.header_current", _latestRelease.Version);
                }

                MarkdownRichTextRenderer.RenderSummary(
                    _txtWhatsNew,
                    header,
                    _latestRelease.Body,
                    _ui.T("installer.whats_new.empty", _latestRelease.Version),
                    Font,
                    maxLines: 18);
                return;
            }

            if (_noPublishedRelease)
            {
                MarkdownRichTextRenderer.RenderPlainMessage(_txtWhatsNew, _ui.LatestReleaseNone, Font);
                return;
            }

            if (_lastUpdateError != null)
            {
                MarkdownRichTextRenderer.RenderPlainMessage(_txtWhatsNew, _ui.T("installer.whats_new.failed", _lastUpdateError()), Font);
                return;
            }

            MarkdownRichTextRenderer.RenderPlainMessage(_txtWhatsNew, _ui.T("installer.whats_new.not_checked"), Font);
        }

        /// <summary>
        /// Returns the text for a failed check. The system's own words go to the Activity Log, because a wrong clock or a
        /// proxy also counts as a connection problem.
        /// </summary>
        private Func<string> DescribeCheckError(UpdateCheckResult result)
        {
            if (!result.ConnectionFailed) return () => FormatApiError(result.ErrorMessage);

            LogErrorDetails(result.ErrorDetails);
            return () => _ui.ConnectionFailed;
        }

        private void LogErrorDetails(string? details)
        {
            if (!string.IsNullOrWhiteSpace(details)) AppendLog(_ui.ErrorDetails(details!));
        }

        private string FormatApiError(string? rawError)
        {
            if (string.IsNullOrWhiteSpace(rawError))
            {
                return _ui.T("installer.status.unknown_error");
            }
            if (rawError!.IndexOf("rate limit", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return _ui.T("installer.status.rate_limited");
            }
            var http = System.Text.RegularExpressions.Regex.Match(rawError, @"^GitHub API returned HTTP (\d+)\.$");
            return http.Success ? _ui.GitHubHttpError(http.Groups[1].Value) : rawError;
        }

        private async Task CheckForUpdatesAsync(bool announceWhenUpToDate)
        {
            if (_isBusy) return;

            RenderWhatsNewPanel(isLoading: true);
            Control? returnTarget = BeginBusy(_ui.T("installer.status.checking_updates"));
            bool updateAvailable = false;
            string? finalStatus = null;
            bool speakFinal = false;

            try
            {
                bool hasInstalled = TryGetInstalledSemVer(out SemVer installedVer);
                using var apiCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
                apiCts.CancelAfter(TimeSpan.FromSeconds(20));

                var result = await _updateChecker.CheckForUpdateAsync(
                    installedVer,
                    SelectedEdition,
                    includePreReleases: false,
                    cancellationToken: apiCts.Token);

                if (IsDisposed) return;

                if (!result.Success)
                {
                    _lastUpdateError = DescribeCheckError(result);
                    _noPublishedRelease = false;
                    finalStatus = _ui.T("installer.status.update_check_failed", _lastUpdateError());
                    speakFinal = true;
                    return;
                }

                _lastUpdateError = null;
                _latestRelease = result.LatestRelease;
                if (_latestRelease == null)
                {
                    _noPublishedRelease = true;
                    finalStatus = _ui.LatestReleaseNone;
                    speakFinal = true;
                    return;
                }

                _noPublishedRelease = false;
                updateAvailable = result.UpdateAvailable;
                if (updateAvailable)
                {
                    finalStatus = hasInstalled
                        ? _ui.T("installer.status.update_available", _latestRelease.Version, installedVer)
                        : _ui.T("installer.whats_new.header_not_installed", _latestRelease.Version).TrimEnd(':');
                    speakFinal = true;
                }
                else
                {
                    finalStatus = _ui.T("installer.status.up_to_date", _latestRelease.Version);
                    speakFinal = announceWhenUpToDate;
                }
            }
            catch (OperationCanceledException) when (_lifetimeCts.IsCancellationRequested)
            {
                return;
            }
            catch (OperationCanceledException)
            {
                _lastUpdateError = () => _ui.Bi("Request timed out.", "หมดเวลาเชื่อมต่อ");
                finalStatus = _ui.T("installer.status.update_check_failed", _lastUpdateError());
                speakFinal = true;
            }
            finally
            {
                if (!IsDisposed)
                {
                    RenderWhatsNewPanel(isLoading: false);
                    // Focus rule: when a newer update is detected, place focus straight into What's New!
                    Control preferred = updateAvailable
                        ? (Control)_txtWhatsNew
                        : (returnTarget ?? _btnCheckUpdates);
                    EndBusy(preferred, finalStatus, speakFinal);
                }
            }
        }

        private async Task InstallOrUpdateFromGitHubAsync()
        {
            if (_isBusy) return;

            string gameDir = _txtGamePath.Text.Trim();
            if (!SteamGameLocator.IsValidGameDirectory(gameDir))
            {
                FocusGuard.RestoreFocusSafely(this, _btnBrowse, _txtLog);
                SetStatus(_ui.T("installer.status.invalid_folder"), speak: true, interrupt: false);
                return;
            }

            if (SelectedEdition == GameEdition.Full)
            {
                SetStatus(_ui.FullEditionNotYetSupported, speak: true, interrupt: false);
                return;
            }

            if (ModInstallerEngine.IsGameRunning(gameDir))
            {
                SetStatus(_ui.T("installer.status.game_running"), speak: true, interrupt: false);
                return;
            }

            if (!ConfirmFolderHoldsDemo(gameDir, _btnInstall))
            {
                SetStatus(_ui.InstallCanceled, speak: true, interrupt: false);
                return;
            }

            BeginBusy(_ui.T("installer.status.checking_updates"));
            string? tempZip = null;
            string? finalStatus = null;
            bool installSucceeded = false;
            CancellationTokenSource? downloadCts = null;

            try
            {
                if (_latestRelease == null)
                {
                    using var apiCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
                    apiCts.CancelAfter(TimeSpan.FromSeconds(20));

                    var check = await _updateChecker.CheckForUpdateAsync(GetInstalledSemVerOrZero(), SelectedEdition, cancellationToken: apiCts.Token);
                    if (IsDisposed) return;

                    if (!check.Success)
                    {
                        _lastUpdateError = DescribeCheckError(check);
                        finalStatus = _ui.T("installer.status.update_check_failed", _lastUpdateError());
                        return;
                    }
                    _lastUpdateError = null;
                    _latestRelease = check.LatestRelease;
                    _noPublishedRelease = _latestRelease == null;
                    RenderWhatsNewPanel();
                }

                var asset = _latestRelease?.FindAssetForEdition(SelectedEdition);
                if (_latestRelease == null || asset == null)
                {
                    finalStatus = _ui.NoMatchingAssetForEdition(_ui.EditionLabel(SelectedEdition));
                    return;
                }

                if (!Uri.TryCreate(asset.DownloadUrl, UriKind.Absolute, out Uri? downloadUri) ||
                    !string.Equals(downloadUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                {
                    finalStatus = _ui.T("installer.status.install_failed", _ui.T("installer.status.invalid_url_scheme"));
                    return;
                }

                string safeAssetName = Path.GetFileName(asset.Name);
                if (string.IsNullOrWhiteSpace(safeAssetName))
                {
                    safeAssetName = "package.zip";
                }

                tempZip = Path.Combine(Path.GetTempPath(), $"MDAccess_{Guid.NewGuid():N}_{safeAssetName}");
                SetStatus(_ui.DownloadingRelease(safeAssetName), speak: true, interrupt: false);
                _lastSpokenMilestone = 0;

                downloadCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
                _downloadCts = downloadCts;
                await DownloadFileWithProgressAsync(downloadUri.AbsoluteUri, tempZip, asset.SizeBytes, downloadCts.Token);
                if (IsDisposed) return;

                if (asset.SizeBytes > 0)
                {
                    long downloadedBytes = new FileInfo(tempZip).Length;
                    if (downloadedBytes != asset.SizeBytes)
                    {
                        finalStatus = _ui.T("installer.status.checksum_failed");
                        return;
                    }
                }

                bool verified = false;
                var checksumAsset = _latestRelease.FindChecksumsAsset();
                if (checksumAsset != null &&
                    Uri.TryCreate(checksumAsset.DownloadUrl, UriKind.Absolute, out Uri? sumUri) &&
                    string.Equals(sumUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                {
                    SetStatus(_ui.T("installer.status.checksum_verifying"), speak: false);
                    using var sumCts = CancellationTokenSource.CreateLinkedTokenSource(downloadCts.Token);
                    sumCts.CancelAfter(TimeSpan.FromSeconds(20));

                    using HttpResponseMessage sumResponse = await _downloadClient.GetAsync(sumUri.AbsoluteUri, sumCts.Token);
                    if (IsDisposed) return;
                    if (!sumResponse.IsSuccessStatusCode)
                    {
                        finalStatus = _ui.T("installer.status.checksum_failed");
                        return;
                    }

                    string sumText = await sumResponse.Content.ReadAsStringAsync();
                    if (IsDisposed) return;

                    string? expectedHash = ModInstallerEngine.ParseExpectedSha256(sumText, asset.Name);
                    if (!string.IsNullOrEmpty(expectedHash))
                    {
                        bool hashOk = await Task.Run(() => ModInstallerEngine.VerifyFileSha256(tempZip, expectedHash!));
                        if (IsDisposed) return;
                        if (!hashOk)
                        {
                            finalStatus = _ui.T("installer.status.checksum_failed");
                            return;
                        }
                        verified = true;
                    }
                }

                while (_cancelDownloadQuestion is { } openQuestion)
                {
                    await openQuestion.Task;
                }
                if (IsDisposed) return;

                // From here on files are written, so closing the window must wait again.
                downloadCts.Token.ThrowIfCancellationRequested();
                _downloadCts = null;

                if (!verified && !AskYesNo(_ui.ConfirmUnverifiedDownload(safeAssetName), _ui.UnverifiedDownloadTitle, _txtLog))
                {
                    finalStatus = _ui.InstallCanceled;
                    return;
                }

                // The game may have been started during the download.
                if (ModInstallerEngine.IsGameRunning(gameDir))
                {
                    finalStatus = _ui.T("installer.status.game_running");
                    return;
                }

                bool keepConfig = _chkKeepConfig.Checked;
                string versionStr = _latestRelease.Version.ToString();
                var edition = SelectedEdition;

                var progress = new Progress<InstallProgress>(p => ReportInstallProgress(50 + p.Percent / 2, p));
                var installResult = await Task.Run(() =>
                    ModInstallerEngine.InstallFromZip(tempZip, gameDir, versionStr, edition, keepConfig, progress));
                if (IsDisposed) return;

                if (installResult.Success)
                {
                    _progressBar.Value = 100;
                    installSucceeded = true;
                    finalStatus = _ui.T("installer.status.install_success", versionStr, installResult.FilesWritten);
                }
                else
                {
                    finalStatus = _ui.T("installer.status.install_failed", InstallError(installResult));
                }
            }
            catch (OperationCanceledException) when (_lifetimeCts.IsCancellationRequested)
            {
                return;
            }
            catch (OperationCanceledException) when (_closeAfterDownloadCancel)
            {
                return;
            }
            catch (OperationCanceledException)
            {
                finalStatus = _ui.T("installer.status.install_failed", _ui.Bi("Request timed out.", "หมดเวลาเชื่อมต่อ"));
            }
            catch (TimeoutException)
            {
                finalStatus = _ui.T("installer.status.install_failed", _ui.DownloadStalled);
            }
            catch (Exception ex)
            {
                bool connectionFailed = ConnectionProblem.Is(ex);
                if (connectionFailed && !IsDisposed) LogErrorDetails(ConnectionProblem.Describe(ex));
                finalStatus = _ui.T("installer.status.install_failed", connectionFailed ? _ui.ConnectionFailed : ex.Message);
            }
            finally
            {
                _downloadCts = null;
                downloadCts?.Dispose();
                TryDeleteTempFile(tempZip);
                if (!IsDisposed)
                {
                    RefreshDetectedComboItems();
                    RenderWhatsNewPanel();
                    EndBusy(installSucceeded ? _btnLaunch : _btnInstall, finalStatus, speakFinalStatus: finalStatus != null);
                    if (_closeAfterDownloadCancel)
                    {
                        Close();
                    }
                }
            }
        }

        /// <summary>
        /// The published mod is made for the Demo only. Asks before it goes into a folder that holds the full game
        /// or that cannot be told apart.
        /// </summary>
        private bool ConfirmFolderHoldsDemo(string gameDir, Control returnTarget)
        {
            GameEdition detected = SteamGameLocator.DetectEdition(gameDir);
            if (detected == GameEdition.Demo) return true;

            return AskYesNo(
                detected == GameEdition.Full ? _ui.ConfirmFullEdition : _ui.ConfirmUnclearEdition,
                _ui.EditionCheckTitle,
                returnTarget);
        }

        private string InstallError(InstallOperationResult result) =>
            result.NotAModPackage ? _ui.NotAModPackage : result.ErrorMessage ?? _ui.T("installer.status.unknown_error");

        private bool AskYesNo(string message, string title, Control returnTarget)
        {
            DialogResult answer = FocusGuard.RunModalWithFocusRestore(
                this,
                () => MessageBox.Show(
                    this,
                    message,
                    title,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2),
                fallback: returnTarget,
                explicitReturnTarget: returnTarget);
            return answer == DialogResult.Yes;
        }

        private async Task InstallFromLocalZipAsync()
        {
            if (_isBusy) return;

            string gameDir = _txtGamePath.Text.Trim();
            if (!SteamGameLocator.IsValidGameDirectory(gameDir))
            {
                FocusGuard.RestoreFocusSafely(this, _btnBrowse, _txtLog);
                SetStatus(_ui.T("installer.status.invalid_folder"), speak: true, interrupt: false);
                return;
            }

            if (ModInstallerEngine.IsGameRunning(gameDir))
            {
                SetStatus(_ui.T("installer.status.game_running"), speak: true, interrupt: false);
                return;
            }

            using var openDlg = new OpenFileDialog
            {
                Title = _ui.Bi("Install from Local Zip", "ติดตั้งจากไฟล์ซิปในเครื่อง"),
                Filter = _ui.T("installer.dialog.zip_filter"),
                CheckFileExists = true
            };

            DialogResult pick = FocusGuard.RunModalWithFocusRestore(
                this,
                () => openDlg.ShowDialog(this),
                fallback: _btnInstallZip,
                explicitReturnTarget: _btnInstallZip);

            if (pick != DialogResult.OK || string.IsNullOrWhiteSpace(openDlg.FileName))
            {
                return;
            }

            if (ModInstallerEngine.IsGameRunning(gameDir))
            {
                SetStatus(_ui.T("installer.status.game_running"), speak: true, interrupt: false);
                return;
            }

            string zipPath = openDlg.FileName;
            bool isFullEditionZip = Path.GetFileName(zipPath).StartsWith(EditionMetadata.Full.ReleaseAssetPrefix, StringComparison.OrdinalIgnoreCase);
            if (!isFullEditionZip && !ConfirmFolderHoldsDemo(gameDir, _btnInstallZip))
            {
                SetStatus(_ui.InstallCanceled, speak: true, interrupt: false);
                return;
            }

            string version = InferVersionFromZipName(Path.GetFileNameWithoutExtension(zipPath));
            bool keepConfig = _chkKeepConfig.Checked;
            var edition = SelectedEdition;

            BeginBusy(_ui.T("installer.stage.reading_archive"));
            string? finalStatus = null;
            bool installSucceeded = false;
            try
            {
                var progress = new Progress<InstallProgress>(p => ReportInstallProgress(p.Percent, p));
                var result = await Task.Run(() =>
                    ModInstallerEngine.InstallFromZip(zipPath, gameDir, version, edition, keepConfig, progress));
                if (IsDisposed) return;

                if (result.Success)
                {
                    _progressBar.Value = 100;
                    installSucceeded = true;
                    finalStatus = _ui.T("installer.status.install_success", version, result.FilesWritten);
                }
                else
                {
                    finalStatus = _ui.T("installer.status.install_failed", InstallError(result));
                }
            }
            catch (Exception ex)
            {
                finalStatus = _ui.T("installer.status.install_failed", ex.Message);
            }
            finally
            {
                if (!IsDisposed)
                {
                    RefreshDetectedComboItems();
                    RenderWhatsNewPanel();
                    EndBusy(installSucceeded ? _btnLaunch : _btnInstallZip, finalStatus, speakFinalStatus: finalStatus != null);
                }
            }
        }

        private async Task UninstallModAsync()
        {
            if (_isBusy) return;

            string gameDir = _txtGamePath.Text.Trim();
            if (!SteamGameLocator.IsValidGameDirectory(gameDir))
            {
                FocusGuard.RestoreFocusSafely(this, _btnBrowse, _txtLog);
                SetStatus(_ui.T("installer.status.invalid_folder"), speak: true, interrupt: false);
                return;
            }

            if (ModInstallerEngine.IsGameRunning(gameDir))
            {
                SetStatus(_ui.T("installer.status.game_running"), speak: true, interrupt: false);
                return;
            }

            bool removeBepInEx = _chkRemoveBepInEx.Checked;
            bool keepConfig = _chkKeepConfig.Checked;

            IReadOnlyList<string> otherMods = Array.Empty<string>();
            if (removeBepInEx)
            {
                try
                {
                    otherMods = ModInstallerEngine.FindOtherMods(gameDir);
                }
                catch (Exception ex)
                {
                    SetStatus(_ui.T("installer.status.uninstall_failed", ex.Message), speak: true, interrupt: false);
                    return;
                }
            }

            DialogResult confirm = FocusGuard.RunModalWithFocusRestore(
                this,
                () => MessageBox.Show(
                    this,
                    _ui.ConfirmUninstallMessage(gameDir, removeBepInEx, keepConfig, otherMods),
                    _ui.ConfirmUninstallTitle,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2),
                fallback: _btnUninstall,
                explicitReturnTarget: _btnUninstall);

            if (confirm != DialogResult.Yes)
            {
                return;
            }

            if (ModInstallerEngine.IsGameRunning(gameDir))
            {
                SetStatus(_ui.T("installer.status.game_running"), speak: true, interrupt: false);
                return;
            }

            BeginBusy(_ui.T("installer.stage.uninstalling"));
            string? finalStatus = null;
            try
            {
                var progress = new Progress<InstallProgress>(p => ReportInstallProgress(p.Percent, p));
                var result = await Task.Run(() =>
                    ModInstallerEngine.Uninstall(gameDir, removeBepInEx, removeUserConfig: !keepConfig, progress));
                if (IsDisposed) return;

                if (result.Success)
                {
                    _progressBar.Value = 100;
                    finalStatus = _ui.T("installer.status.uninstall_success", result.FilesRemoved);
                    if (result.LoaderKeptForMods.Count > 0)
                    {
                        finalStatus = _ui.JoinSentences(finalStatus, _ui.LoaderKeptForMods(result.LoaderKeptForMods));
                    }
                }
                else
                {
                    finalStatus = _ui.T("installer.status.uninstall_failed", result.ErrorMessage ?? _ui.T("installer.status.unknown_error"));
                }
            }
            catch (Exception ex)
            {
                finalStatus = _ui.T("installer.status.uninstall_failed", ex.Message);
            }
            finally
            {
                if (!IsDisposed)
                {
                    RefreshDetectedComboItems();
                    RenderWhatsNewPanel();
                    EndBusy(_btnInstall, finalStatus, speakFinalStatus: finalStatus != null);
                }
            }
        }

        private void LaunchGame()
        {
            string gameDir = _txtGamePath.Text.Trim();
            string exePath = Path.Combine(gameDir, EditionMetadata.Demo.ExecutableName);
            if (!File.Exists(exePath))
            {
                SetStatus(_ui.T("installer.status.invalid_folder"), speak: true, interrupt: false);
                return;
            }

            try
            {
                using var proc = Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    WorkingDirectory = gameDir,
                    UseShellExecute = true
                });
                SetStatus(_ui.LaunchingGame, speak: true, interrupt: false);
            }
            catch (Exception ex)
            {
                SetStatus(_ui.LaunchFailed(ex.Message), speak: true, interrupt: false);
            }
        }

        private void ShowHelpDialog()
        {
            using var dlg = new HelpDialog(_ui, _speech);
            FocusGuard.RunModalWithFocusRestore(this, () => dlg.ShowDialog(this), fallback: _btnHelp);
        }

        private void ShowReleaseNotesDialog(Control? explicitReturnTarget = null)
        {
            if (_latestRelease == null) return;
            using var dlg = new ReleaseNotesDialog(_ui, _latestRelease, _speech);
            FocusGuard.RunModalWithFocusRestore(
                this,
                () => dlg.ShowDialog(this),
                fallback: explicitReturnTarget ?? _btnViewFullNotes,
                explicitReturnTarget: explicitReturnTarget);
        }

        private async Task DownloadFileWithProgressAsync(string url, string destinationPath, long expectedBytes, CancellationToken ct = default)
        {
            using HttpResponseMessage response = await IdleTimeout.RunAsync(
                token => _downloadClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token), DownloadIdleLimit, ct);
            response.EnsureSuccessStatusCode();

            long totalBytes = response.Content.Headers.ContentLength ?? expectedBytes;
            using Stream source = await response.Content.ReadAsStreamAsync();
            using FileStream dest = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

            byte[] buffer = new byte[81920];
            long readTotal = 0;
            int lastDlPercent = -1;
            int read;
            while ((read = await IdleTimeout.RunAsync(
                token => source.ReadAsync(buffer, 0, buffer.Length, token), DownloadIdleLimit, ct)) > 0)
            {
                await dest.WriteAsync(buffer, 0, read, ct);
                readTotal += read;

                if (totalBytes > 0 && !IsDisposed)
                {
                    int dlPercent = (int)Math.Min(100, (readTotal * 100L) / totalBytes);
                    if (dlPercent != lastDlPercent)
                    {
                        lastDlPercent = dlPercent;
                        _progressBar.Value = dlPercent / 2;
                        _lblStatusLine.Text = _ui.DownloadingProgress(dlPercent);
                    }

                    if (dlPercent >= 50 && _lastSpokenMilestone < 50)
                    {
                        _lastSpokenMilestone = 50;
                        _speech.Output(_ui.NormalizeForSpeech(_ui.DownloadingProgress(50)), interrupt: false);
                    }
                }
            }
        }

        private void ReportInstallProgress(int barPercent, InstallProgress p)
        {
            if (IsDisposed || !_isBusy) return;
            _progressBar.Value = Math.Max(0, Math.Min(100, barPercent));
            string stageText = string.IsNullOrEmpty(p.StageKey) ? p.Detail : _ui.T(p.StageKey);
            _lblStatusLine.Text = string.IsNullOrEmpty(p.Detail) ? stageText : $"{stageText} ({p.Detail})";
        }

        private Control? BeginBusy(string message)
        {
            try { _startupCheckCts?.Cancel(); } catch { }
            _isBusy = true;
            _progressBar.Value = 0;
            // Move focus to the navigable Activity Log FIRST before speaking/disabling so EVENT_OBJECT_FOCUS
            // never cuts off the status announcement (zero stranded focus & zero speech cutoff).
            Control? previous = FocusGuard.MoveFocusBeforeDisable(this, _txtLog, _interactiveControls);
            SetStatus(message, speak: true, interrupt: false);
            return previous;
        }

        private void EndBusy(Control? preferredFocus, string? finalStatusMessage = null, bool speakFinalStatus = false)
        {
            _isBusy = false;
            foreach (Control ctrl in _interactiveControls)
            {
                if (!ctrl.IsDisposed)
                {
                    ctrl.Enabled = true;
                }
            }

            RefreshStatusLabelsAndButtons();
            // Move focus FIRST, then speak non-disruptively so focus transitions never cut off status speech.
            FocusGuard.RestoreFocusSafely(this, preferredFocus, _txtLog);

            if (!string.IsNullOrWhiteSpace(finalStatusMessage))
            {
                SetStatus(finalStatusMessage!, speak: speakFinalStatus, interrupt: false);
            }
        }

        private void SyncSpeechLanguage()
        {
            if (_speech is PrismSpeechService prism)
            {
                prism.LanguageCode = _ui.Manager.CurrentLanguage;
            }
        }

        private void SetStatus(string message, bool speak, bool interrupt = false)
        {
            string normalized = _ui.NormalizeForSpeech(message);
            _lblStatusLine.Text = normalized;
            AppendLog(normalized);
            if (speak)
            {
                _speech.Output(normalized, interrupt: interrupt);
            }
        }

        private void AppendLog(string line)
        {
            if (string.IsNullOrWhiteSpace(line) || _txtLog.IsDisposed) return;
            string stamped = $"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}";
            _txtLog.AppendText(stamped);
        }

        private bool TryGetInstalledSemVer(out SemVer version)
        {
            string gameDir = _txtGamePath.Text.Trim();
            string? installed = SteamGameLocator.IsValidGameDirectory(gameDir)
                ? ModInstallerEngine.ReadInstalledVersion(gameDir)
                : null;
            if (installed != null && SemVer.TryParse(installed, out SemVer parsed))
            {
                version = parsed;
                return true;
            }
            version = new SemVer(0, 0, 0);
            return false;
        }

        private SemVer GetInstalledSemVerOrZero()
        {
            return TryGetInstalledSemVer(out SemVer parsed) ? parsed : new SemVer(0, 0, 0);
        }

        private static string InferVersionFromZipName(string fileNameWithoutExt)
        {
            int idx = fileNameWithoutExt.IndexOf("-v", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                string tail = fileNameWithoutExt.Substring(idx + 2);
                string[] platformSuffixes = { "-win-x64", "-win-x86", "-linux-x64", "-osx-x64", "-osx-arm64" };
                for (int i = 0; i < platformSuffixes.Length; i++)
                {
                    if (tail.EndsWith(platformSuffixes[i], StringComparison.OrdinalIgnoreCase))
                    {
                        tail = tail.Substring(0, tail.Length - platformSuffixes[i].Length);
                        break;
                    }
                }
                if (SemVer.TryParse(tail, out SemVer parsedFull))
                {
                    return parsedFull.ToString();
                }

                int dash = tail.IndexOf('-');
                string candidate = dash > 0 ? tail.Substring(0, dash) : tail;
                if (SemVer.TryParse(candidate, out SemVer parsed))
                {
                    return parsed.ToString();
                }
            }
            return ModInfo.Version;
        }

        private static void TryDeleteTempFile(string? path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
                // Ignore temp cleanup failures
            }
        }
    }
}
