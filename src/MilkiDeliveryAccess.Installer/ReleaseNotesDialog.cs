using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Core.Updating;

namespace MilkiDeliveryAccess.Installer
{
    /// <summary>
    /// Accessible GitHub-style release notes dialog rendering parsed Markdown via <see cref="MarkdownReleaseNotesParser"/>
    /// inside a read-only <see cref="RichTextBox"/> (zero raw Markdown symbols) alongside a keyboard-accessible
    /// Detected Links <see cref="ListBox"/> for opening or copying validated external URLs.
    /// </summary>
    internal sealed class ReleaseNotesDialog : Form
    {
        private sealed class ReleaseLinkListItem
        {
            public ReleaseNotesLink Link { get; }

            public ReleaseLinkListItem(ReleaseNotesLink link)
            {
                Link = link;
            }

            public override string ToString()
            {
                return string.Equals(Link.Label, Link.Url, StringComparison.OrdinalIgnoreCase)
                    ? Link.Url
                    : $"{Link.Label} \u2014 {Link.Url}";
            }
        }

        private readonly InstallerUiText _ui;
        private readonly ISpeechBackend _speech;
        private readonly string _releaseUrl;
        private readonly Font _dialogFont;

        private readonly QuietRichTextBox _txtNotes;
        private readonly Label _lblLinks;
        private readonly ListBox _lstLinks;
        private readonly Label _lblLinkFeedback;
        private readonly Button _btnOpenLink;
        private readonly Button _btnCopyLink;
        private readonly Button _btnOpenUrl;
        private readonly Button _btnClose;

