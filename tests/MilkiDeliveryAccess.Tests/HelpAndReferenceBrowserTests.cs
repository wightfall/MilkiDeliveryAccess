using System;
using System.Collections.Generic;
using System.Linq;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class HelpAndReferenceBrowserTests
    {
        [Theory]
        [InlineData("en")]
        [InlineData("th")]
        public void EveryScreenId_HasNonEmptyScreenNameAndContextHelp(string language)
        {
            var loc = new LocalizationManager();
            Assert.True(loc.SetLanguage(language));

            var allScreens = (ScreenId[])Enum.GetValues(typeof(ScreenId));
            Assert.True(allScreens.Length >= 22);

            foreach (ScreenId screen in allScreens)
            {
                string nameKey = HelpRegistry.GetScreenNameKey(screen);
                string helpKey = HelpRegistry.GetHelpBodyKey(screen);

                string screenName = HelpRegistry.GetScreenName(screen, loc);
                string body = loc.T(helpKey);
                string fullHelp = HelpRegistry.GetContextHelp(screen, loc);

                Assert.False(string.IsNullOrWhiteSpace(screenName), $"Blank screen name for {screen} ({language})");
                Assert.NotEqual(nameKey, screenName);

                Assert.False(string.IsNullOrWhiteSpace(body), $"Blank help body for {screen} ({language})");
                Assert.NotEqual(helpKey, body);

                Assert.Contains(screenName, fullHelp);
                Assert.Contains(body, fullHelp);
            }
        }

        [Fact]
        public void ReferenceBrowserModel_AllDefaultGroupsAndEntries_ResolveInEnAndTh()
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

                    foreach (var entry in group.Entries)
                    {
                        string label = loc.T(entry.LabelKey);
                        string desc = loc.T(entry.DescriptionKey);
                        Assert.False(string.IsNullOrWhiteSpace(label));
                        Assert.False(string.IsNullOrWhiteSpace(desc));
                        Assert.NotEqual(entry.LabelKey, label);
                        Assert.NotEqual(entry.DescriptionKey, desc);
                    }
                }
            }
        }

        [Fact]
        public void ReferenceBrowserModel_PageDownPageUpMoveNextPreviousFirstLast_NavigateAccurately()
        {
            var loc = new LocalizationManager();
            var model = new ReferenceBrowserModel();
            int groupCount = model.Groups.Count;
            Assert.Equal(7, groupCount);

            // Open resets position to (0, 0)
            string openMsg = model.Open(loc);
            Assert.True(model.IsOpen);
            Assert.Equal(0, model.GroupIndex);
            Assert.Equal(0, model.EntryIndex);
            Assert.False(string.IsNullOrWhiteSpace(openMsg));

            // Move inside first group
            Assert.False(model.MoveNext());
            Assert.Equal(0, model.GroupIndex);
            Assert.Equal(1, model.EntryIndex);

            // Page Down (NextGroup) jumps to entry 0 of every subsequent group and wraps back to 0
            for (int expectedGroup = 1; expectedGroup < groupCount; expectedGroup++)
            {
                model.NextGroup();
                Assert.Equal(expectedGroup, model.GroupIndex);
                Assert.Equal(0, model.EntryIndex);
            }
            model.NextGroup(); // wrap from last group -> 0
            Assert.Equal(0, model.GroupIndex);
            Assert.Equal(0, model.EntryIndex);

            // Page Up (PreviousGroup) wraps from 0 -> last group, and steps backward resetting EntryIndex to 0
            model.Last();
            Assert.Equal(model.Groups[0].Entries.Count - 1, model.EntryIndex);

            model.PreviousGroup();
            Assert.Equal(groupCount - 1, model.GroupIndex);
            Assert.Equal(0, model.EntryIndex);

            for (int expectedGroup = groupCount - 2; expectedGroup >= 0; expectedGroup--)
            {
                model.PreviousGroup();
                Assert.Equal(expectedGroup, model.GroupIndex);
                Assert.Equal(0, model.EntryIndex);
            }

            // First & Last within current group
            model.Last();
            int lastIdx = model.CurrentGroup.Entries.Count - 1;
            Assert.Equal(lastIdx, model.EntryIndex);

            // MoveNext at end of group crosses into next group (returns true)
            Assert.True(model.MoveNext());
            Assert.Equal(1, model.GroupIndex);
            Assert.Equal(0, model.EntryIndex);

            // MovePrevious at start of group crosses back to last entry of previous group (returns true)
            Assert.True(model.MovePrevious());
            Assert.Equal(0, model.GroupIndex);
            Assert.Equal(lastIdx, model.EntryIndex);

            model.First();
            Assert.Equal(0, model.EntryIndex);

            // MovePrevious at (0, 0) wraps to last entry of last group
            Assert.True(model.MovePrevious());
            Assert.Equal(groupCount - 1, model.GroupIndex);
            Assert.Equal(model.Groups[groupCount - 1].Entries.Count - 1, model.EntryIndex);

            // Close
            string closeMsg = model.Close(loc);
            Assert.False(model.IsOpen);
            Assert.False(string.IsNullOrWhiteSpace(closeMsg));
        }

        [Fact]
        public void ReferenceBrowserModel_Activate_InvokesCallbackWithExactSoundCueForAll25GameAnd4ModCues()
        {
            var loc = new LocalizationManager();
            var model = new ReferenceBrowserModel();
            model.Open(loc);

            // Verify catalog counts up front: 25 game ESoundName cues + 4 mod audio cues = 29
            Assert.Equal(29, SoundCueInfo.AllCues.Count);
            Assert.Equal(25, SoundCueInfo.AllCues.Count(c => !c.IsModCue && c.SoundNameId > 0));
            Assert.Equal(4, SoundCueInfo.AllCues.Count(c => c.IsModCue && c.SoundNameId == -1));
            Assert.Equal(25, SoundCueInfo.AllCues.Where(c => !c.IsModCue).Select(c => c.SoundNameId).Distinct().Count());
            Assert.Equal(4, SoundCueInfo.AllCues.Where(c => c.IsModCue).Select(c => c.ModCue).Distinct().Count());

            var playedCues = new List<SoundCueInfo>();
            int totalEntries = model.Groups.Sum(g => g.Entries.Count);
            int keyEntryCount = 0;

            for (int step = 0; step < totalEntries; step++)
            {
                var current = model.CurrentEntry;
                SoundCueInfo? captured = null;
                string announcement = model.Activate(loc, cue =>
                {
                    captured = cue;
                    playedCues.Add(cue);
                });

                Assert.False(string.IsNullOrWhiteSpace(announcement));
                if (current.IsSoundCue)
                {
                    Assert.NotNull(captured);
                    Assert.Same(current.SoundCue, captured);
                }
                else
                {
                    Assert.Null(captured);
                    keyEntryCount++;
                }

                model.MoveNext();
            }

            // Returned to starting position after full cycle
            Assert.Equal(0, model.GroupIndex);
            Assert.Equal(0, model.EntryIndex);
            Assert.True(keyEntryCount > 0);

            // Every single one of the 25 game cues and 4 mod cues was reachable and played
            Assert.Equal(29, playedCues.Count);
            var expectedIds = new HashSet<string>(SoundCueInfo.AllCues.Select(c => c.Id), StringComparer.Ordinal);
            var playedIds = new HashSet<string>(playedCues.Select(c => c.Id), StringComparer.Ordinal);
            Assert.True(expectedIds.SetEquals(playedIds));

            // Spot-check all 4 mod audio cues are present
            Assert.Contains(playedCues, c => c.ModCue == ModAudioCue.BeaconTarget);
            Assert.Contains(playedCues, c => c.ModCue == ModAudioCue.BeaconArrival);
            Assert.Contains(playedCues, c => c.ModCue == ModAudioCue.UiBoundary);
            Assert.Contains(playedCues, c => c.ModCue == ModAudioCue.NotificationPing);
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
    }
}
