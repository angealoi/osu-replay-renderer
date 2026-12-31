using osu.Framework.Graphics;
using osu.Framework.Testing;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Difficulty;
using osu.Game.Rulesets.Judgements;
using osu.Game.Rulesets.Objects;
using osu.Game.Scoring;
using osu.Game.Screens.Play;
using osu_replay_renderer_netcore.CustomHosts.Record;
using osu_replay_renderer_netcore.HUD.Builtin;
using System;
using System.Collections.Generic;
using System.Linq;

namespace osu_replay_renderer_netcore
{
    partial class RecorderReplayPlayer : ReplayPlayer, osu.Framework.Input.Bindings.IKeyBindingHandler<osu.Game.Input.Bindings.GlobalAction>
    {
        public Score GivenScore { get; private set; }

        public bool HideOverlays { get; set; } = true;

        [osu.Framework.Allocation.Resolved]
        private osu.Game.Configuration.OsuConfigManager config { get; set; }

        public RecorderReplayPlayer(Score score) : base(score)
        {
            GivenScore = score;

            // Read now: the score is worked out afresh as the replay is played.
            failed = score.ScoreInfo.Rank == ScoreRank.F;
            lastFrameTime = score.Replay.Frames.LastOrDefault()?.Time;
        }

        /// <summary>Whether the play is on record as a failed one.</summary>
        private readonly bool failed;

        /// <summary>When the replay's last frame is: nothing the player did is known after it.</summary>
        private readonly double? lastFrameTime;

        /// <summary>Milliseconds from the first note to where a failed play ends, or null for one that was not failed.</summary>
        public double? FailedAfter => failed && lastFrameTime != null && Beatmap.Value.Beatmap.HitObjects.Count > 0
            ? Math.Max(0, lastFrameTime.Value - Beatmap.Value.Beatmap.HitObjects[0].StartTime)
            : null;

        /// <summary>
        /// The game shows a box with a button here and plays on behind it. There is nobody to
        /// press it: the video goes on to the results.
        /// </summary>
        protected override void PerformFail()
        {
            // Once whatever else was judged in this frame has been counted.
            Schedule(() =>
            {
                if (!osu.Framework.Screens.ScreenExtensions.IsCurrentScreen(this)) return;

                ScoreProcessor.FailScore(Score.ScoreInfo);
                ValidForResume = false;
                osu.Framework.Screens.ScreenExtensions.Push(this, CreateResults(Score.DeepClone().ScoreInfo));
            });
        }

        protected override osu.Game.Screens.Ranking.ResultsScreen CreateResults(ScoreInfo score) => new RecorderResultsScreen(score);

