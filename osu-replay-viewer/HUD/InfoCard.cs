using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Textures;
using osu.Framework.Localisation;
using osu.Game.Beatmaps;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osu.Game.Rulesets.Mods;
using osu.Game.Screens.Play.HUD;
using osuTK;
using osuTK.Graphics;
using System.Collections.Generic;

namespace osu_replay_renderer_netcore.HUD
{
    /// <summary>
    /// The card the video's own screens are built on: a solid grey panel at the centre of
    /// the screen with its sections stacked top to bottom, hidden until <see cref="Appear"/>.
    /// </summary>
    partial class InfoCard : CompositeDrawable
    {
        public const float WIDTH = 640;
        public const float PADDING = 18;

        /// <summary>How long the card takes to come in.</summary>
        public const double APPEAR_DURATION = 450;

        // A little larger than the game's own text, to stay readable at video sizes.
        private const float shown_scale = 1.2f;
        private const float header_height = 98;

        private static readonly Color4 card_colour = new Color4(42, 45, 54, 255);
        private static readonly Color4 header_colour = new Color4(72, 76, 90, 255);

        private readonly Container content;

        public InfoCard(params Drawable[] sections)
        {
            RelativeSizeAxes = Axes.Both;

            InternalChild = content = new Container
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Width = WIDTH,
                AutoSizeAxes = Axes.Y,
                Scale = new Vector2(shown_scale),
                // Out of sight until Appear().
                Alpha = 0,
                Children = new Drawable[]
                {
                    // A faint, wide halo of light behind the card. On a dark screen a shadow shows
                    // nothing, so there it is this that lifts the card.
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        CornerRadius = 12,
                        EdgeEffect = new EdgeEffectParameters
                        {
                            Type = EdgeEffectType.Glow,
                            Colour = Color4.White.Opacity(0.09f),
                            Radius = 70,
                            Hollow = true
                        },
                        Child = new Box { RelativeSizeAxes = Axes.Both, Alpha = 0, AlwaysPresent = true }
                    },
                    // No outline, which catches the eye, and no see-through layers on the card itself,
                    // which look like haze: the card is a solid grey, with a shadow for bright screens.
                    new Container
                    {
                        RelativeSizeAxes = Axes.X,
                        AutoSizeAxes = Axes.Y,
                        Masking = true,
                        CornerRadius = 12,
                        EdgeEffect = new EdgeEffectParameters
                        {
                            Type = EdgeEffectType.Shadow,
                            Colour = Color4.Black.Opacity(0.4f),
                            Radius = 28,
                            Offset = new Vector2(0, 6),
                            Hollow = true
                        },
                        Children = new Drawable[]
                        {
                            new Box
                            {
                                RelativeSizeAxes = Axes.Both,
                                Colour = card_colour,
                                Alpha = 0.97f
                            },
                            new FillFlowContainer
                            {
                                RelativeSizeAxes = Axes.X,
                                AutoSizeAxes = Axes.Y,
                                Direction = FillDirection.Vertical,
                                Children = sections
                            }
                        }
                    }
                }
            };
        }

        /// <summary>Bring the card in: it fades up while growing slightly and rising into place.</summary>
        public void Appear()
        {
            content.FadeIn(APPEAR_DURATION * 0.7, Easing.OutQuint);
            content.ScaleTo(shown_scale * 0.92f).ScaleTo(shown_scale, APPEAR_DURATION, Easing.OutQuint);
            content.MoveToY(18).MoveToY(0, APPEAR_DURATION, Easing.OutQuint);
        }

        /// <summary>Song, difficulty and mods over a strip of the beatmap's own background.</summary>
        /// <param name="reveal">Brings in the text and the mods. The strip itself comes with the card.</param>
        public static Drawable CreateHeader(IWorkingBeatmap beatmap, IReadOnlyList<Mod> mods, CardReveal reveal)
        {
            var metadata = beatmap.BeatmapInfo.Metadata;
            Texture background = headerStrip(beatmap.GetBackground());

            return new Container
            {
            RelativeSizeAxes = Axes.X,
            Height = header_height,
            Children = new Drawable[]
            {
                // A solid grey a step lighter than the rest of the card. The picture goes over it
                // not quite opaque, so that even a black one leaves the header off-black.
                new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = header_colour
                },
                new Sprite
                {
                    RelativeSizeAxes = Axes.Both,
                    Alpha = 0.8f,
                    Texture = background
                },
                // Darker towards the left, where the text is.
                new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Alpha = background != null ? 1 : 0,
                    Colour = ColourInfo.GradientHorizontal(Color4.Black.Opacity(0.5f), Color4.Black.Opacity(0.1f))
                },
                reveal.Slide(new FillFlowContainer
                {
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    // Room on the right for the mods.
                    Padding = new MarginPadding { Left = PADDING, Right = 150 },
                    Direction = FillDirection.Vertical,
                    Children = new Drawable[]
                    {
                        // One line each, so that a long title cannot push the difficulty out of sight.
                        new TruncatingSpriteText
                        {
                            RelativeSizeAxes = Axes.X,
                            Font = OsuFont.GetFont(size: 26, weight: FontWeight.Bold),
                            Text = new RomanisableString(metadata.TitleUnicode, metadata.Title)
                        },
                        reveal.Fade(new TruncatingSpriteText
                        {
                            RelativeSizeAxes = Axes.X,
                            Font = OsuFont.GetFont(size: 18, weight: FontWeight.SemiBold),
                            Text = beatmap.BeatmapInfo.DifficultyName
                        }, 200),
                        reveal.Fade(new TruncatingSpriteText
                        {
                            RelativeSizeAxes = Axes.X,
                            Font = OsuFont.GetFont(size: 15, weight: FontWeight.SemiBold),
                            Text = LocalisableString.Interpolate($"by {new RomanisableString(metadata.ArtistUnicode, metadata.Artist)}")
                        }, 280)
                    }
                }, 120),
                reveal.Slide(new ModDisplay
                {
                    Anchor = Anchor.CentreRight,
                    Origin = Anchor.CentreRight,
                    X = -PADDING,
                    Scale = new Vector2(0.55f),
                    ExpansionMode = ExpansionMode.AlwaysExpanded,
                    Current = new Bindable<IReadOnlyList<Mod>>(Stable.StablePlay.Shown(mods))
                }, 280, true)
            }
            };
        }

        /// <summary>
        /// The middle band of the background, in the proportions of the header. Cutting the
        /// picture itself, rather than clipping the header, leaves the card's rounded
        /// corners and outline to the card.
        /// </summary>
        private static Texture headerStrip(Texture background)
        {
            if (background == null) return null;

            const float aspect = WIDTH / header_height;

            float width = background.Width;
            float height = background.Height;

            if (width / height > aspect)
                width = height * aspect;
            else
                height = width / aspect;

            return background.Crop(new RectangleF((background.Width - width) / 2, (background.Height - height) / 2, width, height));
        }
    }
}
