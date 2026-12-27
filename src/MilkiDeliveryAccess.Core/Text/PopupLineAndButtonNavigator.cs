using System;
using System.Collections.Generic;
using MilkiDeliveryAccess.Core.Localization;

namespace MilkiDeliveryAccess.Core.Text
{
    /// <summary>
    /// Represents a real interactive button at the bottom of a button-bearing popup.
    /// </summary>
    public readonly struct PopupButtonItem
    {
        public string Label { get; }
        public bool IsInteractable { get; }

        public PopupButtonItem(string label, bool isInteractable = true)
        {
            Label = label ?? string.Empty;
            IsInteractable = isInteractable;
        }
    }

    /// <summary>
    /// Outcome of pressing Enter / Space / Gamepad South on a popup managed by
    /// <see cref="PopupLineAndButtonNavigator"/>.
    /// </summary>
    public enum PopupActivateKind
    {
        None = 0,
        RepeatLine = 1,
        ActivateButton = 2,
        ButtonDisabled = 3
    }

    /// <summary>
    /// Result returned by <see cref="PopupLineAndButtonNavigator"/> navigation operations.
    /// </summary>
    public readonly struct PopupNavResult
    {
        public string Announcement { get; }
        public int ItemIndex { get; }
        public int TotalCount { get; }
        public bool IsOnButton { get; }
        public int ButtonIndex { get; }
        public int TextLineIndex { get; }
        public bool Moved { get; }
        public bool Repeated { get; }
        public bool HitBoundary { get; }
        public bool Wrapped { get; }

        public bool HasSpeech => !string.IsNullOrEmpty(Announcement);

        public PopupNavResult(
            string announcement,
            int itemIndex,
            int totalCount,
            bool isOnButton,
            int buttonIndex,
            int textLineIndex,
            bool moved = false,
            bool repeated = false,
            bool hitBoundary = false,
            bool wrapped = false)
        {
            Announcement = announcement ?? string.Empty;
            ItemIndex = itemIndex;
            TotalCount = totalCount;
            IsOnButton = isOnButton;
            ButtonIndex = buttonIndex;
            TextLineIndex = textLineIndex;
            Moved = moved;
            Repeated = repeated;
            HitBoundary = hitBoundary;
            Wrapped = wrapped;
        }

        public static PopupNavResult Empty => new PopupNavResult(
            string.Empty,
            itemIndex: -1,
            totalCount: 0,
            isOnButton: false,
            buttonIndex: -1,
            textLineIndex: -1);
    }

    /// <summary>
    /// Result returned by <see cref="PopupLineAndButtonNavigator.Activate"/>.
    /// Guarantees that pressing Enter on a read-only text line NEVER activates a button.
    /// </summary>
    public readonly struct PopupActivateResult
    {
        public PopupActivateKind Kind { get; }
        public int ButtonIndex { get; }
        public string Announcement { get; }

        public bool HasSpeech => !string.IsNullOrEmpty(Announcement);

        public PopupActivateResult(PopupActivateKind kind, int buttonIndex, string announcement)
        {
            Kind = kind;
            ButtonIndex = buttonIndex;
            Announcement = announcement ?? string.Empty;
        }

        public static PopupActivateResult None => new PopupActivateResult(PopupActivateKind.None, -1, string.Empty);
    }

