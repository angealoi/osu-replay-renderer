using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Game.Rulesets.Osu;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osu.Game.Screens.Play.HUD;
using osuTK;
using osuTK.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;

namespace osu_replay_renderer_netcore.HUD
{
    /// <summary>
    /// One row per key: a bar that lights while the key is down, the number of presses so far,
    /// and a tile for every press that grows out of the bar while the key is held and then
    /// drifts away to the left, fading as it goes.
    ///
    /// That is the form for the right of the screen, with the keys' names at its outer edge.
    /// The form for the left is its mirror image: the names at the left, the tiles drifting
    /// to the right.
    ///
    /// Laid out after "KeyOverlay by HosizoraN", a tosu counter drawn for a 1080p screen, so
    /// its sizes are multiplied by 768/1080 for the game's coordinates. The keys are the ones
    /// the game's own key counter counts, so every ruleset gets its own rows.
    ///
    /// Under the number of presses is how fast the key is being tapped, worked out the way
    /// "BTMC Key Overlay by L1te" does: from the time since the same key's last press, taking
    /// the two keys to alternate (30000 / milliseconds), and back to 0 after a second's rest.
    /// </summary>
    public partial class KeyHistory : CompositeDrawable
    {
        private const float s = 768f / 1080;

        private const float row_pitch = 60 * s;
        private const float row_height = 40 * s;
        private const float tiles_width = 265 * s;
        private const float bar_width = 8 * s;
        private const float name_gap = 9 * s;
        private const float name_width = 27 * s;
        private const float count_gap = 11 * s;
        private const float font_size = 22 * s;

        // With two lines beside the bar, each is smaller than the single number was.
        private const float count_size = 19 * s;
        private const float tempo_size = 17 * s;
        private const float tempo_unit_size = tempo_size * 0.7f;

        /// <summary>How long after a key's last press its tapping speed goes back to 0.</summary>
        private const double tempo_rest = 1000;

        /// <summary>How fast a tile grows and then moves, per millisecond: 0.3 of the counter's pixels.</summary>
        private const float speed = 0.3f * s;

        /// <summary>How far a tile travels: from the bar's right edge to the far end of the row.</summary>
        private const float run_length = tiles_width + bar_width;

        /// <summary>The part of the tiles' run, nearest the bar, that is not faded.</summary>
        private const float solid_part = 0.3f;

        private static readonly Color4 idle_colour = new Color4(104, 104, 104, 255);
        private static readonly Color4 pressed_colour = Color4.White;

        private readonly InputCountController controller;
        private readonly Func<double> pressTime;
        private readonly Func<double> rate;
        private readonly bool leftSide;
        private readonly List<Row> rows = new List<Row>();

        /// <param name="pressTime">
        /// The beatmap time of the input being handled. A replay's presses are played back at
        /// their own times, several within one frame of video if need be, so this is far finer
        /// than the frame the press is drawn on.
        /// </param>
        /// <param name="rate">How fast the beatmap is being played, for speed-changing mods.</param>
        /// <param name="leftSide">Draw the form for the left of the screen instead of the one for the right.</param>
        public KeyHistory(InputCountController controller, Func<double> pressTime, Func<double> rate, bool leftSide = false)
        {
            this.controller = controller;
            this.pressTime = pressTime;
            this.rate = rate;
            this.leftSide = leftSide;
            Width = tiles_width + bar_width + name_gap + name_width;
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            var triggers = controller.Triggers.ToList();

            for (int i = 0; i < triggers.Count; i++)
            {
                // The game numbers the keys of every mode B1, B2 and so on; the counter calls them K1, K2.
                string name = triggers[i].Name;
                // Not osu!'s third, though: that one is for smoke.
                bool smoke = triggers[i] is KeyCounterActionTrigger<OsuAction> { Action: OsuAction.Smoke };
                if (!smoke && name.Length > 1 && name[0] == 'B' && int.TryParse(name.AsSpan(1), out int number)) name = $"K{number}";

                var row = new Row(name, leftSide) { Y = i * row_pitch + (row_pitch - row_height) / 2 };

                rows.Add(row);
                AddInternal(row);

                triggers[i].OnActivate += forwards =>
                {
                    // Read now, while the input is being handled; the drawing is done later.
                    double time = pressTime();
                    double speed = Math.Max(rate(), 0.01);
                    Schedule(() => row.Press(forwards, time, speed));
                };
                triggers[i].OnDeactivate += _ => Schedule(row.Release);
            }

            Height = Math.Max(triggers.Count, 1) * row_pitch;
        }

        private partial class Row : CompositeDrawable
        {
            private readonly bool leftSide;
            private readonly Container tileArea;
            private readonly Box bar;
            private readonly OsuSpriteText count;
            private readonly OsuSpriteText tempo;

            private double? lastPress;
            private double? lastPressTime;

            private readonly List<Tile> tiles = new List<Tile>();
            private Tile held;
            private int presses;

            private class Tile
            {
                public float Length;
                public float Offset;
                public Drawable Drawable;
            }

