using osu.Framework.Timing;

namespace osu_replay_renderer_netcore.CustomHosts.Record
{
    /// <summary>
    /// The clock that drives the whole scene graph while recording. It never looks at the
    /// system time: every call to <see cref="Advance"/> moves it forward by exactly one
    /// video frame, so the output is identical no matter how fast the machine renders.
    /// </summary>
    public class RecordClock : IFrameBasedClock
    {
        /// <summary>Length of one video frame, in milliseconds.</summary>
        public double FrameTime { get; }

        /// <summary>Index of the frame currently being simulated.</summary>
        public long CurrentFrame { get; private set; }

        private readonly int fps;

        public RecordClock(int frameRate)
        {
            fps = frameRate;
            FrameTime = 1000.0 / fps;
        }

        /// <summary>Move to the next video frame.</summary>
        public void Advance(long frames = 1)
        {
            CurrentFrame += frames;
            ElapsedFrameTime = FrameTime * frames;
        }

        /// <summary>
        /// Repeat the current frame without letting time pass. Used while the previous
        /// frame has not been captured yet.
        /// </summary>
        public void Hold() => ElapsedFrameTime = 0;

        public double ElapsedFrameTime { get; private set; }
        public double FramesPerSecond => fps;
        FrameTimeInfo IFrameBasedClock.TimeInfo => new() { Elapsed = ElapsedFrameTime, Current = CurrentTime };
        public double CurrentTime => 1000.0 * CurrentFrame / fps;
        public double Rate => 1.00;
        public bool IsRunning => true;

        public void ProcessFrame() { }
    }
}
