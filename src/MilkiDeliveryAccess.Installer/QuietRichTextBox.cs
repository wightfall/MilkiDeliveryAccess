using System;
using System.Reflection;
using System.Windows.Forms;

namespace MilkiDeliveryAccess.Installer
{
    /// <summary>
    /// Read-only-friendly <see cref="RichTextBox"/> subclass that preserves styled typography
    /// (headings, bold/italic spans, bullets, indentation, colors) while:
    /// 1. Suppressing .NET 6+'s <see cref="RichTextBox.OnGotFocus"/> call to
    ///    <c>AccessibilityObject.RaiseAutomationNotification(Other, MostRecent, Text)</c>,
    ///    which otherwise interrupts NVDA/JAWS/Narrator mid-announcement of the control's
    ///    group/dialog title and dumps the entire multi-line body.
    /// 2. Returning zero for <c>WM_GETOBJECT(UiaRootObjectId)</c> so UIA uses WinForms'
    ///    <see cref="Control.AccessibilityObject"/> MSAA proxy (exposing localized
    ///    <see cref="Control.AccessibleName"/> and <see cref="Control.AccessibleDescription"/>
    ///    as UIA <c>Name</c>, <c>HelpText</c>, <c>LegacyIAccessible.Name</c>, and
    ///    <c>LegacyIAccessible.Description</c> instead of <c>MSFTEDIT.DLL</c>'s hardcoded
    ///    <c>"RichEdit Control"</c>).
    /// </summary>
    internal sealed class QuietRichTextBox : RichTextBox
    {
        private const int WmGetObject = 0x003D;
        private const int UiaRootObjectId = -25;

        private static readonly object? ControlGotFocusEventKey =
            typeof(Control).GetField("s_gotFocusEvent", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null)
            ?? typeof(Control).GetField("EventGotFocus", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);

        public QuietRichTextBox()
        {
            AcceptsTab = false;
            AutoWordSelection = false;
            DetectUrls = false;
        }

        protected override AccessibleObject CreateAccessibilityInstance()
        {
            return new QuietRichTextBoxAccessibleObject(this);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmGetObject && unchecked((int)m.LParam.ToInt64()) == UiaRootObjectId)
            {
                m.Result = IntPtr.Zero;
                return;
            }

            base.WndProc(ref m);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            // Intentionally skip RichTextBox.OnGotFocus (which raises AutomationNotificationProcessing.MostRecent)
            // while still forwarding any registered Control.GotFocus handlers.
            if (CanRaiseEvents && ControlGotFocusEventKey != null && Events[ControlGotFocusEventKey] is EventHandler handler)
            {
                handler(this, e);
            }
        }

        private sealed class QuietRichTextBoxAccessibleObject : ControlAccessibleObject
        {
            public QuietRichTextBoxAccessibleObject(QuietRichTextBox owner)
                : base(owner)
            {
            }

            // UIA's MSAA proxy maps IAccessible.get_accHelp -> UIA HelpTextPropertyId.
            public override string? Help => Owner?.AccessibleDescription;
        }
    }
}
