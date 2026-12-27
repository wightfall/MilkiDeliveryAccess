namespace MilkiDeliveryAccess.Core.Input
{
    /// <summary>
    /// Decides from repeated looks whether Steam's overlay process is gone for good. Steam starts a crashed one again
    /// after about three seconds and gives the keys back to the game after about five, so one look is not enough.
    /// </summary>
    public sealed class OverlayProcessWatch
    {
        public const int MissesNeeded = 3;

        private bool _seen;
        private int _misses;

        public void Reset()
        {
            _seen = false;
            _misses = 0;
        }

        /// <summary>Returns true when the process was there before and is missing for the third time in a row.</summary>
        public bool Report(bool isRunning)
        {
            if (isRunning)
            {
                _seen = true;
                _misses = 0;
                return false;
            }
            return _seen && ++_misses >= MissesNeeded;
        }
    }
}
