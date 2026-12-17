using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using MilkiDeliveryAccess.Core.Help;
using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Navigation;
using MilkiDeliveryAccess.Core.Settings;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class ModSettingsTests
    {
        private static readonly Regex AccidentalDoublePeriodRegex = new Regex(@"(?<!\.)\.\.(?!\.)", RegexOptions.Compiled);
        private static readonly Regex RedundantPeriodAfterPunctRegex = new Regex(@"[!?:;,]\s*\.(?!\.)", RegexOptions.Compiled);
        private static readonly Regex StrayThaiPeriodRegex = new Regex(@"(?<!\.)(?<!\sน)(?<!^น)\.(?=\s|$)", RegexOptions.Compiled);

        [Fact]
        public void ModSettingsData_Defaults_MatchV130Specification()
        {
            var d = ModSettingsData.CreateDefaults();

            // Group 1 — General & Speech (21 stored properties)
            Assert.Equal("en", d.Language);
            Assert.True(d.ShowStartupDemoNotice);
            Assert.True(d.InterruptOnNavigation);
            Assert.True(d.AnnounceSoundCuePreview);
            Assert.True(d.AutoReadTooltips);
            Assert.True(d.AutoReadScreenTransitions);
            Assert.True(d.AnnounceRoles);
            Assert.True(d.AnnouncePositions);
            Assert.True(d.AnnounceModDescriptions);
            Assert.True(d.AnnounceModHints);
            Assert.True(d.AnnounceGameDescriptions);
            Assert.True(d.AnnounceQuestRewards);
            Assert.True(d.AnnounceResourceChanges);
            Assert.True(d.AnnounceVisualCues);
            Assert.True(d.AnnounceRolesAndPositions); // Backward-compat computed helper
            Assert.True(d.EffectiveAnnounceRoles);
            Assert.True(d.EffectiveAnnouncePositions);
            Assert.True(d.EffectiveAnnounceModDescriptions);
            Assert.True(d.EffectiveAnnounceModHints);
            Assert.True(d.EffectiveAnnounceGameDescriptions);
            Assert.True(d.AnnounceTravelMilestones);
            Assert.Equal(50, d.TravelMilestoneMeters);
            Assert.True(d.AutoEnableAutoClickAnimals);
            Assert.False(d.ConciseSpeech);
            Assert.False(d.EnableShiftTabNavigation); // Steam Overlay safe default!
            Assert.False(d.DebugLogging);
            Assert.False(d.EnableDebugCommands); // Opt-in default!

            // Group 2 — Menus, Wrapping, World Scanner & Message Buffer (6 stored properties)
            Assert.True(d.WrapMenus);
            Assert.True(d.FirstLetterNavigation);
            Assert.True(d.ScannerEnabled);
            Assert.Equal(ScannerCategory.All, d.ScannerCategory);
            Assert.True(d.AutoAnnouncePassingObjects);
            Assert.True(d.BufferEnabled);

            // Group 3 — Audio & Sound Cue Volumes (17 stored properties; raised audible defaults)
            Assert.Equal(0.85f, d.MasterCueVolume, 4);
            Assert.True(d.BeaconEnabled);
            Assert.True(d.BeaconTargetEnabled);
            Assert.Equal(0.80f, d.BeaconTargetVolume, 4);
            Assert.True(d.BeaconArrivalEnabled);
            Assert.Equal(0.90f, d.BeaconArrivalVolume, 4);
            Assert.True(d.UiBoundaryEnabled);
            Assert.Equal(0.80f, d.UiBoundaryVolume, 4);
            Assert.True(d.UiWrapEnabled);
            Assert.Equal(0.80f, d.UiWrapVolume, 4);
            Assert.True(d.UiActivateEnabled);
            Assert.Equal(0.75f, d.UiActivateVolume, 4);
            Assert.True(d.UiCloseEnabled);
            Assert.Equal(0.75f, d.UiCloseVolume, 4);
            Assert.True(d.NotificationPingEnabled);
            Assert.Equal(0.90f, d.NotificationPingVolume, 4);
            Assert.Equal(0.90f, d.GameCuePreviewVolume, 4);

            Assert.Equal(new[] { 25, 50, 100 }, ModSettingsData.TravelMilestoneOptions);
            Assert.Equal(5, ModSettingsData.VolumeStepPercent);
            Assert.Equal(0.05f, ModSettingsData.VolumeStep, 4);
        }

        [Fact]
        public void ModSettingsData_CloneAndResetToDefaults_HandleAll43Properties()
        {
            var mutated = CreateFullyMutatedSettings();
            var clone = mutated.Clone();

            Assert.NotSame(mutated, clone);
            AssertSettingsEqual(mutated, clone);

            // Mutating clone must not affect original
            clone.Language = "fr";
            clone.MasterCueVolume = 0.10f;
            clone.WrapMenus = true;
            Assert.Equal("th", mutated.Language);
            Assert.Equal(0.45f, mutated.MasterCueVolume, 4);
            Assert.False(mutated.WrapMenus);

            // ResetToDefaults restores every single property
            mutated.ResetToDefaults();
            AssertSettingsEqual(ModSettingsData.CreateDefaults(), mutated);
        }

        [Fact]
        public void ModSettingsData_Normalize_ClampsVolumesLanguageMilestonesAndCategory()
        {
            var s = new ModSettingsData
            {
                Language = "  TH  ",
                TravelMilestoneMeters = 10,
                ScannerCategory = (ScannerCategory)999,
                MasterCueVolume = 2.5f,
                BeaconTargetVolume = -0.3f,
                BeaconArrivalVolume = float.NaN,
                UiBoundaryVolume = 1.01f,
                UiWrapVolume = 3.0f,
                UiActivateVolume = -0.5f,
                UiCloseVolume = float.NaN,
                NotificationPingVolume = -100f,
                GameCuePreviewVolume = 0.55f
            };

            s.Normalize();

            Assert.Equal("th", s.Language);
            Assert.Equal(25, s.TravelMilestoneMeters);
            Assert.Equal(ScannerCategory.All, s.ScannerCategory);
            Assert.Equal(1.0f, s.MasterCueVolume, 4);
            Assert.Equal(0.0f, s.BeaconTargetVolume, 4);
            Assert.Equal(0.0f, s.BeaconArrivalVolume, 4);
            Assert.Equal(1.0f, s.UiBoundaryVolume, 4);
            Assert.Equal(1.0f, s.UiWrapVolume, 4);
            Assert.Equal(0.0f, s.UiActivateVolume, 4);
            Assert.Equal(0.0f, s.UiCloseVolume, 4);
            Assert.Equal(0.0f, s.NotificationPingVolume, 4);
            Assert.Equal(0.55f, s.GameCuePreviewVolume, 4);

            // Blank language falls back to "en"
            s.Language = "   ";
            s.Normalize();
            Assert.Equal("en", s.Language);

            // Travel milestone rounding buckets
            Assert.Equal(25, ModSettingsData.NormalizeTravelMilestoneMeters(0));
            Assert.Equal(25, ModSettingsData.NormalizeTravelMilestoneMeters(37));
            Assert.Equal(50, ModSettingsData.NormalizeTravelMilestoneMeters(38));
            Assert.Equal(50, ModSettingsData.NormalizeTravelMilestoneMeters(75));
            Assert.Equal(100, ModSettingsData.NormalizeTravelMilestoneMeters(76));
            Assert.Equal(100, ModSettingsData.NormalizeTravelMilestoneMeters(500));

            // Percent conversion helpers
            Assert.Equal(0, ModSettingsData.ToPercent(-0.2f));
            Assert.Equal(0, ModSettingsData.ToPercent(float.NaN));
            Assert.Equal(70, ModSettingsData.ToPercent(0.70f));
            Assert.Equal(100, ModSettingsData.ToPercent(1.5f));
            Assert.Equal(0.0f, ModSettingsData.FromPercent(-10), 4);
            Assert.Equal(0.35f, ModSettingsData.FromPercent(35), 4);
            Assert.Equal(1.0f, ModSettingsData.FromPercent(150), 4);
        }

        [Fact]
        public void ModSettingsData_GetEffectiveCueVolumes_RespectMasterAndIndividualToggles()
        {
            var s = new ModSettingsData
            {
                MasterCueVolume = 0.50f,
                BeaconEnabled = true,
                BeaconTargetEnabled = true,
                BeaconTargetVolume = 0.60f,
                BeaconArrivalEnabled = true,
                BeaconArrivalVolume = 0.80f,
                UiBoundaryEnabled = true,
                UiBoundaryVolume = 0.40f,
                UiWrapEnabled = true,
                UiWrapVolume = 0.80f,
                UiActivateEnabled = true,
                UiActivateVolume = 0.70f,
                UiCloseEnabled = true,
                UiCloseVolume = 0.50f,
                NotificationPingEnabled = true,
                NotificationPingVolume = 1.00f,
                GameCuePreviewVolume = 0.90f
            };

            Assert.Equal(0.30f, s.GetEffectiveCueVolume(ModAudioCue.BeaconTarget), 4);
            Assert.Equal(0.40f, s.GetEffectiveCueVolume(ModAudioCue.BeaconArrival), 4);
            Assert.Equal(0.20f, s.GetEffectiveCueVolume(ModAudioCue.UiBoundary), 4);
            Assert.Equal(0.40f, s.GetEffectiveCueVolume(ModAudioCue.UiWrap), 4);
            Assert.Equal(0.35f, s.GetEffectiveCueVolume(ModAudioCue.UiActivate), 4);
            Assert.Equal(0.25f, s.GetEffectiveCueVolume(ModAudioCue.UiClose), 4);
            Assert.Equal(0.50f, s.GetEffectiveCueVolume(ModAudioCue.NotificationPing), 4);
            Assert.Equal(0.0f, s.GetEffectiveCueVolume(ModAudioCue.None), 4);
            Assert.Equal(0.45f, s.GetEffectiveGameCuePreviewVolume(), 4);

            // Disabling individual new UI cue toggles silences only those cues
            s.UiWrapEnabled = false;
            s.UiActivateEnabled = false;
            s.UiCloseEnabled = false;
            Assert.Equal(0f, s.GetEffectiveCueVolume(ModAudioCue.UiWrap), 4);
            Assert.Equal(0f, s.GetEffectiveCueVolume(ModAudioCue.UiActivate), 4);
            Assert.Equal(0f, s.GetEffectiveCueVolume(ModAudioCue.UiClose), 4);

            // Disabling BeaconEnabled silences BOTH beacon cues while leaving UI/notification cues active
            s.BeaconEnabled = false;
            Assert.Equal(0f, s.GetEffectiveCueVolume(ModAudioCue.BeaconTarget), 4);
            Assert.Equal(0f, s.GetEffectiveCueVolume(ModAudioCue.BeaconArrival), 4);
            Assert.Equal(0.20f, s.GetEffectiveCueVolume(ModAudioCue.UiBoundary), 4);
            Assert.Equal(0.50f, s.GetEffectiveCueVolume(ModAudioCue.NotificationPing), 4);

            // Re-enable master beacon, disable individual cue toggles
            s.BeaconEnabled = true;
            s.BeaconTargetEnabled = false;
            s.BeaconArrivalEnabled = false;
            s.UiBoundaryEnabled = false;
            s.NotificationPingEnabled = false;
            Assert.Equal(0f, s.GetEffectiveCueVolume(ModAudioCue.BeaconTarget), 4);
            Assert.Equal(0f, s.GetEffectiveCueVolume(ModAudioCue.BeaconArrival), 4);
            Assert.Equal(0f, s.GetEffectiveCueVolume(ModAudioCue.UiBoundary), 4);
            Assert.Equal(0f, s.GetEffectiveCueVolume(ModAudioCue.NotificationPing), 4);
            // Game cue preview volume is still unaffected by individual mod cue toggles
            Assert.Equal(0.45f, s.GetEffectiveGameCuePreviewVolume(), 4);

            // Setting MasterCueVolume to 0 silences everything including game cue previews
            s.BeaconTargetEnabled = true;
            s.UiBoundaryEnabled = true;
            s.MasterCueVolume = 0f;
            Assert.Equal(0f, s.GetEffectiveCueVolume(ModAudioCue.BeaconTarget), 4);
            Assert.Equal(0f, s.GetEffectiveCueVolume(ModAudioCue.UiBoundary), 4);
            Assert.Equal(0f, s.GetEffectiveGameCuePreviewVolume(), 4);
        }

        [Fact]
        public void ModSettingsData_GranularToggles_AreIndependent_AndCompatHelperWorks()
        {
            var s = ModSettingsData.CreateDefaults();
            s.AnnouncePositions = false;
            Assert.True(s.AnnounceRoles);
            Assert.False(s.AnnouncePositions);
            Assert.False(s.AnnounceRolesAndPositions);
            Assert.True(s.EffectiveAnnounceRoles);
            Assert.False(s.EffectiveAnnouncePositions);

            var copy = s.Clone();
            Assert.True(copy.AnnounceRoles);
            Assert.False(copy.AnnouncePositions);

            s.AnnounceRolesAndPositions = true;
            Assert.True(s.AnnounceRoles);
            Assert.True(s.AnnouncePositions);

            s.AnnounceRolesAndPositions = false;
            Assert.False(s.AnnounceRoles);
            Assert.False(s.AnnouncePositions);

            // ConciseSpeech acts as master shorthand over Effective* without mutating underlying prefs
            s.ResetToDefaults();
            s.ConciseSpeech = true;
            Assert.True(s.AnnounceRoles && s.AnnouncePositions && s.AnnounceModDescriptions && s.AnnounceModHints && s.AnnounceGameDescriptions);
            Assert.False(s.EffectiveAnnounceRoles);
            Assert.False(s.EffectiveAnnouncePositions);
            Assert.False(s.EffectiveAnnounceModDescriptions);
            Assert.False(s.EffectiveAnnounceModHints);
            Assert.False(s.EffectiveAnnounceGameDescriptions);
        }

        [Fact]
        public void ModSettingsMenuModel_Has4GroupsAnd44Items_AllLocalizedCleanlyInEnAndTh()
        {
            var loc = new LocalizationManager();
            var model = new ModSettingsMenuModel();

            Assert.Equal(4, model.Groups.Count);
            Assert.Equal(new[] { "general", "navigation", "audio", "reset" }, model.Groups.Select(g => g.Id).ToArray());
            Assert.Equal(21, model.Groups[0].Items.Count);
            Assert.Equal(8, model.Groups[1].Items.Count);
            Assert.Equal(17, model.Groups[2].Items.Count);
            Assert.Single(model.Groups[3].Items);
            Assert.Equal(47, model.Groups.Sum(g => g.Items.Count));

            // Unique item IDs
            var allIds = model.Groups.SelectMany(g => g.Items).Select(i => i.Id).ToList();
            Assert.Equal(47, allIds.Distinct(StringComparer.Ordinal).Count());
            Assert.Contains("show_startup_demo_notice", allIds);
            Assert.True(model.Settings.ShowStartupDemoNotice);
            Assert.Contains("announce_first_letter_no_match", allIds);
            Assert.Contains("arrow_key_line_reading", allIds);
            Assert.False(model.Settings.AnnounceFirstLetterNoMatch);
            Assert.True(model.Settings.ArrowKeyLineReading);
            Assert.Contains("announce_roles", allIds);
            Assert.Contains("announce_positions", allIds);
            Assert.Contains("announce_mod_descriptions", allIds);
            Assert.Contains("announce_mod_hints", allIds);
            Assert.Contains("announce_game_descriptions", allIds);
            Assert.Contains("announce_quest_rewards", allIds);
            Assert.Contains("announce_resource_changes", allIds);
            Assert.Contains("announce_visual_cues", allIds);
            Assert.Contains("first_letter_navigation", allIds);
            Assert.Contains("enable_debug_commands", allIds);
            Assert.Contains("buffer_enabled", allIds);
            Assert.Contains("ui_wrap_enabled", allIds);
            Assert.Contains("ui_wrap_volume", allIds);
            Assert.Contains("ui_activate_enabled", allIds);
            Assert.Contains("ui_activate_volume", allIds);
            Assert.Contains("ui_close_enabled", allIds);
            Assert.Contains("ui_close_volume", allIds);
            Assert.DoesNotContain("announce_roles_and_positions", allIds);

            foreach (string lang in new[] { "en", "th" })
            {
                Assert.True(loc.SetLanguage(lang));
                string openMsg = model.Open(loc);
                AssertCleanSpeech(openMsg, lang, "Open");

                int totalNodes = model.Groups.Count + model.Groups.Sum(g => g.Items.Count);
                Assert.Equal(51, totalNodes);

                for (int step = 0; step < totalNodes; step++)
                {
                    string current = model.FormatCurrentAnnouncement(loc);
                    Assert.False(string.IsNullOrWhiteSpace(current));
                    AssertCleanSpeech(current, lang, $"node ({model.CurrentGroupIndex},{model.CurrentEntryIndex})");

                    if (model.IsOnGroupHeading)
                    {
                        string title = loc.T(model.CurrentGroup.TitleKey);
                        Assert.NotEqual(model.CurrentGroup.TitleKey, title);
                        Assert.Contains(title, current);
                        Assert.Contains(model.CurrentGroup.Items.Count.ToString(), current);
                    }
                    else
                    {
                        var item = model.CurrentItem!;
                        Assert.NotEqual(item.LabelKey, loc.T(item.LabelKey));
                        Assert.NotEqual(item.DescriptionKey, loc.T(item.DescriptionKey));
                    }

                    model.MoveNext(loc);
                }

                // Back at (0, -1) after full cycle with default WrapMenus = true
                Assert.Equal(0, model.CurrentGroupIndex);
                Assert.Equal(-1, model.CurrentEntryIndex);
                Assert.True(model.IsOnGroupHeading);

                string closeMsg = model.Close(loc);
                Assert.False(model.IsOpen);
                AssertCleanSpeech(closeMsg, lang, "Close");
            }
        }

        [Fact]
        public void ModSettingsMenuModel_GroupHeadingNavigation_PageUpPageDownUpDownAndWrap()
        {
            var loc = new LocalizationManager();
            var model = new ModSettingsMenuModel();

            string opened = model.Open(loc);
            Assert.True(model.IsOpen);
            Assert.Equal(0, model.CurrentGroupIndex);
            Assert.Equal(-1, model.CurrentEntryIndex);
            Assert.True(model.IsOnGroupHeading);
            Assert.Null(model.CurrentItem);
            Assert.False(model.LastHitBoundary);
            Assert.Contains("21", opened, StringComparison.Ordinal);

            // Down enters first setting (0)
            var r1 = model.MoveNext(loc);
            Assert.True(r1.Moved);
            Assert.False(r1.ChangedGroup);
            Assert.False(r1.HitBoundary);
            Assert.Equal(0, model.CurrentGroupIndex);
            Assert.Equal(0, model.CurrentEntryIndex);
            Assert.False(model.IsOnGroupHeading);
            Assert.Equal("language", model.CurrentItem!.Id);

            // Up from 0 returns BACK to Group Heading (-1)
            var r2 = model.MovePrevious(loc);
            Assert.True(r2.Moved);
            Assert.False(r2.ChangedGroup);
            Assert.Equal(0, model.CurrentGroupIndex);
            Assert.Equal(-1, model.CurrentEntryIndex);
            Assert.True(model.IsOnGroupHeading);
            Assert.Null(model.CurrentItem);
            Assert.Equal(model.FormatCurrentGroupAnnouncement(loc), r2.Announcement);

            // Step into item 2, then PageDown (NextGroup) -> ALWAYS lands on heading (-1) with item count
            model.MoveNext(loc); // 0
            model.MoveNext(loc); // 1
            model.MoveNext(loc); // 2
            Assert.Equal(2, model.CurrentEntryIndex);

            for (int g = 1; g < model.Groups.Count; g++)
            {
                var nextG = model.NextGroup(loc);
                Assert.True(nextG.Moved);
                Assert.True(nextG.ChangedGroup);
                Assert.False(nextG.HitBoundary);
                Assert.Equal(g, model.CurrentGroupIndex);
                Assert.Equal(-1, model.CurrentEntryIndex);
                Assert.True(model.IsOnGroupHeading);
                Assert.Equal(model.FormatCurrentGroupAnnouncement(loc), nextG.Announcement);
                Assert.Contains(model.Groups[g].Items.Count.ToString(), nextG.Announcement);
            }

            // Wrap NextGroup from last group (3) -> (0, -1)
            var wrapG = model.NextGroup(loc);
            Assert.True(wrapG.Moved);
            Assert.True(wrapG.ChangedGroup);
            Assert.True(wrapG.Wrapped);
            Assert.True(model.LastWrapped);
            Assert.Equal(0, model.CurrentGroupIndex);
            Assert.Equal(-1, model.CurrentEntryIndex);

            // Enter item 0 of group 0, then PageUp (PreviousGroup) -> wraps to last group heading (3, -1)
            model.MoveNext(loc);
            Assert.False(model.LastWrapped);
            Assert.Equal(0, model.CurrentEntryIndex);
            var prevG = model.PreviousGroup(loc);
            Assert.True(prevG.Moved);
            Assert.True(prevG.ChangedGroup);
            Assert.True(prevG.Wrapped);
            Assert.Equal(3, model.CurrentGroupIndex);
            Assert.Equal(-1, model.CurrentEntryIndex);
            Assert.True(model.IsOnGroupHeading);
            Assert.Contains("1", prevG.Announcement);

            // Step into audio group (2), verify MovePrevious from (3, -1) lands on last item of group 2
            var toAudioLast = model.MovePrevious(loc);
            Assert.True(toAudioLast.Moved);
            Assert.True(toAudioLast.ChangedGroup);
            Assert.False(toAudioLast.Wrapped);
            Assert.Equal(2, model.CurrentGroupIndex);
            Assert.Equal(16, model.CurrentEntryIndex);
            Assert.Equal("game_cue_preview_volume", model.CurrentItem!.Id);

            // MoveNext from last item of group 2 lands on heading (3, -1)
            var backToResetHeading = model.MoveNext(loc);
            Assert.True(backToResetHeading.Moved);
            Assert.True(backToResetHeading.ChangedGroup);
            Assert.Equal(3, model.CurrentGroupIndex);
            Assert.Equal(-1, model.CurrentEntryIndex);

            // First & Last + MoveNext/MovePrevious Wrapped flags
            var lastRes = model.Last(loc);
            Assert.True(lastRes.Moved);
            Assert.Equal(3, model.CurrentGroupIndex);
            Assert.Equal(0, model.CurrentEntryIndex);
            Assert.Equal("reset_defaults", model.CurrentItem!.Id);

            var wrapForward = model.MoveNext(loc);
            Assert.True(wrapForward.Moved);
            Assert.True(wrapForward.Wrapped);
            Assert.Equal(0, model.CurrentGroupIndex);
            Assert.Equal(-1, model.CurrentEntryIndex);

            var wrapBack = model.MovePrevious(loc);
            Assert.True(wrapBack.Moved);
            Assert.True(wrapBack.Wrapped);
            Assert.Equal(3, model.CurrentGroupIndex);
            Assert.Equal(0, model.CurrentEntryIndex);

            var firstRes = model.First(loc);
            Assert.True(firstRes.Moved);
            Assert.True(firstRes.ChangedGroup);
            Assert.Equal(0, model.CurrentGroupIndex);
            Assert.Equal(-1, model.CurrentEntryIndex);

            // WrapMenus = false: boundary checks for item stepping AND group jumps
            model.Settings.WrapMenus = false;

            var topUp = model.MovePrevious(loc);
            Assert.False(topUp.Moved);
            Assert.True(topUp.HitBoundary);
            Assert.True(model.LastHitBoundary);
            Assert.Equal(0, model.CurrentGroupIndex);
            Assert.Equal(-1, model.CurrentEntryIndex);

            var topPgUp = model.PreviousGroup(loc);
            Assert.False(topPgUp.Moved);
            Assert.True(topPgUp.HitBoundary);
            Assert.True(model.LastHitBoundary);
            Assert.Equal(0, model.CurrentGroupIndex);
            Assert.Equal(-1, model.CurrentEntryIndex);

            model.Last(loc);
            Assert.False(model.LastHitBoundary);

            var botDown = model.MoveNext(loc);
            Assert.False(botDown.Moved);
            Assert.True(botDown.HitBoundary);
            Assert.True(model.LastHitBoundary);
            Assert.Equal(3, model.CurrentGroupIndex);
            Assert.Equal(0, model.CurrentEntryIndex);

            var botPgDn = model.NextGroup(loc);
            Assert.False(botPgDn.Moved);
            Assert.True(botPgDn.HitBoundary);
            Assert.True(model.LastHitBoundary);
            Assert.Equal(3, model.CurrentGroupIndex);
            Assert.Equal(0, model.CurrentEntryIndex);

            // Valid move clears LastHitBoundary
            var recover = model.MovePrevious(loc);
            Assert.True(recover.Moved);
            Assert.False(recover.HitBoundary);
            Assert.False(model.LastHitBoundary);
        }

        [Fact]
        public void ModSettingsMenuModel_AdjustLeftRightAndActivate_UpdatesTogglesChoicesVolumesAndFiresPreviewCue()
        {
            var loc = new LocalizationManager();
            var model = new ModSettingsMenuModel();
            var previews = new List<ModAudioCue>();
            int changedEvents = 0;
            model.PreviewCueRequested += cue => previews.Add(cue);
            model.SettingsChanged += _ => changedEvents++;

            model.Open(loc);

            // Activate / Adjust on group heading returns hint and makes no change
            var headingAct = model.Activate(loc);
            Assert.False(headingAct.Changed);
            Assert.Contains("Down arrow", headingAct.Announcement);
            var headingRight = model.AdjustRight(loc);
            Assert.False(headingRight.Changed);
            Assert.Equal(0, changedEvents);

            // Choice: Language (group 0, item 0)
            model.MoveNext(loc);
            Assert.Equal("language", model.CurrentItem!.Id);
            var langRight = model.AdjustRight(loc);
            Assert.True(langRight.Changed);
            Assert.Equal("th", loc.CurrentLanguage);
            Assert.Equal("th", model.Settings.Language);
            Assert.Contains("ไทย", langRight.Announcement);
            var langLeft = model.AdjustLeft(loc);
            Assert.True(langLeft.Changed);
            Assert.Equal("en", loc.CurrentLanguage);
            Assert.Equal("en", model.Settings.Language);

            // Choice: travel_milestone_meters (50 -> 100 -> 25 -> 50)
            MoveToItem(model, loc, "travel_milestone_meters");
            Assert.Equal(50, model.Settings.TravelMilestoneMeters);
            Assert.True(model.AdjustRight(loc).Changed);
            Assert.Equal(100, model.Settings.TravelMilestoneMeters);
            Assert.True(model.AdjustRight(loc).Changed);
            Assert.Equal(25, model.Settings.TravelMilestoneMeters);
            Assert.True(model.AdjustLeft(loc).Changed);
            Assert.Equal(100, model.Settings.TravelMilestoneMeters);

            // Choice: scanner_category cycles all 5 categories
            MoveToItem(model, loc, "scanner_category");
            Assert.Equal(ScannerCategory.All, model.Settings.ScannerCategory);
            model.AdjustRight(loc);
            Assert.Equal(ScannerCategory.NpcAndDelivery, model.Settings.ScannerCategory);
            model.AdjustRight(loc);
            Assert.Equal(ScannerCategory.Resources, model.Settings.ScannerCategory);
            model.AdjustRight(loc);
            Assert.Equal(ScannerCategory.ShopAndStations, model.Settings.ScannerCategory);
            model.AdjustRight(loc);
            Assert.Equal(ScannerCategory.TravelAndExits, model.Settings.ScannerCategory);
            model.AdjustRight(loc);
            Assert.Equal(ScannerCategory.All, model.Settings.ScannerCategory);
            model.AdjustLeft(loc);
            Assert.Equal(ScannerCategory.TravelAndExits, model.Settings.ScannerCategory);

            // Volume: master_cue_volume (default 85%, steps by 5%, fires NotificationPing preview)
            previews.Clear();
            MoveToItem(model, loc, "master_cue_volume");
            var volUp = model.AdjustRight(loc);
            Assert.True(volUp.Changed);
            Assert.False(volUp.HitBoundary);
            Assert.Equal(0.90f, model.Settings.MasterCueVolume, 4);
            Assert.Equal(ModAudioCue.NotificationPing, volUp.PreviewCue);
            Assert.Contains("90%", volUp.Announcement);
            Assert.Single(previews);
            Assert.Equal(ModAudioCue.NotificationPing, previews[0]);

            var volDown = model.AdjustLeft(loc);
            Assert.True(volDown.Changed);
            Assert.Equal(0.85f, model.Settings.MasterCueVolume, 4);
            Assert.Equal(2, previews.Count);

            // Enter on volume item previews without changing value
            var volPreview = model.Activate(loc);
            Assert.False(volPreview.Changed);
            Assert.Equal(ModAudioCue.NotificationPing, volPreview.PreviewCue);
            Assert.Equal(3, previews.Count);

            // Clamp at 100% and 0% sets LastHitBoundary, suppresses preview, and does NOT fire SettingsChanged or set LastValueChanged
            int savesBeforeClamp = changedEvents;
            model.Settings.MasterCueVolume = 1.0f;
            var atMax = model.AdjustRight(loc);
            Assert.False(atMax.Changed);
            Assert.False(model.LastValueChanged);
            Assert.Null(atMax.ChangedSettingId);
            Assert.Null(model.LastChangedSettingId);
            Assert.True(atMax.HitBoundary);
            Assert.True(model.LastHitBoundary);
            Assert.Null(atMax.PreviewCue);
            Assert.Equal(3, previews.Count);
            Assert.Equal(savesBeforeClamp, changedEvents);

            model.Settings.MasterCueVolume = 0.0f;
            var atMin = model.AdjustLeft(loc);
            Assert.False(atMin.Changed);
            Assert.False(model.LastValueChanged);
            Assert.Null(atMin.ChangedSettingId);
            Assert.True(atMin.HitBoundary);
            Assert.True(model.LastHitBoundary);
            Assert.Null(atMin.PreviewCue);
            Assert.Equal(3, previews.Count);
            Assert.Equal(savesBeforeClamp, changedEvents);

            // Real change populates ChangedSettingId / Name / Value before SettingsChanged fires
            string? capturedId = null;
            string? capturedValue = null;
            Action<ModSettingsData> spy = _ =>
            {
                capturedId = model.LastChangedSettingId;
                capturedValue = model.LastChangedSettingValue;
            };
            model.SettingsChanged += spy;
            var stepUp = model.AdjustRight(loc);
            model.SettingsChanged -= spy;
            Assert.True(stepUp.Changed);
            Assert.True(model.LastValueChanged);
            Assert.Equal("master_cue_volume", stepUp.ChangedSettingId);
            Assert.Equal("5%", stepUp.ChangedSettingValue);
            Assert.False(string.IsNullOrWhiteSpace(stepUp.ChangedSettingName));
            Assert.Equal("master_cue_volume", capturedId);
            Assert.Equal("5%", capturedValue);

            // Audio cue toggle: turning OFF does not preview; turning ON fires specific cue preview
            previews.Clear();
            MoveToItem(model, loc, "beacon_arrival_enabled");
            Assert.True(model.Settings.BeaconArrivalEnabled);
            var toggleOff = model.AdjustLeft(loc);
            Assert.True(toggleOff.Changed);
            Assert.False(model.Settings.BeaconArrivalEnabled);
            Assert.Null(toggleOff.PreviewCue);
            Assert.Empty(previews);

            var toggleOn = model.Activate(loc);
            Assert.True(toggleOn.Changed);
            Assert.True(model.Settings.BeaconArrivalEnabled);
            Assert.Equal(ModAudioCue.BeaconArrival, toggleOn.PreviewCue);
            Assert.Single(previews);
            Assert.Equal(ModAudioCue.BeaconArrival, previews[0]);

            // Verify ui_boundary_volume (default 80%) and new UiWrap/UiActivate/UiClose previews
            previews.Clear();
            MoveToItem(model, loc, "ui_boundary_volume");
            var boundaryUp = model.AdjustRight(loc);
            Assert.Equal(0.85f, model.Settings.UiBoundaryVolume, 4);
            Assert.Equal(ModAudioCue.UiBoundary, boundaryUp.PreviewCue);
            MoveToItem(model, loc, "ui_wrap_volume");
            Assert.Equal(ModAudioCue.UiWrap, model.AdjustRight(loc).PreviewCue);
            Assert.Equal(0.85f, model.Settings.UiWrapVolume, 4);
            MoveToItem(model, loc, "ui_activate_volume");
            Assert.Equal(ModAudioCue.UiActivate, model.AdjustRight(loc).PreviewCue);
            Assert.Equal(0.80f, model.Settings.UiActivateVolume, 4);
            MoveToItem(model, loc, "ui_close_volume");
            Assert.Equal(ModAudioCue.UiClose, model.AdjustRight(loc).PreviewCue);
            Assert.Equal(0.80f, model.Settings.UiCloseVolume, 4);
            Assert.Equal(new[] { ModAudioCue.UiBoundary, ModAudioCue.UiWrap, ModAudioCue.UiActivate, ModAudioCue.UiClose }, previews);

            // Verify ConciseSpeech omits description and position
            MoveToItem(model, loc, "concise_speech");
            string verboseAnn = model.FormatCurrentAnnouncement(loc);
            Assert.Contains("Setting", verboseAnn);
            model.Activate(loc);
            Assert.True(model.Settings.ConciseSpeech);
            string conciseAnn = model.FormatCurrentAnnouncement(loc);
            Assert.DoesNotContain("Setting", conciseAnn);

            Assert.True(changedEvents > 0);
        }

        [Fact]
        public void ModSettingsMenuModel_TwoStepResetAllToDefault_ResetsEveryFieldAndSwitchesLanguageToEn()
        {
            var loc = new LocalizationManager();
            var mutated = CreateFullyMutatedSettings();
            Assert.True(loc.SetLanguage("th"));

            var model = new ModSettingsMenuModel(mutated);
            var previews = new List<ModAudioCue>();
            int changedEvents = 0;
            model.PreviewCueRequested += c => previews.Add(c);
            model.SettingsChanged += _ => changedEvents++;

            model.Open(loc);
            model.Last(loc);
            Assert.Equal("reset_defaults", model.CurrentItem!.Id);
            Assert.False(model.IsResetConfirmationPending);

            // Left/Right on action item does not reset or enter pending state
            var leftRes = model.AdjustLeft(loc);
            Assert.False(leftRes.Changed);
            Assert.False(leftRes.WasReset);
            Assert.False(model.IsResetConfirmationPending);

            // Step 1: first Enter enters confirmation pending without mutating settings
            var promptRes = model.Activate(loc);
            Assert.True(model.IsResetConfirmationPending);
            Assert.False(promptRes.Changed);
            Assert.False(promptRes.WasReset);
            Assert.Equal("th", loc.CurrentLanguage);
            Assert.Equal("th", model.Settings.Language);
            Assert.Equal(0, changedEvents);
            // Mutated settings have ConciseSpeech=true & AnnounceModHints=false -> short confirm prompt without key hint
            Assert.Equal(loc.T("settings.reset.confirm_prompt_short"), promptRes.Announcement);
            AssertCleanSpeech(promptRes.Announcement, "th", "reset prompt short TH");

            // Also verify full prompt mentioning Enter when hints are enabled
            var defaultModel = new ModSettingsMenuModel();
            defaultModel.Open(loc);
            defaultModel.Last(loc);
            var fullPromptRes = defaultModel.Activate(loc);
            Assert.Contains("Enter", fullPromptRes.Announcement, StringComparison.Ordinal);
            AssertCleanSpeech(fullPromptRes.Announcement, "th", "reset prompt full TH");

            // Moving away cancels confirmation cleanly
            model.MovePrevious(loc);
            Assert.False(model.IsResetConfirmationPending);

            // Return, enter pending, verify Close also cancels pending
            model.MoveNext(loc);
            model.Activate(loc);
            Assert.True(model.IsResetConfirmationPending);
            model.Close(loc);
            Assert.False(model.IsResetConfirmationPending);

            // Re-open, navigate to reset_defaults, press Enter TWICE to complete reset
            model.Open(loc);
            model.Last(loc);
            var step1 = model.Activate(loc);
            Assert.True(model.IsResetConfirmationPending);
            Assert.False(step1.WasReset);

            var step2 = model.Activate(loc);
            Assert.False(model.IsResetConfirmationPending);
            Assert.True(step2.Changed);
            Assert.True(step2.WasReset);
            Assert.Equal(ModAudioCue.NotificationPing, step2.PreviewCue);
            Assert.Contains(ModAudioCue.NotificationPing, previews);
            Assert.Equal(1, changedEvents);

            // Language switched back to "en" and announcement is in English with zero double periods
            Assert.Equal("en", loc.CurrentLanguage);
            Assert.Contains("reset to defaults", step2.Announcement, StringComparison.OrdinalIgnoreCase);
            AssertCleanSpeech(step2.Announcement, "en", "reset done EN");

            // Every single one of the 31 stored fields matches defaults
            AssertSettingsEqual(ModSettingsData.CreateDefaults(), model.Settings);
            Assert.True(model.LastValueChanged);
            Assert.Equal("reset_defaults", step2.ChangedSettingId);
            Assert.Equal("Defaults", step2.ChangedSettingValue);
        }

        [Theory]
        [InlineData("en")]
        [InlineData("th")]
        public void ModSettingsMenuModel_All8GranularToggleCombinations_ProduceCleanSpeechWithoutLeaks(string lang)
        {
            var loc = new LocalizationManager();
            Assert.True(loc.SetLanguage(lang));
            var model = new ModSettingsMenuModel();

            for (int mask = 0; mask < 8; mask++)
            {
                bool showPos = (mask & 1) != 0;
                bool showDesc = (mask & 2) != 0;
                bool showHint = (mask & 4) != 0;
                model.Settings.ConciseSpeech = false;
                model.Settings.AnnouncePositions = showPos;
                model.Settings.AnnounceModDescriptions = showDesc;
                model.Settings.AnnounceModHints = showHint;

                string openAnn = model.Open(loc);
                AssertCleanSpeech(openAnn, lang, $"open mask={mask}");
                if (!showHint) Assert.DoesNotContain("Page Down", openAnn);
                if (!showPos) Assert.DoesNotContain(lang == "en" ? "group 1 of 4" : "หมวดหมู่ 1 จาก 4", openAnn);

                int totalNodes = model.Groups.Count + model.Groups.Sum(g => g.Items.Count);
                for (int i = 0; i < totalNodes; i++)
                {
                    string ann = model.FormatCurrentAnnouncement(loc);
                    AssertCleanSpeech(ann, lang, $"node ({model.CurrentGroupIndex},{model.CurrentEntryIndex}) mask={mask}");

                    if (model.IsOnGroupHeading)
                    {
                        if (lang == "en" && model.CurrentGroup.Items.Count == 1)
                        {
                            Assert.Contains("1 setting", ann);
                            Assert.DoesNotContain("1 settings", ann);
                        }

                        var act = model.Activate(loc);
                        Assert.False(act.Changed);
                        Assert.False(model.LastValueChanged);
                        AssertCleanSpeech(act.Announcement, lang, $"heading act mask={mask}");
                        if (showHint) Assert.Contains(loc.T("settings.menu.group_heading_hint"), act.Announcement);
                        else Assert.DoesNotContain(loc.T("settings.menu.group_heading_hint"), act.Announcement);
                    }
                    else
                    {
                        var item = model.CurrentItem!;
                        string descText = loc.T(item.DescriptionKey);
                        if (showDesc) Assert.Contains(descText, ann);
                        else Assert.DoesNotContain(descText, ann);

                        string posText = loc.T("settings.menu.item_position", model.CurrentEntryIndex + 1, model.CurrentGroup.Items.Count);
                        if (showPos) Assert.Contains(posText, ann, StringComparison.Ordinal);
                        else Assert.DoesNotContain(posText, ann, StringComparison.Ordinal);

                        if (item.Kind == SettingsItemKind.Volume)
                        {
                            string volHint = loc.T("settings.hint.volume");
                            if (showHint) Assert.Contains(volHint, ann);
                            else Assert.DoesNotContain(volHint, ann);
                        }
                        else if (item.Id == "reset_defaults")
                        {
                            string resetHint = loc.T("settings.hint.reset");
                            if (showHint) Assert.Contains(resetHint, ann);
                            else Assert.DoesNotContain(resetHint, ann);
                        }
                        else if (!showDesc && !showPos)
                        {
                            Assert.Equal(model.FormatItemValueAnnouncement(item, loc), ann);
                        }
                    }

                    model.MoveNext(loc);
                }
            }
        }

        [Fact]
        public void ModSettingsMenuModel_CanToggleAll5NewGranularSpeechSettings()
        {
            var loc = new LocalizationManager();
            var model = new ModSettingsMenuModel();
            model.Open(loc);

            string[] ids =
            {
                "announce_roles",
                "announce_positions",
                "announce_mod_descriptions",
                "announce_mod_hints",
                "announce_game_descriptions"
            };

            foreach (string id in ids)
            {
                MoveToItem(model, loc, id);
                var res = model.Activate(loc);
                Assert.True(res.Changed);
                Assert.Equal(id, res.ChangedSettingId);
                Assert.Equal("Off", res.ChangedSettingValue);
            }

            Assert.False(model.Settings.AnnounceRoles);
            Assert.False(model.Settings.AnnouncePositions);
            Assert.False(model.Settings.AnnounceModDescriptions);
            Assert.False(model.Settings.AnnounceModHints);
            Assert.False(model.Settings.AnnounceGameDescriptions);
        }

        [Fact]
        public void ModSettingsMenuModel_CanToggleAll4NewV130SettingsIndependently()
        {
            var loc = new LocalizationManager();
            var model = new ModSettingsMenuModel();
            model.Open(loc);

            string[] ids =
            {
                "announce_quest_rewards",
                "announce_resource_changes",
                "announce_visual_cues",
                "first_letter_navigation"
            };

            foreach (string id in ids)
            {
                MoveToItem(model, loc, id);
                var res = model.Activate(loc);
                Assert.True(res.Changed);
                Assert.Equal(id, res.ChangedSettingId);
                Assert.Equal("Off", res.ChangedSettingValue);
            }

            Assert.False(model.Settings.AnnounceQuestRewards);
            Assert.False(model.Settings.AnnounceResourceChanges);
            Assert.False(model.Settings.AnnounceVisualCues);
            Assert.False(model.Settings.FirstLetterNavigation);
            Assert.True(model.Settings.WrapMenus);
            Assert.True(model.Settings.AnnounceGameDescriptions);
        }

        private static void MoveToItem(ModSettingsMenuModel model, LocalizationManager loc, string itemId)
        {
            model.First(loc);
            int maxSteps = model.Groups.Count + model.Groups.Sum(g => g.Items.Count) + 2;
            for (int i = 0; i < maxSteps; i++)
            {
                if (model.CurrentItem != null && model.CurrentItem.Id == itemId)
                {
                    return;
                }
                model.MoveNext(loc);
            }
            throw new InvalidOperationException($"Could not find settings item '{itemId}'.");
        }

        private static ModSettingsData CreateFullyMutatedSettings()
        {
            return new ModSettingsData
            {
                Language = "th",
                ShowStartupDemoNotice = false,
                InterruptOnNavigation = false,
                AnnounceSoundCuePreview = false,
                AutoReadTooltips = false,
                AutoReadScreenTransitions = false,
                AnnounceRoles = false,
                AnnouncePositions = true,
                AnnounceModDescriptions = false,
                AnnounceModHints = false,
                AnnounceGameDescriptions = false,
                AnnounceQuestRewards = false,
                AnnounceResourceChanges = false,
                AnnounceVisualCues = false,
                AnnounceTravelMilestones = false,
                TravelMilestoneMeters = 100,
                AutoEnableAutoClickAnimals = false,
                ConciseSpeech = true,
                EnableShiftTabNavigation = true,
                DebugLogging = true,
                EnableDebugCommands = true,
                WrapMenus = false,
                FirstLetterNavigation = false,
                ScannerEnabled = false,
                ScannerCategory = ScannerCategory.TravelAndExits,
                AutoAnnouncePassingObjects = false,
                BufferEnabled = false,
                MasterCueVolume = 0.45f,
                BeaconEnabled = false,
                BeaconTargetEnabled = false,
                BeaconTargetVolume = 0.25f,
                BeaconArrivalEnabled = false,
                BeaconArrivalVolume = 0.35f,
                UiBoundaryEnabled = false,
                UiBoundaryVolume = 0.15f,
                UiWrapEnabled = false,
                UiWrapVolume = 0.20f,
                UiActivateEnabled = false,
                UiActivateVolume = 0.50f,
                UiCloseEnabled = false,
                UiCloseVolume = 0.55f,
                NotificationPingEnabled = false,
                NotificationPingVolume = 0.95f,
                GameCuePreviewVolume = 0.30f
            };
        }

        private static void AssertSettingsEqual(ModSettingsData expected, ModSettingsData actual)
        {
            Assert.Equal(expected.Language, actual.Language);
            Assert.Equal(expected.ShowStartupDemoNotice, actual.ShowStartupDemoNotice);
            Assert.Equal(expected.InterruptOnNavigation, actual.InterruptOnNavigation);
            Assert.Equal(expected.AnnounceSoundCuePreview, actual.AnnounceSoundCuePreview);
            Assert.Equal(expected.AutoReadTooltips, actual.AutoReadTooltips);
            Assert.Equal(expected.AutoReadScreenTransitions, actual.AutoReadScreenTransitions);
            Assert.Equal(expected.AnnounceRoles, actual.AnnounceRoles);
            Assert.Equal(expected.AnnouncePositions, actual.AnnouncePositions);
            Assert.Equal(expected.AnnounceModDescriptions, actual.AnnounceModDescriptions);
            Assert.Equal(expected.AnnounceModHints, actual.AnnounceModHints);
            Assert.Equal(expected.AnnounceGameDescriptions, actual.AnnounceGameDescriptions);
            Assert.Equal(expected.AnnounceQuestRewards, actual.AnnounceQuestRewards);
            Assert.Equal(expected.AnnounceResourceChanges, actual.AnnounceResourceChanges);
            Assert.Equal(expected.AnnounceVisualCues, actual.AnnounceVisualCues);
            Assert.Equal(expected.AnnounceRolesAndPositions, actual.AnnounceRolesAndPositions);
            Assert.Equal(expected.AnnounceTravelMilestones, actual.AnnounceTravelMilestones);
            Assert.Equal(expected.TravelMilestoneMeters, actual.TravelMilestoneMeters);
            Assert.Equal(expected.AutoEnableAutoClickAnimals, actual.AutoEnableAutoClickAnimals);
            Assert.Equal(expected.ConciseSpeech, actual.ConciseSpeech);
            Assert.Equal(expected.EnableShiftTabNavigation, actual.EnableShiftTabNavigation);
            Assert.Equal(expected.DebugLogging, actual.DebugLogging);
            Assert.Equal(expected.EnableDebugCommands, actual.EnableDebugCommands);
            Assert.Equal(expected.WrapMenus, actual.WrapMenus);
            Assert.Equal(expected.FirstLetterNavigation, actual.FirstLetterNavigation);
            Assert.Equal(expected.ScannerEnabled, actual.ScannerEnabled);
            Assert.Equal(expected.ScannerCategory, actual.ScannerCategory);
            Assert.Equal(expected.AutoAnnouncePassingObjects, actual.AutoAnnouncePassingObjects);
            Assert.Equal(expected.BufferEnabled, actual.BufferEnabled);
            Assert.Equal(expected.MasterCueVolume, actual.MasterCueVolume, 4);
            Assert.Equal(expected.BeaconEnabled, actual.BeaconEnabled);
            Assert.Equal(expected.BeaconTargetEnabled, actual.BeaconTargetEnabled);
            Assert.Equal(expected.BeaconTargetVolume, actual.BeaconTargetVolume, 4);
            Assert.Equal(expected.BeaconArrivalEnabled, actual.BeaconArrivalEnabled);
            Assert.Equal(expected.BeaconArrivalVolume, actual.BeaconArrivalVolume, 4);
            Assert.Equal(expected.UiBoundaryEnabled, actual.UiBoundaryEnabled);
            Assert.Equal(expected.UiBoundaryVolume, actual.UiBoundaryVolume, 4);
            Assert.Equal(expected.UiWrapEnabled, actual.UiWrapEnabled);
            Assert.Equal(expected.UiWrapVolume, actual.UiWrapVolume, 4);
            Assert.Equal(expected.UiActivateEnabled, actual.UiActivateEnabled);
            Assert.Equal(expected.UiActivateVolume, actual.UiActivateVolume, 4);
            Assert.Equal(expected.UiCloseEnabled, actual.UiCloseEnabled);
            Assert.Equal(expected.UiCloseVolume, actual.UiCloseVolume, 4);
            Assert.Equal(expected.NotificationPingEnabled, actual.NotificationPingEnabled);
            Assert.Equal(expected.NotificationPingVolume, actual.NotificationPingVolume, 4);
            Assert.Equal(expected.GameCuePreviewVolume, actual.GameCuePreviewVolume, 4);
        }

        private static void AssertCleanSpeech(string text, string lang, string context)
        {
            Assert.False(AccidentalDoublePeriodRegex.IsMatch(text), $"Double period in {lang} ({context}): '{text}'");
            Assert.False(RedundantPeriodAfterPunctRegex.IsMatch(text), $"Redundant period after punctuation in {lang} ({context}): '{text}'");
            if (lang == "th")
            {
                Assert.False(StrayThaiPeriodRegex.IsMatch(text), $"Stray ASCII period in TH ({context}): '{text}'");
            }
        }

        [Fact]
        public void ChoiceSettings_RespectWrapMenusAndSetBoundaryFlags()
        {
            var loc = new LocalizationManager();
            var settings = ModSettingsData.CreateDefaults();
            settings.WrapMenus = false;
            settings.TravelMilestoneMeters = 25;
            settings.ScannerCategory = ScannerCategory.All;

            var model = new ModSettingsMenuModel(settings);
            model.Open(loc);

            // Navigate to travel_milestone_meters (Choice: 25, 50, 100)
            while (model.CurrentItem == null || model.CurrentItem.Id != "travel_milestone_meters")
            {
                model.MoveNext(loc);
            }

            // At min (25) with WrapMenus = false -> AdjustLeft hits boundary
            var hitMin = model.AdjustLeft(loc);
            Assert.False(hitMin.Changed);
            Assert.True(hitMin.HitBoundary);
            Assert.False(hitMin.Wrapped);
            Assert.True(model.LastHitBoundary);
            Assert.Equal(25, settings.TravelMilestoneMeters);

            // Step to max (100) then hit boundary on AdjustRight
            Assert.True(model.AdjustRight(loc).Changed);
            Assert.Equal(50, settings.TravelMilestoneMeters);
            Assert.True(model.AdjustRight(loc).Changed);
            Assert.Equal(100, settings.TravelMilestoneMeters);

            var hitMax = model.AdjustRight(loc);
            Assert.False(hitMax.Changed);
            Assert.True(hitMax.HitBoundary);
            Assert.False(hitMax.Wrapped);

            // Enable WrapMenus -> AdjustRight wraps cleanly from 100 -> 25
            settings.WrapMenus = true;
            var wrappedRes = model.AdjustRight(loc);
            Assert.True(wrappedRes.Changed);
            Assert.True(wrappedRes.Wrapped);
            Assert.False(wrappedRes.HitBoundary);
            Assert.True(model.LastWrapped);
            Assert.Equal(25, settings.TravelMilestoneMeters);
        }

        [Theory]
        [InlineData("en")]
        [InlineData("th")]
        public void ShowStartupDemoNotice_DefaultOn_ToggleAndResetWorkCleanly(string lang)
        {
            var loc = new LocalizationManager();
            Assert.True(loc.SetLanguage(lang));
            var model = new ModSettingsMenuModel();
            model.Open(loc);

            MoveToItem(model, loc, "show_startup_demo_notice");
            Assert.True(model.Settings.ShowStartupDemoNotice);
            string initialAnn = model.FormatCurrentAnnouncement(loc);
            AssertCleanSpeech(initialAnn, lang, "show_startup_demo_notice initial");

            var offRes = model.Activate(loc);
            Assert.True(offRes.Changed);
            Assert.False(model.Settings.ShowStartupDemoNotice);
            Assert.Equal("show_startup_demo_notice", offRes.ChangedSettingId);
            AssertCleanSpeech(offRes.Announcement, lang, "show_startup_demo_notice off");

            var onRes = model.AdjustRight(loc);
            Assert.True(onRes.Changed);
            Assert.True(model.Settings.ShowStartupDemoNotice);
            AssertCleanSpeech(onRes.Announcement, lang, "show_startup_demo_notice on");
        }
    }
}
