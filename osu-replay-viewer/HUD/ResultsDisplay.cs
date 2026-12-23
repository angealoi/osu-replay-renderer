using osu.Framework.Allocation;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Extensions.LocalisationExtensions;
using osu.Framework.Localisation;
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
        private void load(BeatmapDifficultyCache difficultyCache, OsuColour colours)
        {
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
                InfoCard.CreateHeader(beatmap, score.Mods),
                createSummary(),
                new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Padding = new MarginPadding { Horizontal = padding, Top = 14 },
                    Direction = FillDirection.Horizontal,
                    Children = new[]
                    {
                        createFigure("ACCURACY", $"{score.Accuracy * 100:0.00}%"),
                        createFigure("MAX COMBO", maxCombo > 0 ? $"{score.MaxCombo:N0}x / {maxCombo:N0}x" : $"{score.MaxCombo:N0}x"),
                        createFigure("PP", pp.HasValue ? $"{Math.Round(pp.Value, MidpointRounding.AwayFromZero):N0}" : "-"),
                        createFigure("UR", unstableRate.HasValue ? $"{unstableRate.Value:0.0}" : "-")
                    }
                },
                new GridContainer
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 44,
                    Margin = new MarginPadding { Top = 14, Bottom = 18 },
                    Padding = new MarginPadding { Horizontal = padding - 4 },
                    Content = new[] { judgements.Select(j => createJudgement(j, colours)).ToArray() }
                },
                createLeaderboard(colours));
        }

        /// <summary>Bring the card in.</summary>
        public void Appear() => card.Appear();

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
                new Container
                {
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    Size = new Vector2(132, 66),
                    Child = new DrawableRank(score.Rank)
                },
                createAvatar(player, 50).With(a =>
                {
                    a.Anchor = Anchor.CentreLeft;
                    a.Origin = Anchor.CentreLeft;
                    a.X = 150;
                    a.Alpha = player == null ? 0 : 1;
                }),
                new FillFlowContainer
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
                },
                new FillFlowContainer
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
                        new OsuSpriteText
                        {
                            Anchor = Anchor.TopRight,
                            Origin = Anchor.TopRight,
                            Font = OsuFont.GetFont(size: 38, weight: FontWeight.Light, fixedWidth: true),
                            Spacing = new Vector2(-2, 0),
                            Text = score.TotalScore.ToString("N0")
                        }
                    }
                }
            }
        };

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
            int own = scores.FindIndex(s => score.OnlineID > 0 && s.ID == (ulong)score.OnlineID);

            // One made in osu!stable goes by the number it was given there.
            if (own < 0 && score.LegacyOnlineID > 0)
                own = scores.FindIndex(s => s.LegacyScoreId == (ulong)score.LegacyOnlineID);
            if (own < 0 && player != null)
                own = scores.FindIndex(s => s.UserID == player.OnlineID && s.TotalScore == score.TotalScore);

            // Its replay has no number when it was saved before the score was sent, and its score
            // is worked out differently there and here. When it was made and its combo tell it.
            if (own < 0 && player != null && score.OnlineID <= 0 && score.LegacyOnlineID <= 0)
            {
                own = scores.FindIndex(s => s.LegacyScoreId != null && s.UserID == player.OnlineID && s.MaxCombo == score.MaxCombo
                                            && Math.Abs((s.EndedAt - score.Date).TotalSeconds) < 60);
            }

            bool onBoard = own >= 0;
            int standing = onBoard ? own
                : OnlineContext.ByPerformance ? scores.Count(s => (s.PP ?? 0) > (ownPerformance ?? 0))
                : scores.Count(s => s.TotalScore > score.TotalScore);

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
                    new Container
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
                    },
                    new Container
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = rows * leaderboard_row_height,
                        Margin = new MarginPadding { Bottom = 16 },
                        Padding = new MarginPadding { Horizontal = padding - 6 },
                        // Down the left column first, then down the right.
                        ChildrenEnumerable = indices.Select((index, i) => createLeaderboardRow(scores[index], index + 1, index == own && onBoard, colours).With(r =>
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
        private Drawable createLeaderboardRow(SoloScoreInfo entry, int place, bool own, OsuColour colours) => new Container
        {
            RelativeSizeAxes = Axes.X,
            Width = 0.5f,
            Height = leaderboard_row_height,
            Padding = new MarginPadding { Horizontal = 6, Vertical = 2 },
            Child = new Container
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
                        Text = $"{entry.Accuracy * 100:0.00}%"
                    }
                }
            }
        };

        /// <summary>A number with a small label over it. Four sit side by side.</summary>
        private static Drawable createFigure(string label, string value) => new FillFlowContainer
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
                new OsuSpriteText
                {
                    Font = OsuFont.GetFont(size: 21, weight: FontWeight.SemiBold),
                    Text = value
                }
            }
        };

        /// <summary>One judgement: its count large, its name small, in the colour the game gives it.</summary>
        private static Drawable createJudgement(HitResultDisplayStatistic judgement, OsuColour colours)
        {
            Color4 colour = colours.ForHitResult(judgement.Result);

            return new Container
            {
                RelativeSizeAxes = Axes.Both,
                Padding = new MarginPadding { Horizontal = 4 },
                Child = new Container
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
                        new OsuSpriteText
                        {
                            Anchor = Anchor.CentreRight,
                            Origin = Anchor.CentreRight,
                            X = -12,
                            Font = OsuFont.GetFont(size: 20, weight: FontWeight.Bold),
                            Text = judgement.Count.ToString("N0")
                        }
                    }
                }
            };
        }
    }
}
