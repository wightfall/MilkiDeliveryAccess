using System;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Text;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class PopupLineAndButtonNavigatorTests
    {
        private static LocalizationManager CreateLoc(string lang)
        {
            var loc = new LocalizationManager(loadEmbeddedResources: true);
            loc.SetLanguage(lang);
            return loc;
        }

        [Theory]
        [InlineData(true, "Sleep until tomorrow, button")]
        [InlineData(false, "Sleep until tomorrow.")]
        public void ButtonLabelThatIsASentence_HasNoFullStopInTheMiddle(bool announceRoles, string expected)
        {
            var nav = new PopupLineAndButtonNavigator(announceRoles: announceRoles);
            nav.Configure(new[] { "Day 1" }, new[] { new PopupButtonItem("Sleep until tomorrow.", isInteractable: true) }, "en", initialButtonIndex: 0);
            Assert.Equal(expected, nav.FormatCurrentAnnouncement(CreateLoc("en")));
        }

        [Fact]
        public void InteractionPopup_InitialFocusOnButton0_DownToNevermindActivatesButton1NotButton0_EnterOnTextLineRepeatsOnly()
        {
            var en = CreateLoc("en");
            var nav = new PopupLineAndButtonNavigator(
                arrowKeyLineReading: true,
                wrapNavigation: true,
                announceRoles: true,
                announcePositions: true);

            nav.Configure(
                rawTextLines: new[] { "Buy a refreshing drink from the vending machine?" },
                buttons: new[]
                {
                    new PopupButtonItem("Buy (5 coins)", isInteractable: true),
                    new PopupButtonItem("Nevermind.", isInteractable: true)
                },
                langCode: "en",
                initialButtonIndex: 0);

            // Initial focus MUST start on Button 0 (Buy)
            Assert.True(nav.IsOnButton);
            Assert.Equal(0, nav.FocusedButtonIndex);
            Assert.Equal(-1, nav.FocusedTextLineIndex);
            string openBtn = nav.FormatCurrentAnnouncement(en);
            Assert.Contains("Buy (5 coins)", openBtn);
            Assert.Contains("button", openBtn);
            Assert.Contains("1 of 2", openBtn);

            // Pressing Down moves onto real Button 1 (Nevermind)
            var downToCancel = nav.MoveNext(en);
            Assert.True(downToCancel.Moved);
            Assert.True(downToCancel.IsOnButton);
            Assert.Equal(1, downToCancel.ButtonIndex);
            Assert.Contains("Nevermind, button", downToCancel.Announcement);
            Assert.Contains("2 of 2", downToCancel.Announcement);

            // CRITICAL BUG 1 REGRESSION CHECK: Pressing Enter on Nevermind returns ActivateButton(1), NEVER 0!
            var actCancel = nav.Activate(en);
            Assert.Equal(PopupActivateKind.ActivateButton, actCancel.Kind);
            Assert.Equal(1, actCancel.ButtonIndex);

            // Tab / Left / Right cycle directly between real buttons (1 <-> 0)
            var leftToBuy = nav.CyclePreviousButton(en);
            Assert.True(leftToBuy.IsOnButton);
            Assert.Equal(0, leftToBuy.ButtonIndex);
            Assert.Equal(PopupActivateKind.ActivateButton, nav.Activate(en).Kind);
            Assert.Equal(0, nav.Activate(en).ButtonIndex);

            var rightToCancel = nav.CycleNextButton(en);
            Assert.True(rightToCancel.IsOnButton);
            Assert.Equal(1, rightToCancel.ButtonIndex);
            Assert.Equal(1, nav.Activate(en).ButtonIndex);

            // Up from Button 0 steps onto the read-only prompt text line
            nav.CyclePreviousButton(en); // back to Button 0
            var upToPrompt = nav.MovePrevious(en);
            Assert.True(upToPrompt.Moved);
            Assert.False(upToPrompt.IsOnButton);
            Assert.Equal(-1, upToPrompt.ButtonIndex);
            Assert.Equal(0, upToPrompt.TextLineIndex);
            Assert.Equal("Buy a refreshing drink from the vending machine?", upToPrompt.Announcement);
            Assert.DoesNotContain("Line 1 of 1", upToPrompt.Announcement, StringComparison.Ordinal);

            // CRITICAL SAFETY RULE: Pressing Enter on a read-only text line repeats the line and NEVER activates a button!
            var actPrompt = nav.Activate(en);
            Assert.Equal(PopupActivateKind.RepeatLine, actPrompt.Kind);
            Assert.Equal(-1, actPrompt.ButtonIndex);
            Assert.Equal("Buy a refreshing drink from the vending machine?", actPrompt.Announcement);

            // Tab from text line jumps straight onto Button 0
            var tabFromText = nav.CycleNextButton(en);
            Assert.True(tabFromText.IsOnButton);
            Assert.Equal(0, tabFromText.ButtonIndex);
        }

        [Fact]
        public void InteractionPopup_DisabledMainButton_ReturnsButtonDisabledAndNeverActivates()
        {
            var en = CreateLoc("en");
            var nav = new PopupLineAndButtonNavigator();
            nav.Configure(
                rawTextLines: new[] { "Buy a drink?" },
                buttons: new[]
                {
                    new PopupButtonItem("Buy (5 coins)", isInteractable: false),
                    new PopupButtonItem("Nevermind.", isInteractable: true)
                },
                langCode: "en",
                initialButtonIndex: 0);

            Assert.Contains("unavailable", nav.FormatCurrentAnnouncement(en));
            var actDisabled = nav.Activate(en);
            Assert.Equal(PopupActivateKind.ButtonDisabled, actDisabled.Kind);
            Assert.Equal(0, actDisabled.ButtonIndex);
            Assert.Contains("Cannot perform action", actDisabled.Announcement);

            // Move down to Nevermind -> activates cleanly
            nav.MoveNext(en);
            var actCancel = nav.Activate(en);
            Assert.Equal(PopupActivateKind.ActivateButton, actCancel.Kind);
            Assert.Equal(1, actCancel.ButtonIndex);
        }

        [Fact]
        public void DemoLetters_SingleOkButton_AlwaysVisibleReachableAndConfirmable()
        {
            var en = CreateLoc("en");
            var nav = new PopupLineAndButtonNavigator(
                arrowKeyLineReading: true,
                wrapNavigation: true,
                announceRoles: true,
                announcePositions: true);

            nav.Configure(
                rawTextLines: new[]
                {
                    "Hey there, thanks for playing our demo!",
                    "Line two",
                    "Line three",
                    "Line four",
                    "Line five",
                    "Line six"
                },
                buttons: new[] { new PopupButtonItem("ok :)", isInteractable: true) },
                langCode: "en",
                initialButtonIndex: 0);

            // Initial focus lands on the single OK button (NOT hidden!)
            Assert.True(nav.IsOnButton);
            Assert.Equal(0, nav.FocusedButtonIndex);
            Assert.Equal(6, nav.TextLineCount);
            Assert.Equal(7, nav.VisibleItemCount);
            string btnText = nav.FormatCurrentAnnouncement(en);
            Assert.Contains("ok :)", btnText);
            Assert.Contains("button", btnText);
            Assert.DoesNotContain("1 of 1", btnText, StringComparison.Ordinal);

            // BUG 2B REGRESSION CHECK: Pressing Tab/Left/Right while on single OK button ALWAYS speaks it cleanly!
            var tabOnSingle = nav.CycleNextButton(en);
            Assert.True(tabOnSingle.IsOnButton);
            Assert.True(tabOnSingle.Repeated);
            Assert.False(tabOnSingle.HitBoundary);
            Assert.Contains("ok :)", tabOnSingle.Announcement);

            // Pressing Up from Button 0 reads upward through Line 6 -> Line 1
            var upToLine6 = nav.MovePrevious(en);
            Assert.False(upToLine6.IsOnButton);
            Assert.Equal(5, upToLine6.TextLineIndex);
            Assert.Contains("Line six", upToLine6.Announcement);
            Assert.Contains("Line 6 of 6", upToLine6.Announcement);

            // Pressing Enter on Line 6 re-reads Line 6 safely (does NOT close the letter!)
            var enterOnText = nav.Activate(en);
            Assert.Equal(PopupActivateKind.RepeatLine, enterOnText.Kind);
            Assert.Equal(-1, enterOnText.ButtonIndex);
            Assert.Contains("Line six", enterOnText.Announcement);

            // Pressing Home jumps to Line 1 of 6
            var home = nav.First(en);
            Assert.False(home.IsOnButton);
            Assert.Equal(0, home.TextLineIndex);
            Assert.Contains("Line 1 of 6", home.Announcement);

            // Pressing Tab from Line 1 jumps straight back onto OK button!
            var tabFromLine1 = nav.CycleNextButton(en);
            Assert.True(tabFromLine1.Moved);
            Assert.True(tabFromLine1.IsOnButton);
            Assert.Equal(0, tabFromLine1.ButtonIndex);
            Assert.Contains("ok :)", tabFromLine1.Announcement);

            // Pressing End from Line 1 also lands on OK button
            nav.First(en);
            var end = nav.Last(en);
            Assert.True(end.IsOnButton);
            Assert.Equal(0, end.ButtonIndex);
            Assert.Contains("ok :)", end.Announcement);

            // Pressing Enter on OK button activates Button 0
            var actOk = nav.Activate(en);
            Assert.Equal(PopupActivateKind.ActivateButton, actOk.Kind);
            Assert.Equal(0, actOk.ButtonIndex);
        }

        [Fact]
        public void PanelEnding_DelayedButtonReveal_GuardPreventsEarlyActivateAndFocusesButton0OnceActive()
        {
            var en = CreateLoc("en");
            var nav = new PopupLineAndButtonNavigator();

            // During 9s Animator reveal: 0 lines, 0 buttons
            nav.Configure(Array.Empty<string>(), Array.Empty<PopupButtonItem>(), "en");
            Assert.False(nav.HasContent);
            Assert.Equal(PopupActivateKind.None, nav.Activate(en).Kind);

            // Once reveal finishes: text + [Discord, Bye bye]
            nav.Configure(
                rawTextLines: new[] { "Congrats, you completed the demo!", "See you soon!" },
                buttons: new[]
                {
                    new PopupButtonItem("Discord", isInteractable: true),
                    new PopupButtonItem("Bye bye", isInteractable: true)
                },
                langCode: "en",
                initialButtonIndex: 0);

            Assert.True(nav.IsOnButton);
            Assert.Equal(0, nav.FocusedButtonIndex);
            Assert.Contains("Discord", nav.FormatCurrentAnnouncement(en));

            var down = nav.MoveNext(en);
            Assert.True(down.IsOnButton);
            Assert.Equal(1, down.ButtonIndex);
            Assert.Contains("Bye bye", down.Announcement);
            Assert.Equal(1, nav.Activate(en).ButtonIndex);
        }

        [Fact]
        public void ArrowKeyLineReadingFalse_HidesTextLinesAndNavigatesButtonsOnly()
        {
            var en = CreateLoc("en");
            var nav = new PopupLineAndButtonNavigator(
                arrowKeyLineReading: false,
                wrapNavigation: false,
                announceRoles: true,
                announcePositions: true);

            nav.Configure(
                rawTextLines: new[] { "Prompt line 1", "Prompt line 2" },
                buttons: new[]
                {
                    new PopupButtonItem("Buy (5 coins)", isInteractable: true),
                    new PopupButtonItem("Nevermind.", isInteractable: true)
                },
                langCode: "en",
                initialButtonIndex: 0);

            Assert.Equal(0, nav.VisibleTextLineCount);
            Assert.Equal(2, nav.VisibleItemCount);
            Assert.True(nav.IsOnButton);
            Assert.Equal(0, nav.FocusedButtonIndex);

            // Up at Button 0 hits boundary (does NOT enter hidden text lines!)
            var up = nav.MovePrevious(en);
            Assert.False(up.Moved);
            Assert.True(up.HitBoundary);
            Assert.True(nav.IsOnButton);
            Assert.Equal(0, nav.FocusedButtonIndex);

            // Down moves directly to Button 1
            var down = nav.MoveNext(en);
            Assert.True(down.Moved);
            Assert.True(down.IsOnButton);
            Assert.Equal(1, down.ButtonIndex);

            // Turning ArrowKeyLineReading on -> navigating onto text -> turning it off snaps cleanly onto Button 0!
            nav.SyncSettings(arrowKeyLineReading: true, wrapNavigation: false, announceRoles: true, announcePositions: true);
            nav.First(en);
            Assert.True(nav.IsOnTextLine);

            nav.SyncSettings(arrowKeyLineReading: false, wrapNavigation: false, announceRoles: true, announcePositions: true);
            Assert.True(nav.IsOnButton);
            Assert.Equal(0, nav.FocusedButtonIndex);
        }

        [Fact]
        public void AnnouncePositionsFalse_OmitsLineNumbersAndButtonRatios_InEnglishAndThai()
        {
            // English
            var en = CreateLoc("en");
            var navEn = new PopupLineAndButtonNavigator(
                arrowKeyLineReading: true,
                wrapNavigation: true,
                announceRoles: true,
                announcePositions: false);

            navEn.Configure(
                rawTextLines: new[] { "First line", "Second line", "Third line" },
                buttons: new[]
                {
                    new PopupButtonItem("Buy (5 coins)", isInteractable: true),
                    new PopupButtonItem("Nevermind.", isInteractable: true)
                },
                langCode: "en");

            string btn0 = navEn.FormatCurrentAnnouncement(en);
            Assert.Equal("Buy (5 coins), button", btn0);
            Assert.DoesNotContain("1 of 2", btn0, StringComparison.Ordinal);

            var btn1 = navEn.MoveNext(en);
            Assert.Equal("Nevermind, button", btn1.Announcement);
            Assert.DoesNotContain("2 of 2", btn1.Announcement, StringComparison.Ordinal);

            var line1 = navEn.First(en);
            Assert.Equal("First line", line1.Announcement);
            Assert.DoesNotContain("Line 1 of 3", line1.Announcement, StringComparison.OrdinalIgnoreCase);

            var line2 = navEn.MoveNext(en);
            Assert.Equal("Second line", line2.Announcement);
            Assert.DoesNotContain("Line 2 of 3", line2.Announcement, StringComparison.OrdinalIgnoreCase);

            // Thai: zero "บรรทัดที่", zero "จาก", zero stray ASCII '.'
            var th = CreateLoc("th");
            var navTh = new PopupLineAndButtonNavigator(
                arrowKeyLineReading: true,
                wrapNavigation: true,
                announceRoles: true,
                announcePositions: false);

            navTh.Configure(
                rawTextLines: new[] { "บรรทัดแรก", "บรรทัดสอง", "บรรทัดสาม" },
                buttons: new[]
                {
                    new PopupButtonItem("ซื้อ (5 เหรียญ)", isInteractable: true),
                    new PopupButtonItem("ไม่เป็นไรดีกว่า", isInteractable: true)
                },
                langCode: "th");

            string thBtn0 = navTh.FormatCurrentAnnouncement(th);
            Assert.Equal("ซื้อ (5 เหรียญ), ปุ่ม", thBtn0);
            Assert.DoesNotContain("1 จาก 2", thBtn0, StringComparison.Ordinal);
            Assert.DoesNotContain(".", thBtn0, StringComparison.Ordinal);

            var thLine1 = navTh.First(th);
            Assert.Equal("บรรทัดแรก", thLine1.Announcement);
            Assert.DoesNotContain("บรรทัดที่", thLine1.Announcement, StringComparison.Ordinal);
            Assert.DoesNotContain(".", thLine1.Announcement, StringComparison.Ordinal);

            // Dynamic flip AnnouncePositions = true -> includes positions; flip back to false -> omits them
            navTh.SyncSettings(arrowKeyLineReading: true, wrapNavigation: true, announceRoles: true, announcePositions: true);
            Assert.Contains("บรรทัดที่ 1 จาก 3", navTh.FormatCurrentAnnouncement(th));
            navTh.SyncSettings(arrowKeyLineReading: true, wrapNavigation: true, announceRoles: true, announcePositions: false);
            Assert.Equal("บรรทัดแรก", navTh.FormatCurrentAnnouncement(th));
        }

        [Fact]
        public void SingleTextLineWithoutButtons_PreservesCleanRepeatWithoutBoundary()
        {
            var en = CreateLoc("en");
            var nav = new PopupLineAndButtonNavigator(wrapNavigation: false, announcePositions: true);
            nav.Configure(new[] { "Only one line." }, Array.Empty<PopupButtonItem>(), "en");

            var down = nav.MoveNext(en);
            Assert.True(down.Repeated);
            Assert.False(down.HitBoundary);
            Assert.Equal("Only one line.", down.Announcement);
            Assert.DoesNotContain("Line 1 of 1", down.Announcement, StringComparison.Ordinal);

            var up = nav.MovePrevious(en);
            Assert.True(up.Repeated);
            Assert.Equal("Only one line.", up.Announcement);
        }

        [Fact]
        public void WrapNavigationDisabled_ClampsAtTopAndBottomAndButtonEdges()
        {
            var en = CreateLoc("en");
            var nav = new PopupLineAndButtonNavigator(
                arrowKeyLineReading: true,
                wrapNavigation: false,
                announceRoles: true,
                announcePositions: true);

            nav.Configure(
                rawTextLines: new[] { "Summary line 1", "Summary line 2" },
                buttons: new[]
                {
                    new PopupButtonItem("Confirm", isInteractable: true),
                    new PopupButtonItem("Cancel", isInteractable: true)
                },
                langCode: "en");

            // At Button 0: Tab -> Button 1; Tab again -> HitBoundary
            var nextBtn = nav.CycleNextButton(en);
            Assert.True(nextBtn.Moved);
            Assert.Equal(1, nextBtn.ButtonIndex);

            var edgeBtn = nav.CycleNextButton(en);
            Assert.False(edgeBtn.Moved);
            Assert.True(edgeBtn.HitBoundary);
            Assert.Equal(1, edgeBtn.ButtonIndex);

            // Down at last item (Button 1) -> HitBoundary
            var bottomEdge = nav.MoveNext(en);
            Assert.False(bottomEdge.Moved);
            Assert.True(bottomEdge.HitBoundary);

            // Home -> Line 1; Up -> HitBoundary
            nav.First(en);
            var topEdge = nav.MovePrevious(en);
            Assert.False(topEdge.Moved);
            Assert.True(topEdge.HitBoundary);
            Assert.Equal(0, topEdge.TextLineIndex);
        }

        [Fact]
        public void Configure_KeepFocus_StaysOnTheSameLineOrButton()
        {
            var en = new LocalizationManager(loadEmbeddedResources: true);
            var nav = new PopupLineAndButtonNavigator();
            var buttons = new[] { new PopupButtonItem("Go"), new PopupButtonItem("Stay") };
            nav.Configure(new[] { "One.", "Two.", "Three." }, buttons);

            // Nothing chosen yet: same as a normal opening.
            Assert.Equal(0, nav.FocusedButtonIndex);

            nav.CycleNextButton(en);
            nav.Configure(new[] { "A.", "B.", "C." }, buttons, keepFocus: true);
            Assert.Equal(1, nav.FocusedButtonIndex);

            nav.First(en);
            nav.MoveNext(en);
            nav.Configure(new[] { "D.", "E.", "F." }, buttons, keepFocus: true);
            Assert.Equal(1, nav.FocusedTextLineIndex);
            Assert.Equal(PopupActivateKind.RepeatLine, nav.Activate(en).Kind);

            // The other language may have fewer lines.
            nav.Configure(new[] { "Only." }, buttons, keepFocus: true);
            Assert.Equal(0, nav.FocusedTextLineIndex);

            nav.Clear();
            nav.Configure(new[] { "New." }, buttons, keepFocus: true);
            Assert.Equal(0, nav.FocusedButtonIndex);

            nav.First(en);
            nav.Configure(new[] { "Next popup." }, buttons);
            Assert.Equal(0, nav.FocusedButtonIndex);
        }
    }
}
