using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Track;
using osu.Framework.Platform;
using osu.Framework.Timing;
using osu.Game.Beatmaps;
using osu.Game.Beatmaps.ControlPoints;
using osu.Game.Screens.Play;
using osu.Game.Storyboards;
using System;
using System.Linq;
using System.Reflection;

namespace osu_replay_renderer_netcore.CustomHosts.Record
{
    /// <summary>
    /// Replaces <see cref="MasterGameplayClockContainer"/> while recording.
    ///
    /// The stock container follows the audio track, which runs on real time. Here gameplay
    /// time is instead advanced by "one video frame x current playback rate" on every update,
    /// so each rendered frame sits at an exact, reproducible point of the beatmap. The
    /// playback rate is read from the same adjustment list mods write to (Double Time,
    /// Wind Up, Adaptive Speed, ...), so rate mods follow the game's own logic.
    /// </summary>
    public partial class RecordGameplayClockContainer : GameplayClockContainer, IBeatSyncProvider
    {
        private readonly RecordSourceClock source;
        private readonly IBeatmap beatmap;

        private bool trackPlaced;

        [Resolved]
        private GameHost host { get; set; }

        public RecordGameplayClockContainer(WorkingBeatmap working, double gameplayStartTime)
            : this(new RecordSourceClock(), working, gameplayStartTime)
        {
        }

        private RecordGameplayClockContainer(RecordSourceClock source, WorkingBeatmap working, double gameplayStartTime)
            // Offsets exist to compensate for the latency of a real audio device, and
            // decoupling exists to let time run where the track cannot. Neither applies
            // to a clock we fully control.
            : base(source, applyOffsets: false, requireDecoupling: false)
        {
            this.source = source;
            beatmap = working.Beatmap;

            GameplayStartTime = gameplayStartTime;
            StartTime = findEarliestStartTime(gameplayStartTime, beatmap, working.Storyboard);

            disableInterpolation();
        }

        /// <summary>
        /// The framed clock smooths its source using a real-time stopwatch, which would make
        /// gameplay time depend on rendering speed. A negative tolerance makes it take the
        /// source time verbatim on every frame.
        /// </summary>
        private void disableInterpolation()
        {
            FieldInfo field = typeof(FramedBeatmapClock).GetField("interpolatedTrack", BindingFlags.NonPublic | BindingFlags.Instance)
                              ?? throw new InvalidOperationException("FramedBeatmapClock.interpolatedTrack not found; osu.Game internals have changed.");

            var interpolating = (InterpolatingFramedClock)field.GetValue(GameplayClock);
            interpolating.AllowableErrorMilliseconds = -1;
        }

        // Mirrors MasterGameplayClockContainer.findEarliestStartTime, which is private.
        private static double findEarliestStartTime(double gameplayStartTime, IBeatmap beatmap, Storyboard storyboard)
        {
            double time = Math.Min(0, gameplayStartTime);

            double? firstStoryboardEvent = storyboard.EarliestEventTime;
            if (firstStoryboardEvent != null)
                time = Math.Min(time, firstStoryboardEvent.Value);

            double firstHitObjectTime = beatmap.HitObjects.First().StartTime;
            if (beatmap.AudioLeadIn > 0)
                time = Math.Min(time, firstHitObjectTime - beatmap.AudioLeadIn);

            return time;
        }

        protected override void Update()
        {
            double frequency = AdjustmentsFromMods.AggregateFrequency.Value;
            double tempo = AdjustmentsFromMods.AggregateTempo.Value;

            source.Rate = frequency * tempo;
            source.Advance(Clock.ElapsedFrameTime);

            if (!trackPlaced && source.IsRunning && source.CurrentTime >= 0)
            {
                trackPlaced = true;

                if (host is ReplayRecordGameHost recordHost)
                {
                    // Gameplay time may already be slightly past zero on this frame;
                    // convert that overshoot back into output (video) time.
                    double overshootSeconds = source.Rate > 0 ? source.CurrentTime / source.Rate / 1000.0 : 0;
                    recordHost.PlaceTrack(recordHost.OutputTimeSeconds - overshootSeconds, frequency, tempo);
                }
            }

            base.Update();
        }

        ControlPointInfo IBeatSyncProvider.ControlPoints => beatmap.ControlPointInfo;

        // There is no live audio stream to analyse while rendering offline.
        ChannelAmplitudes IHasAmplitudes.CurrentAmplitudes => ChannelAmplitudes.Empty;

        IClock IBeatSyncProvider.Clock => this;
    }

    /// <summary>
    /// A clock that only moves when told to.
    /// </summary>
    public class RecordSourceClock : IAdjustableClock
    {
        public double CurrentTime { get; private set; }
        public double Rate { get; set; } = 1;
        public bool IsRunning { get; private set; }

        /// <summary>Advance by an amount of output time, scaled by the playback rate.</summary>
        public void Advance(double elapsedOutputMilliseconds)
        {
            if (IsRunning) CurrentTime += elapsedOutputMilliseconds * Rate;
        }

        public void Reset()
        {
            CurrentTime = 0;
            IsRunning = false;
        }

        public void Start() => IsRunning = true;
        public void Stop() => IsRunning = false;

        public bool Seek(double position)
        {
            CurrentTime = position;
            return true;
        }

        public void ResetSpeedAdjustments() => Rate = 1;
    }
}
