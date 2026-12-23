using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Game.Beatmaps;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osu.Game.Rulesets.Difficulty;
using osu.Game.Rulesets.Difficulty.Preprocessing;
using osu.Game.Rulesets.Difficulty.Skills;
using osu.Game.Rulesets.Judgements;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Scoring;
using osu.Game.Screens.Play;
using osuTK;
using osuTK.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace osu_replay_renderer_netcore.HUD
{
    /// <summary>
    /// The bottom-left block of the gameplay HUD: how hard the map is over its length as
    /// a graph that lights up as the play moves through it, a mark under the graph for
    /// every 100, 50, miss and slider break at the moment it happened, the star rating
    /// and tempo so far, and how many of each of those judgements there have been.
    /// </summary>
    partial class StrainPanel : CompositeDrawable
    {
        /// <summary>
        /// How wide the HUD's left column is. With its margin it ends short of where the
        /// largest circles reach at the left edge of the play area, so it never covers one.
        /// </summary>
        public const float WIDTH = 172;

        private const float panel_width = WIDTH;
        private const float graph_height = 85;
        private const float row_height = 4.3f;
        // About one bar per pixel of a 1080p video, so the tops of the bars read as one line.
        private const int bar_count = 300;

        /// <summary>The graph has one point for each stretch of this many milliseconds, as played.</summary>
        private const double section_length = 400;

        // The part of the graph still to come is dimmer than the part already played.
        private const float played_alpha = 1f;
        private const float unplayed_alpha = 0.4f;

        /// <summary>
        /// The skills the graph shows, back to front, by the name the ruleset gives them:
        /// the colour of each and how see-through it is, so that the ones behind show.
        /// </summary>
        private (string Skill, string Label, Color4 Colour, float Opacity)[] layers;

        private static (string, string, Color4, float)[] layersOf(int ruleset)
        {
            var green = new Color4(140, 215, 100, 255);
            var white = new Color4(240, 240, 240, 255);
            var red = new Color4(235, 45, 45, 255);

            return ruleset switch
            {
                0 => new[] { ("Aim", "aim", green, 0.75f), ("Speed", "speed", white, 0.55f), ("Reading", "reading", red, 0.7f) },
                // Its reading, which is about scroll speed, counts for next to nothing in the rating.
                1 => new[] { ("Stamina", "stamina", green, 0.75f), ("Colour", "colour", white, 0.55f), ("Rhythm", "rhythm", red, 0.7f) },
                2 => new[] { ("Movement", "movement", green, 0.75f) },
                3 => new[] { ("Strain", "strain", green, 0.75f) },
                _ => new[] { ("", "difficulty", green, 0.75f) },
            };
        }

        /// <summary>
        /// How much each skill counts for beside the others. osu!'s are of one measure as they
        /// are; taiko's are each weighed by the ruleset's calculator before it puts them together.
        /// </summary>
        private double[] weigh(Skill[] skills, IBeatmap beatmap)
        {
            double[] weights = layers.Select(_ => 1.0).ToArray();
            if (gameplayState.Ruleset.RulesetInfo.OnlineID != 1) return weights;

            // As in TaikoDifficultyCalculator.
            const double all = 0.084375;
            const double stamina = 0.445 * all, colour = 0.375 * all, rhythm = 0.770 * all;

            bool relax = gameplayState.Mods.Any(m => m is ModRelax);
            bool convert = beatmap.BeatmapInfo.Ruleset.OnlineID == 0;
            Skill find(string name) => skills.First(s => s.GetType().Name == name);
            double value(string name) => find(name).DifficultyValue();

            double hard = ((StrainSkill)find("Stamina")).CountTopWeightedStrains(value("Stamina"));

            weights[0] = stamina * (1 + 0.15 * Math.Clamp((hard - 1000) / 555, 0, 1)) / (relax || convert ? 1.5 : 1);
            weights[1] = relax ? 0 : colour;
            weights[2] = rhythm * Math.Pow(value("Stamina") * stamina * value("Colour") * colour, 0.1);
            return weights;
        }

        [Resolved]
        private IGameplayClock gameplayClock { get; set; }

        [Resolved]
        private GameplayState gameplayState { get; set; }

        [Resolved]
        private ScoreProcessor scoreProcessor { get; set; }

        [Resolved]
        private IBindable<WorkingBeatmap> working { get; set; }

        private Box[][] bars;
        private readonly Counter[] counters = new Counter[4];

        private List<TimedDifficultyAttributes> timedAttributes;

        /// <summary>The map's difficulty up to each object, for others that need it; null if it could not be worked out.</summary>
        public List<TimedDifficultyAttributes> TimedAttributes => timedAttributes;
        private double finalStars;

        // The graph runs from the first object to the end of the last. A map can use only
        // part of a much longer song, and the graph would be squeezed into a corner otherwise.
        private double startTime;
        private double endTime;

        private OsuSpriteText starsText;
        private OsuSpriteText bpmText;

        private int shownBars = -1;
        private string shownStars;
        private int shownBpm = -1;

        [BackgroundDependencyLoader]
        private void load()
        {
            var hitObjects = gameplayState.Beatmap.HitObjects;
            startTime = hitObjects.Count > 0 ? hitObjects[0].StartTime : 0;
            endTime = hitObjects.Count > 0 ? Math.Max(hitObjects.Max(h => h.GetEndTime()), startTime + 1) : 1;

            layers = layersOf(gameplayState.Ruleset.RulesetInfo.OnlineID);
            bars = new Box[layers.Length][];

            float[][] heights = calculateStrains();
            calculateStars();

            Width = panel_width;
            AutoSizeAxes = Axes.Y;

            Container graph;
            FillFlowContainer legend;
            FillFlowContainer segments;
            FillFlowContainer counts;

            counters[0] = new Counter(Color4Extensions.FromHex("27b641"), Color4Extensions.FromHex("aaff81"), new Color4(0, 30, 0, 204));
            counters[1] = new Counter(Color4Extensions.FromHex("b87f34"), Color4Extensions.FromHex("ffe97f"), new Color4(30, 15, 0, 204));
            counters[2] = new Counter(Color4Extensions.FromHex("b83133"), Color4Extensions.FromHex("fd7e7e"), new Color4(30, 0, 0, 204));
            counters[3] = new Counter(Color4Extensions.FromHex("b8b8b8"), Color4.White, new Color4(39, 39, 39, 204));

            InternalChild = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Children = new Drawable[]
                {
                    graph = new Container
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = graph_height,
                    },
                    new FillFlowContainer
                    {
                        RelativeSizeAxes = Axes.X,
                        AutoSizeAxes = Axes.Y,
                        Direction = FillDirection.Vertical,
                        ChildrenEnumerable = counters.Select(c => c.Row),
                    },
                    // Which colour is which skill.
                    legend = new FillFlowContainer
                    {
                        RelativeSizeAxes = Axes.X,
                        AutoSizeAxes = Axes.Y,
                        Margin = new MarginPadding { Top = 4 },
                        Direction = FillDirection.Horizontal,
                        Spacing = new Vector2(12, 0),
                    },
                    // Star rating and tempo as they stand at this point of the map.
                    new Container
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = 29,
                        Margin = new MarginPadding { Top = 5 },
                        Masking = true,
                        CornerRadius = 4.5f,
                        Children = new Drawable[]
                        {
                            new Box
                            {
                                RelativeSizeAxes = Axes.Both,
                                Colour = new Color4(165, 165, 165, 225),
                            },
                            new FillFlowContainer
                            {
                                Anchor = Anchor.CentreLeft,
                                Origin = Anchor.CentreLeft,
                                X = 9,
                                AutoSizeAxes = Axes.Both,
                                Direction = FillDirection.Horizontal,
                                Spacing = new Vector2(4, 0),
                                Children = new Drawable[]
                                {
                                    new SpriteIcon
                                    {
                                        Anchor = Anchor.CentreLeft,
                                        Origin = Anchor.CentreLeft,
                                        Icon = FontAwesome.Solid.Star,
                                        Size = new Vector2(12),
                                    },
                                    starsText = new OsuSpriteText
                                    {
                                        Anchor = Anchor.CentreLeft,
                                        Origin = Anchor.CentreLeft,
                                        Font = OsuFont.Torus.With(size: 16, weight: FontWeight.SemiBold),
                                    },
                                }
                            },
                            bpmText = new OsuSpriteText
                            {
                                Anchor = Anchor.CentreRight,
                                Origin = Anchor.CentreRight,
                                X = -10,
                                Font = OsuFont.Torus.With(size: 16, weight: FontWeight.SemiBold),
                            },
                        }
                    },
                    // One coloured stretch per judgement, each with its count underneath.
                    new Container
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = 3.7f,
                        Margin = new MarginPadding { Top = 5.5f },
                        Child = new Container
                        {
                            RelativeSizeAxes = Axes.Both,
                            Masking = true,
                            CornerRadius = 1.85f,
                            Child = segments = new FillFlowContainer
                            {
                                RelativeSizeAxes = Axes.Both,
                                Direction = FillDirection.Horizontal,
                            },
                        },
                    },
                    counts = new FillFlowContainer
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = 22,
                        Margin = new MarginPadding { Top = 7 },
                        Direction = FillDirection.Horizontal,
                    },
                }
            };

            for (int layer = 0; layer < layers.Length; layer++)
            {
                Container content;

                // Each skill fades as a whole, so that its bars do not darken one another where they overlap.
                graph.Add(new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Alpha = layers[layer].Opacity,
                    Child = content = new Container { RelativeSizeAxes = Axes.Both },
                });

                addBars(content, bars[layer] = new Box[bar_count], heights[layer], layers[layer].Colour, unplayed_alpha);

                legend.Add(new FillFlowContainer
                {
                    AutoSizeAxes = Axes.Both,
                    Direction = FillDirection.Horizontal,
                    Spacing = new Vector2(3, 0),
                    Children = new Drawable[]
                    {
                        new Circle
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Size = new Vector2(11, 4.5f),
                            Colour = layers[layer].Colour,
                        },
                        new OsuSpriteText
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Text = layers[layer].Label,
                            Font = OsuFont.Torus.With(size: 10, weight: FontWeight.SemiBold),
                            Shadow = true,
                        },
                    }
                });
            }

            foreach (var counter in counters)
            {
                segments.Add(new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Width = 0.25f,
                    Colour = counter.Colour,
                });

                counts.Add(new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Width = 0.25f,
                    Child = counter.Text,
                });
            }
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            scoreProcessor.NewJudgement += onJudgement;
            scoreProcessor.JudgementReverted += onReverted;
        }

        private void onJudgement(JudgementResult result) => countFor(result.Type)?.Add(progress);

        private void onReverted(JudgementResult result) => countFor(result.Type)?.RemoveLast();

        private Counter countFor(HitResult type)
        {
            switch (type)
            {
                case HitResult.Ok:
                    return counters[0];

                case HitResult.Meh:
                    return counters[1];

                case HitResult.Miss:
                    return counters[2];

                default:
                    // A slider break: the combo is lost without a miss on the circle itself.
                    return type.BreaksCombo() ? counters[3] : null;
            }
        }

        /// <summary>
        /// How far through the map the play is, from the first object (0) to the end of the last (1).
        /// </summary>
        private float progress => (float)Math.Clamp((gameplayClock.CurrentTime - startTime) / (endTime - startTime), 0, 1);

        protected override void Update()
        {
            base.Update();

            int played = (int)Math.Round(progress * bar_count);

            if (played != shownBars)
            {
                for (int i = 0; i < bar_count; i++)
                {
                    foreach (var layer in bars)
                        layer[i].Alpha = i < played ? played_alpha : unplayed_alpha;
                }

                shownBars = played;
            }

            string stars = currentStars().ToString("0.0#");

            if (stars != shownStars)
                starsText.Text = shownStars = stars;

            int bpm = (int)Math.Round(working.Value.Beatmap.ControlPointInfo.TimingPointAt(gameplayClock.CurrentTime).BPM * gameplayClock.GetTrueGameplayRate());

            if (bpm != shownBpm)
            {
                bpmText.Text = $"{bpm}BPM";
                shownBpm = bpm;
            }
        }

        private double currentStars()
        {
            if (timedAttributes == null || timedAttributes.Count == 0)
                return finalStars;

            double time = gameplayClock.CurrentTime;
            int low = 0, high = timedAttributes.Count - 1, found = -1;

            while (low <= high)
            {
                int mid = (low + high) / 2;

                if (timedAttributes[mid].Time <= time)
                {
                    found = mid;
                    low = mid + 1;
                }
                else
                    high = mid - 1;
            }

            return found < 0 ? 0 : timedAttributes[found].Attributes.StarRating;
        }

        private void calculateStars()
        {
            try
            {
                var calculator = gameplayState.Ruleset.CreateDifficultyCalculator(working.Value);

                // Given nothing to stop it by, the calculator gives up after ten seconds, which a
                // very long map can take. There is no hurry here: the video's clock stands still.
                using var never = new CancellationTokenSource();
                timedAttributes = calculator.CalculateTimed(gameplayState.Mods, never.Token);
                finalStars = timedAttributes.Count > 0 ? timedAttributes[^1].Attributes.StarRating : 0;
            }
            catch (Exception e)
            {
                Console.WriteLine($"Star rating over time is unavailable: {e.Message}");
                timedAttributes = null;
            }
        }

        private static void addBars(Container graph, Box[] bars, float[] heights, Color4 colour, float alpha)
        {
            for (int i = 0; i < bar_count; i++)
            {
                graph.Add(bars[i] = new Box
                {
                    Anchor = Anchor.BottomLeft,
                    Origin = Anchor.BottomLeft,
                    RelativeSizeAxes = Axes.Both,
                    RelativePositionAxes = Axes.X,
                    X = (float)i / bar_count,
                    Width = 1f / bar_count,
                    Height = heights[i],
                    Colour = colour,
                    Alpha = alpha,
                    // Soft along the top only: neighbouring bars must meet without a seam between them.
                    EdgeSmoothness = new Vector2(0, 1),
                });
            }
        }

        /// <summary>
        /// The height of every bar of every layer, from 0 to 1 of the highest point of the
        /// highest skill, so that the skills can be told apart by size as well. The game's
        /// difficulty calculator works strain out object by object but keeps it to itself,
        /// so its steps are run here by hand to read the values off each skill.
        /// </summary>
        private float[][] calculateStrains()
        {
            float[][] result = layers.Select(_ => new float[bar_count]).ToArray();

            try
            {
                const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;

                var calculator = gameplayState.Ruleset.CreateDifficultyCalculator(working.Value);
                Type type = typeof(DifficultyCalculator);

                type.GetMethod("preProcess", hidden).Invoke(calculator, new object[] { gameplayState.Mods, CancellationToken.None });

                var beatmap = (IBeatmap)type.GetProperty("Beatmap", hidden).GetValue(calculator);
                var mods = (Mod[])type.GetField("playableMods", hidden).GetValue(calculator);
                var skills = (Skill[])calculator.GetType().GetMethod("CreateSkills", hidden).Invoke(calculator, new object[] { beatmap, mods });
                var objects = ((IEnumerable<DifficultyHitObject>)type.GetMethod("getDifficultyHitObjects", hidden).Invoke(calculator, null)).ToList();

                if (skills.Length == 0 || objects.Count == 0)
                    return result;

                foreach (var o in objects)
                {
                    foreach (var skill in skills)
                        skill.Process(o);
                }

                double rate = Math.Max(osu.Game.Utils.ModUtils.CalculateRateWithMods(gameplayState.Mods), 0.01);
                double[] times = objects.Select(o => o.BaseObject.StartTime / rate).ToArray();

                double highest = 0;
                double[] weights = weigh(skills, beatmap);
                double[][] values = new double[layers.Length][];

                for (int layer = 0; layer < layers.Length; layer++)
                {
                    // The first of its name: aim is worked out a second time without sliders.
                    Skill skill = skills.FirstOrDefault(s => s.GetType().Name == layers[layer].Skill);

                    if (skill == null)
                        continue;

                    values[layer] = graphOf(times, skill, rate).Select(v => v * weights[layer]).ToArray();
                    highest = Math.Max(highest, values[layer].Max());
                }

                // A ruleset with none of these skills gets its first one, in the first colour.
                if (highest <= 0)
                {
                    values[0] = graphOf(times, skills[0], rate);
                    highest = values[0].Max();
                }

                if (highest <= 0)
                    return result;

                for (int layer = 0; layer < layers.Length; layer++)
                {
                    if (values[layer] == null)
                        continue;

                    for (int i = 0; i < bar_count; i++)
                        result[layer][i] = (float)Math.Clamp(values[layer][i] / highest, 0, 1);
                }
            }
            catch (Exception e)
            {
                Console.WriteLine($"Difficulty graph is unavailable: {(e.InnerException ?? e).Message}");

                foreach (float[] layer in result)
                    Array.Clear(layer);
            }

            return result;
        }

        /// <summary>
        /// One skill's graph. As the overlay this follows gets it: the highest strain in each
        /// 400 ms of the map as played,
        /// a smooth line through those points, and the area under the line filled.
        /// </summary>
        /// <param name="times">When each object starts, in milliseconds as played.</param>
        /// <param name="skill">The skill, with every object processed.</param>
        /// <param name="rate">How much faster than written the song is played.</param>
        private double[] graphOf(double[] times, Skill skill, double rate)
        {
            var values = skill.GetObjectDifficulties();
            int count = Math.Min(values.Count, times.Length);

            // Strain falls away between objects. How fast is each skill's own business; these are osu!'s.
            double decayBase = skill.GetType().Name switch
            {
                "Aim" => 0.2,
                "Speed" => 0.3,
                "Reading" => 0.8,
                "Stamina" => 0.4,
                "Colour" => 0.8,
                "Rhythm" => 0.4,
                "Movement" => 0.2,
                "Strain" => 0.3,
                _ => 0.25,
            };

            double total = (endTime - startTime) / rate;
            // Other modes' skills can leave out more than the first object, which can stand well ahead of the rest.
            int before = gameplayState.Ruleset.RulesetInfo.OnlineID == 0
                ? 0
                : (int)Math.Max(0, (times[0] - startTime / rate) / section_length);
            int sections = (int)Math.Floor((times[count - 1] - times[0]) / section_length) + 1;
            double[] points = new double[Math.Max(before + sections, (int)Math.Ceiling(total / section_length))];

            int next = 0;

            for (int section = 0; section < sections; section++)
            {
                double from = times[0] + section * section_length;
                double peak = 0;

                // What is left, at the start of this section, of the strain at the object before it.
                if (next > 0)
                    peak = Math.Max(values[next - 1], 0) * Math.Pow(decayBase, (from - times[next - 1]) / 1000);

                for (; next < count && times[next] < from + section_length; next++)
                    peak = Math.Max(peak, values[next]);

                points[before + section] = peak;
            }

            double[] heights = new double[bar_count];

            // The slope of the line at each point, chosen so that it never overshoots a point
            // on its way to the next (monotone cubic interpolation).
            int n = points.Length;
            double[] slopes = new double[n];

            for (int i = 0; i < n; i++)
            {
                double left = i > 0 ? points[i] - points[i - 1] : 0;
                double right = i < n - 1 ? points[i + 1] - points[i] : 0;

                if (i == 0)
                    slopes[i] = right;
                else if (i == n - 1)
                    slopes[i] = left;
                else if (left * right <= 0)
                    slopes[i] = 0;
                else
                    slopes[i] = 2 * left * right / (left + right);
            }

            double valueAt(double x)
            {
                x = Math.Clamp(x, 0, n - 1);
                int i = Math.Min((int)x, n - 2);

                if (i < 0)
                    return points[0];

                double t = x - i;
                double t2 = t * t;
                double t3 = t2 * t;

                return (2 * t3 - 3 * t2 + 1) * points[i]
                       + (t3 - 2 * t2 + t) * slopes[i]
                       + (-2 * t3 + 3 * t2) * points[i + 1]
                       + (t3 - t2) * slopes[i + 1];
            }

            for (int bar = 0; bar < bar_count; bar++)
            {
                // A bar is as tall as the line gets anywhere across its width.
                double from = (double)bar / bar_count * (n - 1);
                double to = (double)(bar + 1) / bar_count * (n - 1);
                double value = Math.Max(valueAt(from), valueAt(to));

                for (int i = (int)Math.Ceiling(from); i <= to && i < n; i++)
                    value = Math.Max(value, points[i]);

                for (int step = 1; step < 4; step++)
                    value = Math.Max(value, valueAt(from + (to - from) * step / 4));

                heights[bar] = Math.Max(value, 0);
            }

            return heights;
        }

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            if (scoreProcessor != null)
            {
                scoreProcessor.NewJudgement -= onJudgement;
                scoreProcessor.JudgementReverted -= onReverted;
            }
        }

        /// <summary>
        /// One kind of judgement: its count, and the row under the graph marking where each one fell.
        /// </summary>
        private class Counter
        {
            public readonly Color4 Colour;
            public readonly Container Row;
            public readonly OsuSpriteText Text;

            private readonly Color4 markColour;
            private readonly Container marks;
            private int count;

            public Counter(Color4 colour, Color4 markColour, Color4 rowColour)
            {
                Colour = colour;
                this.markColour = markColour;

                // Takes no room until the first judgement of this kind.
                Row = new Container
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 0,
                    Masking = true,
                    Children = new Drawable[]
                    {
                        new Box { RelativeSizeAxes = Axes.Both, Colour = rowColour },
                        marks = new Container { RelativeSizeAxes = Axes.Both },
                    }
                };

                Text = new OsuSpriteText
                {
                    Anchor = Anchor.TopCentre,
                    Origin = Anchor.TopCentre,
                    Text = "0x",
                    Font = OsuFont.Torus.With(size: 20, weight: FontWeight.SemiBold),
                    Shadow = true,
                };
            }

            public void Add(float position)
            {
                count++;
                Text.Text = $"{count}x";
                Row.ResizeHeightTo(row_height, 300, Easing.Out);

                marks.Add(new Box
                {
                    RelativeSizeAxes = Axes.Y,
                    RelativePositionAxes = Axes.X,
                    X = position,
                    Width = 0.75f,
                    Colour = markColour,
                    EdgeSmoothness = Vector2.Zero,
                });
            }

            public void RemoveLast()
            {
                if (count == 0)
                    return;

                count--;
                Text.Text = $"{count}x";

                if (marks.Count > 0)
                    marks.Remove(marks[^1], true);

                if (count == 0)
                    Row.ResizeHeightTo(0, 300, Easing.Out);
            }
        }
    }
}
