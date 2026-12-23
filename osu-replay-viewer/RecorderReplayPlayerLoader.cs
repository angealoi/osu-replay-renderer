using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Platform;
using osu.Framework.Testing;
using osu.Game.Screens.Play;
using osu_replay_renderer_netcore.CustomHosts;
using osu_replay_renderer_netcore.HUD;
using System.Linq;

namespace osu_replay_renderer_netcore
{
    /// <summary>
    /// The game's loading screen, doubling as the video's intro: once everything has
    /// loaded it is recorded for <see cref="IntroSeconds"/> with the beatmap's details
    /// added, and only then does gameplay begin.
    /// </summary>
    partial class RecorderReplayPlayerLoader : PlayerLoader
    {
        /// <summary>How long the intro is held in the video. 0 starts the video at gameplay.</summary>
        public double IntroSeconds { get; set; }

        /// <summary>Time given to the screen's own fade-ins to finish before recording starts.</summary>
        private const double settle_time = 700;

        /// <summary>Time the video shows only the background before the card comes in.</summary>
        private const double appear_delay = 150;

        [Resolved]
        private GameHost gameHost { get; set; }

        private double? loadedAt;
        private double? introStartedAt;
        private bool introFinished;

        public RecorderReplayPlayerLoader(RecorderReplayPlayer player) : base(() => player)
        {
            // While recording the window is hidden and therefore never the active one.
            WindowShouldBeActiveForGameplayStart = false;
        }

        protected override bool ReadyForGameplay => base.ReadyForGameplay && introFinished;

        protected override void LoadComplete()
        {
            base.LoadComplete();

            // The settings panel is only useful to someone sitting at the game.
            PlayerSettings.RemoveAll(_ => true, true);

            // Neither are warnings addressed to the person about to play.
            foreach (var disclaimer in this.ChildrenOfType<PlayerLoaderDisclaimer>().ToArray())
                disclaimer.Alpha = 0;

            if (IntroSeconds > 0)
            {
                // The game's own listing of the song is long and pushes everything down the
                // screen; a more compact one takes its place and fades along with it.
                MetadataInfo.ChildrenOfType<FillFlowContainer>().First().Alpha = 0;
                ((Container)MetadataInfo.Parent).Add(intro = new IntroDisplay(Beatmap.Value, Ruleset.Value.CreateInstance(), Mods.Value) { Alpha = 0 });
            }
        }

        private IntroDisplay intro;

        protected override void Update()
        {
            base.Update();

            if (intro != null) intro.Alpha = MetadataInfo.Alpha;

            // Holding gameplay back makes the game think the user paused loading; it is us.
            MetadataInfo.UserBlocked = false;

            if (introFinished) return;

            if (IntroSeconds <= 0)
            {
                introFinished = true;
                return;
            }

            if (CurrentPlayer?.LoadState != LoadState.Ready || MetadataInfo.Alpha < 1) return;

            loadedAt ??= Time.Current;

            if (introStartedAt == null)
            {
                if (Time.Current - loadedAt < settle_time) return;

                introStartedAt = Time.Current;
                ((ReplayRecordGameHost)gameHost).StartCapture();

                // The video opens on the bare background for a moment, then the card comes in.
                Scheduler.AddDelayed(() => intro.Appear(IntroSeconds), appear_delay);
            }
            else if (Time.Current - introStartedAt >= appear_delay + InfoCard.APPEAR_DURATION + IntroSeconds * 1000)
                introFinished = true;
        }
    }
}
