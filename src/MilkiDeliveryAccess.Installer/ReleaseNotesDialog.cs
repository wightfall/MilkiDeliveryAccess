using System;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using MilkiDeliveryAccess.Core.Speech;
using MilkiDeliveryAccess.Core.Updating;

namespace MilkiDeliveryAccess.Installer
{
    internal sealed class ReleaseNotesDialog : Form
    {
        private readonly TextBox _txtNotes;
        private readonly Button _btnOpenUrl;
        private readonly Button _btnClose;
        private readonly string _releaseUrl;

        public ReleaseNotesDialog(InstallerUiText ui, GitHubReleaseInfo release, ISpeechBackend speech)
        {
            _releaseUrl = release.HtmlUrl;
            Text = $"{ui.ReleaseNotesTitle} — v{release.Version}";
            AccessibleName = Text;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            MaximizeBox = true;
            ShowInTaskbar = false;
            ClientSize = new Size(640, 460);
            MinimumSize = new Size(460, 320);
            Font = new Font("Segoe UI", 10F, FontStyle.Regular);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12),
                ColumnCount = 1,
                RowCount = 2
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var sb = new StringBuilder();
            sb.AppendLine($"{release.Name} ({release.TagName})");
            if (!string.IsNullOrWhiteSpace(release.PublishedAt))
            {
                sb.AppendLine($"Published: {release.PublishedAt}");
            }
            sb.AppendLine($"Assets: {release.Assets.Count}");
            foreach (var asset in release.Assets)
            {
                sb.AppendLine($"  - {asset.Name} ({asset.SizeBytes:N0} bytes)");
            }
            sb.AppendLine();
            sb.AppendLine(string.IsNullOrWhiteSpace(release.Body)
                ? ui.Bi("No release notes provided.", "ไม่มีคำอธิบายเพิ่มเติมสำหรับรุ่นนี้")
                : release.Body.Replace("\r\n", "\n").Replace("\n", "\r\n"));

            _txtNotes = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill,
                TabStop = true,
                TabIndex = 0,
                BackColor = SystemColors.Window,
                Text = sb.ToString(),
                AccessibleName = ui.ReleaseNotesTitle
            };

            var btnBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                Margin = new Padding(0, 10, 0, 0)
            };

            _btnClose = new Button
            {
                Text = ui.BtnClose,
                AccessibleName = ui.T("installer.btn.close"),
                DialogResult = DialogResult.OK,
                AutoSize = true,
                MinimumSize = new Size(100, 34),
                TabIndex = 2
            };

            _btnOpenUrl = new Button
            {
                Text = ui.BtnOpenGitHub,
                AutoSize = true,
                MinimumSize = new Size(160, 34),
                Enabled = !string.IsNullOrWhiteSpace(_releaseUrl),
                TabIndex = 1
            };
            _btnOpenUrl.Click += (_, _) => OpenReleaseInBrowser();

            btnBar.Controls.Add(_btnClose);
            btnBar.Controls.Add(_btnOpenUrl);

            layout.Controls.Add(_txtNotes, 0, 0);
            layout.Controls.Add(btnBar, 0, 1);
            Controls.Add(layout);

            AcceptButton = _btnClose;
            CancelButton = _btnClose;
            ActiveControl = _txtNotes;

            Shown += (_, _) =>
            {
                ActiveControl = _txtNotes;
                _txtNotes.SelectionStart = 0;
                _txtNotes.SelectionLength = 0;
                _txtNotes.Focus();
                speech.Output(ui.NormalizeForSpeech(ui.Bi(
                    "Release notes for version {0}. Use arrow keys to read, or Escape to close.",
                    "รายละเอียดเวอร์ชัน {0} ใช้ปุ่มลูกศรเพื่ออ่าน หรือกด Escape เพื่อปิด",
                    release.Version)));
            };
        }

        private void OpenReleaseInBrowser()
        {
            if (string.IsNullOrWhiteSpace(_releaseUrl)) return;
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = _releaseUrl,
                    UseShellExecute = true
                });
            }
            catch
            {
                // Ignore shell open failure
            }
        }
    }
}