    /// <summary>
    /// Pure, engine-agnostic button-safe popup navigation state machine for all button-bearing popups
    /// (InteractionPopup, DemoLetters, DeliveryReceipt, NightSummary, FarmResults).
    ///
    /// Models each popup cleanly as <c>[read-only text lines...] + [real interactive buttons...]</c>:
    /// - Initial focus starts on Button 0 (or <c>initialButtonIndex</c>) whenever buttons exist, so
    ///   OK / Buy / Close / Sleep / Discord is immediately focused and ready to activate.
    /// - When <see cref="ArrowKeyLineReading"/> is true, Up/Down/Home/End walk seamlessly across
    ///   read-only text lines AND the real buttons (pressing Up from Button 0 reads upward through
    ///   the prompt/letter/summary; pressing Down walks down onto Button 0 -> Button 1).
    /// - When <see cref="ArrowKeyLineReading"/> is false, Up/Down/Home/End navigate ONLY the real buttons.
    /// - Tab / Left / Right (and Shift+Tab) cycle directly across real buttons (jumping from any text
    ///   line straight onto a button, and cleanly confirming Button 0 on single-button popups).
    /// - Pressing Enter/Space/Confirm (<see cref="Activate"/>) on a read-only text line ALWAYS returns
    ///   <see cref="PopupActivateKind.RepeatLine"/> and NEVER fires any button. Pressing Confirm on a
    ///   real button returns <see cref="PopupActivateKind.ActivateButton"/> with that exact
    ///   <see cref="PopupActivateResult.ButtonIndex"/> (or <see cref="PopupActivateKind.ButtonDisabled"/>
    ///   when non-interactable).
    /// - Respects <see cref="WrapNavigation"/>, <see cref="AnnounceRoles"/>, and <see cref="AnnouncePositions"/>
    ///   in both English and Thai (omitting "Line X of Y" and "X of Y" completely when
    ///   <see cref="AnnouncePositions"/> is false).
    /// </summary>
    public sealed class PopupLineAndButtonNavigator
    {
        private readonly List<string> _textLines = new List<string>();
        private readonly List<PopupButtonItem> _buttons = new List<PopupButtonItem>();

        private bool _hasFocus;
        private bool _focusIsButton;
        private int _buttonIndex = -1;
        private int _textLineIndex = -1;

        public IReadOnlyList<string> TextLines => _textLines;
        public IReadOnlyList<PopupButtonItem> Buttons => _buttons;
        public int TextLineCount => _textLines.Count;
        public int ButtonCount => _buttons.Count;
        public int VisibleTextLineCount => ArrowKeyLineReading ? _textLines.Count : 0;
        public int VisibleItemCount => VisibleTextLineCount + _buttons.Count;
        public bool HasContent => _textLines.Count > 0 || _buttons.Count > 0;
        public bool HasVisibleItems => VisibleItemCount > 0;

        public bool ArrowKeyLineReading { get; set; } = true;
        public bool WrapNavigation { get; set; } = true;
        public bool AnnounceRoles { get; set; } = true;
        public bool AnnouncePositions { get; set; } = true;

        public bool IsOnButton => _hasFocus && _focusIsButton && _buttonIndex >= 0 && _buttonIndex < _buttons.Count;
        public bool IsOnTextLine => _hasFocus && !_focusIsButton && ArrowKeyLineReading && _textLineIndex >= 0 && _textLineIndex < _textLines.Count;
        public int FocusedButtonIndex => IsOnButton ? _buttonIndex : -1;
        public int FocusedTextLineIndex => IsOnTextLine ? _textLineIndex : -1;

        public PopupLineAndButtonNavigator(
            bool arrowKeyLineReading = true,
            bool wrapNavigation = true,
            bool announceRoles = true,
            bool announcePositions = true)
        {
            ArrowKeyLineReading = arrowKeyLineReading;
            WrapNavigation = wrapNavigation;
            AnnounceRoles = announceRoles;
            AnnouncePositions = announcePositions;
        }

        public void Clear()
        {
            _textLines.Clear();
            _buttons.Clear();
            _hasFocus = false;
            _focusIsButton = false;
            _buttonIndex = -1;
            _textLineIndex = -1;
        }

        /// <summary>
        /// Dynamically syncs navigation and speech verbosity settings, snapping off a hidden text line
        /// onto Button 0 if <paramref name="arrowKeyLineReading"/> was turned off.
        /// </summary>
        public void SyncSettings(
            bool arrowKeyLineReading,
            bool wrapNavigation,
            bool announceRoles,
            bool announcePositions)
        {
            ArrowKeyLineReading = arrowKeyLineReading;
            WrapNavigation = wrapNavigation;
            AnnounceRoles = announceRoles;
            AnnouncePositions = announcePositions;
            EnsureValidFocus();
        }

