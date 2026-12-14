using System;
using System.Drawing;
using System.Windows.Forms;
using MilkiDeliveryAccess.Core.Speech;

namespace MilkiDeliveryAccess.Installer
{
    internal sealed class HelpDialog : Form
    {
        private readonly Font _dialogFont;
        private readonly TextBox _txtHelp;
        private readonly Button _btnClose;

        public HelpDialog(InstallerUiText ui, ISpeechBackend speech)
        {
            Text = ui.HelpDialogTitle;
            AccessibleName = ui.HelpDialogTitle;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            MaximizeBox = true;
            ShowInTaskbar = false;
            ClientSize = new Size(640, 480);
            MinimumSize = new Size(480, 340);
            _dialogFont = new Font("Segoe UI", 10F, FontStyle.Regular);
            Font = _dialogFont;
            KeyPreview = true;

            KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.F2 && !e.Control && !e.Alt)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    speech.RepeatLast();
                }
                else if (e.KeyCode == Keys.ControlKey)
                {
                    speech.Stop();
                }
            };
            FormClosed += (_, _) => _dialogFont.Dispose();

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12),
                ColumnCount = 1,
                RowCount = 2
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _txtHelp = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill,
                TabStop = true,
                TabIndex = 0,
                BackColor = SystemColors.Window,
                Text = ui.HelpDialogBody,
                AccessibleName = ui.Bi("Help Guide Content", "เนื้อหาคู่มือและปุ่มลัด"),
                AccessibleDescription = ui.Bi("Use Up and Down arrows to read keyboard shortcuts.", "ใช้ปุ่มลูกศรขึ้นลงเพื่ออ่านรายการปุ่มลัด")
            };

            _btnClose = new Button
            {
                Text = ui.BtnClose,
                AccessibleName = ui.T("installer.btn.close"),
                DialogResult = DialogResult.OK,
                AutoSize = true,
                MinimumSize = new Size(110, 34),
                Anchor = AnchorStyles.Right,
                Margin = new Padding(0, 10, 0, 0),
                TabIndex = 1
            };

            layout.Controls.Add(_txtHelp, 0, 0);
            layout.Controls.Add(_btnClose, 0, 1);
            Controls.Add(layout);

            AcceptButton = _btnClose;
            CancelButton = _btnClose;
            ActiveControl = _txtHelp;

            Shown += (_, _) =>
            {
                // Avoid redundant ActiveControl/Focus() calls; clear TextBox's initial SelectAll only if selected.
                if (_txtHelp.SelectionLength > 0)
                {
                    _txtHelp.SelectionStart = 0;
                    _txtHelp.SelectionLength = 0;
                }

                // Let dedicated screen readers (NVDA/JAWS/Narrator) announce the dialog title & focused textbox
                // natively via UIA without cancelSpeech() cutting them off; speak non-interrupting only for TTS fallback.
                if (!speech.IsScreenReaderBackend)
                {
                    speech.Output(ui.NormalizeForSpeech(ui.Bi(
                        "Installer help opened. Use Up and Down arrows to read shortcuts, or press Escape to close.",
                        "เปิดหน้าต่างคู่มือตัวติดตั้งแล้ว ใช้ลูกศรขึ้นลงเพื่ออ่านปุ่มลัด หรือกด Escape เพื่อปิด")),
                        interrupt: false);
                }
            };
        }
    }
}
