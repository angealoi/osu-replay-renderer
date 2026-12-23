using osu.Framework.Allocation;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Platform;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osu.Game.Rulesets.Difficulty;
using osu.Game.Rulesets.Judgements;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Scoring;
using osu.Game.Scoring;
using osu.Game.Screens.Play;
using osuTK;
using osuTK.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;

namespace osu_replay_renderer_netcore.HUD
{
    /// <summary>
    /// One strip for the bottom of the screen: the combo on the left, a hit error bar in the
    /// middle with the unstable rate over it, and the play's worth in pp on the right.
    ///
    /// The bar is laid out after "HitErrorMeter by KapiWilq", a tosu counter drawn for a 1080p
    /// screen, so its sizes are multiplied by 768/1080 for the game's coordinates. As there,
    /// the bar's length follows the hit windows (1.125 of the counter's pixels for every
    /// millisecond), each judgement has its own stretch of colour, every hit leaves a line in
    /// the colour of the stretch it landed in, and the arrow follows the recent hits' average.
    /// </summary>
    public partial class HitErrorBar : CompositeDrawable
    {
        private const float s = 768f / 1080;

        // As the counter has it.
        private const float width_per_millisecond = 1.125f * s;
        private const float bar_height = 6 * s;
        private const float row_height = 36 * s;
        private const float main_tick_width = 4 * s;
        private const float main_tick_height = 24 * s;
        private const float line_width = 4 * s;
        private const float line_height = 36 * s;
        private const float arrow_height = 8 * s;
        private const float arrow_gap = 4 * s;
        private const float rate_size = 34 * s;
        private const float rate_gap = 6 * s;
        private const float number_size = 40 * s;
        private const float side_gap = 16 * s;
        private const float side_width = 130 * s;

        /// <summary>How long a hit's line takes to grow to its height, and then to fade away.</summary>
        private const double line_appear = 250;
        private const double line_fade = 3000;

        /// <summary>How much larger the combo and the pp get with a hit, and how long they take to go back.</summary>
        private const float pop_scale = 1.08f;
        private const double pop_duration = 150;

        /// <summary>How long they take back to white after the combo was lost.</summary>
        private const double combo_lost_duration = 600;
        private static readonly Color4 combo_lost_colour = new Color4(0xff, 0x45, 0x45, 255);

        /// <summary>How long the pp take to their new value. Short, as they change with every hit.</summary>
        private const double performance_roll = 350;

        // The counter's colours for 320, 300, 200, 100 and 50.
        private static readonly Color4 perfect_colour = new Color4(0x99, 0xdd, 0xff, 255);
        private static readonly Color4 great_colour = new Color4(0x47, 0xb6, 0xeb, 255);
        private static readonly Color4 good_colour = new Color4(0x99, 0xff, 0xa0, 255);
        private static readonly Color4 ok_colour = new Color4(0x47, 0xeb, 0x54, 255);
        private static readonly Color4 meh_colour = new Color4(0xeb, 0xc2, 0x47, 255);

        private readonly HitWindows hitWindows;
        private readonly Func<List<TimedDifficultyAttributes>> timedAttributes;

        [Resolved]
        private ScoreProcessor scoreProcessor { get; set; }

        [Resolved]
        private GameplayState gameplayState { get; set; }

        [Resolved]
        private GameHost host { get; set; }

        private Container lines;
        private Drawable arrow;
        private OsuSpriteText comboText;
        private OsuSpriteText rateText;

        // The number shown runs up or down to the real one over half a second.
        private double shownRate;
        private double targetRate;
        private OsuSpriteText performanceText;
        private RollingNumber performanceNumber;

        private readonly List<(double length, Color4 colour)> windows = new List<(double, Color4)>();
        private readonly double widestWindow;
        private readonly float barWidth;

        // For the unstable rate: ten times the spread of the hits' timing.
        private int hits;
        private double offsetSum;
        private double offsetSquareSum;

        private double? average;

        private PerformanceCalculator performanceCalculator;
        private ScoreInfo liveScore;
        private JudgementResult lastResult;
        private int shownPerformance = -1;

