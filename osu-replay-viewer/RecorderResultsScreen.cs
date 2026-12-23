using osu.Framework.Graphics;
using osu.Game.Scoring;
using osu.Game.Screens.Ranking;
using osu_replay_renderer_netcore.HUD;

namespace osu_replay_renderer_netcore
{
    /// <summary>
    /// The game's results screen with its panels put out of sight and the video's own card
    /// shown in their place. Everything else the screen does stays: the blurred background,
    /// the applause.
    /// </summary>
    partial class RecorderResultsScreen : SoloResultsScreen
    {
        /// <summary>Time the screen shows only the background before the card comes in.</summary>
        private const double appear_delay = 350;

        /// <summary>The rank the play ended with.</summary>
        public ScoreRank Rank => Score.Rank;

        /// <summary>How long the screen is up, from <see cref="StartedAt"/> on.</summary>
        public double Seconds { get; set; }

        /// <summary>When the screen's time, and with it its sound, began.</summary>
        public double StartedAt { get; set; }

        /// <summary>Whether the sound that goes with the card is played.</summary>
        public bool HasSound { get; set; }

        public RecorderResultsScreen(ScoreInfo score) : base(score)
        {
            AllowRetry = false;
            AllowWatchingReplay = false;
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            foreach (Drawable own in InternalChildren)
                own.Alpha = 0;

            ResultsDisplay results;
            AddInternal(results = new ResultsDisplay(Score, Beatmap.Value));

            Scheduler.AddDelayed(() => results.Appear(Seconds * 1000, Time.Current - StartedAt, HasSound), appear_delay);
        }
    }
}