        /// <summary>
        /// Configures read-only text lines and real interactive buttons, placing initial focus on
        /// <paramref name="initialButtonIndex"/> (clamped to valid buttons; defaults to Button 0),
        /// or on text line 0 when no buttons are active yet. With <paramref name="keepFocus"/> the player stays on the
        /// same text line or button, for when the same popup is set up again, for example in another language.
        /// </summary>
        public void Configure(
            IEnumerable<string>? rawTextLines,
            IEnumerable<PopupButtonItem>? buttons,
            string langCode = "en",
            int initialButtonIndex = 0,
            bool splitInlineBullets = false,
            bool splitSingleLineSentences = false,
            bool keepFocus = false)
        {
            int keptTextLine = keepFocus ? FocusedTextLineIndex : -1;
            if (keepFocus && IsOnButton)
            {
                initialButtonIndex = _buttonIndex;
            }

            _textLines.Clear();
            _buttons.Clear();
            _hasFocus = false;
            _focusIsButton = false;
            _buttonIndex = -1;
            _textLineIndex = -1;

            LineReaderModel.ParseNormalizedLines(
                rawTextLines,
                _textLines,
                langCode,
                splitInlineBullets,
                splitSingleLineSentences);

            PopulateButtons(buttons, langCode);

            if (keptTextLine >= 0 && _textLines.Count > 0)
            {
                _hasFocus = true;
                _textLineIndex = Math.Min(keptTextLine, _textLines.Count - 1);
            }
            else if (_buttons.Count > 0)
            {
                int idx = initialButtonIndex;
                if (idx < 0) idx = 0;
                if (idx >= _buttons.Count) idx = _buttons.Count - 1;
                _hasFocus = true;
                _focusIsButton = true;
                _buttonIndex = idx;
                _textLineIndex = -1;
            }
            else if (_textLines.Count > 0)
            {
                _hasFocus = true;
                _focusIsButton = false;
                _textLineIndex = 0;
                _buttonIndex = -1;
            }
        }

        /// <summary>
        /// Updates the live button list (for example when delayed Animator buttons become active or
        /// interactability changes) while preserving the player's current text/button focus.
        /// </summary>
        public void UpdateButtons(
            IEnumerable<PopupButtonItem>? buttons,
            string langCode = "en",
            bool focusFirstButtonIfNoneSelected = true)
        {
            int previousButtonCount = _buttons.Count;
            _buttons.Clear();
            PopulateButtons(buttons, langCode);

            if (_buttons.Count == 0)
            {
                if (_focusIsButton)
                {
                    if (_textLines.Count > 0)
                    {
                        _hasFocus = true;
                        _focusIsButton = false;
                        _textLineIndex = 0;
                        _buttonIndex = -1;
                    }
                    else
                    {
                        _hasFocus = false;
                        _focusIsButton = false;
                        _buttonIndex = -1;
                        _textLineIndex = -1;
                    }
                }
                return;
            }

            if (_focusIsButton)
            {
                if (_buttonIndex < 0) _buttonIndex = 0;
                if (_buttonIndex >= _buttons.Count) _buttonIndex = _buttons.Count - 1;
                _hasFocus = true;
                _textLineIndex = -1;
                return;
            }

            if (!_hasFocus || (focusFirstButtonIfNoneSelected && previousButtonCount == 0) || !ArrowKeyLineReading)
            {
                _hasFocus = true;
                _focusIsButton = true;
                _buttonIndex = 0;
                _textLineIndex = -1;
            }
        }

        /// <summary>
        /// Moves focus explicitly to real button <paramref name="buttonIndex"/> (e.g., from first-letter
        /// navigation or overlay focus restoration).
        /// </summary>
        public bool SelectButton(int buttonIndex)
        {
            if (buttonIndex < 0 || buttonIndex >= _buttons.Count)
            {
                return false;
            }

            _hasFocus = true;
            _focusIsButton = true;
            _buttonIndex = buttonIndex;
            _textLineIndex = -1;
            return true;
        }

        public string FormatCurrentAnnouncement(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            EnsureValidFocus();
            if (!_hasFocus || VisibleItemCount == 0)
            {
                return string.Empty;
            }

            if (_focusIsButton)
            {
                return FormatButtonAnnouncement(_buttonIndex, loc);
            }

            return FormatTextLineAnnouncement(_textLineIndex, loc);
        }

        public PopupNavResult MoveNext(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return StepVisible(loc, delta: +1);
        }

        public PopupNavResult MovePrevious(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return StepVisible(loc, delta: -1);
        }