        protected override GameplayClockContainer CreateGameplayClockContainer(WorkingBeatmap beatmap, double gameplayStart)
        {
            // Gameplay follows the recording's frame clock instead of the audio track.
            return new RecordGameplayClockContainer(beatmap, gameplayStart);
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            HUDOverlay.HoldToQuit.Hide();

            if (HideOverlays)
            {
                // Playback controls and the skip prompt belong to interactive viewing.
                GameplayClockContainer.Remove(ReplayOverlay, false);
                GameplayClockContainer.RemoveRecursive(v => v is SkipOverlay);
            }

            var game = Game as OsuGameRecorder;

            if (Stable.StablePlay.Active)
                Stable.StablePlay.Counter = new Stable.StableScoreCounter(ScoreProcessor, Beatmap.Value, GameplayState.Beatmap, GameplayState.Ruleset, GameplayState.Mods, Score, Stable.StablePlay.Recorded);

            HUD.HudLayout.Use(GameplayState.Ruleset.RulesetInfo.ShortName);

            // Part of the HUD, so they show and hide with it. By default they stand one above the
            // other in the left margin, above the game's own combo counter and progress bar.
            var pieces = new List<HUD.HudLayoutEditor.Piece>();

            var strainPanel = new HUD.StrainPanel();
            hidden.Add("JudgementCounterDisplay");

            // Never shown: the game's own leaderboard, which with no ranking to show still lists
            // the player alone, and the health bar, which says nothing in a finished play.
            // With the health bar goes the line the default layout draws leading into it.
            hidden.UnionWith(new[] { "DrawableGameplayLeaderboard", "GameplayLeaderboard", "HealthDisplay", "BoxElement" });
            place(strainPanel, "graph", "그래프", 10f / 1366, 628f / 768);

            var ranking = Online.OnlineContext.Leaderboard;

            // The layout editor needs a leaderboard to place, whether or not there is a real one.
            if (game.HudEditMode && (ranking == null || ranking.Count == 0))
                ranking = HUD.SampleRanking.Create(GameplayState.Ruleset.RulesetInfo.OnlineID);

            if (ranking != null && ranking.Count > 0)
            {
                // Clear of the graph at its tallest, when every kind of judgement has its row of marks.
                place(new HUD.LiveLeaderboard(ranking, () => strainPanel.TimedAttributes), "leaderboard", "순위표", 10f / 1366, 430f / 768);

                // It stands where the game's own leaderboard is, and shows the same thing.
                config.SetValue(osu.Game.Configuration.OsuSetting.GameplayLeaderboard, false);
            }

            // On the right, above the game's own key counter. Its form for the left of the
            // screen keeps a place of its own: the two are told apart by name, so choosing the
            // other form does not put it where this one was. It goes under the graph where the
            // mode has few enough keys to fit there, as osu! has, and beside the graph otherwise.
            if (game.ShowKeyHistory)
            {
                hidden.Add("KeyCounterDisplay");
                // Chosen for each mode, as the layout is.
                bool leftSide = game.KeyHistoryLeftIn(GameplayState.Ruleset.RulesetInfo.ShortName);
                var keys = new HUD.KeyHistory(HUDOverlay.InputCountController, () => DrawableRuleset.FrameStableClock.CurrentTime, () => GameplayClockContainer.GetTrueGameplayRate(), leftSide);

                if (leftSide)
                    place(keys, "keysleft", "키 입력 (왼쪽용)", (GameplayState.Ruleset.RulesetInfo.OnlineID == 0 ? 10f : 196f) / 1366, 762f / 768);
                else
                    place(keys, "keys", "키 입력", 1116f / 1366, 600f / 768);
            }

            // Along the bottom, in the middle, above the game's progress bar.
            if (game.ShowHitErrorBar)
            {
                var errorBar = new HUD.HitErrorBar(DrawableRuleset.FirstAvailableHitWindows ?? osu.Game.Rulesets.Scoring.HitWindows.Empty, () => strainPanel.TimedAttributes);
                // Placed by its middle: the bar's length follows the map's hit windows, and the
                // strip should stay centred on whatever it was centred on.
                place(errorBar, "hiterrorbar", "히트 에러 바", 0.5f, 716f / 768, Anchor.BottomCentre);
                hidden.UnionWith(new[] { "HitErrorMeter", "ComboCounter", "PerformancePointsCounter" });
            }

            // At the top, in the middle.
            if (game.ShowScorePanel)
            {
                hidden.UnionWith(new[] { "ScoreCounter", "AccuracyCounter", "SongProgress", "ArgonWedgePiece", "ModDisplay" });
                var scorePanel = new HUD.ScorePanel();
                place(scorePanel, "score", "점수", 0.5f, (8 + scorePanel.Height) / 768, Anchor.BottomCentre);
            }

            // The field the notes are on can be made smaller and moved, to stand clear of the
            // HUD. What is placed is a frame the size of the field; the field is fitted to it.
            // The place was chosen over osu!'s field; those of the other modes have another shape
            // and stand elsewhere, and are left where the game puts them.
            bool hasField = GameplayState.Ruleset.RulesetInfo.OnlineID == 0;
            bool placesField = hasField && HUD.HudLayout.Get(HUD.HudLayout.FIELD) != null;

            if ((game.HudEditMode && hasField) || placesField)
            {
                fieldFrame = new osu.Framework.Graphics.Containers.Container();
                fieldPiece = place(fieldFrame, HUD.HudLayout.FIELD, "플레이필드", 0, 1);
                fieldPiece.Fine = true;
                fieldPlaced = placesField;
            }

            editorPieces = game.HudEditMode ? pieces : null;

            // With no field to measure first, the editor can start at once.
            if (editorPieces != null && fieldFrame == null)
                startEditor();

            HUD.HudLayoutEditor.Piece place(Drawable piece, string name, string label, float x, float y, Anchor origin = Anchor.BottomLeft)
            {
                var defaultPosition = new osuTK.Vector2(x, y);
                var chosen = HUD.HudLayout.Get(name);

                if (chosen != null)
                {
                    (x, y) = (chosen.X, chosen.Y);
                    piece.Scale = new osuTK.Vector2(chosen.Scale);
                }

                var entry = new HUD.HudLayoutEditor.Piece { Name = name, Label = label, Drawable = piece, DefaultPosition = defaultPosition };
                pieces.Add(entry);

                // Placed by a point on its bottom edge: the pieces grow upwards.
                piece.Anchor = Anchor.TopLeft;
                piece.Origin = origin;
                piece.RelativePositionAxes = Axes.Both;
                piece.Position = new osuTK.Vector2(x, y);

                HUDOverlay.Add(piece);
                return entry;
            }

            if (
                game.ExperimentalFlags.Contains("performance-graph") ||
                game.ExperimentalFlags.Contains("performance-points-graph") ||
                game.ExperimentalFlags.Contains("pp-graph")
            ) SetupPerformanceGraph();
        }

