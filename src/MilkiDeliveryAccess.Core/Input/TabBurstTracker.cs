using System.Collections.Generic;

namespace MilkiDeliveryAccess.Core.Input
{
    /// <summary>The keys that <see cref="TabBurstTracker"/> keeps in order.</summary>
    public struct TabBurstKeys
    {
        public bool Tab;
        public bool Shift;
        public bool Ctrl;
        public bool Alt;
        public bool Enter;
        public bool NumpadEnter;
        public bool Space;
    }

    /// <summary>
    /// Keeps every Tab press when several arrive in one frame, for example while the game froze for a moment. Unity only
    /// tells whether Tab was pressed during a frame, not how often, and not whether Enter or Space came before or after
    /// it. The presses are handed out in order, one per frame.
    /// </summary>
    public sealed class TabBurstTracker
    {
        public const int MaxWaitingPresses = 8;

        private enum Key
        {
            Tab,
            Enter,
            NumpadEnter,
            Space
        }

        private struct Press
        {
            public Key Key;
            public bool Shift;
            public bool Ctrl;
        }

        private readonly List<Press> _thisFrame = new List<Press>(MaxWaitingPresses);
        private readonly List<Press> _waiting = new List<Press>(MaxWaitingPresses);
        private TabBurstKeys _down;
        private bool _modifiersKnown;
        private bool _hadEventThisFrame;
        private bool _shiftChangedThisFrame;
        private bool _ctrlChangedThisFrame;

        /// <summary>Call for every keyboard event, in order. Keys pressed together with Alt belong to Windows.</summary>
        public void OnKeyboardEvent(TabBurstKeys now)
        {
            bool tabPressed = now.Tab && !_down.Tab;

            // Unity forgets held keys when the keyboard is reset, so the first event after that can look like a change.
            if (_modifiersKnown && (_hadEventThisFrame || !tabPressed))
            {
                _shiftChangedThisFrame |= now.Shift != _down.Shift;
                _ctrlChangedThisFrame |= now.Ctrl != _down.Ctrl;
            }

            if (!now.Alt)
            {
                if (tabPressed) AddPress(Key.Tab, now);
                if (now.Enter && !_down.Enter) AddPress(Key.Enter, now);
                if (now.NumpadEnter && !_down.NumpadEnter) AddPress(Key.NumpadEnter, now);
                if (now.Space && !_down.Space) AddPress(Key.Space, now);
            }

            _down = now;
            _modifiersKnown = true;
            _hadEventThisFrame = true;
        }

        /// <summary>
        /// Call once per frame with the presses found the normal way. Returns the presses that count on this frame. For a
        /// Tab press, Shift and Ctrl are changed to what was held with it.
        /// </summary>
        public TabBurstKeys NextFrame(TabBurstKeys frame)
        {
            // Leave out what the normal way did not accept, such as the key repeat of a held key.
            _thisFrame.RemoveAll(p => !IsPressed(frame, p.Key));

            int tabs = 0;
            for (int i = 0; i < _thisFrame.Count; i++)
            {
                Press press = _thisFrame[i];
                if (press.Key != Key.Tab) continue;

                tabs++;
                if (!_shiftChangedThisFrame) press.Shift = frame.Shift;
                if (!_ctrlChangedThisFrame) press.Ctrl = frame.Ctrl;
                _thisFrame[i] = press;
            }

            if (_waiting.Count > 0)
            {
                AddMissing(frame, Key.Tab);
                AddMissing(frame, Key.Enter);
                AddMissing(frame, Key.NumpadEnter);
                AddMissing(frame, Key.Space);
            }
            else if (tabs == 0 || _thisFrame.Count == 1)
            {
                if (tabs == 1)
                {
                    frame.Shift = _thisFrame[0].Shift;
                    frame.Ctrl = _thisFrame[0].Ctrl;
                }

                EndFrame();
                return frame;
            }

            for (int i = 0; i < _thisFrame.Count && _waiting.Count < MaxWaitingPresses; i++)
            {
                _waiting.Add(_thisFrame[i]);
            }
            EndFrame();

            Press next = _waiting[0];
            _waiting.RemoveAt(0);
            frame.Tab = next.Key == Key.Tab;
            frame.Enter = next.Key == Key.Enter;
            frame.NumpadEnter = next.Key == Key.NumpadEnter;
            frame.Space = next.Key == Key.Space;
            if (frame.Tab)
            {
                frame.Shift = next.Shift;
                frame.Ctrl = next.Ctrl;
            }
            return frame;
        }

        /// <summary>Forgets presses that were not handed out yet, for example when the game loses focus.</summary>
        public void Discard()
        {
            _waiting.Clear();
            EndFrame();
            ForgetModifiers();
        }

        /// <summary>
        /// Forgets waiting Enter and Space presses, but keeps Tab. For a change of screen: a press meant for a button of
        /// the old screen must not press one on the new screen.
        /// </summary>
        public void DiscardActivations()
        {
            _waiting.RemoveAll(p => p.Key != Key.Tab);
        }

        /// <summary>Call when the keyboard was reset, because Unity then no longer knows which keys are held.</summary>
        public void ForgetModifiers()
        {
            _modifiersKnown = false;
        }

        private void EndFrame()
        {
            _thisFrame.Clear();
            _hadEventThisFrame = false;
            _shiftChangedThisFrame = false;
            _ctrlChangedThisFrame = false;
        }

        private void AddPress(Key key, TabBurstKeys now)
        {
            if (_thisFrame.Count < MaxWaitingPresses)
            {
                _thisFrame.Add(new Press { Key = key, Shift = now.Shift, Ctrl = now.Ctrl });
            }
        }

        private void AddMissing(TabBurstKeys frame, Key key)
        {
            if (IsPressed(frame, key) && !_thisFrame.Exists(p => p.Key == key))
            {
                AddPress(key, frame);
            }
        }

        private static bool IsPressed(TabBurstKeys keys, Key key)
        {
            switch (key)
            {
                case Key.Tab: return keys.Tab;
                case Key.Enter: return keys.Enter;
                case Key.NumpadEnter: return keys.NumpadEnter;
                default: return keys.Space;
            }
        }
    }
}