        public PopupNavResult First(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            EnsureValidFocus();
            int visibleTextCount = VisibleTextLineCount;
            int total = visibleTextCount + _buttons.Count;
            if (total == 0)
            {
                return PopupNavResult.Empty;
            }

            if (total == 1)
            {
                SetFocusFromFlatIndex(0, visibleTextCount);
                return BuildNavResult(loc, visibleTextCount, moved: false, repeated: true);
            }

            int cur = GetCurrentFlatIndex(visibleTextCount);
            bool alreadyFirst = cur == 0;
            SetFocusFromFlatIndex(0, visibleTextCount);
            return BuildNavResult(loc, visibleTextCount, moved: !alreadyFirst, hitBoundary: alreadyFirst);
        }

        public PopupNavResult Last(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            EnsureValidFocus();
            int visibleTextCount = VisibleTextLineCount;
            int total = visibleTextCount + _buttons.Count;
            if (total == 0)
            {
                return PopupNavResult.Empty;
            }

            if (total == 1)
            {
                SetFocusFromFlatIndex(0, visibleTextCount);
                return BuildNavResult(loc, visibleTextCount, moved: false, repeated: true);
            }

            int last = total - 1;
            int cur = GetCurrentFlatIndex(visibleTextCount);
            bool alreadyLast = cur == last;
            SetFocusFromFlatIndex(last, visibleTextCount);
            return BuildNavResult(loc, visibleTextCount, moved: !alreadyLast, hitBoundary: alreadyLast);
        }

        /// <summary>
        /// Tab / Right Arrow: cycles directly forward among real buttons. If currently on a read-only
        /// text line, jumps straight to Button 0. If only 1 button exists, repeats Button 0 cleanly so
        /// the button is always discoverable and audible.
        /// </summary>
        public PopupNavResult CycleNextButton(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return CycleButton(loc, forward: true);
        }

        /// <summary>
        /// Shift+Tab / Left Arrow: cycles directly backward among real buttons. If currently on a
        /// read-only text line, jumps to the last button. If only 1 button exists, repeats Button 0 cleanly.
        /// </summary>
        public PopupNavResult CyclePreviousButton(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            return CycleButton(loc, forward: false);
        }

        /// <summary>
        /// Enter / Space / Gamepad South:
        /// - On a read-only text line: returns <see cref="PopupActivateKind.RepeatLine"/> and re-reads
        ///   that line cleanly (NEVER clicks any button or deducts coins!).
        /// - On a real interactable button: returns <see cref="PopupActivateKind.ActivateButton"/> with
        ///   that exact <see cref="PopupActivateResult.ButtonIndex"/>.
        /// - On a real disabled button: returns <see cref="PopupActivateKind.ButtonDisabled"/> with
        ///   localized <c>mod.ui.cannot_afford</c>.
        /// </summary>
        public PopupActivateResult Activate(LocalizationManager loc)
        {
            if (loc == null) throw new ArgumentNullException(nameof(loc));
            EnsureValidFocus();
            if (!_hasFocus || VisibleItemCount == 0)
            {
                return PopupActivateResult.None;
            }

            if (!_focusIsButton)
            {
                return new PopupActivateResult(
                    PopupActivateKind.RepeatLine,
                    buttonIndex: -1,
                    announcement: FormatTextLineAnnouncement(_textLineIndex, loc));
            }

            var button = _buttons[_buttonIndex];
            if (!button.IsInteractable)
            {
                return new PopupActivateResult(
                    PopupActivateKind.ButtonDisabled,
                    buttonIndex: _buttonIndex,
                    announcement: TextSanitizer.NormalizeForSpeech(loc.T("mod.ui.cannot_afford"), loc.CurrentLanguage));
            }

            return new PopupActivateResult(
                PopupActivateKind.ActivateButton,
                buttonIndex: _buttonIndex,
                announcement: string.Empty);
        }