        /// <param name="hitWindows">How early or late a hit may be for each judgement.</param>
        /// <param name="timedAttributes">The map's difficulty up to each object, once it has been worked out.</param>
        public HitErrorBar(HitWindows hitWindows, Func<List<TimedDifficultyAttributes>> timedAttributes)
        {
            this.hitWindows = hitWindows;
            this.timedAttributes = timedAttributes;

            foreach (var (result, length) in hitWindows.GetAllAvailableWindows().Where(w => w.result != HitResult.Miss && w.length > 0).OrderBy(w => w.length))
                windows.Add((length, colourFor(result)));

            widestWindow = windows.Count > 0 ? windows[^1].length : 0;

            // Easy maps with slowing mods have very wide windows; the strip has to stay on the screen.
            barWidth = Math.Clamp(2 * MathF.Floor((float)widestWindow * width_per_millisecond), 60, 450);

            Size = new Vector2(barWidth + 2 * (side_gap + side_width), rate_size + rate_gap + arrow_height + arrow_gap + row_height);
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            var ownInfo = gameplayState.Score.ScoreInfo;

            performanceCalculator = gameplayState.Ruleset.CreatePerformanceCalculator();
            liveScore = new ScoreInfo(ownInfo.BeatmapInfo, ownInfo.Ruleset) { Mods = gameplayState.Mods.Select(m => m.DeepClone()).ToArray() };

            Container bands;

            InternalChildren = new Drawable[]
            {
                rateText = new OsuSpriteText
                {
                    Anchor = Anchor.TopCentre,
                    Origin = Anchor.TopCentre,
                    Font = OsuFont.Default.With(size: rate_size, weight: FontWeight.Bold),
                    Shadow = true,
                    Text = "0",
                },
                // Everything that is placed along the bar, with the bar's centre as its zero.
                new Container
                {
                    Anchor = Anchor.BottomCentre,
                    Origin = Anchor.BottomCentre,
                    Size = new Vector2(barWidth, row_height),
                    Children = new Drawable[]
                    {
                        bands = new Container
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            Size = new Vector2(barWidth, bar_height),
                            Masking = true,
                            CornerRadius = bar_height / 2,
                        },
                        lines = new Container
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            RelativeSizeAxes = Axes.Y,
                        },
                        // Where a perfectly timed hit lands.
                        new Container
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            Size = new Vector2(main_tick_width, main_tick_height),
                            Masking = true,
                            CornerRadius = main_tick_width / 2,
                            EdgeEffect = new osu.Framework.Graphics.Effects.EdgeEffectParameters
                            {
                                Type = osu.Framework.Graphics.Effects.EdgeEffectType.Shadow,
                                Colour = Color4.Black.Opacity(0.6f),
                                Radius = 5 * s,
                            },
                            Child = new Box { RelativeSizeAxes = Axes.Both, Colour = Color4.White },
                        },
                        arrow = new SpriteIcon
                        {
                            Anchor = Anchor.TopCentre,
                            Origin = Anchor.BottomCentre,
                            Y = -arrow_gap,
                            Size = new Vector2(arrow_height * 1.75f, arrow_height),
                            Icon = FontAwesome.Solid.ChevronDown,
                            Shadow = true,
                        },
                    },
                },
                comboText = new OsuSpriteText
                {
                    Anchor = Anchor.BottomCentre,
                    Origin = Anchor.CentreRight,
                    Position = new Vector2(-(barWidth / 2 + side_gap), -row_height / 2),
                    Font = OsuFont.Default.With(size: number_size, weight: FontWeight.Bold),
                    Shadow = true,
                    Text = "0x",
                },
                performanceText = new OsuSpriteText
                {
                    Anchor = Anchor.BottomCentre,
                    Origin = Anchor.CentreLeft,
                    Position = new Vector2(barWidth / 2 + side_gap, -row_height / 2),
                    Font = OsuFont.Default.With(size: number_size, weight: FontWeight.Bold),
                    Shadow = true,
                },
            };

            performanceNumber = new RollingNumber(performanceText, host, v => $"{Math.Round(v):0}pp");

            if (windows.Count == 0)
                bands.Add(new Box { RelativeSizeAxes = Axes.Both, Colour = great_colour });

            // Each judgement's stretch runs from where the better one's ends, on both sides.
            double from = 0;

            foreach (var (length, colour) in windows)
            {
                addBand(bands, from, length, colour);
                from = length;
            }
        }

        private static Color4 colourFor(HitResult result)
        {
            switch (result)
            {
                case HitResult.Perfect: return perfect_colour;
                case HitResult.Great: return great_colour;
                case HitResult.Good: return good_colour;
                case HitResult.Ok: return ok_colour;
                default: return meh_colour;
            }
        }

        /// <summary>The same stretch of time on both sides of the centre.</summary>
        private void addBand(Container bands, double from, double to, Color4 colour)
        {
            float start = position(from);
            float width = position(to) - start;

            foreach (int side in new[] { -1, 1 })
            {
                bands.Add(new Box
                {
                    Anchor = Anchor.Centre,
                    Origin = side < 0 ? Anchor.CentreRight : Anchor.CentreLeft,
                    X = side * start,
                    Width = width,
                    RelativeSizeAxes = Axes.Y,
                    Colour = colour,
                    // Neighbouring stretches meet exactly, with no softened edge between them.
                    EdgeSmoothness = new Vector2(0, 1),
                });
            }
        }

        /// <summary>How far from the bar's centre a hit that much early (negative) or late lands.</summary>
        private float position(double offset) =>
            widestWindow <= 0 ? 0 : (float)(Math.Clamp(offset / widestWindow, -1, 1) * barWidth / 2);

        protected override void LoadComplete()
        {
            base.LoadComplete();

            comboText.Text = $"{scoreProcessor.Combo.Value}x";
            scoreProcessor.Combo.BindValueChanged(combo => showCombo(combo.OldValue, combo.NewValue));
            scoreProcessor.NewJudgement += onJudgement;
        }

        private void showCombo(int before, int combo)
        {
            // It goes up by one at a time, so there is nothing to roll through.
            comboText.Text = $"{combo}x";

            // The numbers on both sides of the bar beat with the hits, away from it, and light
            // up red where the combo is lost.
            foreach (var number in new[] { comboText, performanceText })
            {
                if (combo > before)
                    number.ScaleTo(pop_scale).ScaleTo(1, pop_duration, Easing.OutQuad);
                else
                    number.FlashColour(combo_lost_colour, combo_lost_duration, Easing.InQuad);
            }
        }

        private void onJudgement(JudgementResult result)
        {
            lastResult = result;

            if (!result.IsHit || !result.Type.IsScorable() || result.Type.IsBonus()) return;

            // Slider ticks and the like have no timing to be early or late against.
            if (result.HitObject.HitWindows == null || result.HitObject.HitWindows.WindowFor(HitResult.Miss) == 0) return;

            double offset = result.TimeOffset;

            // The end of a held note may be off by more than its start for the same judgement.
            // On the bar it goes where a start that was judged alike would.
            double shown = result.HitObject is osu.Game.Rulesets.Mania.Objects.TailNote ? offset / osu.Game.Rulesets.Mania.Objects.TailNote.RELEASE_WINDOW_LENIENCE : offset;

            // The start of a slider in a play from osu!stable is only ever hit or missed, whatever its timing.
            HitResult judged = result.Type.IsBasic() ? result.Type : result.HitObject.HitWindows.ResultFor(offset);

            Schedule(() => addLine(shown, colourFor(judged)));

            // Measured at the song's own speed, as the game does it.
            double atNormalSpeed = offset / Math.Max(result.GameplayRate ?? 1, 0.01);

            hits++;
            offsetSum += atNormalSpeed;
            offsetSquareSum += atNormalSpeed * atNormalSpeed;

            double mean = offsetSum / hits;
            double unstableRate = 10 * Math.Sqrt(Math.Max(offsetSquareSum / hits - mean * mean, 0));

            targetRate = unstableRate;
        }

        private void addLine(double offset, Color4 colour)
        {
            // Grows out of the bar, then fades; drawn so that lines over one another add up to
            // something brighter, as the counter's "screen" blending does.
            var line = new Container
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                X = position(offset),
                Size = new Vector2(line_width, 0),
                Masking = true,
                CornerRadius = line_width / 2,
                Blending = BlendingParameters.Additive,
                Child = new Box { RelativeSizeAxes = Axes.Both, Colour = colour },
            };

            lines.Add(line);
            line.ResizeHeightTo(line_height, line_appear, Easing.OutQuint)
                .Then().FadeOut(line_fade)
                .Expire();

            // Each hit pulls the arrow a tenth of the way towards itself.
            average = average is double before ? before * 0.9 + offset * 0.1 : offset;
            arrow.MoveToX(position(average.Value), 800, Easing.OutQuint);
        }

        protected override void Update()
        {
            base.Update();

            if (shownRate != targetRate)
            {
                double step = Math.Abs(targetRate - shownRate) * Math.Min(Math.Max(Time.Elapsed, 0) / 150, 1);
                shownRate = Math.Abs(targetRate - shownRate) < 0.005 ? targetRate : shownRate + Math.Sign(targetRate - shownRate) * step;
                rateText.Text = shownRate.ToString("0");
            }

            if (lastResult == null) return;

            // Worked out once a frame at most, however many judgements the frame brought.
            JudgementResult result = lastResult;
            lastResult = null;

            var attributes = timedAttributes();

            if (attributes == null || attributes.Count == 0 || performanceCalculator == null) return;

            try
            {
                int index = attributes.BinarySearch(new TimedDifficultyAttributes(result.HitObject.GetEndTime(), null));
                if (index < 0) index = ~index - 1;

                scoreProcessor.PopulateScore(liveScore);
                int performance = (int)Math.Round(performanceCalculator.Calculate(liveScore, attributes[Math.Clamp(index, 0, attributes.Count - 1)].Attributes).Total);

                if (performance != shownPerformance)
                    performanceNumber.RollTo(shownPerformance = performance, performance_roll);
            }
            catch
            {
                // Keeps the last value that could be worked out.
            }
        }

        protected override void Dispose(bool isDisposing)
        {
            if (scoreProcessor != null)
                scoreProcessor.NewJudgement -= onJudgement;

            base.Dispose(isDisposing);
        }
    }
}
