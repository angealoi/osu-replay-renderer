using osu.Framework.Allocation;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Extensions.LocalisationExtensions;
using osu.Framework.Localisation;
using osu.Framework.Platform;
using osu.Game.Beatmaps;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osu.Game.Online.API.Requests.Responses;
using osu.Game.Online.Leaderboards;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Textures;
using osu_replay_renderer_netcore.Online;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Scoring;
using osu.Game.Scoring;
using osuTK;
using osuTK.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace osu_replay_renderer_netcore.HUD
{
    /// <summary>
    /// What the video ends on: the same card as the intro, now holding the outcome of the
    /// play. Rank, player and score at the top, then accuracy, combo, performance and
    /// timing spread, then how many of each judgement there were.
    /// </summary>
    partial class ResultsDisplay : CompositeDrawable
    {
        private const float padding = InfoCard.PADDING;

        private readonly ScoreInfo score;
        private readonly IWorkingBeatmap beatmap;

        private InfoCard card;
        private BeatmapDifficultyCache difficultyCache;

        [Resolved]
        private RulesetStore rulesets { get; set; }

        public ResultsDisplay(ScoreInfo score, IWorkingBeatmap beatmap)
        {
            this.score = score;
            this.beatmap = beatmap;
        }

        [BackgroundDependencyLoader]
        private void load(BeatmapDifficultyCache difficultyCache, OsuColour colours, GameHost host)
        {
            reveal = new CardReveal(host);
            RelativeSizeAxes = Axes.Both;

            this.difficultyCache = difficultyCache;

            double? pp = score.PP ?? calculatePerformance(score);
            ownPerformance = pp;
            double? unstableRate = score.HitEvents.CalculateUnstableRate()?.Result;
            int maxCombo = score.GetMaximumAchievableCombo();

            // Only what was actually judged: bonus and tick counts would crowd the row.
            List<HitResultDisplayStatistic> judgements = score.GetStatisticsForDisplay()
                                                              .Where(s => s.Result.IsBasic())
                                                              .OrderByDescending(s => s.Result)
                                                              .ToList();

            InternalChild = card = new InfoCard(
                InfoCard.CreateHeader(beatmap, score.Mods, reveal),
                createSummary(),
                new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Padding = new MarginPadding { Horizontal = padding, Top = 14 },
                    Direction = FillDirection.Horizontal,
                    Children = new[]
                    {
                        createFigure(0, "ACCURACY", score.Accuracy, ScorePanel.Percent),
                        createFigure(1, "MAX COMBO", score.MaxCombo, v => maxCombo > 0 ? $"{Math.Floor(v):N0}x / {maxCombo:N0}x" : $"{Math.Floor(v):N0}x"),
                        createFigure(2, "PP", pp, v => $"{Math.Round(v, MidpointRounding.AwayFromZero):N0}"),
                        createFigure(3, "UR", unstableRate, v => $"{v:0.0}")
                    }
                },
                new GridContainer
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 44,
                    Margin = new MarginPadding { Top = 14, Bottom = 18 },
                    Padding = new MarginPadding { Horizontal = padding - 4 },
                    Content = new[] { judgements.Select((j, i) => createJudgement(j, i, colours)).ToArray() }
                },
                createLeaderboard(colours));
        }

        private CardReveal reveal;

        private const double summary_at = 200;
        private const double figures_at = 420;
        private const double judgements_at = 620;
        private const double leaderboard_at = 850;
        private const double count_duration = 1000;

        /// <summary>
        /// Bring the card in, and then what is on it. The score is counted up along with the
        /// ticks of the results sound, and the rank lands when it does in there. Without the
        /// sound, or where the card is gone too soon after it, there is no waiting for that.
        /// </summary>
        /// <param name="shown">How long the results are shown, in milliseconds.</param>
        /// <param name="elapsed">How much of that is over by now.</param>
        /// <param name="hasSound">Whether the results sound is played, from the start of that time.</param>
        public void Appear(double shown, double elapsed, bool hasSound)
        {
            // Everything is to be read, too, once it is there.
            const double left_after_landing = 1000;

            bool withSound = hasSound && shown >= Audio.ResultsSound.LANDING + left_after_landing;
            double speed = withSound ? 1 : Math.Clamp((shown - elapsed) / 2500, 0, 1);

            card.Appear();
            reveal.Play(speed);

            if (withSound)
            {
                countScore(Audio.ResultsSound.TICKS_START - elapsed, Audio.ResultsSound.TICKS_LENGTH, Easing.OutSine);
                landRank(Audio.ResultsSound.LANDING - elapsed);
            }
            else
            {
                countScore(summary_at * speed, count_duration * speed, Easing.OutQuint);
                landRank(1500 * speed);
            }
        }

        private OsuSpriteText scoreText;
        private Container rankBadge;
        private Drawable rankFlash;

        private void countScore(double at, double duration, Easing easing) =>
            reveal.StartCount(scoreText, Stable.StablePlay.ScoreOf(score), v => Math.Floor(v).ToString("N0"), Math.Max(0, at), duration, easing);

        /// <summary>The rank comes down onto its place, to be there at the given time, and lights up as it hits.</summary>
        private void landRank(double at)
        {
            double fall = Math.Min(160, Math.Max(0, at));

            using (rankBadge.BeginDelayedSequence(Math.Max(0, at) - fall))
            {
                rankBadge.FadeIn(fall * 0.6);
                rankBadge.ScaleTo(1.7f).ScaleTo(1, fall, Easing.InQuad);
            }

            using (rankFlash.BeginDelayedSequence(Math.Max(0, at)))
                rankFlash.FadeTo(0.75f).FadeOut(550, Easing.OutQuad);
        }

        /// <summary>
        /// A score that was never submitted carries no performance points, so they are worked
        /// out here the way the game's own results screen does. The video's clock stands still
        /// while this runs, so waiting costs nothing in the video.
        /// </summary>
        private double? calculatePerformance(ScoreInfo score)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

                return Task.Run(async () =>
                {
                    var attributes = await difficultyCache.GetDifficultyAsync(score.BeatmapInfo!, score.Ruleset, score.Mods, timeout.Token).ConfigureAwait(false);
                    var calculator = score.Ruleset.CreateInstance().CreatePerformanceCalculator();

                    if (attributes?.DifficultyAttributes == null || calculator == null) return (double?)null;

                    var result = await calculator.CalculateAsync(score, attributes.Value.DifficultyAttributes, timeout.Token).ConfigureAwait(false);
                    return result.Total;
                }).GetAwaiter().GetResult();
            }
            catch (Exception e)
            {
                Console.WriteLine("Performance points could not be calculated: " + e.Message);
                return null;
            }
        }

        /// <summary>Rank on the left, who played and when beside it, the score on the right.</summary>
        private Drawable createSummary() => new Container
        {
            RelativeSizeAxes = Axes.X,
            Height = 76,
            Margin = new MarginPadding { Top = 16 },
            Padding = new MarginPadding { Horizontal = padding },
            Children = new Drawable[]
            {
                // Where the rank is going to land.
                reveal.Fade(new CircularContainer
                {
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    Size = rank_size,
                    Masking = true,
                    Child = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = Color4.Black.Opacity(0.2f)
                    }
                }, summary_at),
                rankBadge = new Container
                {
                    Anchor = Anchor.CentreLeft,
                    // Comes down onto its middle.
                    Origin = Anchor.Centre,
                    X = rank_size.X / 2,
                    Size = rank_size,
                    Alpha = 0,
                    Children = new Drawable[]
                    {
                        new DrawableRank(score.Rank),
                        rankFlash = new CircularContainer
                        {
                            RelativeSizeAxes = Axes.Both,
                            Masking = true,
                            Alpha = 0,
                            Child = new Box { RelativeSizeAxes = Axes.Both }
                        }
                    }
                },
                reveal.Slide(createAvatar(player, 50).With(a =>
                {
                    a.Anchor = Anchor.CentreLeft;
                    a.Origin = Anchor.CentreLeft;
                    a.X = 150;
                    a.Alpha = player == null ? 0 : 1;
                }), summary_at),
                reveal.Slide(new FillFlowContainer
                {
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    X = player == null ? 150 : 212,
                    AutoSizeAxes = Axes.Both,
                    Direction = FillDirection.Vertical,
                    Children = new Drawable[]
                    {
                        new OsuSpriteText
                        {
                            Font = OsuFont.GetFont(size: 22, weight: FontWeight.Bold),
                            Text = player?.Username ?? score.User.Username
                        },
                        new OsuSpriteText
                        {
                            Font = OsuFont.GetFont(size: 14),
                            Colour = OsuColour.Gray(0.75f),
                            Text = $"played on {score.Date.ToLocalTime():yyyy-MM-dd}"
                        }
                    }
                }, summary_at + 60),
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
                            Font = OsuFont.GetFont(size: 13, weight: FontWeight.Bold),
                            Colour = OsuColour.Gray(0.75f),
                            Text = "SCORE"
                        },
                        scoreText = new OsuSpriteText
                        {
                            Anchor = Anchor.TopRight,
                            Origin = Anchor.TopRight,
                            Font = OsuFont.GetFont(size: 38, weight: FontWeight.Light, fixedWidth: true),
                            Spacing = new Vector2(-2, 0),
                            Text = "0"
                        }
                    }
                }, summary_at, true)
            }
        };

        private static readonly Vector2 rank_size = new Vector2(132, 66);

        /// <summary>The player as the website knows them, or null when that could not be found out.</summary>
        private static APIUser player => OnlineContext.Player;

        [Resolved]
        private OnlineAssetCachingStore onlineTextures { get; set; }

        [Resolved]
        private LargeTextureStore textures { get; set; }

        /// <summary>
        /// A user's picture with rounded corners, fetched from the website here and now. The
        /// game's own avatar loads in the background and would pop in some frames later; the
        /// video's clock stands still while this one is fetched, so it is there from the start.
        /// </summary>
        private Container createAvatar(APIUser user, float size)
        {
            Texture texture = null;

            try
            {
                if (user != null && user.OnlineID > 1)
                    texture = onlineTextures.Get(user.AvatarUrl ?? $"https://a.ppy.sh/{user.OnlineID}");
            }
            catch (Exception e)
            {
                Console.WriteLine($"Avatar of {user.Username} could not be fetched: {e.Message}");
            }

            return new Container
            {
                Size = new Vector2(size),
                Masking = true,
                CornerRadius = size * 0.2f,
                Child = new Sprite
                {
                    RelativeSizeAxes = Axes.Both,
                    FillMode = FillMode.Fill,
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Texture = texture ?? textures.Get("Online/avatar-guest")
                }
            };
        }

        private const int leaderboard_rows = 5;
        private const float leaderboard_row_height = 30;

        /// <summary>
        /// The beatmap's best scores worldwide in two columns, with this play picked out when it
        /// is among them. Nothing at all when the leaderboard was not fetched or is empty.
        /// </summary>
        private double? ownPerformance;

        private Drawable createLeaderboard(OsuColour colours)
        {
            List<SoloScoreInfo> scores = OnlineContext.Leaderboard;

            if (scores == null || scores.Count == 0)
                return Empty();

            if (OnlineContext.ByPerformance)
            {
                // The order depends on every score's points, so all are worked out, not only those shown.
                foreach (SoloScoreInfo entry in scores.Where(e => e.PP == null))
                {
                    try
                    {
                        entry.PP = calculatePerformance(entry.ToScoreInfo(rulesets, score.BeatmapInfo));
                    }
                    catch (Exception e)
                    {
                        Console.WriteLine($"Performance points of {entry.User?.Username} could not be calculated: {e.Message}");
                    }
                }

                scores = scores.OrderByDescending(s => s.PP ?? 0).ThenByDescending(s => s.TotalScore).ToList();
            }

            // This play itself when the website has it, otherwise where its score would stand.
            int own = OwnEntry.Find(scores, score, player);

            bool onBoard = own >= 0;
            int standing = onBoard ? own
                : OnlineContext.ByPerformance ? scores.Count(s => (s.PP ?? 0) > (ownPerformance ?? 0))
                : scores.Count(s => s.TotalScore > Stable.StablePlay.ScoreOf(score));

            string placement = onBoard ? $"THIS PLAY  #{standing + 1}"
                : standing < scores.Count ? $"THIS PLAY WOULD BE  #{standing + 1}"
                : $"THIS PLAY IS OUTSIDE THE TOP {scores.Count}";

            // The top of the board, with the last place given up to this play when it is further down.
            int shown = Math.Min(scores.Count, leaderboard_rows * 2);
            List<int> indices = Enumerable.Range(0, shown).ToList();
            if (onBoard && own >= shown) indices[^1] = own;

            // The website gives no performance points for some scores: loved beatmaps, mods or mod
            // settings that are not ranked. Those shown are worked out here like this play's own.
            foreach (SoloScoreInfo entry in indices.Select(i => scores[i]).Where(e => e.PP == null))
            {
                try
                {
                    entry.PP = calculatePerformance(entry.ToScoreInfo(rulesets, score.BeatmapInfo));
                }
                catch (Exception e)
                {
                    Console.WriteLine($"Performance points of {entry.User?.Username} could not be calculated: {e.Message}");
                }
            }

            int rows = (indices.Count + 1) / 2;

            return new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = 1,
                        Colour = Color4.White.Opacity(0.08f)
                    },
                    reveal.Fade(new Container
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = 36,
                        Padding = new MarginPadding { Horizontal = padding },
                        Children = new Drawable[]
                        {
                            new OsuSpriteText
                            {
                                Anchor = Anchor.BottomLeft,
                                Origin = Anchor.BottomLeft,
                                Y = -6,
                                Font = OsuFont.GetFont(size: 12, weight: FontWeight.Bold),
                                Colour = OsuColour.Gray(0.75f),
                                Text = "GLOBAL RANKING"
                            },
                            new OsuSpriteText
                            {
                                Anchor = Anchor.BottomRight,
                                Origin = Anchor.BottomRight,
                                Y = -6,
                                Font = OsuFont.GetFont(size: 12, weight: FontWeight.Bold),
                                Colour = onBoard ? colours.Yellow : OsuColour.Gray(0.75f),
                                Text = placement
                            }
                        }
                    }, leaderboard_at),
                    new Container
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = rows * leaderboard_row_height,
                        Margin = new MarginPadding { Bottom = 16 },
                        Padding = new MarginPadding { Horizontal = padding - 6 },
                        // Down the left column first, then down the right.
                        ChildrenEnumerable = indices.Select((index, i) => createLeaderboardRow(scores[index], index + 1, index == own && onBoard, i, colours).With(r =>
                        {
                            r.RelativePositionAxes = Axes.X;
                            r.X = i < rows ? 0 : 0.5f;
                            r.Y = (i < rows ? i : i - rows) * leaderboard_row_height;
                        }))
                    }
                }
            };
        }

        /// <summary>One line of the leaderboard: place, picture, name, then score, performance points and accuracy.</summary>
        private Drawable createLeaderboardRow(SoloScoreInfo entry, int place, bool own, int index, OsuColour colours) => new Container
        {
            RelativeSizeAxes = Axes.X,
            Width = 0.5f,
            Height = leaderboard_row_height,
            Padding = new MarginPadding { Horizontal = 6, Vertical = 2 },
            Child = reveal.Slide(new Container
            {
                RelativeSizeAxes = Axes.Both,
                Masking = true,
                CornerRadius = 5,
                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = own ? colours.Yellow.Opacity(0.22f) : Color4.White.Opacity(0.05f)
                    },
                    new OsuSpriteText
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreRight,
                        X = 26,
                        Font = OsuFont.GetFont(size: 12, weight: FontWeight.Bold),
                        Colour = OsuColour.Gray(0.75f),
                        Text = $"#{place}"
                    },
                    createAvatar(entry.User, 20).With(a =>
                    {
                        a.Anchor = Anchor.CentreLeft;
                        a.Origin = Anchor.CentreLeft;
                        a.X = 31;
                    }),
                    new TruncatingSpriteText
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        X = 56,
                        Width = 90,
                        Font = OsuFont.GetFont(size: 13, weight: FontWeight.SemiBold),
                        Text = entry.User?.Username ?? "?"
                    },
                    new OsuSpriteText
                    {
                        Anchor = Anchor.CentreRight,
                        Origin = Anchor.CentreRight,
                        X = -100,
                        Font = OsuFont.GetFont(size: 13, fixedWidth: true),
                        Spacing = new Vector2(-1, 0),
                        Text = entry.TotalScore.ToString("N0")
                    },
                    new OsuSpriteText
                    {
                        Anchor = Anchor.CentreRight,
                        Origin = Anchor.CentreRight,
                        X = -54,
                        Font = OsuFont.GetFont(size: 12, weight: FontWeight.SemiBold),
                        Colour = colours.YellowLight,
                        Text = entry.PP.HasValue ? $"{Math.Round(entry.PP.Value, MidpointRounding.AwayFromZero):0}pp" : "-"
                    },
                    new OsuSpriteText
                    {
                        Anchor = Anchor.CentreRight,
                        Origin = Anchor.CentreRight,
                        X = -8,
                        Font = OsuFont.GetFont(size: 12),
                        Colour = OsuColour.Gray(0.75f),
                        Text = ScorePanel.Percent(entry.Accuracy)
                    }
                }
            }, leaderboard_at + 80 + index * 45)
        };

        /// <summary>A number with a small label over it, or a dash where there is none. Four sit side by side.</summary>
        private Drawable createFigure(int index, string label, double? value, Func<double, string> format) => reveal.Fade(new FillFlowContainer
        {
            Width = (InfoCard.WIDTH - padding * 2) / 4,
            AutoSizeAxes = Axes.Y,
            Direction = FillDirection.Vertical,
            Children = new Drawable[]
            {
                new OsuSpriteText
                {
                    Font = OsuFont.GetFont(size: 12, weight: FontWeight.Bold),
                    Colour = OsuColour.Gray(0.75f),
                    Text = label
                },
                value is double number
                    ? reveal.Count(createValue(), number, format, figures_at + index * 80, count_duration)
                    : createValue().With(t => t.Text = "-")
            }
        }, figures_at + index * 80);

        private static OsuSpriteText createValue() => new OsuSpriteText { Font = OsuFont.GetFont(size: 21, weight: FontWeight.SemiBold) };

        /// <summary>One judgement: its count large, its name small, in the colour the game gives it.</summary>
        private Drawable createJudgement(HitResultDisplayStatistic judgement, int index, OsuColour colours)
        {
            double at = judgements_at + index * 80;
            Color4 colour = colours.ForHitResult(judgement.Result);

            return new Container
            {
                RelativeSizeAxes = Axes.Both,
                Padding = new MarginPadding { Horizontal = 4 },
                Child = reveal.Slide(new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Masking = true,
                    CornerRadius = 6,
                    Children = new Drawable[]
                    {
                        new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Colour = colour.Darken(1.8f)
                        },
                        // A stripe of the full colour down the left edge.
                        new Box
                        {
                            RelativeSizeAxes = Axes.Y,
                            Width = 5,
                            Colour = colour
                        },
                        new OsuSpriteText
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            X = 16,
                            Font = OsuFont.GetFont(size: 12, weight: FontWeight.Bold),
                            Colour = colour.Lighten(0.6f),
                            Text = judgement.DisplayName.ToUpper()
                        },
                        reveal.Count(new OsuSpriteText
                        {
                            Anchor = Anchor.CentreRight,
                            Origin = Anchor.CentreRight,
                            X = -12,
                            Font = OsuFont.GetFont(size: 20, weight: FontWeight.Bold)
                        }, judgement.Count, v => Math.Floor(v).ToString("N0"), at, count_duration)
                    }
                }, at)
            };
        }
    }
}