        private PopupNavResult StepVisible(LocalizationManager loc, int delta)
        {
            EnsureValidFocus();
            int visibleTextCount = VisibleTextLineCount;
            int total = visibleTextCount + _buttons.Count;
            if (total == 0)
            {
                return PopupNavResult.Empty;
            }

            if (total == 1)
            {
                SetFocusFromFlatIndex(0, visibleTextCount);
                return BuildNavResult(loc, visibleTextCount, moved: false, repeated: true);
            }

            int cur = GetCurrentFlatIndex(visibleTextCount);
            if (cur < 0 || cur >= total)
            {
                int start = delta >= 0 ? 0 : total - 1;
                SetFocusFromFlatIndex(start, visibleTextCount);
                return BuildNavResult(loc, visibleTextCount, moved: true);
            }

            int next = cur + delta;
            if (next < 0)
            {
                if (WrapNavigation)
                {
                    SetFocusFromFlatIndex(total - 1, visibleTextCount);
                    return BuildNavResult(loc, visibleTextCount, moved: true, wrapped: true);
                }
                return BuildNavResult(loc, visibleTextCount, moved: false, hitBoundary: true);
            }

            if (next >= total)
            {
                if (WrapNavigation)
                {
                    SetFocusFromFlatIndex(0, visibleTextCount);
                    return BuildNavResult(loc, visibleTextCount, moved: true, wrapped: true);
                }
                return BuildNavResult(loc, visibleTextCount, moved: false, hitBoundary: true);
            }

            SetFocusFromFlatIndex(next, visibleTextCount);
            return BuildNavResult(loc, visibleTextCount, moved: true);
        }

        private PopupNavResult CycleButton(LocalizationManager loc, bool forward)
        {
            EnsureValidFocus();
            int visibleTextCount = VisibleTextLineCount;
            int btnCount = _buttons.Count;
            if (btnCount == 0)
            {
                return PopupNavResult.Empty;
            }

            if (!_focusIsButton)
            {
                int target = forward ? 0 : btnCount - 1;
                _hasFocus = true;
                _focusIsButton = true;
                _buttonIndex = target;
                _textLineIndex = -1;
                return BuildNavResult(loc, visibleTextCount, moved: true);
            }

            if (btnCount == 1)
            {
                _buttonIndex = 0;
                return BuildNavResult(loc, visibleTextCount, moved: false, repeated: true);
            }

            int next = _buttonIndex + (forward ? 1 : -1);
            if (next < 0)
            {
                if (WrapNavigation)
                {
                    _buttonIndex = btnCount - 1;
                    return BuildNavResult(loc, visibleTextCount, moved: true, wrapped: true);
                }
                return BuildNavResult(loc, visibleTextCount, moved: false, hitBoundary: true);
            }

            if (next >= btnCount)
            {
                if (WrapNavigation)
                {
                    _buttonIndex = 0;
                    return BuildNavResult(loc, visibleTextCount, moved: true, wrapped: true);
                }
                return BuildNavResult(loc, visibleTextCount, moved: false, hitBoundary: true);
            }

            _buttonIndex = next;
            return BuildNavResult(loc, visibleTextCount, moved: true);
        }

        private void EnsureValidFocus()
        {
            int visibleTextCount = VisibleTextLineCount;
            int btnCount = _buttons.Count;

            if (visibleTextCount == 0 && btnCount == 0)
            {
                _hasFocus = false;
                _focusIsButton = false;
                _buttonIndex = -1;
                _textLineIndex = -1;
                return;
            }

            if (_hasFocus && _focusIsButton)
            {
                if (btnCount > 0)
                {
                    if (_buttonIndex < 0) _buttonIndex = 0;
                    if (_buttonIndex >= btnCount) _buttonIndex = btnCount - 1;
                    _textLineIndex = -1;
                    return;
                }
                // Buttons disappeared; fall back to visible text line 0
                _focusIsButton = false;
                _buttonIndex = -1;
                _textLineIndex = 0;
                return;
            }

            if (_hasFocus && !_focusIsButton)
            {
                if (visibleTextCount > 0)
                {
                    if (_textLineIndex < 0) _textLineIndex = 0;
                    if (_textLineIndex >= visibleTextCount) _textLineIndex = visibleTextCount - 1;
                    _buttonIndex = -1;
                    return;
                }
                // ArrowKeyLineReading turned off while on a text line; snap onto Button 0
                _focusIsButton = true;
                _buttonIndex = 0;
                _textLineIndex = -1;
                return;
            }

            // No focus yet: prefer Button 0, otherwise text line 0
            _hasFocus = true;
            if (btnCount > 0)
            {
                _focusIsButton = true;
                _buttonIndex = 0;
                _textLineIndex = -1;
            }
            else
            {
                _focusIsButton = false;
                _textLineIndex = 0;
                _buttonIndex = -1;
            }
        }

