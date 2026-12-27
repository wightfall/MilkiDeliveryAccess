using System.Collections.Generic;

namespace MilkiDeliveryAccess.Core.Input
{
    /// <summary>
    /// Keeps every Tab press when several arrive in one frame, for example while the game froze for a moment. Unity only
    /// tells whether Tab was pressed during a frame, not how often. The presses are handed out in order, one per frame.
    /// </summary>
    public sealed class TabBurstTracker
    {
        public const int MaxWaitingPresses = 8;

        private readonly List<bool> _pressesThisFrame = new List<bool>(MaxWaitingPresses);
        private readonly Queue<bool> _waiting = new Queue<bool>(MaxWaitingPresses);
        private bool _tabDown;

        /// <summary>
        /// Call for every keyboard event, in order. Tab together with Ctrl or Alt is another shortcut and is not counted.
        /// </summary>
        public void OnKeyboardEvent(bool tabDown, bool shiftDown, bool ctrlOrAltDown)
        {
            if (tabDown && !_tabDown && !ctrlOrAltDown && _pressesThisFrame.Count < MaxWaitingPresses)
            {
                _pressesThisFrame.Add(shiftDown);
            }

            _tabDown = tabDown;
        }

        /// <summary>
        /// Call once per frame with the Tab press found the normal way. Returns whether a press counts on this frame, and
        /// changes <paramref name="shift"/> to the Shift state that belongs to it.
        /// </summary>
        public bool NextFrame(bool tabPressed, ref bool shift)
        {
            if (tabPressed)
            {
                if (_pressesThisFrame.Count > 1)
                {
                    foreach (bool withShift in _pressesThisFrame)
                    {
                        AddWaiting(withShift);
                    }
                }
                else if (_waiting.Count > 0)
                {
                    AddWaiting(shift);
                }
            }

            _pressesThisFrame.Clear();
            if (_waiting.Count == 0)
            {
                return tabPressed;
            }

            shift = _waiting.Dequeue();
            return true;
        }

        /// <summary>Forgets presses that were not handed out yet, for example when the game loses focus.</summary>
        public void Discard()
        {
            _pressesThisFrame.Clear();
            _waiting.Clear();
        }

        private void AddWaiting(bool withShift)
        {
            if (_waiting.Count < MaxWaitingPresses)
            {
                _waiting.Enqueue(withShift);
            }
        }
    }
}
