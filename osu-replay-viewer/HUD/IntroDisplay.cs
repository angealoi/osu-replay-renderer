using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Textures;
using osu.Framework.IO.Stores;
using osu.Framework.Localisation;
using osu.Framework.Platform;
using osu.Game.Beatmaps;
using osu.Game.Beatmaps.Drawables;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Difficulty;
using osu.Game.Rulesets.Mods;
using osu.Game.Screens.Play.HUD;
using osu.Game.Utils;
using osuTK;
using osuTK.Graphics;
using osu_replay_renderer_netcore.Audio;
using System;
using System.Collections.Generic;
using System.Linq;

namespace osu_replay_renderer_netcore.HUD
{
    /// <summary>
    /// What the video opens with: one card at the centre of the screen naming the song
    /// and difficulty over the beatmap's background, its difficulty settings as bars,
    /// and star rating, tempo, length and mapper along the bottom. All values are as
    /// they are with the replay's mods applied.
    /// </summary>
    partial class IntroDisplay : CompositeDrawable
    {
        private const float card_width = InfoCard.WIDTH;
        private const float card_padding = InfoCard.PADDING;
        private const float item_spacing = 20;
        private const float item_width = (card_width - card_padding * 2 - item_spacing) / 2;


        private readonly IWorkingBeatmap beatmap;
        private readonly Ruleset ruleset;
        private readonly IReadOnlyList<Mod> mods;

        public IntroDisplay(IWorkingBeatmap beatmap, Ruleset ruleset, IReadOnlyList<Mod> mods)
        {
            this.beatmap = beatmap;
            this.ruleset = ruleset;
            this.mods = mods;
        }

        private IBindable<StarDifficulty> starDifficulty;
        private StarRatingDisplay starRating;

        [BackgroundDependencyLoader]
        private void load(BeatmapDifficultyCache difficultyCache, GameHost host)
        {
            reveal = new CardReveal(host);

            // The game itself decides what each ruleset shows here and how mods change it.
            List<RulesetBeatmapAttribute> attributes = ruleset.GetBeatmapAttributesForDisplay(beatmap.BeatmapInfo, mods.ToList())
                                                              .OrderBy(a => displayOrder(a.Acronym))
                                                              .ToList();

            bars = attributes.Count;

            var metadata = beatmap.BeatmapInfo.Metadata;
            double rate = Math.Max(ModUtils.CalculateRateWithMods(mods), 0.01);
            double bpm = beatmap.BeatmapInfo.BPM * rate;
            TimeSpan length = TimeSpan.FromMilliseconds(beatmap.BeatmapInfo.Length / rate);

            RelativeSizeAxes = Axes.Both;

            InternalChild = card = new InfoCard(
                InfoCard.CreateHeader(beatmap, mods, reveal),
                new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Padding = new MarginPadding { Horizontal = card_padding, Top = 16 },
                    Direction = FillDirection.Full,
                    Spacing = new Vector2(item_spacing, 8),
                    ChildrenEnumerable = attributes.Select(createAttribute)
                },
                createFooter(metadata, bpm, length));

            starDifficulty = difficultyCache.GetBindableDifficulty(beatmap.BeatmapInfo);
        }

        private InfoCard card;

        private CardReveal reveal;

        private const double attributes_at = 340;
        private const double footer_at = 640;

        // A little further apart than the bars themselves come in, for each to be heard.
        private const double taps_apart = 115;
        private int bars;

        /// <summary>The star rating is counted up, by the display itself, from the moment it is told.</summary>
        private bool starsShown;

        private static double speedFor(double seconds) => Math.Min(1, seconds / 2);

        /// <summary>The sound for all of this, beginning with <see cref="Appear"/>, or null when it cannot be made.</summary>
        public AudioBuffer CreateSound(IResourceStore<byte[]> resources, double seconds, double volume)
        {
            double speed = speedFor(seconds);
            double[] taps = Enumerable.Range(0, bars).Select(i => (attributes_at + i * taps_apart) * speed).ToArray();

            return IntroSound.Create(resources, taps, Math.Max(footer_at, attributes_at + bars * taps_apart - 10) * speed, volume);
        }

        /// <summary>Bring the card in, and then what is on it.</summary>
        /// <param name="seconds">How long the card is up. In a short time everything comes faster.</param>
        public void Appear(double seconds)
        {
            double speed = speedFor(seconds);

            card.Appear();
            reveal.Play(speed);

            Scheduler.AddDelayed(() =>
            {
                starsShown = true;
                starRating.Current.Value = starDifficulty.Value;
            }, footer_at * speed);
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            // Star rating depends on the mods and is worked out in the background.
            starDifficulty.BindValueChanged(d =>
            {
                if (starsShown) starRating.Current.Value = d.NewValue;
            });
        }

