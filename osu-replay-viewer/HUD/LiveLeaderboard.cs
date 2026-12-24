using osu.Framework.Allocation;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Textures;
using osu.Game.Beatmaps;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osu.Game.Online;
using osu.Game.Online.API.Requests.Responses;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Difficulty;
using osu.Game.Rulesets.Judgements;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Scoring;
using osu.Game.Rulesets.UI;
using osu.Game.Scoring;
using osu.Game.Screens.Play;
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
    /// The beatmap's online ranking during play. The replay starts below every score on
    /// it and climbs past each one as its own score overtakes theirs. Eight rows show at
    /// a time: the replay's own and the seven above it, or the top eight once it is
    /// among them.
    /// </summary>
    partial class LiveLeaderboard : CompositeDrawable
    {
        private const float row_width = StrainPanel.WIDTH;
        private const float row_height = 36.3f;
        private const float row_pitch = 34.7f;
        private const int visible_rows = 8;

        // The mods of each score sit inside its row, so nothing reaches past the rows.
        private const float mods_width = 0;

        private const float mod_scale = 0.18f;

        /// <summary>How wide one mod icon of a row is drawn.</summary>
        private const float mod_width = 80 * mod_scale;

        /// <summary>How far apart the mod icons of a row are; they overlap a little.</summary>
        private const float mod_pitch = 8.5f;

        private const double move_duration = 300;

        private readonly List<SoloScoreInfo> scores;
        private readonly Func<List<TimedDifficultyAttributes>> timedAttributes;

        [Resolved]
        private GameplayState gameplayState { get; set; }

        [Resolved]
        private ScoreProcessor scoreProcessor { get; set; }

        [Resolved]
        private OnlineAssetCachingStore onlineTextures { get; set; }

        [Resolved]
        private LargeTextureStore textures { get; set; }

        [Resolved]
        private RulesetStore rulesets { get; set; }

        [Resolved]
        private BeatmapDifficultyCache difficultyCache { get; set; }

        private readonly List<Row> rows = new List<Row>();
        private Row own;
        private Box marker;
        private Container markerHolder;

        private PerformanceCalculator performanceCalculator;
        private ScoreInfo liveScore;
        private double livePerformance;
        private int misses;

        private int position = -1;

        /// <summary>Where on the ranking this very play is, or -1.</summary>
        private int ownEntry = -1;

        /// <param name="scores">The beatmap's ranking as the website gave it.</param>
        /// <param name="timedAttributes">The map's difficulty up to each object, once it has been worked out.</param>
        public LiveLeaderboard(List<SoloScoreInfo> scores, Func<List<TimedDifficultyAttributes>> timedAttributes)
        {
            // Put in order once every score's performance points are known, in load().
            this.scores = scores.ToList();
            this.timedAttributes = timedAttributes;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            var ruleset = gameplayState.Ruleset;
            var ownInfo = gameplayState.Score.ScoreInfo;

            performanceCalculator = ruleset.CreatePerformanceCalculator();
            liveScore = new ScoreInfo(ownInfo.BeatmapInfo, ownInfo.Ruleset) { Mods = gameplayState.Mods.Select(m => m.DeepClone()).ToArray() };

            Width = row_width + mods_width;
            Height = visible_rows * row_pitch + (row_height - row_pitch);

            Container others;

            InternalChildren = new Drawable[]
            {
                // Everyone else is dimmer than the replay's own row.
                new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Masking = true,
                    Alpha = 0.5f,
                    Child = others = new Container { RelativeSizeAxes = Axes.Both },
                },
                markerHolder = new Container
                {
                    Size = new Vector2(3.7f, 18.7f),
                    X = -6.4f,
                    Masking = true,
                    CornerRadius = 1.85f,
                    EdgeEffect = new EdgeEffectParameters
                    {
                        Type = EdgeEffectType.Glow,
                        Colour = new Color4(165, 165, 165, 128),
                        Radius = 5,
                    },
                    Child = marker = new Box { RelativeSizeAxes = Axes.Both, Colour = new Color4(165, 165, 165, 255) },
                },
            };

            string ownName = ownInfo.User?.Username;

            // Scores on maps that give no performance points still get theirs worked out;
            // all of them before any is placed, as the order may depend on it.
            foreach (var entry in scores)
            {
                if (entry.PP == null)
                {
                    try
                    {
                        entry.PP = calculatePerformance(entry.ToScoreInfo(rulesets, ownInfo.BeatmapInfo));
                    }
                    catch (Exception e)
                    {
                        Console.WriteLine($"Performance points of {entry.User?.Username} could not be calculated: {e.Message}");
                    }
                }
            }

            var ordered = scores.OrderByDescending(standing).ThenByDescending(s => s.TotalScore).ToList();
            scores.Clear();
            scores.AddRange(ordered);
            ownEntry = Online.OwnEntry.Find(scores, ownInfo, Online.OnlineContext.Player ?? ownInfo.User);

            for (int i = 0; i < scores.Count; i++)
            {
                var entry = scores[i];

                Mod[] mods = Array.Empty<Mod>();

                try
                {
                    mods = Stable.StablePlay.Shown(entry.Mods.Select(m => m.ToMod(ruleset))).ToArray();
                }
                catch
                {
                    // A mod this build does not know is left off the row.
                }

                var row = new Row(this, entry.User, mods)
                {
                    Alpha = 0,
                    NameColour = entry.User?.Username != null && entry.User.Username == ownName ? Color4Extensions.FromHex("71cdff") : Color4.White,
                };

                row.Set(entry.User?.Username ?? "?", entry.PP ?? 0, entry.TotalScore, entry.MaxCombo, entry.Statistics.GetValueOrDefault(HitResult.Miss), entry.Accuracy, entry.Rank);
                rows.Add(row);
                others.Add(row);
            }

            var player = Online.OnlineContext.Player ?? ownInfo.User;

            AddInternal(own = new Row(this, player, Stable.StablePlay.Shown(gameplayState.Mods).ToArray()));
            own.LoadAvatar();
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            scoreProcessor.NewJudgement += onJudgement;
            scoreProcessor.JudgementReverted += onReverted;

            arrange(false);
        }

        private void onJudgement(JudgementResult result)
        {
            if (result.Type == HitResult.Miss)
                misses++;

            updatePerformance(result);
        }

        private void onReverted(JudgementResult result)
        {
            if (result.Type == HitResult.Miss)
                misses = Math.Max(misses - 1, 0);

            updatePerformance(result);
        }

        /// <summary>
        /// What the play is worth so far: its judgements against the difficulty of the map up to this object.
        /// </summary>
        private void updatePerformance(JudgementResult result)
        {
            var attributes = timedAttributes();

            if (attributes == null || attributes.Count == 0 || performanceCalculator == null)
                return;

            try
            {
                int index = attributes.BinarySearch(new TimedDifficultyAttributes(result.HitObject.GetEndTime(), null));
                if (index < 0) index = ~index - 1;

                scoreProcessor.PopulateScore(liveScore);
                livePerformance = performanceCalculator.Calculate(liveScore, attributes[Math.Clamp(index, 0, attributes.Count - 1)].Attributes).Total;
            }
            catch
            {
                // Keeps the last value that could be worked out.
            }
        }

        protected override void Update()
        {
            base.Update();

            long total = Stable.StablePlay.Counter?.Total.Value ?? scoreProcessor.TotalScore.Value;

            own.Set(gameplayState.Score.ScoreInfo.User?.Username ?? "?", livePerformance, total, scoreProcessor.HighestCombo.Value, misses, scoreProcessor.Accuracy.Value, scoreProcessor.Rank.Value);

            // Level with a score counts as past it.
            double mine = Online.OnlineContext.ByPerformance ? livePerformance : total;
            int better = 0;

            for (int i = 0; i < scores.Count; i++)
            {
                if (i != ownEntry && standing(scores[i]) > mine) better++;
            }

            // This play's own entry is worth what the play is worth at its end, but the website
            // may have worked its points out a hair higher. It is level with itself all the same.
            bool level = scoreProcessor.HasCompleted.Value && better <= ownEntry;
            if (ownEntry >= 0 && standing(scores[ownEntry]) > mine && !level) better++;

            int now = 1 + better;

            if (now != position)
            {
                bool first = position < 0;
                position = now;
                arrange(!first);
            }
        }

        /// <summary>
        /// Puts every row where its place in the ranking has it. The window covers the
        /// replay's place and the seven above, and never starts higher than first place.
        /// </summary>
        private void arrange(bool animate)
        {
            if (position < 0)
                position = scores.Count + 1;

            int first = Math.Max(1, position - (visible_rows - 1));
            double duration = animate ? move_duration : 0;

            for (int i = 0; i < rows.Count; i++)
            {
                // Everyone the replay has passed is one place lower than the ranking had them.
                int place = i + 1 >= position ? i + 2 : i + 1;
                bool visible = place >= first && place < first + visible_rows;

                rows[i].Place = place;
                rows[i].MoveToY((place - first) * row_pitch, duration, Easing.Out);
                rows[i].FadeTo(visible ? 1 : 0, duration, Easing.Out);

                // Fetched when the row is about to come into view rather than all at the start.
                if (place >= first - 1 && place <= first + visible_rows)
                    rows[i].LoadAvatar();
            }

            float y = (position - first) * row_pitch;

            own.Place = position;
            own.MoveToY(y, duration, Easing.Out);
            markerHolder.MoveToY(y + (row_height - markerHolder.Height) / 2, duration, Easing.Out);
        }

        /// <summary>What a score is ranked by: its performance points or its total, as was asked for.</summary>
        private static double standing(SoloScoreInfo score)
            => Online.OnlineContext.ByPerformance ? score.PP ?? 0 : score.TotalScore;

        private double? calculatePerformance(ScoreInfo score)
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

        private Texture fetchAvatar(APIUser user)
        {
            try
            {
                if (user != null && user.OnlineID > 1)
                    return onlineTextures.Get(user.AvatarUrl ?? $"https://a.ppy.sh/{user.OnlineID}");
            }
            catch (Exception e)
            {
                Console.WriteLine($"Avatar of {user.Username} could not be fetched: {e.Message}");
            }

            return null;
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

        /// <summary>12345678 as 12.3M, the way the rows have room for.</summary>
        private static string shortened(long value)
        {
            if (value >= 1_000_000_000) return $"{Math.Round(value / 1e9, 1):0.#}B";
            if (value >= 1_000_000) return $"{Math.Round(value / 1e6, 1):0.#}M";
            if (value >= 1_000) return $"{Math.Round(value / 1e3, 1):0.#}K";

            return value.ToString();
        }

        private static Color4 colourOf(ScoreRank rank)
        {
            switch (rank)
            {
                case ScoreRank.XH:
                case ScoreRank.SH:
                    return Color4.White;

                case ScoreRank.X:
                case ScoreRank.S:
                    return Color4Extensions.FromHex("faef8b");

                case ScoreRank.A:
                    return Color4Extensions.FromHex("64ffb2");

                case ScoreRank.B:
                    return Color4Extensions.FromHex("55abfc");

                case ScoreRank.C:
                    return Color4Extensions.FromHex("ea8af7");

                default:
                    return Color4Extensions.FromHex("ff6161");
            }
        }

        private static string letterOf(ScoreRank rank)
        {
            switch (rank)
            {
                case ScoreRank.XH:
                case ScoreRank.X:
                    return "X";

                case ScoreRank.SH:
                case ScoreRank.S:
                    return "S";

                case ScoreRank.F:
                    return "D";

                default:
                    return rank.ToString();
            }
        }

        /// <summary>
        /// One score: its place, the player's picture with the grade in its corner, name and
        /// performance points above, and score, highest combo, misses and accuracy below.
        /// </summary>
        private partial class Row : CompositeDrawable
        {
            private readonly LiveLeaderboard leaderboard;
            private readonly APIUser user;

            private readonly OsuSpriteText placeText;
            private readonly OsuSpriteText nameText;
            private readonly OsuSpriteText performanceText;
            private readonly OsuSpriteText scoreText;
            private readonly OsuSpriteText comboText;
            private readonly OsuSpriteText missText;
            private readonly OsuSpriteText accuracyText;
            private readonly OsuSpriteText rankText;
            private readonly Sprite avatar;

            private bool avatarLoaded;
            private int place = -1;
            private string shown;

            public Color4 NameColour
            {
                set => nameText.Colour = value;
            }

            public Row(LiveLeaderboard leaderboard, APIUser user, Mod[] mods)
            {
                this.leaderboard = leaderboard;
                this.user = user;

                Size = new Vector2(row_width + mods_width, row_height);

                Color4 grey = Color4Extensions.FromHex("9e9e9e");
                FillFlowContainer modFlow;

                InternalChildren = new Drawable[]
                {
                    new Container
                    {
                        Size = new Vector2(row_width, row_height),
                        Masking = true,
                        CornerRadius = 5.3f,
                        Child = new Box { RelativeSizeAxes = Axes.Both, Colour = Color4.Black.Opacity(0.55f) },
                    },
                    placeText = new OsuSpriteText
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.Centre,
                        X = 10.5f,
                        Font = OsuFont.Torus.With(size: 11),
                    },
                    new Container
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        X = 21,
                        Size = new Vector2(26.7f),
                        Masking = true,
                        CornerRadius = 5.3f,
                        Children = new Drawable[]
                        {
                            new Box { RelativeSizeAxes = Axes.Both, Colour = Color4Extensions.FromHex("222") },
                            avatar = new Sprite { RelativeSizeAxes = Axes.Both, FillMode = FillMode.Fill, Anchor = Anchor.Centre, Origin = Anchor.Centre },
                            // Darkens the corner the grade sits in.
                            new Box
                            {
                                RelativeSizeAxes = Axes.Both,
                                Colour = new ColourInfo
                                {
                                    TopLeft = Color4.Black.Opacity(0f),
                                    TopRight = Color4.Black.Opacity(0.25f),
                                    BottomLeft = Color4.Black.Opacity(0.25f),
                                    BottomRight = Color4.Black.Opacity(0.9f),
                                },
                            },
                            rankText = new OsuSpriteText
                            {
                                Anchor = Anchor.BottomRight,
                                Origin = Anchor.BottomRight,
                                Position = new Vector2(-1.5f, 0.5f),
                                Font = OsuFont.Torus.With(size: 11.5f, weight: FontWeight.Bold),
                            },
                        }
                    },
                    new Container
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        X = 52,
                        Size = new Vector2(row_width - 52 - 7, 29),
                        Children = new Drawable[]
                        {
                            nameText = new TruncatingSpriteText
                            {
                                // Whatever the mods and the performance points leave of the line.
                                Width = row_width - 52 - 7 - 36 - (mods.Length > 0 ? 4 + (mods.Length - 1) * mod_pitch + mod_width : 0),
                                Font = OsuFont.Torus.With(size: 12.5f, weight: FontWeight.SemiBold),
                            },
                            performanceText = new OsuSpriteText
                            {
                                Anchor = Anchor.TopRight,
                                Origin = Anchor.TopRight,
                                Colour = grey,
                                Font = OsuFont.Torus.With(size: 12.5f, weight: FontWeight.Bold),
                            },
                            scoreText = new OsuSpriteText
                            {
                                Anchor = Anchor.BottomLeft,
                                Origin = Anchor.BottomLeft,
                                Colour = grey,
                                Font = OsuFont.Torus.With(size: 10),
                            },
                            new FillFlowContainer
                            {
                                Anchor = Anchor.BottomLeft,
                                Origin = Anchor.BottomLeft,
                                X = 47,
                                AutoSizeAxes = Axes.Both,
                                Direction = FillDirection.Horizontal,
                                Spacing = new Vector2(4, 0),
                                Children = new Drawable[]
                                {
                                    comboText = new OsuSpriteText
                                    {
                                        Colour = grey,
                                        Font = OsuFont.Torus.With(size: 10),
                                    },
                                    missText = new OsuSpriteText
                                    {
                                        Colour = Color4Extensions.FromHex("ff6767"),
                                        Font = OsuFont.Torus.With(size: 10, weight: FontWeight.SemiBold),
                                    },
                                }
                            },
                            accuracyText = new OsuSpriteText
                            {
                                Anchor = Anchor.BottomRight,
                                Origin = Anchor.BottomRight,
                                Colour = grey,
                                Font = OsuFont.Torus.With(size: 10),
                            },
                        }
                    },
                    // Between the name and the performance points.
                    modFlow = new FillFlowContainer
                    {
                        Anchor = Anchor.TopRight,
                        Origin = Anchor.TopRight,
                        Position = new Vector2(-(mods_width + 7 + 36), 5),
                        AutoSizeAxes = Axes.Both,
                        Direction = FillDirection.Horizontal,
                        Spacing = new Vector2(mod_pitch - mod_width, 0),
                    },
                };

                foreach (Mod mod in mods)
                {
                    modFlow.Add(new ModIcon(mod, false)
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        Scale = new Vector2(mod_scale),
                    });
                }
            }

            public int Place
            {
                set
                {
                    if (place == value)
                        return;

                    place = value;
                    placeText.Text = value.ToString();

                    // The first three places are picked out in gold, white and bronze.
                    Color4? medal = value switch
                    {
                        1 => Color4Extensions.FromHex("ffdc3e"),
                        2 => Color4.White,
                        3 => Color4Extensions.FromHex("ff953e"),
                        _ => null,
                    };

                    placeText.Colour = medal ?? Color4.White;
                    placeText.Font = OsuFont.Torus.With(size: 11, weight: medal != null ? FontWeight.Bold : FontWeight.Regular);
                }
            }

            public void Set(string name, double performance, long score, int combo, int misses, double accuracy, ScoreRank rank)
            {
                string key = $"{name}|{Math.Round(performance)}|{score}|{combo}|{misses}|{ScorePanel.Percent(accuracy)}|{rank}";

                if (key == shown)
                    return;

                shown = key;

                nameText.Text = name;
                performanceText.Text = $"{Math.Round(performance, MidpointRounding.AwayFromZero):0}pp";
                scoreText.Text = shortened(score);
                comboText.Text = $"{combo:N0}x".Replace(',', ' ');
                missText.Text = misses > 0 ? misses.ToString() : string.Empty;
                accuracyText.Text = ScorePanel.Percent(accuracy);
                rankText.Text = letterOf(rank);
                rankText.Colour = colourOf(rank);
            }

            public void LoadAvatar()
            {
                if (avatarLoaded)
                    return;

                avatarLoaded = true;
                avatar.Texture = leaderboard.fetchAvatar(user) ?? leaderboard.textures.Get("Online/avatar-guest");
            }
        }
    }
}