            public Row(string name, bool leftSide)
            {
                this.leftSide = leftSide;

                RelativeSizeAxes = Axes.X;
                Height = row_height;

                // A key that has not been pressed yet has no row.
                Alpha = 0;

                // Everything is laid out for the right of the screen. For the left, each part
                // stands as far from the left edge as it did from the right, and what was held
                // by its right end is held by its left.
                float width = tiles_width + bar_width + name_gap + name_width;
                float at(float x, float partWidth = 0) => leftSide ? width - x - partWidth : x;
                Anchor inner = leftSide ? Anchor.CentreLeft : Anchor.CentreRight;
                Anchor outer = leftSide ? Anchor.CentreRight : Anchor.CentreLeft;
                Anchor innerTop = leftSide ? Anchor.TopLeft : Anchor.TopRight;

                InternalChild = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Children = new Drawable[]
                    {
                        tileArea = new Container
                        {
                            X = at(0, run_length),
                            Width = run_length,
                            RelativeSizeAxes = Axes.Y,
                            Masking = true,
                        },
                        new Container
                        {
                            X = at(tiles_width, bar_width),
                            Width = bar_width,
                            RelativeSizeAxes = Axes.Y,
                            Masking = true,
                            CornerRadius = bar_width / 2,
                            Child = bar = new Box { RelativeSizeAxes = Axes.Both, Colour = idle_colour },
                        },
                        new FillFlowContainer
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = inner,
                            X = at(tiles_width - count_gap),
                            AutoSizeAxes = Axes.Both,
                            Direction = FillDirection.Vertical,
                            Spacing = new Vector2(0, -2 * s),
                            Children = new Drawable[]
                            {
                                count = new OsuSpriteText
                                {
                                    Anchor = innerTop,
                                    Origin = innerTop,
                                    Font = OsuFont.Default.With(size: count_size, weight: FontWeight.Regular),
                                    Shadow = true,
                                    Text = "0",
                                },
                                new FillFlowContainer
                                {
                                    Anchor = innerTop,
                                    Origin = innerTop,
                                    AutoSizeAxes = Axes.Both,
                                    Direction = FillDirection.Horizontal,
                                    Children = new Drawable[]
                                    {
                                        tempo = new OsuSpriteText
                                        {
                                            Anchor = Anchor.BottomLeft,
                                            Origin = Anchor.BottomLeft,
                                            Font = OsuFont.Default.With(size: tempo_size, weight: FontWeight.SemiBold),
                                            Shadow = true,
                                            Text = "0",
                                        },
                                        new OsuSpriteText
                                        {
                                            Anchor = Anchor.BottomLeft,
                                            Origin = Anchor.BottomLeft,
                                            Margin = new MarginPadding { Bottom = 1 * s },
                                            Font = OsuFont.Default.With(size: tempo_unit_size, weight: FontWeight.Regular),
                                            Shadow = true,
                                            Text = "bpm",
                                        },
                                    },
                                },
                            },
                        },
                        new OsuSpriteText
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = outer,
                            X = at(tiles_width + bar_width + name_gap),
                            Font = OsuFont.Default.With(size: font_size, weight: FontWeight.Regular),
                            Text = name.ToUpperInvariant(),
                        },
                    },
                };
            }

            /// <param name="time">When in the beatmap the key went down.</param>
            /// <param name="rate">How fast the beatmap is being played.</param>
            public void Press(bool forwards, double time, double rate)
            {
                if (!forwards) return;

                if (++presses == 1)
                {
                    this.FadeIn(500, Easing.OutQuad);
                    InternalChild.MoveToY(-10 * s).MoveToY(0, 500, Easing.OutQuad);
                }

                count.Text = presses.ToString();
                bar.Colour = pressed_colour;

                // Beatmap time passes "rate" times as fast as the video's.
                if (lastPressTime is double last && time > last)
                    tempo.Text = Math.Round(30000 / ((time - last) / rate)).ToString("0");

                lastPressTime = time;
                lastPress = Time.Current;

                held = new Tile { Drawable = createTile(leftSide) };
                tiles.Add(held);
                tileArea.Add(held.Drawable);
                place(held);
            }

            public void Release()
            {
                held = null;
                bar.Colour = idle_colour;
            }

            private static Drawable createTile(bool leftSide) => new Container
            {
                RelativeSizeAxes = Axes.Y,
                Height = 0.95f,
                Anchor = Anchor.CentreLeft,
                Origin = leftSide ? Anchor.CentreLeft : Anchor.CentreRight,
                Masking = true,
                CornerRadius = 5 * s,
                Alpha = 0.5f,
                Child = new Box { RelativeSizeAxes = Axes.Both, Colour = idle_colour },
            };

            protected override void Update()
            {
                base.Update();

                if (lastPress is double last && Time.Current - last > tempo_rest)
                {
                    tempo.Text = "0";
                    lastPress = lastPressTime = null;
                }

                float moved = (float)Math.Max(Time.Elapsed, 0) * speed;

                for (int i = tiles.Count - 1; i >= 0; i--)
                {
                    Tile tile = tiles[i];

                    if (tile == held)
                        tile.Length = Math.Min(tile.Length + moved, run_length);
                    else
                        tile.Offset += moved;

                    if (tile.Offset > run_length)
                    {
                        tileArea.Remove(tile.Drawable, true);
                        tiles.RemoveAt(i);
                        continue;
                    }

                    place(tile);
                }
            }

            /// <summary>
            /// A tile's right end starts at the bar's right edge and moves left from there. The
            /// tile is given the fade of the stretch it lies over: each tile is one shape with
            /// one gradient, so nothing shows where the fade begins. For the left of the screen
            /// it is the other way round: from the bar's left edge, to the right.
            /// </summary>
            private void place(Tile tile)
            {
                // Measured from the far end of the run, as the fade is.
                float near = run_length - tile.Offset;
                float far = near - tile.Length;

                tile.Drawable.Width = tile.Length;
                tile.Drawable.X = leftSide ? run_length - near : near;
                tile.Drawable.Colour = leftSide
                    ? ColourInfo.GradientHorizontal(fadeAt(near), fadeAt(far))
                    : ColourInfo.GradientHorizontal(fadeAt(far), fadeAt(near));
            }

            /// <summary>How much of a tile shows at a point of the run, measured from its far end.</summary>
            private static Color4 fadeAt(float x) => new Color4(1f, 1f, 1f, Math.Clamp(x / (run_length * (1 - solid_part)), 0f, 1f));
        }
    }
}
