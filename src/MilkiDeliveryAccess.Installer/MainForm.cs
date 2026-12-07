using System.Drawing;
using System.Windows.Forms;
using MilkiDeliveryAccess.Core;

namespace MilkiDeliveryAccess.Installer
{
    public sealed class MainForm : Form
    {
        public MainForm()
        {
            Text = $"{ModInfo.FullPluginName} Installer v{ModInfo.Version}";
            AccessibleName = Text;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(640, 420);
            MinimumSize = new Size(560, 360);
        }
    }
}
