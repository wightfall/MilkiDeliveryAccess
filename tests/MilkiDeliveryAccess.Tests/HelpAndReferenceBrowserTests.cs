using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class HelpAndReferenceBrowserTests
    {
        private static readonly Regex AccidentalDoublePeriodRegex = new Regex(@"(?<!\.)\.\.(?!\.)", RegexOptions.Compiled);
        private static readonly Regex RedundantPeriodAfterPunctRegex = new Regex(@"[!?:;,]\s*\.(?!\.)", RegexOptions.Compiled);
        private static readonly Regex StrayThaiPeriodRegex = new Regex(@"(?<!\.)(?<!\sน)(?<!^น)\.(?=\s|$)", RegexOptions.Compiled);

        [Theory]
        [InlineData("en")]
        [InlineData("th")]
        public void EveryScreenId_All26_HasNonEmptyCleanScreenNameAndContextHelp(string language)
        {
            var loc = new LocalizationManager();
            Assert.True(loc.SetLanguage(language));

            var allScreens = (ScreenId[])Enum.GetValues(typeof(ScreenId));
            Assert.Equal(26, allScreens.Length);
            Assert.Contains(ScreenId.ModSettings, allScreens);
            Assert.Contains(ScreenId.WorldScanner, allScreens);
            Assert.Contains(ScreenId.MenuTransition, allScreens);

            var seenNameKeys = new HashSet<string>(StringComparer.Ordinal);
            var seenHelpKeys = new HashSet<string>(StringComparer.Ordinal);

            foreach (ScreenId screen in allScreens)
            {
                string nameKey = HelpRegistry.GetScreenNameKey(screen);
                string helpKey = HelpRegistry.GetHelpBodyKey(screen);
                Assert.True(seenNameKeys.Add(nameKey), $"Duplicate name key '{nameKey}' for {screen}");
                Assert.True(seenHelpKeys.Add(helpKey), $"Duplicate help key '{helpKey}' for {screen}");

                string screenName = HelpRegistry.GetScreenName(screen, loc);
                string body = loc.T(helpKey);
                string fullHelp = HelpRegistry.GetContextHelp(screen, loc);

                Assert.False(string.IsNullOrWhiteSpace(screenName), $"Blank screen name for {screen} ({language})");
                Assert.NotEqual(nameKey, screenName);

                Assert.False(string.IsNullOrWhiteSpace(body), $"Blank help body for {screen} ({language})");
                Assert.NotEqual(helpKey, body);

                Assert.Contains(screenName, fullHelp);
                Assert.Contains(body, fullHelp);

                AssertCleanSpeech(screenName, language, $"{screen}.name");
                AssertCleanSpeech(body, language, $"{screen}.help");
                AssertCleanSpeech(fullHelp, language, $"{screen}.fullHelp");
            }
        }

        [Fact]
        public void ReferenceBrowserModel_AllDefaultGroupsAndEntries_ResolveCleanlyInEnAndTh()
        {
            var loc = new LocalizationManager();
            var model = new ReferenceBrowserModel();

            string[] expectedGroupIds =
            {
                "global",
                "world",
                "travel",
                "menus",
                "cues_ui",
                "cues_gameplay",
                "cues_mod"
            };

            Assert.Equal(expectedGroupIds, model.Groups.Select(g => g.Id).ToArray());

            foreach (string lang in new[] { "en", "th" })
            {
                Assert.True(loc.SetLanguage(lang));
                foreach (var group in model.Groups)
                {
                    Assert.NotEmpty(group.Entries);
                    string title = loc.T(group.TitleKey);
                    Assert.False(string.IsNullOrWhiteSpace(title));
                    Assert.NotEqual(group.TitleKey, title);
                    AssertCleanSpeech(title, lang, group.TitleKey);

                    foreach (var entry in group.Entries)
                    {
                        string label = loc.T(entry.LabelKey);
                        string desc = loc.T(entry.DescriptionKey);
                        Assert.False(string.IsNullOrWhiteSpace(label));
                        Assert.False(string.IsNullOrWhiteSpace(desc));
                        Assert.NotEqual(entry.LabelKey, label);
                        Assert.NotEqual(entry.DescriptionKey, desc);
                        AssertCleanSpeech(label, lang, entry.LabelKey);
                        AssertCleanSpeech(desc, lang, entry.DescriptionKey);
                    }
                }
            }
        }

        [Fact]
        public void ReferenceBrowserModel_GroupHeadingNavigation_PageDownPageUpUpDownFirstLastAndWrap()
        {
            var loc = new LocalizationManager();
            var model = new ReferenceBrowserModel();
            int groupCount = model.Groups.Count;
            Assert.Equal(7, groupCount);
            Assert.True(model.WrapNavigation);

            // Open ALWAYS lands on Group 0 Heading (0, -1)
            string openMsg = model.Open(loc);
            Assert.True(model.IsOpen);
            Assert.Equal(0, model.CurrentGroupIndex);
            Assert.Equal(-1, model.CurrentEntryIndex);
            Assert.True(model.IsOnGroupHeading);
            Assert.Null(model.CurrentEntry);
            Assert.False(model.LastHitBoundary);
            Assert.Contains(loc.T(model.Groups[0].TitleKey), openMsg);
            Assert.Contains(model.Groups[0].Entries.Count.ToString(), openMsg);
            AssertCleanSpeech(openMsg, "en", "Open");

            // MoveNext (Down) from -1 enters item 0
            var enter0 = model.MoveNext(loc);
            Assert.True(enter0.Moved);
            Assert.False(enter0.ChangedGroup);
            Assert.False(enter0.HitBoundary);
            Assert.Equal(0, model.CurrentGroupIndex);
            Assert.Equal(0, model.CurrentEntryIndex);
            Assert.False(model.IsOnGroupHeading);
            Assert.NotNull(model.CurrentEntry);

            // MovePrevious (Up) from 0 returns BACK to -1 (same group heading!)
            var backToHeading = model.MovePrevious(loc);
            Assert.True(backToHeading.Moved);
            Assert.False(backToHeading.ChangedGroup);
            Assert.False(backToHeading.HitBoundary);
            Assert.Equal(0, model.CurrentGroupIndex);
            Assert.Equal(-1, model.CurrentEntryIndex);
            Assert.True(model.IsOnGroupHeading);
            Assert.Null(model.CurrentEntry);
            Assert.Equal(model.FormatCurrentGroupAnnouncement(loc), backToHeading.Announcement);

            // MoveNext: -1 -> 0 -> 1; MovePrevious: 1 -> 0
            Assert.True(model.MoveNext());
            Assert.Equal(0, model.EntryIndex);
            Assert.True(model.MoveNext());
            Assert.Equal(1, model.EntryIndex);
            Assert.True(model.MovePrevious());
            Assert.Equal(0, model.EntryIndex);

            // PageDown (NextGroup) from inside a group ALWAYS lands on -1 announcing ONLY group heading + item count
            for (int expectedGroup = 1; expectedGroup < groupCount; expectedGroup++)
            {
                var nextG = model.NextGroup(loc);
                Assert.True(nextG.Moved);
                Assert.True(nextG.ChangedGroup);
                Assert.False(nextG.HitBoundary);
                Assert.Equal(expectedGroup, model.CurrentGroupIndex);
                Assert.Equal(-1, model.CurrentEntryIndex);
                Assert.True(model.IsOnGroupHeading);
                Assert.Null(model.CurrentEntry);
                Assert.Equal(model.FormatCurrentGroupAnnouncement(loc), nextG.Announcement);
                Assert.Contains(loc.T(model.Groups[expectedGroup].TitleKey), nextG.Announcement);
                Assert.Contains(model.Groups[expectedGroup].Entries.Count.ToString(), nextG.Announcement);

                // Enter first item so next PageDown verifies reset from item -> -1
                Assert.True(model.MoveNext());
                Assert.Equal(0, model.CurrentEntryIndex);
            }

            // NextGroup wraps from last group -> (0, -1)
            var wrapNextG = model.NextGroup(loc);
            Assert.True(wrapNextG.Moved);
            Assert.True(wrapNextG.ChangedGroup);
            Assert.True(wrapNextG.Wrapped);
            Assert.True(model.LastWrapped);
            Assert.Equal(0, model.CurrentGroupIndex);
            Assert.Equal(-1, model.CurrentEntryIndex);
            Assert.True(model.IsOnGroupHeading);

            // PageUp (PreviousGroup) from middle of group 0 wraps to last group heading (lastGroup, -1)
            model.MoveNext(); // 0
            Assert.False(model.LastWrapped);
            model.MoveNext(); // 1
            var wrapPrevG = model.PreviousGroup(loc);
            Assert.True(wrapPrevG.Moved);
            Assert.True(wrapPrevG.ChangedGroup);
            Assert.True(wrapPrevG.Wrapped);
            Assert.True(model.LastWrapped);
            Assert.Equal(groupCount - 1, model.CurrentGroupIndex);
            Assert.Equal(-1, model.CurrentEntryIndex);
            Assert.True(model.IsOnGroupHeading);
            Assert.Equal(model.FormatCurrentGroupAnnouncement(loc), wrapPrevG.Announcement);

            for (int expectedGroup = groupCount - 2; expectedGroup >= 0; expectedGroup--)
            {
                model.MoveNext(); // step onto item 0 before PageUp
                var prevG = model.PreviousGroup(loc);
                Assert.True(prevG.Moved);
                Assert.True(prevG.ChangedGroup);
                Assert.Equal(expectedGroup, model.CurrentGroupIndex);
                Assert.Equal(-1, model.CurrentEntryIndex);
                Assert.True(model.IsOnGroupHeading);
                Assert.Contains(model.Groups[expectedGroup].Entries.Count.ToString(), prevG.Announcement);
            }

            // Cross group boundary via MoveNext (last item of group 0 -> heading -1 of group 1)
            int lastIdxGroup0 = model.Groups[0].Entries.Count - 1;
            for (int i = 0; i <= lastIdxGroup0; i++)
            {
                Assert.True(model.MoveNext());
            }
            Assert.Equal(0, model.CurrentGroupIndex);
            Assert.Equal(lastIdxGroup0, model.CurrentEntryIndex);

            var crossForward = model.MoveNext(loc);
            Assert.True(crossForward.Moved);
            Assert.True(crossForward.ChangedGroup);
            Assert.Equal(1, model.CurrentGroupIndex);
            Assert.Equal(-1, model.CurrentEntryIndex);
            Assert.True(model.IsOnGroupHeading);
            Assert.Equal(model.FormatCurrentGroupAnnouncement(loc), crossForward.Announcement);

            // Cross group boundary via MovePrevious (heading -1 of group 1 -> last item of group 0)
            var crossBack = model.MovePrevious(loc);
            Assert.True(crossBack.Moved);
            Assert.True(crossBack.ChangedGroup);
            Assert.Equal(0, model.CurrentGroupIndex);
            Assert.Equal(lastIdxGroup0, model.CurrentEntryIndex);
            Assert.False(model.IsOnGroupHeading);

            // First() -> (0, -1); Last() -> (lastGroup, lastEntry)
            var lastRes = model.Last(loc);
            Assert.True(lastRes.Moved);
            Assert.True(lastRes.ChangedGroup);
            Assert.Equal(groupCount - 1, model.CurrentGroupIndex);
            Assert.Equal(model.Groups[groupCount - 1].Entries.Count - 1, model.CurrentEntryIndex);
            Assert.False(model.Last()); // already at last

            // MoveNext from (lastGroup, lastEntry) with WrapNavigation=true wraps to (0, -1)
            var wrapEndToStart = model.MoveNext(loc);
            Assert.True(wrapEndToStart.Moved);
            Assert.True(wrapEndToStart.ChangedGroup);
            Assert.False(wrapEndToStart.HitBoundary);
            Assert.True(wrapEndToStart.Wrapped);
            Assert.Equal(0, model.CurrentGroupIndex);
            Assert.Equal(-1, model.CurrentEntryIndex);

            // MovePrevious from (0, -1) with WrapNavigation=true wraps to (lastGroup, lastEntry)
            var wrapStartToEnd = model.MovePrevious(loc);
            Assert.True(wrapStartToEnd.Moved);
            Assert.True(wrapStartToEnd.ChangedGroup);
            Assert.False(wrapStartToEnd.HitBoundary);
            Assert.True(wrapStartToEnd.Wrapped);
            Assert.Equal(groupCount - 1, model.CurrentGroupIndex);
            Assert.Equal(model.Groups[groupCount - 1].Entries.Count - 1, model.CurrentEntryIndex);

            // First() jumps back to (0, -1)
            var firstRes = model.First(loc);
            Assert.True(firstRes.Moved);
            Assert.True(firstRes.ChangedGroup);
            Assert.Equal(0, model.CurrentGroupIndex);
            Assert.Equal(-1, model.CurrentEntryIndex);
            Assert.False(model.First()); // already at first

            // Close
            string closeMsg = model.Close(loc);
            Assert.False(model.IsOpen);
            Assert.False(model.LastHitBoundary);
            AssertCleanSpeech(closeMsg, "en", "Close");
        }

        [Fact]
        public void ReferenceBrowserModel_WrapNavigationFalse_SetsLastHitBoundaryAtTopAndBottomForItemsAndGroups()
        {
            var loc = new LocalizationManager();
            var model = new ReferenceBrowserModel { WrapNavigation = false };
            model.Open(loc);

            // At (0, -1): MovePrevious hits boundary
            var upTop = model.MovePrevious(loc);
            Assert.False(upTop.Moved);
            Assert.True(upTop.HitBoundary);
            Assert.True(model.LastHitBoundary);
            Assert.Equal(0, model.CurrentGroupIndex);
            Assert.Equal(-1, model.CurrentEntryIndex);

            // At (0, -1): PreviousGroup hits boundary
            var pgUpTop = model.PreviousGroup(loc);
            Assert.False(pgUpTop.Moved);
            Assert.True(pgUpTop.HitBoundary);
            Assert.False(pgUpTop.ChangedGroup);
            Assert.True(model.LastHitBoundary);

            // Valid MoveNext clears LastHitBoundary
            Assert.True(model.MoveNext());
            Assert.False(model.LastHitBoundary);
            Assert.Equal(0, model.CurrentEntryIndex);

            // PreviousGroup from inside group 0 also hits boundary without moving
            Assert.False(model.PreviousGroup());
            Assert.True(model.LastHitBoundary);
            Assert.Equal(0, model.CurrentGroupIndex);
            Assert.Equal(0, model.CurrentEntryIndex);

            // Jump to end (lastGroup, lastEntry)
            int lastGroup = model.Groups.Count - 1;
            int lastEntry = model.Groups[lastGroup].Entries.Count - 1;
            model.Last(loc);
            Assert.False(model.LastHitBoundary);

            // MoveNext hits bottom boundary
            var downBot = model.MoveNext(loc);
            Assert.False(downBot.Moved);
            Assert.True(downBot.HitBoundary);
            Assert.True(model.LastHitBoundary);
            Assert.Equal(lastGroup, model.CurrentGroupIndex);
            Assert.Equal(lastEntry, model.CurrentEntryIndex);

            // NextGroup hits bottom boundary
            var pgDnBot = model.NextGroup(loc);
            Assert.False(pgDnBot.Moved);
            Assert.True(pgDnBot.HitBoundary);
            Assert.False(pgDnBot.ChangedGroup);
            Assert.True(model.LastHitBoundary);
            Assert.Equal(lastGroup, model.CurrentGroupIndex);
            Assert.Equal(lastEntry, model.CurrentEntryIndex);

            // Step up clears boundary flag
            var recover = model.MovePrevious(loc);
            Assert.True(recover.Moved);
            Assert.False(recover.HitBoundary);
            Assert.False(model.LastHitBoundary);
        }

        [Theory]
        [InlineData("en")]
        [InlineData("th")]
        public void ReferenceBrowserModel_FullWalk_All25GameAnd7ModCuesPlayable_SilentAndAnnounced_CleanPunctuation(string lang)
        {
            var loc = new LocalizationManager();
            Assert.True(loc.SetLanguage(lang));

            var model = new ReferenceBrowserModel();
            Assert.Equal(9, model.Groups[0].Entries.Count); // F3 removed, F8 added
            Assert.DoesNotContain(model.Groups[0].Entries, e => e.Id == "key.f3");
            Assert.Contains(model.Groups[0].Entries, e => e.Id == "key.f8");
            Assert.Contains(model.Groups[1].Entries, e => e.Id == "key.buffer_messages");
            Assert.Contains(model.Groups[1].Entries, e => e.Id == "key.buffer_categories");
            Assert.Contains(model.Groups[1].Entries, e => e.Id == "key.buffer_first_last");
            Assert.Equal(16, model.Groups[1].Entries.Count);
            Assert.Equal(6, model.Groups[2].Entries.Count);
            Assert.Equal(10, model.Groups[3].Entries.Count);
            Assert.Contains(model.Groups[3].Entries, e => e.Id == "key.first_letter");
            // World cycle label no longer claims Comma / Period (reserved for Gameplay Message Buffer)
            string worldCycleLabel = loc.T("key.world_cycle.label");
            Assert.DoesNotContain("Comma", worldCycleLabel, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("คอมมา", worldCycleLabel, StringComparison.Ordinal);

            string openMsg = model.Open(loc);
            AssertCleanSpeech(openMsg, lang, "Open");

            // Verify catalog counts up front: 25 game ESoundName cues + 7 mod audio cues = 32
            Assert.Equal(32, SoundCueInfo.AllCues.Count);
            Assert.Equal(25, SoundCueInfo.AllCues.Count(c => !c.IsModCue && c.SoundNameId > 0));
            Assert.Equal(7, SoundCueInfo.AllCues.Count(c => c.IsModCue && c.SoundNameId == -1));
            Assert.Equal(25, SoundCueInfo.AllCues.Where(c => !c.IsModCue).Select(c => c.SoundNameId).Distinct().Count());
            Assert.Equal(7, SoundCueInfo.AllCues.Where(c => c.IsModCue).Select(c => c.ModCue).Distinct().Count());

            var playedAnnounced = new List<SoundCueInfo>();
            var playedSilent = new List<SoundCueInfo>();
            int headingCount = 0;
            int keyEntryCount = 0;
            int totalNodes = model.Groups.Count + model.Groups.Sum(g => g.Entries.Count);

            for (int step = 0; step < totalNodes; step++)
            {
                string currentAnn = model.FormatCurrentAnnouncement(loc);
                Assert.False(string.IsNullOrWhiteSpace(currentAnn));
                AssertCleanSpeech(currentAnn, lang, $"current ({model.CurrentGroupIndex},{model.CurrentEntryIndex})");

                if (model.IsOnGroupHeading)
                {
                    headingCount++;
                    Assert.Null(model.CurrentEntry);
                    SoundCueInfo? headingCue = null;
                    string hintAnn = model.Activate(loc, cue => headingCue = cue, announceCuePreview: true);
                    Assert.Null(headingCue);
                    Assert.False(string.IsNullOrWhiteSpace(hintAnn));
                    Assert.Contains(loc.T("help.browser.group_heading_hint"), hintAnn);
                    AssertCleanSpeech(hintAnn, lang, $"heading activate g={model.CurrentGroupIndex}");
                }
                else
                {
                    var current = model.CurrentEntry!;
                    SoundCueInfo? capturedAnnounced = null;
                    string announcement = model.Activate(loc, cue =>
                    {
                        capturedAnnounced = cue;
                        playedAnnounced.Add(cue);
                    }, announceCuePreview: true);

                    Assert.False(string.IsNullOrWhiteSpace(announcement));
                    AssertCleanSpeech(announcement, lang, $"activate {current.Id}");

                    if (current.IsSoundCue)
                    {
                        Assert.NotNull(capturedAnnounced);
                        Assert.Same(current.SoundCue, capturedAnnounced);
                        string expectedPrefix = lang == "en" ? "Playing" : "กำลังเล่น";
                        Assert.Contains(expectedPrefix, announcement);
                        Assert.Contains(loc.T(current.LabelKey), announcement);

                        // With announceCuePreview: false -> returns string.Empty AND still calls onPlayCue!
                        SoundCueInfo? capturedSilent = null;
                        string silentAnn = model.Activate(loc, cue =>
                        {
                            capturedSilent = cue;
                            playedSilent.Add(cue);
                        }, announceCuePreview: false);

                        Assert.Equal(string.Empty, silentAnn);
                        Assert.Same(current.SoundCue, capturedSilent);
                    }
                    else
                    {
                        Assert.Null(capturedAnnounced);
                        keyEntryCount++;
                    }
                }

                model.MoveNext();
            }

            // Returned to Group 0 Heading (0, -1) after full cycle
            Assert.Equal(0, model.CurrentGroupIndex);
            Assert.Equal(-1, model.CurrentEntryIndex);
            Assert.True(model.IsOnGroupHeading);
            Assert.Equal(7, headingCount);
            Assert.True(keyEntryCount > 0);

            // Every single one of the 25 game cues and 7 mod cues was reachable and played in both modes
            Assert.Equal(32, playedAnnounced.Count);
            Assert.Equal(32, playedSilent.Count);
            var expectedIds = new HashSet<string>(SoundCueInfo.AllCues.Select(c => c.Id), StringComparer.Ordinal);
            Assert.True(expectedIds.SetEquals(playedAnnounced.Select(c => c.Id)));
            Assert.True(expectedIds.SetEquals(playedSilent.Select(c => c.Id)));

            Assert.Contains(playedAnnounced, c => c.ModCue == ModAudioCue.BeaconTarget);
            Assert.Contains(playedAnnounced, c => c.ModCue == ModAudioCue.BeaconArrival);
            Assert.Contains(playedAnnounced, c => c.ModCue == ModAudioCue.UiBoundary);
            Assert.Contains(playedAnnounced, c => c.ModCue == ModAudioCue.NotificationPing);
            Assert.Contains(playedAnnounced, c => c.ModCue == ModAudioCue.UiWrap);
            Assert.Contains(playedAnnounced, c => c.ModCue == ModAudioCue.UiActivate);
            Assert.Contains(playedAnnounced, c => c.ModCue == ModAudioCue.UiClose);

            string closeMsg = model.Close(loc);
            AssertCleanSpeech(closeMsg, lang, "Close");
        }

        [Fact]
        public void ReferenceBrowserModel_InvalidConstructorArgs_Throw()
        {
            Assert.Throws<ArgumentNullException>(() => new ReferenceBrowserModel(null!));
            Assert.Throws<ArgumentException>(() => new ReferenceBrowserModel(Array.Empty<ReferenceGroup>()));
            Assert.Throws<ArgumentException>(() => new ReferenceBrowserModel(new[]
            {
                new ReferenceGroup("empty", "help.group.global", Array.Empty<ReferenceEntry>())
            }));
        }

        [Theory]
        [InlineData("en")]
        [InlineData("th")]
        public void ReferenceBrowserModel_All8GranularToggleCombinations_AreCleanAndRespectFlags(string lang)
        {
            var loc = new LocalizationManager();
            Assert.True(loc.SetLanguage(lang));
            var model = new ReferenceBrowserModel();

            for (int mask = 0; mask < 8; mask++)
            {
                bool showPos = (mask & 1) != 0;
                bool showDesc = (mask & 2) != 0;
                bool showHint = (mask & 4) != 0;
                model.AnnouncePositions = showPos;
                model.AnnounceDescriptions = showDesc;
                model.AnnounceHints = showHint;

                string openMsg = model.Open(loc);
                AssertCleanSpeech(openMsg, lang, $"open mask={mask}");
                if (!showHint) Assert.DoesNotContain("Page Down", openMsg);
                if (!showPos) Assert.DoesNotContain(lang == "en" ? "group 1 of 7" : "หมวดหมู่ 1 จาก 7", openMsg);

                int totalNodes = model.Groups.Count + model.Groups.Sum(g => g.Entries.Count);
                for (int i = 0; i < totalNodes; i++)
                {
                    string ann = model.FormatCurrentAnnouncement(loc);
                    Assert.False(string.IsNullOrWhiteSpace(ann));
                    AssertCleanSpeech(ann, lang, $"node ({model.CurrentGroupIndex},{model.CurrentEntryIndex}) mask={mask}");

                    if (model.IsOnGroupHeading)
                    {
                        string groupPosMarker = lang == "en" ? "group " : "หมวดหมู่ ";
                        if (showPos) Assert.Contains(groupPosMarker, ann, StringComparison.Ordinal);
                        else Assert.DoesNotContain(groupPosMarker, ann, StringComparison.Ordinal);

                        string headingAct = model.Activate(loc);
                        AssertCleanSpeech(headingAct, lang, $"headingAct mask={mask}");
                        if (showHint) Assert.Contains(loc.T("help.browser.group_heading_hint"), headingAct, StringComparison.Ordinal);
                        else Assert.DoesNotContain(loc.T("help.browser.group_heading_hint"), headingAct, StringComparison.Ordinal);
                    }
                    else
                    {
                        var entry = model.CurrentEntry!;
                        string descText = loc.T(entry.DescriptionKey);
                        if (showDesc) Assert.Contains(descText, ann, StringComparison.Ordinal);
                        else Assert.DoesNotContain(descText, ann, StringComparison.Ordinal);

                        string itemPosText = loc.T("help.browser.item_position", model.CurrentEntryIndex + 1, model.CurrentGroup.Entries.Count);
                        if (showPos) Assert.Contains(itemPosText, ann, StringComparison.Ordinal);
                        else Assert.DoesNotContain(itemPosText, ann, StringComparison.Ordinal);

                        if (entry.IsSoundCue)
                        {
                            string cueHint = loc.T("help.browser.cue_hint");
                            if (showHint) Assert.Contains(cueHint, ann, StringComparison.Ordinal);
                            else Assert.DoesNotContain(cueHint, ann, StringComparison.Ordinal);
                        }
                    }

                    model.MoveNext();
                }
            }
        }

        [Fact]
        public void ReferenceBrowserModel_SingleItemGroup_UsesSingularLabel()
        {
            var loc = new LocalizationManager();
            var single = new ReferenceBrowserModel(new[]
            {
                new ReferenceGroup("one", "help.group.global", new[] { new ReferenceEntry("k1", "key.f1.label", "key.f1.desc") })
            });
            single.Open(loc);
            string withPos = single.FormatCurrentGroupAnnouncement(loc);
            Assert.Contains("1 item", withPos);
            Assert.DoesNotContain("1 items", withPos);
            Assert.Contains("group 1 of 1", withPos);

            single.AnnouncePositions = false;
            string noPos = single.FormatCurrentGroupAnnouncement(loc);
            Assert.Contains("1 item", noPos);
            Assert.DoesNotContain("group 1 of 1", noPos);
        }

        [Theory]
        [InlineData("en")]
        [InlineData("th")]
        public void MenuScreens_ContextHelp_MentionHomeAndEnd(string lang)
        {
            var loc = new LocalizationManager();
            Assert.True(loc.SetLanguage(lang));
            ScreenId[] menuScreens =
            {
                ScreenId.MainMenu, ScreenId.Settings, ScreenId.SaveResetModal, ScreenId.Credits,
                ScreenId.DemoLetters, ScreenId.Inventory, ScreenId.Map, ScreenId.Quests,
                ScreenId.InGamePauseSettings, ScreenId.Upgrades, ScreenId.Shop, ScreenId.InteractionPopup,
                ScreenId.FarmCow, ScreenId.HelpBrowser, ScreenId.ModSettings, ScreenId.WorldScanner
            };

            foreach (ScreenId screen in menuScreens)
            {
                string help = HelpRegistry.GetContextHelp(screen, loc);
                Assert.Contains("Home", help);
                Assert.Contains("End", help);
                AssertCleanSpeech(help, lang, $"HomeEnd {screen}");
            }
        }

        private static void AssertCleanSpeech(string text, string lang, string context)
        {
            Assert.False(AccidentalDoublePeriodRegex.IsMatch(text), $"Accidental double period in {lang} ({context}): '{text}'");
            Assert.False(RedundantPeriodAfterPunctRegex.IsMatch(text), $"Redundant period after punctuation in {lang} ({context}): '{text}'");
            if (lang == "th")
            {
                Assert.False(StrayThaiPeriodRegex.IsMatch(text), $"Stray ASCII period in TH ({context}): '{text}'");
            }
        }
    }
}