        /// <summary>
        /// The kinds of piece in the game's own HUD that are not shown, each because one of
        /// ours shows the same thing. A piece is of a kind if its name, or that of anything it
        /// derives from, ends with the kind's: every skin has its own version of each piece,
        /// and not all of them derive from a common one.
        /// </summary>
        private readonly HashSet<string> hidden = new HashSet<string>();

        private readonly Dictionary<Type, bool> hiddenTypes = new Dictionary<Type, bool>();

        private bool isHidden(Type type)
        {
            if (hiddenTypes.TryGetValue(type, out bool known)) return known;

            bool found = false;

            for (Type t = type; t != null && !found; t = t.BaseType)
                found = hidden.Any(t.Name.EndsWith);

            return hiddenTypes[type] = found;
        }

        private osu.Framework.Graphics.Containers.Container fieldFrame;
        private HUD.HudLayoutEditor.Piece fieldPiece;
        private List<HUD.HudLayoutEditor.Piece> editorPieces;

        /// <summary>Whether a place for the field has been chosen, rather than it standing where the game puts it.</summary>
        private bool fieldPlaced;

        /// <summary>Whether the frame has been given the size and place the game itself gives the field.</summary>
        private bool fieldMeasured;

        private void startEditor()
        {
            AddInternal(new HUD.HudLayoutEditor(editorPieces));
            editorPieces = null;
        }

        /// <summary>Fit the field the notes are on to its frame.</summary>
        private void fitField()
        {
            if (fieldFrame == null) return;

            if (!fieldMeasured)
            {
                var onScreen = DrawableRuleset.Playfield.ScreenSpaceDrawQuad.AABBFloat;
                var hudSize = HUDOverlay.ChildSize;

                if (onScreen.Width <= 0 || hudSize.X <= 0 || hudSize.Y <= 0) return;

                var inHud = HUDOverlay.ToLocalSpace(DrawableRuleset.Playfield.ScreenSpaceDrawQuad).AABBFloat;

                fieldFrame.Size = inHud.Size;
                fieldPiece.DefaultPosition = new osuTK.Vector2(inHud.Left / hudSize.X, inHud.Bottom / hudSize.Y);

                if (!fieldPlaced)
                    fieldFrame.Position = fieldPiece.DefaultPosition;

                fieldMeasured = true;

                if (editorPieces != null) startEditor();
            }

            // Both are taken in the spaces the ruleset itself is laid out in, so that nothing
            // above them on the screen, such as the screen's own entering animation, comes into it.
            var field = DrawableRuleset.ToLocalSpace(DrawableRuleset.Playfield.ScreenSpaceDrawQuad).AABBFloat;
            var frame = DrawableRuleset.Parent.ToLocalSpace(fieldFrame.ScreenSpaceDrawQuad).AABBFloat;

            if (field.Width <= 0) return;

            float scale = frame.Width / field.Width;

            DrawableRuleset.Scale = new osuTK.Vector2(scale);
            DrawableRuleset.Position = frame.TopLeft - field.TopLeft * scale;
        }

        private bool editing => Game is OsuGameRecorder { HudEditMode: true };

        // While the layout is edited the keys are the editor's: none of them should seek
        // through the replay or pause it.
        bool osu.Framework.Input.Bindings.IKeyBindingHandler<osu.Game.Input.Bindings.GlobalAction>.OnPressed(osu.Framework.Input.Events.KeyBindingPressEvent<osu.Game.Input.Bindings.GlobalAction> e)
            => editing || OnPressed(e);

        void osu.Framework.Input.Bindings.IKeyBindingHandler<osu.Game.Input.Bindings.GlobalAction>.OnReleased(osu.Framework.Input.Events.KeyBindingReleaseEvent<osu.Game.Input.Bindings.GlobalAction> e)
        {
            if (!editing) OnReleased(e);
        }

