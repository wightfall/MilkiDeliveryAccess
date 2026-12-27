using System;
using System.Collections.Generic;

namespace MilkiDeliveryAccess.Core.Input
{
    /// <summary>
    /// Finds Tab presses that neither Unity nor the keyboard hook got, which happens for a moment while the Steam overlay
    /// opens. A thread that reads the real key state reports what it sees, and this class compares it with the presses that
    /// arrived the normal way, so that every press counts exactly once. All times are in seconds. Safe to call from
    /// several threads.
    /// </summary>
    public sealed class MissedTabTracker
    {
        public const int MaxNotes = 4;

        /// <summary>A press that was not used by then is too old to act on.</summary>
        public const double MaxNoteAgeSeconds = 2.0;

        /// <summary>How far apart the thread and Unity can report the same press.</summary>
        public const double SamePressSeconds = 0.06;

        /// <summary>For this long after the hook took a press, the same press can still show up in the key state.</summary>
        public const double AfterHookSeconds = 0.1;

        /// <summary>For this long after the mod pressed Tab itself, the key state is not looked at.</summary>
        public const double AfterOwnTabSeconds = 0.03;

        /// <summary>For this long after the mod pressed Tab itself, Unity can still report it.</summary>
        public const double OwnTabArrivalSeconds = 0.3;

        private readonly struct Note
        {
            public readonly double Time;
            public readonly bool Shift;

            public Note(double time, bool shift)
            {
                Time = time;
                Shift = shift;
            }
        }

        private readonly object _lock = new object();
        private readonly Queue<Note> _notes = new Queue<Note>(MaxNotes);
        private bool _tabDown;
        private double _unmatchedUnityTab = double.NegativeInfinity;
        private double _lastHookTab = double.NegativeInfinity;
        private double _ownTabEnded = double.NegativeInfinity;
        private bool _ownTabActive;
        private bool _ownTabMayArrive;

        /// <summary>Starts watching. <paramref name="tabDown"/> is true when Tab is down from a press already counted.</summary>
        public void Start(bool tabDown)
        {
            lock (_lock)
            {
                _tabDown = tabDown;
                _notes.Clear();
                _unmatchedUnityTab = double.NegativeInfinity;
            }
        }

        /// <summary>Reports the real key state.</summary>
        /// <param name="mayCount">False when a press belongs to something else, such as Alt+Tab or another window.</param>
        /// <returns>True when Tab was let go of.</returns>
        public bool Observe(double now, bool tabDown, bool shiftDown, bool mayCount)
        {
            lock (_lock)
            {
                if (_ownTabActive || now - _ownTabEnded <= AfterOwnTabSeconds) return false;

                bool pressed = tabDown && !_tabDown;
                bool released = !tabDown && _tabDown;
                _tabDown = tabDown;

                // When the game is busy, Windows may not wait for the hook and lets a press through that the hook also took.
                if (pressed && mayCount && now - _lastHookTab >= AfterHookSeconds)
                {
                    if (Math.Abs(now - _unmatchedUnityTab) < SamePressSeconds)
                    {
                        // Unity was a moment ahead and the press counted already. A note would be taken for the next press.
                        _unmatchedUnityTab = double.NegativeInfinity;
                    }
                    else if (_notes.Count < MaxNotes)
                    {
                        _notes.Enqueue(new Note(now, shiftDown));
                    }
                }
                return released;
            }
        }

        /// <summary>The hook took a Tab press and delivers it itself.</summary>
        public void NotifyHookTab(double now)
        {
            lock (_lock)
            {
                _lastHookTab = now;
            }
        }

        /// <summary>The mod is about to press Tab itself.</summary>
        public void BeginOwnTab()
        {
            lock (_lock)
            {
                _ownTabActive = true;
                _ownTabMayArrive = true;
            }
        }

        public void EndOwnTab(double now)
        {
            lock (_lock)
            {
                _ownTabActive = false;
                _ownTabEnded = now;
            }
        }

        /// <summary>Call when Unity got a Tab press.</summary>
        /// <param name="withShift">True when Shift was really held, even if Unity has forgotten it.</param>
        /// <returns>False when the mod itself pressed this Tab.</returns>
        public bool AcceptUnityTab(double now, out bool withShift)
        {
            lock (_lock)
            {
                withShift = false;
                while (_notes.Count > 0)
                {
                    Note note = _notes.Dequeue();
                    if (now - note.Time >= MaxNoteAgeSeconds) continue;

                    _unmatchedUnityTab = double.NegativeInfinity;
                    withShift = note.Shift;
                    return true;
                }

                // Without a note it can be the mod's own key, which arrives here if the overlay closed just before it.
                bool ownTab = _ownTabMayArrive && (_ownTabActive || now - _ownTabEnded < OwnTabArrivalSeconds);
                _ownTabMayArrive = false;
                if (ownTab) return false;

                // The thread can be a moment later than Unity.
                _unmatchedUnityTab = now;
                return true;
            }
        }

        /// <summary>Takes the presses that nobody else got, in order; true means with Shift.</summary>
        public List<bool> TakeMissed(double now)
        {
            var result = new List<bool>();
            lock (_lock)
            {
                while (_notes.Count > 0)
                {
                    Note note = _notes.Dequeue();
                    bool sameAsUnity = Math.Abs(note.Time - _unmatchedUnityTab) < SamePressSeconds;
                    _unmatchedUnityTab = double.NegativeInfinity;
                    if (!sameAsUnity && now - note.Time < MaxNoteAgeSeconds)
                    {
                        result.Add(note.Shift);
                    }
                }
            }
            return result;
        }
    }
}
