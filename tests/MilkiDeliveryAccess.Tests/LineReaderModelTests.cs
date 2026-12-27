using MilkiDeliveryAccess.Core.Localization;
using MilkiDeliveryAccess.Core.Text;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public sealed class LineReaderModelTests
    {
        private static LocalizationManager CreateLoc(string lang)
        {
            var loc = new LocalizationManager(loadEmbeddedResources: true);
            loc.SetLanguage(lang);
            return loc;
        }

        [Theory]
        [InlineData(true, 2)]
        [InlineData(false, 0)]
        public void SetLines_InAnotherLanguage_CanKeepThePosition(bool keepPosition, int expected)
        {
            var reader = new LineReaderModel();
            reader.SetLines(new[] { "one", "two", "three", "four" });
            var loc = new LocalizationManager(loadEmbeddedResources: true);
            reader.MoveNext(loc);
            reader.MoveNext(loc);

            reader.SetLines(new[] { "a", "b", "c", "d" }, keepPosition: keepPosition);
            Assert.Equal(expected, reader.CurrentIndex);

            reader.SetLines(new[] { "a" }, keepPosition: keepPosition);
            Assert.Equal(0, reader.CurrentIndex);
        }

        [Fact]
        public void EmptyReader_ReturnsEmptyWithoutThrowing()
        {
            var loc = CreateLoc("en");
            var reader = new LineReaderModel();
            Assert.False(reader.HasLines);
            Assert.Equal(0, reader.Count);
            Assert.Equal(-1, reader.CurrentIndex);

            Assert.False(reader.MoveNext(loc).HasSpeech);
            Assert.False(reader.MovePrevious(loc).HasSpeech);
            Assert.False(reader.First(loc).HasSpeech);
            Assert.False(reader.Last(loc).HasSpeech);
            Assert.False(reader.Current(loc).HasSpeech);
        }

        [Theory]
        [InlineData("en", "Yoyo: Good morning, Neha!")]
        [InlineData("th", "โยโย่: อรุณสวัสดิ์ เนฮา!")]
        public void SingleLine_UpDownHomeEnd_AlwaysRepeatWithoutPositionOrBoundary(string lang, string singleLine)
        {
            var loc = CreateLoc(lang);
            var reader = new LineReaderModel(wrapNavigation: false, announcePositions: true);
            reader.SetLines(new[] { singleLine }, lang);

            Assert.True(reader.HasLines);
            Assert.Equal(1, reader.Count);
            Assert.Equal(0, reader.CurrentIndex);

            var down1 = reader.MoveNext(loc);
            Assert.True(down1.Repeated);
            Assert.False(down1.Moved);
            Assert.False(down1.HitBoundary);
            Assert.False(down1.Wrapped);
            Assert.Equal(singleLine, down1.Announcement);
            Assert.DoesNotContain("1 of 1", down1.Announcement, System.StringComparison.Ordinal);
            Assert.DoesNotContain("บรรทัดที่", down1.Announcement, System.StringComparison.Ordinal);

            var up1 = reader.MovePrevious(loc);
            Assert.True(up1.Repeated);
            Assert.False(up1.HitBoundary);
            Assert.Equal(singleLine, up1.Announcement);

            var home = reader.First(loc);
            Assert.True(home.Repeated);
            Assert.Equal(singleLine, home.Announcement);

            var end = reader.Last(loc);
            Assert.True(end.Repeated);
            Assert.Equal(singleLine, end.Announcement);
        }

        [Fact]
        public void MultiLine_StepsWithWrappingAndPositions_InEnglishAndThai()
        {
            var en = CreateLoc("en");
            var reader = new LineReaderModel(wrapNavigation: true, announcePositions: true);
            reader.SetLines(new[] { "Hi Neha,", "", "Welcome to your new home!", "   ", "Yoyo" }, "en");

            Assert.Equal(3, reader.Count);
            Assert.Equal(0, reader.CurrentIndex);

            var r1 = reader.MoveNext(en);
            Assert.True(r1.Moved);
            Assert.False(r1.Wrapped);
            Assert.Equal(1, r1.Index);
            Assert.Contains("Welcome to your new home!", r1.Announcement);
            Assert.Contains("Line 2 of 3", r1.Announcement);
            Assert.DoesNotContain("..", r1.Announcement, System.StringComparison.Ordinal);

            var r2 = reader.MoveNext(en);
            Assert.Equal(2, r2.Index);
            Assert.Contains("Line 3 of 3", r2.Announcement);

            var rWrap = reader.MoveNext(en);
            Assert.True(rWrap.Moved);
            Assert.True(rWrap.Wrapped);
            Assert.Equal(0, rWrap.Index);
            Assert.Contains("Line 1 of 3", rWrap.Announcement);

            var rWrapBack = reader.MovePrevious(en);
            Assert.True(rWrapBack.Moved);
            Assert.True(rWrapBack.Wrapped);
            Assert.Equal(2, rWrapBack.Index);
            Assert.Contains("Line 3 of 3", rWrapBack.Announcement);

            // Thai: space-joined with zero stray ASCII periods
            var th = CreateLoc("th");
            var thReader = new LineReaderModel(wrapNavigation: true, announcePositions: true);
            thReader.SetLines(new[] { "สวัสดี เนฮา", "ยินดีต้อนรับสู่บ้านใหม่" }, "th");
            var thNext = thReader.MoveNext(th);
            Assert.Contains("ยินดีต้อนรับสู่บ้านใหม่", thNext.Announcement);
            Assert.Contains("บรรทัดที่ 2 จาก 2", thNext.Announcement);
            Assert.DoesNotContain(".", thNext.Announcement, System.StringComparison.Ordinal);
        }

        [Fact]
        public void MultiLine_ClampsAtBoundariesWhenWrapDisabled_AndRespectsAnnouncePositionsOff()
        {
            var en = CreateLoc("en");
            var reader = new LineReaderModel(wrapNavigation: false, announcePositions: false);
            reader.SetLines(new[] { "Alpha", "Beta", "Gamma" }, "en");

            var upAtStart = reader.MovePrevious(en);
            Assert.False(upAtStart.Moved);
            Assert.True(upAtStart.HitBoundary);
            Assert.Equal(0, upAtStart.Index);
            Assert.Equal("Alpha", upAtStart.Announcement);

            var homeAtStart = reader.First(en);
            Assert.False(homeAtStart.Moved);
            Assert.True(homeAtStart.HitBoundary);

            var end = reader.Last(en);
            Assert.True(end.Moved);
            Assert.False(end.HitBoundary);
            Assert.Equal(2, end.Index);
            Assert.Equal("Gamma", end.Announcement);
            Assert.DoesNotContain("Line", end.Announcement, System.StringComparison.Ordinal);

            var downAtEnd = reader.MoveNext(en);
            Assert.False(downAtEnd.Moved);
            Assert.True(downAtEnd.HitBoundary);
            Assert.Equal(2, downAtEnd.Index);

            var endAgain = reader.Last(en);
            Assert.False(endAgain.Moved);
            Assert.True(endAgain.HitBoundary);

            var backHome = reader.First(en);
            Assert.True(backHome.Moved);
            Assert.Equal(0, backHome.Index);
            Assert.Equal("Alpha", backHome.Announcement);
        }

        [Fact]
        public void SetText_PreservesNewlinesAndRichTextBreaks_AndSplitsSingleLineSentencesWhenRequested()
        {
            var reader = new LineReaderModel();
            reader.SetText("<b>Line one</b><br>Line two\n\nLine three", "en");
            Assert.Equal(3, reader.Count);
            Assert.Equal("Line one", reader.Lines[0]);
            Assert.Equal("Line two", reader.Lines[1]);
            Assert.Equal("Line three", reader.Lines[2]);

            // Default (splitSingleLineSentences: false) keeps single-paragraph dialogue as 1 repeatable line
            reader.SetText("Hey Neha! Ready to deliver milk today?", "en", splitSingleLineSentences: false);
            Assert.Equal(1, reader.Count);

            // With splitSingleLineSentences: true, splits multi-sentence letter paragraph cleanly
            reader.SetText("Welcome home! Check out the barn. Version 1.4 is live!", "en", splitSingleLineSentences: true);
            Assert.Equal(3, reader.Count);
            Assert.Equal("Welcome home!", reader.Lines[0]);
            Assert.Equal("Check out the barn.", reader.Lines[1]);
            Assert.Equal("Version 1.4 is live!", reader.Lines[2]);
        }

        [Fact]
        public void SetLines_SplitsInlineDashBulletsWhenRequested()
        {
            var reader = new LineReaderModel();
            reader.SetLines(
                new[] { "More cool things: - Bus stops - New milk recipes - Hidden collectibles" },
                "en",
                splitInlineBullets: true);
            Assert.Equal(4, reader.Count);
            Assert.Equal("More cool things:", reader.Lines[0]);
            Assert.Equal("Bus stops", reader.Lines[1]);
            Assert.Equal("New milk recipes", reader.Lines[2]);
            Assert.Equal("Hidden collectibles", reader.Lines[3]);
        }

        [Fact]
        public void AnnouncePositionsFalse_OmitsLineNumbersAcrossAllMovesAndDynamicToggle_InEnglishAndThai()
        {
            var en = CreateLoc("en");
            var enReader = new LineReaderModel(wrapNavigation: true, announcePositions: false);
            enReader.SetLines(new[] { "Line A", "Line B", "Line C", "Line D", "Line E", "Line F" }, "en");

            var cur = enReader.Current(en);
            Assert.Equal("Line A", cur.Announcement);
            Assert.DoesNotContain("Line 1 of 6", cur.Announcement, System.StringComparison.OrdinalIgnoreCase);

            var next = enReader.MoveNext(en);
            Assert.Equal("Line B", next.Announcement);
            Assert.DoesNotContain("of 6", next.Announcement, System.StringComparison.OrdinalIgnoreCase);

            var last = enReader.Last(en);
            Assert.Equal("Line F", last.Announcement);
            Assert.DoesNotContain("of 6", last.Announcement, System.StringComparison.OrdinalIgnoreCase);

            var first = enReader.First(en);
            Assert.Equal("Line A", first.Announcement);
            Assert.DoesNotContain("of 6", first.Announcement, System.StringComparison.OrdinalIgnoreCase);

            var prevWrap = enReader.MovePrevious(en);
            Assert.Equal("Line F", prevWrap.Announcement);
            Assert.DoesNotContain("of 6", prevWrap.Announcement, System.StringComparison.OrdinalIgnoreCase);

            // Dynamically toggle AnnouncePositions on -> off
            enReader.AnnouncePositions = true;
            Assert.Contains("Line 6 of 6", enReader.Current(en).Announcement);
            enReader.AnnouncePositions = false;
            Assert.Equal("Line F", enReader.Current(en).Announcement);
            Assert.DoesNotContain("Line 6 of 6", enReader.Current(en).Announcement, System.StringComparison.OrdinalIgnoreCase);

            // Thai: zero "บรรทัดที่" and zero stray ASCII periods
            var th = CreateLoc("th");
            var thReader = new LineReaderModel(wrapNavigation: true, announcePositions: false);
            thReader.SetLines(new[] { "บรรทัดหนึ่ง", "บรรทัดสอง", "บรรทัดสาม" }, "th");

            var thCur = thReader.Current(th);
            Assert.Equal("บรรทัดหนึ่ง", thCur.Announcement);
            Assert.DoesNotContain("บรรทัดที่", thCur.Announcement, System.StringComparison.Ordinal);
            Assert.DoesNotContain(".", thCur.Announcement, System.StringComparison.Ordinal);

            var thNext = thReader.MoveNext(th);
            Assert.Equal("บรรทัดสอง", thNext.Announcement);
            Assert.DoesNotContain("บรรทัดที่", thNext.Announcement, System.StringComparison.Ordinal);
            Assert.DoesNotContain("จาก 3", thNext.Announcement, System.StringComparison.Ordinal);
            Assert.DoesNotContain(".", thNext.Announcement, System.StringComparison.Ordinal);

            // Dynamic flip in Thai
            thReader.AnnouncePositions = true;
            Assert.Contains("บรรทัดที่ 2 จาก 3", thReader.Current(th).Announcement);
            thReader.AnnouncePositions = false;
            Assert.Equal("บรรทัดสอง", thReader.Current(th).Announcement);
        }
    }
}
