using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MilkiDeliveryAccess.Core;
using MilkiDeliveryAccess.Core.Edition;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Core.Updating;

namespace MilkiDeliveryAccess.Installer
{
    public sealed class MainForm : Form
    {
        private readonly InstallerUiText _ui;
        private readonly ISpeechBackend _speech;
        private readonly GitHubUpdateChecker _updateChecker;
        private readonly HttpClient _downloadClient;

        private readonly List<DetectedGameInstall> _detectedInstalls = new List<DetectedGameInstall>();
        private GitHubReleaseInfo? _latestRelease;
        private bool _isBusy;
        private bool _suppressSelectionEvents;
        private int _lastSpokenMilestone = -1;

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
        private readonly TextBox _txtFolder;
        private readonly Button _btnBrowse;

        // Status group
        private readonly GroupBox _grpStatus;
        private readonly Label _lblInstalledVersion;
        private readonly Label _lblBepInExStatus;
        private readonly Label _lblLatestRelease;

        // Options group
        private readonly GroupBox _grpOptions;
        private readonly CheckBox _chkKeepConfig;
        private readonly CheckBox _chkRemoveBepInEx;

        // Action bar
        private readonly GroupBox _grpActions;
        private readonly Button _btnCheckUpdates;
        private readonly Button _btnInstall;
        private readonly Button _btnInstallZip;
        private readonly Button _btnReleaseNotes;
        private readonly Button _btnUninstall;
        private readonly Button _btnLaunch;

        // Progress & Log
        private readonly ProgressBar _progressBar;
        private readonly Label _lblStatusLine;
        private readonly GroupBox _grpLog;
        private readonly TextBox _txtLog;

        private readonly Control[] _interactiveControls;