        private int GetCurrentFlatIndex(int visibleTextCount)
        {
            if (!_hasFocus) return -1;
            if (_focusIsButton)
            {
                return visibleTextCount + _buttonIndex;
            }
            return _textLineIndex;
        }

        private void SetFocusFromFlatIndex(int flatIndex, int visibleTextCount)
        {
            _hasFocus = true;
            if (flatIndex < visibleTextCount)
            {
                _focusIsButton = false;
                _textLineIndex = flatIndex;
                _buttonIndex = -1;
            }
            else
            {
                _focusIsButton = true;
                _buttonIndex = flatIndex - visibleTextCount;
                _textLineIndex = -1;
            }
        }

        private PopupNavResult BuildNavResult(
            LocalizationManager loc,
            int visibleTextCount,
            bool moved,
            bool repeated = false,
            bool hitBoundary = false,
            bool wrapped = false)
        {
            int total = visibleTextCount + _buttons.Count;
            int flatIdx = GetCurrentFlatIndex(visibleTextCount);
            string announcement = _focusIsButton
                ? FormatButtonAnnouncement(_buttonIndex, loc)
                : FormatTextLineAnnouncement(_textLineIndex, loc);

            return new PopupNavResult(
                announcement: announcement,
                itemIndex: flatIdx,
                totalCount: total,
                isOnButton: _focusIsButton,
                buttonIndex: _focusIsButton ? _buttonIndex : -1,
                textLineIndex: _focusIsButton ? -1 : _textLineIndex,
                moved: moved,
                repeated: repeated,
                hitBoundary: hitBoundary,
                wrapped: wrapped);
        }

        private string FormatTextLineAnnouncement(int lineIdx, LocalizationManager loc)
        {
            if (lineIdx < 0 || lineIdx >= _textLines.Count)
            {
                return string.Empty;
            }

            string line = _textLines[lineIdx];
            if (_textLines.Count <= 1 || !AnnouncePositions)
            {
                return line;
            }

            return TextSanitizer.JoinSentences(
                loc.CurrentLanguage,
                line,
                loc.T("mod.line_reader.position", lineIdx + 1, _textLines.Count));
        }

        private string FormatButtonAnnouncement(int buttonIdx, LocalizationManager loc)
        {
            if (buttonIdx < 0 || buttonIdx >= _buttons.Count)
            {
                return string.Empty;
            }

            var btn = _buttons[buttonIdx];
            var parts = new List<string>(4);
            if (!string.IsNullOrEmpty(btn.Label))
            {
                parts.Add(btn.Label);
            }
            if (AnnounceRoles)
            {
                parts.Add(loc.T("mod.ui.button"));
            }
            if (!btn.IsInteractable)
            {
                parts.Add(loc.T("mod.ui.disabled"));
            }
            if (AnnouncePositions && _buttons.Count > 1)
            {
                parts.Add(loc.T("pattern.ratio", buttonIdx + 1, _buttons.Count));
            }

            if (parts.Count == 0)
            {
                return string.Empty;
            }

            if (parts.Count > 1 && parts[0] == btn.Label)
            {
                // A label can be a whole sentence, such as "Sleep until tomorrow."; more words follow it here.
                string trimmed = btn.Label.TrimEnd(' ', '.');
                if (trimmed.Length > 0) parts[0] = trimmed;
            }

            return TextSanitizer.NormalizeForSpeech(string.Join(", ", parts), loc.CurrentLanguage);
        }

        private void PopulateButtons(IEnumerable<PopupButtonItem>? buttons, string langCode)
        {
            if (buttons == null)
            {
                return;
            }

            foreach (var btn in buttons)
            {
                string cleanedLabel = TextSanitizer.NormalizeForSpeech(btn.Label, langCode);
                _buttons.Add(new PopupButtonItem(cleanedLabel, btn.IsInteractable));
            }
        }
    }
}
