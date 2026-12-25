namespace MilkiDeliveryAccess.Core.Input
{
    /// <summary>
    /// Lets one physical key press through once, however long the key is held. Needed for a key whose action resets
    /// Unity's input devices: Unity then forgets that the key is down, so the next Windows key repeat looks like a
    /// new press.
    /// </summary>
    public sealed class HeldKeyLatch
    {
        private bool _held;

        /// <summary>Call once per frame. Returns true when <paramref name="pressed"/> is a new physical press.</summary>
        /// <param name="osStateKnown">False when Windows key state cannot be read; presses are then never held back.</param>
        /// <param name="ignore">True while a press must not count, for example right after the same key closed something.</param>
        public bool Accept(bool pressed, bool osStateKnown, bool osKeyDown, bool ignore = false)
        {
            bool down = osStateKnown && osKeyDown;
            if (!down)
            {
                _held = false;
            }

            if (!pressed || _held)
            {
                return false;
            }

            _held = down;
            return !ignore;
        }
    }
}
