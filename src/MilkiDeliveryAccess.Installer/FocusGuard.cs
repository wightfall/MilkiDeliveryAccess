using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace MilkiDeliveryAccess.Installer
{
    /// <summary>
    /// Enforces zero-focus-issue WinForms accessibility:
    /// - Never strands focus on a control that is about to be disabled.
    /// - Always restores focus to the triggering control after modal dialogs close.
    /// - Safely falls back to a navigable control when a preferred target is disabled or hidden.
    /// </summary>
    internal static class FocusGuard
    {
        /// <summary>
        /// Moves focus to <paramref name="safeFallback"/> before disabling controls if the form's
        /// currently focused control is among (or inside) <paramref name="controlsToDisable"/>.
        /// </summary>
        public static Control? MoveFocusBeforeDisable(
            ContainerControl host,
            Control safeFallback,
            IEnumerable<Control> controlsToDisable)
        {
            if (host == null) throw new ArgumentNullException(nameof(host));
            if (safeFallback == null) throw new ArgumentNullException(nameof(safeFallback));

            Control? previousActive = GetDeepestActiveControl(host);
            bool activeWillBeDisabled = false;

            foreach (Control ctrl in controlsToDisable)
            {
                if (previousActive != null && IsSameOrDescendant(previousActive, ctrl))
                {
                    activeWillBeDisabled = true;
                    break;
                }
            }

            if (activeWillBeDisabled && safeFallback.Visible && safeFallback.Enabled && safeFallback.CanFocus)
            {
                host.ActiveControl = safeFallback;
                safeFallback.Focus();
            }

            foreach (Control ctrl in controlsToDisable)
            {
                if (!ctrl.IsDisposed)
                {
                    ctrl.Enabled = false;
                }
            }

            return previousActive;
        }

        /// <summary>
        /// Safely focuses <paramref name="preferred"/> if it is visible, enabled, and focusable;
        /// otherwise focuses <paramref name="fallback"/>.
        /// </summary>
        public static void RestoreFocusSafely(ContainerControl host, Control? preferred, Control fallback)
        {
            if (host == null || host.IsDisposed) return;

            if (preferred != null && !preferred.IsDisposed && preferred.Visible && preferred.Enabled && preferred.CanFocus)
            {
                host.ActiveControl = preferred;
                preferred.Focus();
                return;
            }

            if (fallback != null && !fallback.IsDisposed && fallback.Visible && fallback.Enabled && fallback.CanFocus)
            {
                host.ActiveControl = fallback;
                fallback.Focus();
            }
        }

        /// <summary>
        /// Executes a modal dialog while capturing the active control and restoring focus cleanly upon close.
        /// </summary>
        public static DialogResult RunModalWithFocusRestore(
            Form owner,
            Func<DialogResult> showDialog,
            Control fallback,
            Control? explicitReturnTarget = null)
        {
            Control? saved = explicitReturnTarget ?? GetDeepestActiveControl(owner);
            try
            {
                return showDialog();
            }
            finally
            {
                RestoreFocusSafely(owner, saved, fallback);
            }
        }

        public static Control? GetDeepestActiveControl(ContainerControl container)
        {
            Control? active = container.ActiveControl;
            while (active is ContainerControl nested && nested.ActiveControl != null)
            {
                active = nested.ActiveControl;
            }
            return active;
        }

        private static bool IsSameOrDescendant(Control candidate, Control ancestor)
        {
            Control? cur = candidate;
            while (cur != null)
            {
                if (ReferenceEquals(cur, ancestor))
                {
                    return true;
                }
                cur = cur.Parent;
            }
            return false;
        }
    }
}