        public MainForm(LocalizationManager localization, ISpeechBackend speech)
        {
            _ui = new InstallerUiText(localization ?? throw new ArgumentNullException(nameof(localization)));
            _speech = speech ?? throw new ArgumentNullException(nameof(speech));
            SyncSpeechLanguage();
            _ui.Manager.LanguageChanged += _ => SyncSpeechLanguage();

            _downloadClient = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            _downloadClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", GitHubUpdateChecker.UserAgent);
            _updateChecker = new GitHubUpdateChecker(ModInfo.GitHubOwner, ModInfo.GitHubRepo, _downloadClient);

            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(760, 640);
            MinimumSize = new Size(640, 560);
            Font = new Font("Segoe UI", 10F, FontStyle.Regular);
            KeyPreview = true;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12),
                ColumnCount = 1,
                RowCount = 6
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Top bar
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Game selection
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Status
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Options
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Actions
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F)); // Progress + Log

            // --- Row 0: Top Bar ---
            var topBar = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 4,
                RowCount = 1,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 8)
            };
            topBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _lblTitle = new Label
            {
                AutoSize = true,
                Font = new Font("Segoe UI", 13F, FontStyle.Bold),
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
            _btnHelp.Click += (_, _) => ShowHelpDialog();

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
                Margin = new Padding(0, 0, 0, 8)
            };
            gamePanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            gamePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            gamePanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _lblEdition = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 4), TabIndex = 3 };
            _cmbEdition = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Margin = new Padding(0, 2, 8, 4), TabIndex = 4 };
            _cmbEdition.SelectedIndexChanged += OnEditionChanged;

            _lblDetected = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 4), TabIndex = 5 };
            _cmbDetected = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Margin = new Padding(0, 2, 8, 4), TabIndex = 6 };
            _cmbDetected.SelectedIndexChanged += OnDetectedInstallChanged;

            _btnDetect = new Button { AutoSize = true, MinimumSize = new Size(140, 32), Anchor = AnchorStyles.Right, Margin = new Padding(0, 0, 0, 4), TabIndex = 7 };
            _btnDetect.Click += (_, _) => DetectInstallations(announce: true);

            _lblFolder = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 0), TabIndex = 8 };
            _txtFolder = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 8, 0), TabIndex = 9 };
            _txtFolder.TextChanged += OnFolderTextChanged;

            _btnBrowse = new Button { AutoSize = true, MinimumSize = new Size(140, 32), Anchor = AnchorStyles.Right, Margin = new Padding(0), TabIndex = 10 };
            _btnBrowse.Click += (_, _) => BrowseForGameFolder();

            gamePanel.Controls.Add(_lblEdition, 0, 0);
            gamePanel.Controls.Add(_cmbEdition, 1, 0);
            gamePanel.SetColumnSpan(_cmbEdition, 2);

            gamePanel.Controls.Add(_lblDetected, 0, 1);
            gamePanel.Controls.Add(_cmbDetected, 1, 1);
            gamePanel.Controls.Add(_btnDetect, 2, 1);

            gamePanel.Controls.Add(_lblFolder, 0, 2);
            gamePanel.Controls.Add(_txtFolder, 1, 2);
            gamePanel.Controls.Add(_btnBrowse, 2, 2);

            root.Controls.Add(gamePanel, 0, 1);

            // --- Row 2: Status Group ---
            _grpStatus = new GroupBox
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                Padding = new Padding(10, 6, 10, 8),
                Margin = new Padding(0, 0, 0, 8),
                TabStop = false
            };
            var statusStack = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                AutoSize = true
            };
            _lblInstalledVersion = new Label { AutoSize = true, Margin = new Padding(0, 2, 0, 2), AccessibleRole = AccessibleRole.StaticText };
            _lblBepInExStatus = new Label { AutoSize = true, Margin = new Padding(0, 2, 0, 2), AccessibleRole = AccessibleRole.StaticText };
            _lblLatestRelease = new Label { AutoSize = true, Margin = new Padding(0, 2, 0, 2), AccessibleRole = AccessibleRole.StaticText };
            statusStack.Controls.Add(_lblInstalledVersion, 0, 0);
            statusStack.Controls.Add(_lblBepInExStatus, 0, 1);
            statusStack.Controls.Add(_lblLatestRelease, 0, 2);
            _grpStatus.Controls.Add(statusStack);
            root.Controls.Add(_grpStatus, 0, 2);

            // --- Row 3: Options Group ---
            _grpOptions = new GroupBox
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                Padding = new Padding(10, 6, 10, 8),
                Margin = new Padding(0, 0, 0, 8),
                TabIndex = 11
            };
            var optPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                AutoSize = true
            };
            _chkKeepConfig = new CheckBox { AutoSize = true, Checked = true, Margin = new Padding(0, 2, 20, 2), TabIndex = 12 };
            _chkRemoveBepInEx = new CheckBox { AutoSize = true, Checked = false, Margin = new Padding(0, 2, 8, 2), TabIndex = 13 };
            optPanel.Controls.Add(_chkKeepConfig);
            optPanel.Controls.Add(_chkRemoveBepInEx);
            _grpOptions.Controls.Add(optPanel);
            root.Controls.Add(_grpOptions, 0, 3);

            // --- Row 4: Action Buttons ---
            _grpActions = new GroupBox
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                Padding = new Padding(10, 6, 10, 8),
                Margin = new Padding(0, 0, 0, 8),
                TabIndex = 14
            };
            var actionFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                AutoSize = true
            };

            _btnCheckUpdates = CreateActionButton(15);
            _btnCheckUpdates.Click += async (_, _) => await CheckForUpdatesAsync(announceWhenUpToDate: true);

            _btnInstall = CreateActionButton(16);
            _btnInstall.Click += async (_, _) => await InstallOrUpdateFromGitHubAsync();

            _btnInstallZip = CreateActionButton(17);
            _btnInstallZip.Click += async (_, _) => await InstallFromLocalZipAsync();

            _btnReleaseNotes = CreateActionButton(18);
            _btnReleaseNotes.Enabled = false;
            _btnReleaseNotes.Click += (_, _) => ShowReleaseNotesDialog();

            _btnUninstall = CreateActionButton(19);
            _btnUninstall.Click += async (_, _) => await UninstallModAsync();

            _btnLaunch = CreateActionButton(20);
            _btnLaunch.Click += (_, _) => LaunchGame();

            actionFlow.Controls.AddRange(new Control[]
            {
                _btnCheckUpdates, _btnInstall, _btnInstallZip, _btnReleaseNotes, _btnUninstall, _btnLaunch
            });
            _grpActions.Controls.Add(actionFlow);
            root.Controls.Add(_grpActions, 0, 4);

            // --- Row 5: Progress Bar + Live Status + Navigable Log ---
            var bottomPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3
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
                AccessibleRole = AccessibleRole.ProgressBar
            };

            _lblStatusLine = new Label
            {
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 6),
                AccessibleRole = AccessibleRole.StaticText
            };

            _grpLog = new GroupBox
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(8, 4, 8, 8),
                TabIndex = 21
            };
            _txtLog = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill,
                TabStop = true,
                TabIndex = 22,
                BackColor = SystemColors.Window
            };
            _grpLog.Controls.Add(_txtLog);

            bottomPanel.Controls.Add(_progressBar, 0, 0);
            bottomPanel.Controls.Add(_lblStatusLine, 0, 1);
            bottomPanel.Controls.Add(_grpLog, 0, 2);
            root.Controls.Add(bottomPanel, 0, 5);

            Controls.Add(root);

            _interactiveControls = new Control[]
            {
                _cmbLanguage, _btnHelp, _cmbEdition, _cmbDetected, _btnDetect,
                _txtFolder, _btnBrowse, _chkKeepConfig, _chkRemoveBepInEx,
                _btnCheckUpdates, _btnInstall, _btnInstallZip, _btnReleaseNotes,
                _btnUninstall, _btnLaunch
            };

            PopulateLanguageCombo();
            PopulateEditionCombo();
            ApplyLocalizedText();

            KeyDown += OnMainFormKeyDown;
            Shown += OnMainFormShown;
            FormClosed += (_, _) => _downloadClient.Dispose();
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

            _lblFolder.Text = _ui.GameFolderLabel;
            _txtFolder.AccessibleName = _ui.T("installer.label.game_folder").TrimEnd(':');
            _btnBrowse.Text = _ui.BtnBrowse;

            _grpStatus.Text = _ui.StatusGroupTitle;
            _grpOptions.Text = _ui.OptionsGroupTitle;
            _chkKeepConfig.Text = _ui.ChkKeepConfig;
            _chkRemoveBepInEx.Text = _ui.ChkRemoveBepInEx;

            _grpActions.Text = _ui.ActionsGroupTitle;
            _btnCheckUpdates.Text = _ui.BtnCheckUpdates;
            _btnInstall.Text = _ui.BtnInstall;
            _btnInstallZip.Text = _ui.BtnInstallZip;
            _btnReleaseNotes.Text = _ui.BtnReleaseNotes;
            _btnUninstall.Text = _ui.BtnUninstall;
            _btnLaunch.Text = _ui.BtnLaunch;

            _grpLog.Text = _ui.LogGroupTitle;
            _txtLog.AccessibleName = _ui.LogGroupTitle;
            _progressBar.AccessibleName = _ui.Bi("Operation Progress", "ความคืบหน้าการทำงาน");

            RefreshStatusLabelsAndButtons();
        }

        private void OnMainFormShown(object? sender, EventArgs e)
        {
            SyncSpeechLanguage();
            // Re-probe Prism once the top-level window is visible so Windows Narrator (UIA) attaches cleanly
            // without interrupting an already-active dedicated screen reader backend.
            _speech.RefreshBackend(onlyIfUnavailableOrFallback: true);

            DetectInstallations(announce: false);

            Control initialFocus = SteamGameLocator.IsValidGameDirectory(_txtFolder.Text)
                ? (Control)_btnInstall
                : _btnBrowse;
            FocusGuard.RestoreFocusSafely(this, initialFocus, _txtLog);

            string greeting = _detectedInstalls.Count > 0
                ? _ui.JoinSentences(_ui.WindowTitle, _ui.T("installer.status.found_games", _detectedInstalls.Count), _lblInstalledVersion.Text)
                : _ui.JoinSentences(_ui.WindowTitle, _ui.T("installer.status.no_games_found"));

            SetStatus(greeting, speak: true);
        }

        private void OnMainFormKeyDown(object? sender, KeyEventArgs e)
        {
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
            if (_cmbLanguage.SelectedItem is LanguageInfo lang)
            {
                Control? activeBefore = FocusGuard.GetDeepestActiveControl(this);
                _ui.Manager.SetLanguage(lang.Code);
                SyncSpeechLanguage();
                ApplyLocalizedText();
                SetStatus(_ui.T("lang.switched", lang.NativeName), speak: true);
                FocusGuard.RestoreFocusSafely(this, activeBefore, _cmbLanguage);
            }
        }

        private void OnEditionChanged(object? sender, EventArgs e)
        {
            if (_suppressSelectionEvents) return;
            if (SelectedEdition == GameEdition.Full)
            {
                SetStatus(_ui.FullEditionNotYetSupported, speak: true);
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
            int idx = _cmbDetected.SelectedIndex;
            if (idx >= 0 && idx < _detectedInstalls.Count)
            {
                var install = _detectedInstalls[idx];
                _suppressSelectionEvents = true;
                try
                {
                    _txtFolder.Text = install.GameDirectory;
                    _cmbEdition.SelectedIndex = install.Edition == GameEdition.Full ? 1 : 0;
                }
                finally
                {
                    _suppressSelectionEvents = false;
                }
                RefreshStatusLabelsAndButtons();
            }
        }

        private void OnFolderTextChanged(object? sender, EventArgs e)
        {
            if (_suppressSelectionEvents) return;
            RefreshStatusLabelsAndButtons();
        }

        private void DetectInstallations(bool announce)
        {
            _detectedInstalls.Clear();
            var discovered = SteamGameLocator.DiscoverInstallations();
            _detectedInstalls.AddRange(discovered);

            _suppressSelectionEvents = true;
            try
            {
                _cmbDetected.Items.Clear();
                foreach (var inst in _detectedInstalls)
                {
                    _cmbDetected.Items.Add(inst.ToString());
                }

                if (_detectedInstalls.Count > 0)
                {
                    _cmbDetected.SelectedIndex = 0;
                    _txtFolder.Text = _detectedInstalls[0].GameDirectory;
                    _cmbEdition.SelectedIndex = _detectedInstalls[0].Edition == GameEdition.Full ? 1 : 0;
                }
            }
            finally
            {
                _suppressSelectionEvents = false;
            }

            RefreshStatusLabelsAndButtons();

            string msg = _detectedInstalls.Count > 0
                ? _ui.T("installer.status.found_games", _detectedInstalls.Count)
                : _ui.T("installer.status.no_games_found");
            SetStatus(msg, speak: announce);
        }

        private void BrowseForGameFolder()
        {
            using var dialog = new FolderBrowserDialog
            {
                Description = _ui.T("installer.label.game_folder"),
                UseDescriptionForTitle = true,
                SelectedPath = Directory.Exists(_txtFolder.Text) ? _txtFolder.Text : string.Empty
            };

            DialogResult result = FocusGuard.RunModalWithFocusRestore(
                this,
                () => dialog.ShowDialog(this),
                fallback: _btnBrowse,
                explicitReturnTarget: _btnBrowse);

            if (result == DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
            {
                _txtFolder.Text = dialog.SelectedPath;
                var detectedEdition = SteamGameLocator.DetectEdition(dialog.SelectedPath);
                if (detectedEdition == GameEdition.Demo || detectedEdition == GameEdition.Full)
                {
                    _suppressSelectionEvents = true;
                    _cmbEdition.SelectedIndex = detectedEdition == GameEdition.Full ? 1 : 0;
                    _suppressSelectionEvents = false;
                }

                RefreshStatusLabelsAndButtons();

                if (SteamGameLocator.IsValidGameDirectory(dialog.SelectedPath))
                {
                    SetStatus(_ui.NormalizeForSpeech($"{_ui.EditionLabel(SelectedEdition)}: {_lblInstalledVersion.Text}"), speak: true);
                }
                else
                {
                    SetStatus(_ui.T("installer.status.invalid_folder"), speak: true);
                }
            }
        }

        private void RefreshStatusLabelsAndButtons()
        {
            string gameDir = _txtFolder.Text.Trim();
            bool validDir = SteamGameLocator.IsValidGameDirectory(gameDir);
            bool hasBepInEx = validDir && File.Exists(Path.Combine(gameDir, "BepInEx", "core", "BepInEx.dll"));
            InstallManifest? manifest = validDir ? ModInstallerEngine.ReadInstallManifest(gameDir) : null;

            if (!validDir)
            {
                _lblInstalledVersion.Text = _ui.T("installer.status.invalid_folder");
                _lblBepInExStatus.Text = _ui.BepInExStatus(false);
            }
            else
            {
                _lblInstalledVersion.Text = manifest != null && !string.IsNullOrWhiteSpace(manifest.Version)
                    ? _ui.T("installer.status.installed_version", manifest.Version)
                    : _ui.T("installer.status.not_installed");
                _lblBepInExStatus.Text = _ui.BepInExStatus(hasBepInEx);
            }

            _lblLatestRelease.Text = _latestRelease != null
                ? _ui.LatestReleaseAvailable(_latestRelease.Version.ToString())
                : _ui.LatestReleaseNotChecked;

            if (!_isBusy)
            {
                bool editionSupported = SelectedEdition == GameEdition.Demo;
                _btnInstall.Enabled = validDir && editionSupported;
                _btnInstallZip.Enabled = validDir;
                _btnReleaseNotes.Enabled = _latestRelease != null;
                _btnUninstall.Enabled = validDir && (manifest != null || hasBepInEx ||
                    Directory.Exists(Path.Combine(gameDir, ModInstallerEngine.PluginRelativeFolder)));
                _btnLaunch.Enabled = validDir;
            }
        }

        private async Task CheckForUpdatesAsync(bool announceWhenUpToDate)
        {
            if (_isBusy) return;

            Control? returnTarget = BeginBusy(_ui.T("installer.status.checking_updates"));
            try
            {
                SemVer installedVer = GetInstalledSemVerOrZero();
                var result = await _updateChecker.CheckForUpdateAsync(installedVer, SelectedEdition, includePreReleases: false);

                if (!result.Success)
                {
                    SetStatus(_ui.T("installer.status.update_check_failed", result.ErrorMessage ?? "Unknown error"), speak: true);
                    return;
                }

                _latestRelease = result.LatestRelease;
                if (_latestRelease == null)
                {
                    _lblLatestRelease.Text = _ui.LatestReleaseNone;
                    SetStatus(_ui.LatestReleaseNone, speak: true);
                    return;
                }

                if (result.UpdateAvailable)
                {
                    string msg = _ui.T("installer.status.update_available", _latestRelease.Version, installedVer);
                    SetStatus(msg, speak: true);
                }
                else
                {
                    string msg = _ui.T("installer.status.up_to_date", _latestRelease.Version);
                    SetStatus(msg, speak: announceWhenUpToDate);
                }
            }
            finally
            {
                Control preferred = _latestRelease != null && _btnInstall.Enabled ? _btnInstall : (returnTarget ?? _btnCheckUpdates);
                EndBusy(preferred);
            }
        }

        private async Task InstallOrUpdateFromGitHubAsync()
        {
            if (_isBusy) return;

            string gameDir = _txtFolder.Text.Trim();
            if (!SteamGameLocator.IsValidGameDirectory(gameDir))
            {
                SetStatus(_ui.T("installer.status.invalid_folder"), speak: true);
                FocusGuard.RestoreFocusSafely(this, _btnBrowse, _txtLog);
                return;
            }

            if (SelectedEdition == GameEdition.Full)
            {
                SetStatus(_ui.FullEditionNotYetSupported, speak: true);
                return;
            }

            BeginBusy(_ui.T("installer.status.checking_updates"));
            string? tempZip = null;
            try
            {
                if (_latestRelease == null)
                {
                    var check = await _updateChecker.CheckForUpdateAsync(GetInstalledSemVerOrZero(), SelectedEdition);
                    if (!check.Success)
                    {
                        SetStatus(_ui.T("installer.status.update_check_failed", check.ErrorMessage ?? "Unknown error"), speak: true);
                        return;
                    }
                    _latestRelease = check.LatestRelease;
                }

                var asset = _latestRelease?.FindAssetForEdition(SelectedEdition);
                if (_latestRelease == null || asset == null)
                {
                    SetStatus(_ui.NoMatchingAssetForEdition(_ui.EditionLabel(SelectedEdition)), speak: true);
                    return;
                }

                tempZip = Path.Combine(Path.GetTempPath(), $"MDAccess_{Guid.NewGuid():N}_{asset.Name}");
                SetStatus(_ui.DownloadingRelease(asset.Name), speak: true);
                _lastSpokenMilestone = 0;

                await DownloadFileWithProgressAsync(asset.DownloadUrl, tempZip, asset.SizeBytes);

                bool keepConfig = _chkKeepConfig.Checked;
                string versionStr = _latestRelease.Version.ToString();
                var edition = SelectedEdition;

                var progress = new Progress<InstallProgress>(p => ReportInstallProgress(50 + p.Percent / 2, p));
                var installResult = await Task.Run(() =>
                    ModInstallerEngine.InstallFromZip(tempZip, gameDir, versionStr, edition, keepConfig, progress));

                if (installResult.Success)
                {
                    _progressBar.Value = 100;
                    SetStatus(_ui.T("installer.status.install_success", versionStr, installResult.FilesWritten), speak: true);
                }
                else
                {
                    SetStatus(_ui.T("installer.status.install_failed", installResult.ErrorMessage ?? "Unknown error"), speak: true);
                }
            }
            catch (Exception ex)
            {
                SetStatus(_ui.T("installer.status.install_failed", ex.Message), speak: true);
            }
            finally
            {
                TryDeleteTempFile(tempZip);
                EndBusy(_btnLaunch);
            }
        }

        private async Task InstallFromLocalZipAsync()
        {
            if (_isBusy) return;

            string gameDir = _txtFolder.Text.Trim();
            if (!SteamGameLocator.IsValidGameDirectory(gameDir))
            {
                SetStatus(_ui.T("installer.status.invalid_folder"), speak: true);
                FocusGuard.RestoreFocusSafely(this, _btnBrowse, _txtLog);
                return;
            }

            using var openDlg = new OpenFileDialog
            {
                Title = _ui.BtnInstallZip.Replace("&", string.Empty),
                Filter = "Zip Archives (*.zip)|*.zip|All Files (*.*)|*.*",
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

            string zipPath = openDlg.FileName;
            string version = InferVersionFromZipName(Path.GetFileNameWithoutExtension(zipPath));
            bool keepConfig = _chkKeepConfig.Checked;
            var edition = SelectedEdition;

            BeginBusy(_ui.T("installer.stage.reading_archive"));
            try
            {
                var progress = new Progress<InstallProgress>(p => ReportInstallProgress(p.Percent, p));
                var result = await Task.Run(() =>
                    ModInstallerEngine.InstallFromZip(zipPath, gameDir, version, edition, keepConfig, progress));

                if (result.Success)
                {
                    _progressBar.Value = 100;
                    SetStatus(_ui.T("installer.status.install_success", version, result.FilesWritten), speak: true);
                }
                else
                {
                    SetStatus(_ui.T("installer.status.install_failed", result.ErrorMessage ?? "Unknown error"), speak: true);
                }
            }
            catch (Exception ex)
            {
                SetStatus(_ui.T("installer.status.install_failed", ex.Message), speak: true);
            }
            finally
            {
                EndBusy(_btnLaunch);
            }
        }

        private async Task UninstallModAsync()
        {
            if (_isBusy) return;

            string gameDir = _txtFolder.Text.Trim();
            if (!SteamGameLocator.IsValidGameDirectory(gameDir))
            {
                SetStatus(_ui.T("installer.status.invalid_folder"), speak: true);
                return;
            }

            bool removeBepInEx = _chkRemoveBepInEx.Checked;
            bool keepConfig = _chkKeepConfig.Checked;

            DialogResult confirm = FocusGuard.RunModalWithFocusRestore(
                this,
                () => MessageBox.Show(
                    this,
                    _ui.ConfirmUninstallMessage(gameDir, removeBepInEx, keepConfig),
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

            BeginBusy(_ui.T("installer.stage.uninstalling"));
            try
            {
                var progress = new Progress<InstallProgress>(p => ReportInstallProgress(p.Percent, p));
                var result = await Task.Run(() =>
                    ModInstallerEngine.Uninstall(gameDir, removeBepInEx, removeUserConfig: !keepConfig, progress));

                if (result.Success)
                {
                    _progressBar.Value = 100;
                    SetStatus(_ui.T("installer.status.uninstall_success", result.FilesRemoved), speak: true);
                }
                else
                {
                    SetStatus(_ui.T("installer.status.uninstall_failed", result.ErrorMessage ?? "Unknown error"), speak: true);
                }
            }
            catch (Exception ex)
            {
                SetStatus(_ui.T("installer.status.uninstall_failed", ex.Message), speak: true);
            }
            finally
            {
                EndBusy(_btnInstall);
            }
        }

        private void LaunchGame()
        {
            string gameDir = _txtFolder.Text.Trim();
            string exePath = Path.Combine(gameDir, EditionMetadata.Demo.ExecutableName);
            if (!File.Exists(exePath))
            {
                SetStatus(_ui.T("installer.status.invalid_folder"), speak: true);
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    WorkingDirectory = gameDir,
                    UseShellExecute = true
                });
                SetStatus(_ui.LaunchingGame, speak: true);
            }
            catch (Exception ex)
            {
                SetStatus(_ui.LaunchFailed(ex.Message), speak: true);
            }
        }

        private void ShowHelpDialog()
        {
            using var dlg = new HelpDialog(_ui, _speech);
            FocusGuard.RunModalWithFocusRestore(this, () => dlg.ShowDialog(this), fallback: _btnHelp);
        }

        private void ShowReleaseNotesDialog()
        {
            if (_latestRelease == null) return;
            using var dlg = new ReleaseNotesDialog(_ui, _latestRelease, _speech);
            FocusGuard.RunModalWithFocusRestore(this, () => dlg.ShowDialog(this), fallback: _btnReleaseNotes);
        }

        private async Task DownloadFileWithProgressAsync(string url, string destinationPath, long expectedBytes, CancellationToken ct = default)
        {
            using HttpResponseMessage response = await _downloadClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();

            long totalBytes = response.Content.Headers.ContentLength ?? expectedBytes;
            using Stream source = await response.Content.ReadAsStreamAsync();
            using FileStream dest = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

            byte[] buffer = new byte[81920];
            long readTotal = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, 0, buffer.Length, ct)) > 0)
            {
                await dest.WriteAsync(buffer, 0, read, ct);
                readTotal += read;

                if (totalBytes > 0)
                {
                    int dlPercent = (int)Math.Min(100, (readTotal * 100L) / totalBytes);
                    _progressBar.Value = dlPercent / 2;
                    _lblStatusLine.Text = _ui.DownloadingProgress(dlPercent);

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
            if (IsDisposed) return;
            _progressBar.Value = Math.Max(0, Math.Min(100, barPercent));
            string stageText = string.IsNullOrEmpty(p.StageKey) ? p.Detail : _ui.T(p.StageKey);
            _lblStatusLine.Text = string.IsNullOrEmpty(p.Detail) ? stageText : $"{stageText} ({p.Detail})";
        }

        private Control? BeginBusy(string message)
        {
            _isBusy = true;
            _progressBar.Value = 0;
            SetStatus(message, speak: true);
            // Move focus to the navigable Activity Log BEFORE disabling action controls (zero stranded focus!)
            return FocusGuard.MoveFocusBeforeDisable(this, _txtLog, _interactiveControls);
        }

        private void EndBusy(Control? preferredFocus)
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
            FocusGuard.RestoreFocusSafely(this, preferredFocus, _txtLog);
        }

        private void SyncSpeechLanguage()
        {
            if (_speech is PrismSpeechService prism)
            {
                prism.LanguageCode = _ui.Manager.CurrentLanguage;
            }
        }

        private void SetStatus(string message, bool speak)
        {
            string normalized = _ui.NormalizeForSpeech(message);
            _lblStatusLine.Text = normalized;
            AppendLog(normalized);
            if (speak)
            {
                _speech.Output(normalized, interrupt: true);
            }
        }

        private void AppendLog(string line)
        {
            if (string.IsNullOrWhiteSpace(line) || _txtLog.IsDisposed) return;
            string stamped = $"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}";
            _txtLog.AppendText(stamped);
        }

        private SemVer GetInstalledSemVerOrZero()
        {
            string gameDir = _txtFolder.Text.Trim();
            var manifest = SteamGameLocator.IsValidGameDirectory(gameDir)
                ? ModInstallerEngine.ReadInstallManifest(gameDir)
                : null;
            if (manifest != null && SemVer.TryParse(manifest.Version, out SemVer parsed))
            {
                return parsed;
            }
            return new SemVer(0, 0, 0);
        }

        private static string InferVersionFromZipName(string fileNameWithoutExt)
        {
            int idx = fileNameWithoutExt.IndexOf("-v", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                string tail = fileNameWithoutExt.Substring(idx + 2);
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