        public ReleaseNotesDialog(InstallerUiText ui, GitHubReleaseInfo release, ISpeechBackend speech)
        {
            _ui = ui ?? throw new ArgumentNullException(nameof(ui));
            if (release == null) throw new ArgumentNullException(nameof(release));
            _speech = speech ?? throw new ArgumentNullException(nameof(speech));
            _releaseUrl = release.HtmlUrl;

            Text = $"{_ui.ReleaseNotesTitle} \u2014 v{release.Version}";
            AccessibleName = Text;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            MaximizeBox = true;
            ShowInTaskbar = false;
            ClientSize = new Size(720, 560);
            MinimumSize = new Size(520, 400);
            _dialogFont = new Font("Segoe UI", 10F, FontStyle.Regular);
            Font = _dialogFont;
            KeyPreview = true;
            KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.F2 && !e.Control && !e.Alt)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    _speech.RepeatLast();
                }
                else if (e.KeyCode == Keys.ControlKey)
                {
                    _speech.Stop();
                }
            };
            FormClosed += (_, _) => _dialogFont.Dispose();

            ReleaseNotesDocument doc = MarkdownReleaseNotesParser.Parse(release.Body);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12),
                ColumnCount = 1,
                RowCount = 5,
                TabIndex = 0,
                TabStop = false
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F)); // Formatted notes
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // Detected links label
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 96F));  // Detected links list
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // Link feedback line
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // Action buttons

            _txtNotes = new QuietRichTextBox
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
                AccessibleName = _ui.Bi("Release Notes Content", "เนื้อหารายละเอียดเวอร์ชัน"),
                AccessibleDescription = _ui.Bi(
                    "Formatted release notes. Use arrow keys to read line by line.",
                    "รายละเอียดเวอร์ชันแบบจัดรูปแบบ ใช้ปุ่มลูกศรเพื่ออ่านทีละบรรทัด")
            };

            string titleLine = string.IsNullOrWhiteSpace(release.Name)
                ? release.TagName
                : _ui.T("installer.notes.version_header", release.Name, release.TagName);
            string? publishedLine = string.IsNullOrWhiteSpace(release.PublishedAt)
                ? null
                : _ui.T("installer.notes.published", release.PublishedAt);
            string assetsHeader = _ui.T("installer.notes.assets_count", release.Assets.Count);
            string[] assetLines = new string[release.Assets.Count];
            for (int i = 0; i < release.Assets.Count; i++)
            {
                var asset = release.Assets[i];
                string formattedSize = _ui.T("installer.notes.bytes_unit", asset.SizeBytes.ToString("N0", CultureInfo.InvariantCulture));
                assetLines[i] = $"{asset.Name} ({formattedSize})";
            }

            MarkdownRichTextRenderer.RenderFullReleaseNotes(
                _txtNotes,
                titleLine,
                publishedLine,
                assetsHeader,
                assetLines,
                doc,
                _ui.T("installer.whats_new.empty", release.Version),
                Font);

            string linksHeading = _ui.T("installer.notes.links_label", doc.Links.Count);
            _lblLinks = new Label
            {
                Text = linksHeading,
                AutoSize = true,
                Margin = new Padding(0, 10, 0, 4),
                TabIndex = 1
            };

            _lstLinks = new ListBox
            {
                Dock = DockStyle.Fill,
                IntegralHeight = false,
                HorizontalScrollbar = true,
                TabStop = true,
                TabIndex = 2,
                AccessibleName = linksHeading.TrimEnd(':'),
                AccessibleDescription = doc.Links.Count > 0
                    ? _ui.Bi("Press Enter or double-click to open the selected link in your browser.", "กด Enter หรือดับเบิลคลิกเพื่อเปิดลิงก์ที่เลือกในเบราว์เซอร์")
                    : _ui.T("installer.notes.links_empty")
            };

            if (doc.Links.Count > 0)
            {
                for (int i = 0; i < doc.Links.Count; i++)
                {
                    _lstLinks.Items.Add(new ReleaseLinkListItem(doc.Links[i]));
                }
                _lstLinks.SelectedIndex = 0;
            }
            else
            {
                _lstLinks.Items.Add(_ui.T("installer.notes.links_empty"));
            }

            _lstLinks.DoubleClick += (_, _) => OpenSelectedLink();
            _lstLinks.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter && !e.Control && !e.Alt && !e.Shift)
                {
                    if (_lstLinks.SelectedItem is ReleaseLinkListItem)
                    {
                        e.Handled = true;
                        e.SuppressKeyPress = true;
                        OpenSelectedLink();
                    }
                }
            };

            _lblLinkFeedback = new Label
            {
                Text = string.Empty,
                AutoSize = true,
                Margin = new Padding(0, 4, 0, 0),
                TabIndex = 3,
                TabStop = false,
                AccessibleRole = AccessibleRole.StaticText
            };

            var btnBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = true,
                AutoSize = true,
                Margin = new Padding(0, 8, 0, 0),
                TabIndex = 4,
                TabStop = false
            };

            _btnClose = new Button
            {
                Text = _ui.BtnClose,
                AccessibleName = _ui.T("installer.btn.close"),
                DialogResult = DialogResult.OK,
                AutoSize = true,
                MinimumSize = new Size(100, 34),
                TabIndex = 3
            };

            _btnOpenUrl = new Button
            {
                Text = _ui.BtnOpenGitHub,
                AccessibleName = _ui.Bi("Open Release Page in Browser", "เปิดหน้า Release ในเบราว์เซอร์"),
                AutoSize = true,
                MinimumSize = new Size(170, 34),
                Margin = new Padding(0, 3, 8, 3),
                Enabled = MarkdownRichTextRenderer.IsSafeExternalUrl(_releaseUrl),
                TabIndex = 2
            };
            _btnOpenUrl.Click += (_, _) => OpenUrlWithFeedback(_releaseUrl);

            _btnCopyLink = new Button
            {
                Text = _ui.BtnCopySelectedLink,
                AccessibleName = _ui.T("installer.notes.btn_copy_link"),
                AutoSize = true,
                MinimumSize = new Size(140, 34),
                Margin = new Padding(0, 3, 8, 3),
                Enabled = doc.Links.Count > 0,
                TabIndex = 1
            };
            _btnCopyLink.Click += (_, _) => CopySelectedLink();

            _btnOpenLink = new Button
            {
                Text = _ui.BtnOpenSelectedLink,
                AccessibleName = _ui.T("installer.notes.btn_open_link"),
                AutoSize = true,
                MinimumSize = new Size(145, 34),
                Margin = new Padding(0, 3, 8, 3),
                Enabled = doc.Links.Count > 0,
                TabIndex = 0
            };
            _btnOpenLink.Click += (_, _) => OpenSelectedLink();

            _lstLinks.SelectedIndexChanged += (_, _) =>
            {
                bool hasSelection = _lstLinks.SelectedItem is ReleaseLinkListItem;
                _btnOpenLink.Enabled = hasSelection;
                _btnCopyLink.Enabled = hasSelection;
            };

            btnBar.Controls.Add(_btnClose);
            btnBar.Controls.Add(_btnOpenUrl);
            btnBar.Controls.Add(_btnCopyLink);
            btnBar.Controls.Add(_btnOpenLink);

            layout.Controls.Add(_txtNotes, 0, 0);
            layout.Controls.Add(_lblLinks, 0, 1);
            layout.Controls.Add(_lstLinks, 0, 2);
            layout.Controls.Add(_lblLinkFeedback, 0, 3);
            layout.Controls.Add(btnBar, 0, 4);
            Controls.Add(layout);

            CancelButton = _btnClose;
            ActiveControl = _txtNotes;

            bool hasLinks = doc.Links.Count > 0;
            Shown += (_, _) =>
            {
                // ActiveControl and caret position (0, 0) are already configured before ShowDialog;
                // avoid redundant Focus()/SelectionStart calls that fire extra UIA events while NVDA speaks the title.
                if (!_speech.IsScreenReaderBackend)
                {
                    string key = hasLinks
                        ? "installer.notes.opened_speech"
                        : "installer.notes.opened_speech_no_links";
                    _speech.Output(_ui.NormalizeForSpeech(_ui.T(key, release.Version)), interrupt: false);
                }
            };
        }

        private void OpenSelectedLink()
        {
            if (_lstLinks.SelectedItem is ReleaseLinkListItem item)
            {
                OpenUrlWithFeedback(item.Link.Url);
            }
        }

        private void CopySelectedLink()
        {
            if (_lstLinks.SelectedItem is not ReleaseLinkListItem item)
            {
                return;
            }

            try
            {
                Clipboard.SetText(item.Link.Url);
                string msg = _ui.NormalizeForSpeech(_ui.T("installer.notes.link_copied", item.Link.Url));
                _lblLinkFeedback.Text = msg;
                _speech.Output(msg, interrupt: false);
            }
            catch (Exception ex)
            {
                string msg = _ui.NormalizeForSpeech(_ui.T("installer.notes.link_copy_failed", ex.Message));
                _lblLinkFeedback.Text = msg;
                _speech.Output(msg, interrupt: false);
            }
        }

        private void OpenUrlWithFeedback(string? url)
        {
            if (!MarkdownRichTextRenderer.TryOpenSafeUrl(url, out string? error, _ui.T("installer.status.invalid_url_scheme")))
            {
                string msg = _ui.NormalizeForSpeech(_ui.T("installer.notes.link_open_failed", error ?? _ui.T("installer.status.unknown_error")));
                _lblLinkFeedback.Text = msg;
                _speech.Output(msg, interrupt: false);
            }
        }
    }
}