        /// <summary>Star rating, tempo and length on the left, the mapper on the right.</summary>
        private Drawable createFooter(IBeatmapMetadataInfo metadata, double bpm, TimeSpan length) => new Container
        {
            RelativeSizeAxes = Axes.X,
            Height = 52,
            Padding = new MarginPadding { Horizontal = card_padding },
            Children = new Drawable[]
            {
                reveal.Slide(new FillFlowContainer
                {
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    AutoSizeAxes = Axes.Both,
                    Direction = FillDirection.Horizontal,
                    Spacing = new Vector2(10, 0),
                    Children = new Drawable[]
                    {
                        starRating = new StarRatingDisplay(default, animated: true)
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft
                        },
                        // Ranked, loved, graveyard and so on. Stays hidden when that is not known.
                        new osu.Game.Beatmaps.Drawables.BeatmapSetOnlineStatusPill
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Animated = false,
                            TextSize = 13,
                            TextPadding = new MarginPadding { Horizontal = 8, Vertical = 2 },
                            Status = Online.OnlineContext.Status ?? BeatmapOnlineStatus.None
                        },
                        new OsuSpriteText
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Font = OsuFont.GetFont(size: 18, weight: FontWeight.SemiBold),
                            Text = $"•  {bpm:0.#} bpm  •  {(int)length.TotalMinutes}:{length.Seconds:00}"
                        }
                    }
                }, footer_at),
                reveal.Slide(new FillFlowContainer
                {
                    Anchor = Anchor.CentreRight,
                    Origin = Anchor.CentreRight,
                    AutoSizeAxes = Axes.Both,
                    Direction = FillDirection.Vertical,
                    Children = new Drawable[]
                    {
                        new OsuSpriteText
                        {
                            Anchor = Anchor.TopRight,
                            Origin = Anchor.TopRight,
                            Font = OsuFont.GetFont(size: 17, weight: FontWeight.SemiBold),
                            Text = metadata.Author.Username
                        },
                        new OsuSpriteText
                        {
                            Anchor = Anchor.TopRight,
                            Origin = Anchor.TopRight,
                            Font = OsuFont.GetFont(size: 13, italics: true),
                            Colour = OsuColour.Gray(0.75f),
                            Text = "mapper"
                        }
                    }
                }, footer_at + 100, true)
            }
        };

        /// <summary>
        /// One bar: its fill is the value, with the time it stands for (where there is one)
        /// written at the start of the bar and the number at the end.
        /// </summary>
        private Drawable createAttribute(RulesetBeatmapAttribute attribute, int index)
        {
            const double fill_duration = 900;
            double at = attributes_at + index * 70;

            const float label_width = 32;
            const float value_width = 44;

            float filled = attribute.MaxValue > 0 ? Math.Clamp(attribute.AdjustedValue / attribute.MaxValue, 0, 1) : 0;
            Color4 colour = colourFor(attribute.Acronym);

            return reveal.Fade(new Container
            {
                Size = new Vector2(item_width, 22),
                Children = new Drawable[]
                {
                    new OsuSpriteText
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        Font = OsuFont.GetFont(size: 16, weight: FontWeight.Bold),
                        Text = attribute.Acronym
                    },
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Padding = new MarginPadding { Left = label_width, Right = value_width },
                        Child = new Container
                        {
                            RelativeSizeAxes = Axes.Both,
                            Masking = true,
                            // Half the height: fully rounded ends, a pill.
                            CornerRadius = 11,
                            Children = new Drawable[]
                            {
                                new Box
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Colour = colour.Darken(1.6f)
                                },
                                // The filled part ends in the same rounding instead of a straight cut.
                                reveal.Fill(new Container
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Width = filled,
                                    Masking = true,
                                    CornerRadius = 11,
                                    Child = new Box
                                    {
                                        RelativeSizeAxes = Axes.Both,
                                        Colour = colour
                                    }
                                }, 22 / (item_width - label_width - value_width), at, fill_duration)
                            }
                        }
                    },
                    // The number stands beside the bar, which is then one plain pill.
                    reveal.Count(new OsuSpriteText
                    {
                        Anchor = Anchor.CentreRight,
                        Origin = Anchor.CentreRight,
                        Font = OsuFont.GetFont(size: 15, weight: FontWeight.Bold)
                    }, attribute.AdjustedValue, v => ((float)v).ToString("0.00"), at, fill_duration)
                }
            }, at);
        }

        /// <summary>Approach rate and accuracy on the left, circle size and drain on the right.</summary>
        private static int displayOrder(string acronym) => acronym switch
        {
            "AR" => 0,
            "CS" => 1,
            "OD" => 2,
            "HP" => 3,
            _ => 4
        };

        private static Color4 colourFor(string acronym) => acronym switch
        {
            "AR" => new Color4(136, 221, 102, 255),
            "OD" => new Color4(187, 136, 255, 255),
            "CS" => new Color4(255, 102, 119, 255),
            "HP" => new Color4(102, 153, 255, 255),
            _ => new Color4(255, 204, 34, 255)
        };
    }
}
