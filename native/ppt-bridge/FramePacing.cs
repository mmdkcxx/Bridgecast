using System;

namespace PptBridge
{
    /// <summary>
    /// How long the frame loops wait between ticks. Pure (no Win32) so it is unit tested.
    ///
    /// fps 0 (or negative) means "as fast as the capture allows": the loop never sleeps, and the
    /// capture itself is the limiter (PrintWindow + JPEG is ~28 ms at 1920x1080, i.e. ~36 fps).
    /// The stream loop does not divide by fps, because it would turn "unlimited" into a one-second
    /// poll — it is bounded by the capture instead.
    /// </summary>
    public static class FramePacing
    {
        /// <summary>Floor of the capture period: below this the loop is spin-waiting.</summary>
        public const int MinWaitMs = 10;

        /// <summary>Floor of the stream poll: how often a client looks for a new frame.</summary>
        public const int MinPollMs = 16;

        /// <summary>True when fps asks for no fixed rate at all.</summary>
        public static bool Unlimited(int fps)
        {
            return fps <= 0;
        }

        /// <summary>Milliseconds the capture loop should still wait after `spentMs` of work.</summary>
        public static int WaitMs(int fps, int spentMs, int minMs)
        {
            if (Unlimited(fps)) return 0;
            int period = Math.Max(minMs, 1000 / fps);
            int left = period - spentMs;
            return left > 0 ? left : 0;
        }

        /// <summary>
        /// How long a stream client checks for a new frame. An unlimited capture is polled at the
        /// same pace an ordinary 60 fps stream would be, never at 1000 ms.
        /// </summary>
        public static int StreamPollMs(int fps)
        {
            int rate = fps > 0 ? fps : 60;
            return Math.Max(MinPollMs, 1000 / rate);
        }
    }
}
