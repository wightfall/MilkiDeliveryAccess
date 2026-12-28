using System.Collections.Generic;
using MilkiDeliveryAccess.Core.Navigation;

namespace MilkiDeliveryAccess.Core.Input
{
    /// <summary>
    /// Tells whether a punctuation shortcut key such as <c>[</c>, <c>]</c>, <c>-</c> or <c>=</c> types a letter on the
    /// player's keyboard layout. Keys are read by their place on the keyboard, so on a Thai layout <c>[</c> is บ and
    /// must search the menu instead of switching tabs.
    /// </summary>
    public static class LetterKeyGuard
    {
        /// <param name="layoutChar">
        /// Character the key types without Shift, as <c>MapVirtualKeyEx(MAPVK_VK_TO_CHAR)</c> returns it
        /// (dead keys have the top bit set), or 0 when the layout could not be read.
        /// </param>
        /// <param name="typedThisFrame">Characters that arrived in the same frame as the key press.</param>
        public static bool TypesLetter(uint layoutChar, IReadOnlyList<char>? typedThisFrame)
        {
            if (FirstLetterNavigator.IsNavigableCharacter((char)(layoutChar & 0xFFFF), allowCombiningMarks: true))
            {
                return true;
            }

            if (typedThisFrame != null)
            {
                // The key typed its own character, so a letter in the same frame came from another key.
                for (int i = 0; i < typedThisFrame.Count; i++)
                {
                    if (layoutChar != 0 && typedThisFrame[i] == (char)(layoutChar & 0xFFFF))
                    {
                        return false;
                    }
                }

                for (int i = 0; i < typedThisFrame.Count; i++)
                {
                    if (FirstLetterNavigator.IsNavigableCharacter(typedThisFrame[i], allowCombiningMarks: true))
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
