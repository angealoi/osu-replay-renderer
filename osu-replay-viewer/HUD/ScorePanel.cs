using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Platform;
using osu.Game.Beatmaps;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Scoring;
using osu.Game.Scoring;
using osu.Game.Screens.Play;
using osuTK;
using osuTK.Graphics;
using System;
using System.Linq;

namespace osu_replay_renderer_netcore.HUD
{
    /// <summary>
    /// For the top of the screen, in the middle: a bar showing how far through the map the
    /// play is, the score under it, and under that the accuracy with the rank it currently
    /// earns beside it.
    ///
    /// Sized after a 1080p overlay, so its sizes are multiplied by 768/1080.
    /// </summary>
    public partial class ScorePanel : CompositeDrawable
    {
        private const float s = 768f / 1080;

        private const float bar_width = 340 * s;
        private const float bar_height = 6 * s;
        private const float bar_gap = 8 * s;
        private const float score_size = 54 * s;
        private const float accuracy_size = 34 * s;
        private const float line_gap = -6 * s;
        private const float rank_gap = 10 * s;
        private const float mods_gap = 6 * s;
        private const float mods_height = 52 * s;

        /// <summary>The mods of the play, as the game draws them, small and in a row.</summary>
        public partial class Mods : osu.Game.Screens.Play.HUD.ModDisplay
        {
        }

        [Resolved]
        private IBindable<System.Collections.Generic.IReadOnlyList<osu.Game.Rulesets.Mods.Mod>> mods { get; set; }

        [Resolved]
        private ScoreProcessor scoreProcessor { get; set; }

        [Resolved]
        private IGameplayClock gameplayClock { get; set; }

        [Resolved]
        private IBindable<WorkingBeatmap> working { get; set; }

        [Resolved]
        private GameHost host { get; set; }

        private Box progressFill;
        private OsuSpriteText scoreText;
        private OsuSpriteText accuracyText;
        private OsuSpriteText rankText;
        private Mods modDisplay;

        private double startTime;
        private double endTime;

        public ScorePanel()
        {
            Size = new Vector2(bar_width, bar_height + bar_gap + score_size + line_gap + accuracy_size + mods_gap + mods_height);
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            // From the first object to the end of the last, as the difficulty graph counts it.
            var objects = working.Value.Beatmap.HitObjects;

            if (objects.Count > 0)
            {
                startTime = objects[0].StartTime;
                endTime = objects.Max(o => o.GetEndTime());
            }

            InternalChild = new FillFlowContainer
            {
                Anchor = Anchor.TopCentre,
                Origin = Anchor.TopCentre,
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Vertical,
                Children = new Drawable[]
                {
                    new Container
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Size = new Vector2(bar_width, bar_height),
                        Margin = new MarginPadding { Bottom = bar_gap },
                        Masking = true,
                        CornerRadius = bar_height / 2,
                        Children = new Drawable[]
                        {
                            new Box { RelativeSizeAxes = Axes.Both, Colour = Color4.White, Alpha = 0.25f },
                            progressFill = new Box { RelativeSizeAxes = Axes.Both, Width = 0, Colour = Color4.White },
                        },
                    },
                    scoreText = new OsuSpriteText
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Font = OsuFont.Default.With(size: score_size, weight: FontWeight.Bold, fixedWidth: true),
                        Spacing = new Vector2(-2 * s, 0),
                        Shadow = true,
                    },
                    new FillFlowContainer
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Margin = new MarginPadding { Top = line_gap },
                        AutoSizeAxes = Axes.Both,
                        Direction = FillDirection.Horizontal,
                        Spacing = new Vector2(rank_gap, 0),
                        Children = new Drawable[]
                        {
                            accuracyText = new OsuSpriteText
                            {
                                Anchor = Anchor.BottomLeft,
                                Origin = Anchor.BottomLeft,
                                Font = OsuFont.Default.With(size: accuracy_size, weight: FontWeight.Bold),
                                Shadow = true,
                            },
                            rankText = new OsuSpriteText
                            {
                                Anchor = Anchor.BottomLeft,
                                Origin = Anchor.BottomLeft,
                                Font = OsuFont.Default.With(size: accuracy_size, weight: FontWeight.Bold),
                                Shadow = true,
                            },
                        },
                    },
                    new Container
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Margin = new MarginPadding { Top = mods_gap },
                        AutoSizeAxes = Axes.X,
                        Height = mods_height,
                        Child = modDisplay = new Mods
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            ExpansionMode = osu.Game.Screens.Play.HUD.ExpansionMode.AlwaysExpanded,
                        },
                    },
                },
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            modDisplay.Current.Value = Stable.StablePlay.Shown(mods.Value);

            // The score rolls to its new value, as the game's own does. Another hit on the way
            // there sends it on from where it is.
            // No zeros in front: the score grows a place at a time.
            var stable = Stable.StablePlay.Counter;
            var shownScore = new RollingNumber(scoreText, host, v => Math.Floor(v).ToString("#,0"));

            total = stable?.Total.GetBoundCopy() ?? scoreProcessor.TotalScore.GetBoundCopy();
            total.BindValueChanged(score => shownScore.RollTo(score.NewValue, score_roll), true);
            scoreProcessor.Accuracy.BindValueChanged(accuracy => accuracyText.Text = Percent(accuracy.NewValue), true);
            scoreProcessor.Rank.BindValueChanged(rank =>
            {
                rankText.Text = nameOf(rank.NewValue);
                rankText.Colour = OsuColour.ForRank(rank.NewValue);
            }, true);
        }

        private IBindable<long> total;

        /// <summary>How long the score takes to its new value after a hit, in milliseconds.</summary>
        private const double score_roll = 700;

        /// <summary>
        /// An accuracy as it is shown everywhere in the video. Rounded down, as in the game, so
        /// that it never reads as one that would have earned a better rank.
        /// </summary>
        public static string Percent(double accuracy) => $"{Math.Floor(accuracy * 10000) / 100:0.00}%";

        /// <summary>The letters a rank is known by; the silver ranks share theirs with the gold ones.</summary>
        private static string nameOf(ScoreRank rank)
        {
            switch (rank)
            {
                case ScoreRank.X:
                case ScoreRank.XH:
                    return "SS";

                case ScoreRank.S:
                case ScoreRank.SH:
                    return "S";

                case ScoreRank.F:
                    return "D";

                default:
                    return rank.ToString();
            }
        }

        protected override void Update()
        {
            base.Update();

            // Whatever size the game draws its mods at, they are fitted to the row kept for them.
            if (modDisplay.DrawHeight > 0)
                modDisplay.Scale = new Vector2(mods_height / modDisplay.DrawHeight);

            if (endTime > startTime)
                progressFill.Width = (float)Math.Clamp((gameplayClock.CurrentTime - startTime) / (endTime - startTime), 0, 1);
        }
    }
}
