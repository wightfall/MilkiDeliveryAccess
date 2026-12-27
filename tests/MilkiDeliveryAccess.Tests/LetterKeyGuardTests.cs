using System;
using MilkiDeliveryAccess.Core.Input;
using Xunit;

namespace MilkiDeliveryAccess.Tests
{
    public class LetterKeyGuardTests
    {
        [Theory]
        // English layout: [ ] - = stay shortcuts
        [InlineData('[', "[", false)]
        [InlineData(']', "]", false)]
        [InlineData('-', "-", false)]
        [InlineData('=', "=", false)]
        // Thai layout: the same keys type letters
        [InlineData('\u0E1A', "\u0E1A", true)]
        [InlineData('\u0E25', "\u0E25", true)]
        [InlineData('\u0E02', "\u0E02", true)]
        [InlineData('\u0E0A', "\u0E0A", true)]
        // The layout alone is enough when the text arrives a frame later, and the text alone when the layout is unknown
        [InlineData('\u0E1A', "", true)]
        [InlineData('\0', "\u0E25", true)]
        [InlineData('\0', "", false)]
        // A letter typed in the same long frame does not turn ] into a letter key
        [InlineData(']', "a]", false)]
        // A keyboard program can type a letter although the layout says otherwise
        [InlineData('[', "\u0E1A", true)]
        public void TypesLetter_ByLayoutOrTypedText(char layoutChar, string typed, bool expected)
        {
            Assert.Equal(expected, LetterKeyGuard.TypesLetter(layoutChar, typed.ToCharArray()));
        }

        [Fact]
        public void TypesLetter_DeadKeyIsNotALetter()
        {
            Assert.False(LetterKeyGuard.TypesLetter(0x80000000u | '^', Array.Empty<char>()));
        }
    }
}