        private readonly List<Drawable> pieces = new List<Drawable>();
        private readonly List<Drawable> all = new List<Drawable>();
        private double? firstLook;
        private double lastLook;

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            if (Stable.StablePlay.Counter is Stable.StableScoreCounter stable)
            {
                double songTime = DrawableRuleset.FrameStableClock.CurrentTime;

                stable.Advance(songTime);

                if (stable.Spinners != null)
                    Stable.StableSpinnerDisplay.Apply(DrawableRuleset.Playfield, stable.Spinners, songTime);
            }

            if (hidden.Count == 0) return;

            // The skin brings its pieces in whenever it has loaded, and some of them fade
            // themselves back in, so they are looked for on every frame, after they have
            // had their own say.
            // The pieces are looked for on every frame while the skin is still bringing them
            // in, and now and then after that; those found are kept hidden on every frame.
            double now = Clock.CurrentTime;

            if (firstLook == null || now - firstLook < 3000 || Math.Abs(now - lastLook) >= 250)
            {
                firstLook ??= now;
                lastLook = now;

                pieces.Clear();
                all.Clear();
                TreeWalk.Visit(HUDOverlay, all);

                foreach (var piece in all)
                {
                    if (piece is not HUD.ScorePanel.Mods && isHidden(piece.GetType()))
                        pieces.Add(piece);
                }

                all.Clear();
            }

            foreach (var piece in pieces)
            {
                if (piece.Alpha > 0) piece.Alpha = 0;
            }
        }

        protected override void Update()
        {
            base.Update();

            fitField();

            // The health can come out a little differently from how it was when the play was made.
            if (failed && lastFrameTime != null && !HealthProcessor.HasFailed && GameplayClockContainer.CurrentTime > lastFrameTime + 1000)
                HealthProcessor.TriggerFailure();

            // Shift+Tab, which the editor uses, is also the game's key for hiding the HUD.
            if (editing && config.Get<osu.Game.Configuration.HUDVisibilityMode>(osu.Game.Configuration.OsuSetting.HUDVisibilityMode) != osu.Game.Configuration.HUDVisibilityMode.Always)
                config.SetValue(osu.Game.Configuration.OsuSetting.HUDVisibilityMode, osu.Game.Configuration.HUDVisibilityMode.Always);

            // While the layout is being edited the replay stops at a moment the test map is made
            // for instead of going on to the results, so the pieces can be moved about over the game.
            if (Game is OsuGameRecorder { HudEditMode: true } && Host is CustomHosts.ReplayRecordGameHost host && !host.Frozen
                && GameplayClockContainer.CurrentTime >= HUD.TestMap.EDGE_TIME - HUD.TestMap.STOP_BEFORE)
                host.Frozen = true;
        }

        [osu.Framework.Allocation.Resolved]
        private osu.Framework.Platform.GameHost Host { get; set; }

        private void SetupPerformanceGraph()
        {
            PerformanceGraph performanceGraph;
            AddInternal(performanceGraph = new()
            {
                Anchor = Anchor.TopLeft,
                Origin = Anchor.TopLeft,
                Width = 300,
                Margin = new MarginPadding { Left = 10f, Top = 50f }
            });

            BeatmapDifficultyCache diffCache = null;
            List<TimedDifficultyAttributes> timedAttrs = null;

            Action<JudgementResult> ppChange = judgement =>
            {
                if (diffCache == null)
                {
                    diffCache = Game.ChildrenOfType<BeatmapDifficultyCache>().First();
                    var task = diffCache.GetTimedDifficultyAttributesAsync(
                        (Game as OsuGameRecorder).WorkingBeatmap,
                        GameplayState.Ruleset,
                        Mods.Value.ToArray()
                    );
                    task.Wait();
                    timedAttrs = task.Result;
                }

                // Get attribute at judgement time
                int attribIndex = timedAttrs.BinarySearch(new TimedDifficultyAttributes(judgement.HitObject.GetEndTime(), null));
                if (attribIndex < 0) attribIndex = ~attribIndex - 1;
                var attrib = timedAttrs[Math.Clamp(attribIndex, 0, timedAttrs.Count - 1)].Attributes;

                // Calculate
                PerformanceCalculator calc = GameplayState.Ruleset.CreatePerformanceCalculator();
                performanceGraph.PP.Value = calc.Calculate(GameplayState.Score.ScoreInfo, attrib).Total;

                // TODO: Expose PP to OsuGameRecorder
            };

            DrawableRuleset.Playfield.NewResult += (_, judgement) => ppChange(judgement);
            DrawableRuleset.Playfield.RevertResult += ppChange;
        }
    }
}
