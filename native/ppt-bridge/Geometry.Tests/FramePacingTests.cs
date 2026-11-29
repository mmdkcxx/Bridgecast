using Xunit;

namespace PptBridge.Tests
{
    /// <summary>
    /// Pacing of the capture and stream loops. fps 0 means "as fast as the capture allows"
    /// (a grab costs ~28 ms at 1920x1080, so that is ~36 fps); it must never turn into a slow
    /// loop by dividing by it.
    /// </summary>
    public class FramePacingTests
    {
        [Theory]
        [InlineData(15)]
        [InlineData(30)]
        [InlineData(60)]
        public void A_finite_fps_waits_out_the_period(int fps)
        {
            int period = 1000 / fps;
            Assert.Equal(period, FramePacing.WaitMs(fps, 0, 10));
            Assert.Equal(period - 5, FramePacing.WaitMs(fps, 5, 10));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(-100)]
        public void Unlimited_never_waits(int fps)
        {
            Assert.True(FramePacing.Unlimited(fps));
            Assert.Equal(0, FramePacing.WaitMs(fps, 0, 10));
        }

        [Theory]
        [InlineData(15)]
        [InlineData(30)]
        [InlineData(60)]
        public void A_finite_fps_is_not_unlimited(int fps)
        {
            Assert.False(FramePacing.Unlimited(fps));
        }

        [Fact]
        public void A_slow_fps_still_waits()
        {
            Assert.Equal(1000, FramePacing.WaitMs(1, 0, 10));
        }

        [Fact]
        public void A_very_high_fps_is_floored_so_the_loop_does_not_spin()
        {
            Assert.Equal(10, FramePacing.WaitMs(1000, 0, 10));
        }

        [Fact]
        public void A_slow_grab_does_not_produce_a_negative_wait()
        {
            Assert.Equal(0, FramePacing.WaitMs(30, 50, 10));
        }

        [Theory]
        [InlineData(0, 16)]
        [InlineData(-3, 16)]
        [InlineData(15, 66)]
        [InlineData(30, 33)]
        [InlineData(60, 16)]
        public void The_stream_polls_promptly_when_frames_are_unlimited(int fps, int expected)
        {
            // An unlimited capture must not make the stream loop wait 1000 ms (1000 / max(1, 0)).
            Assert.Equal(expected, FramePacing.StreamPollMs(fps));
        }

        [Fact]
        public void The_stream_poll_is_floored()
        {
            Assert.Equal(16, FramePacing.StreamPollMs(1000));
        }
    }
}
