using osu.Framework.Bindables;
using osu.Game.Beatmaps;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Judgements;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Objects.Legacy;
using osu.Game.Rulesets.Objects.Types;
using osu.Game.Rulesets.Osu.Objects;
using osu.Game.Rulesets.Scoring;
using osu.Game.Rulesets.Scoring.Legacy;
using osu.Game.Scoring;
using System;
using System.Collections.Generic;
using System.Linq;

namespace osu_replay_renderer_netcore.Stable
{
    /// <summary>
    /// Keeps osu!stable's score for a play of osu!'s own mode as it is played back: every hit
    /// is worth its points and as much again for each twenty-fifth of them, times the combo so
    /// far, how hard the map is and the mods. The same sums as the game's own, which only
    /// works out the most a map can give.
    ///
    /// Played back here, a play can go a little otherwise than it did in stable. Once it is over the score is the one on record.
    /// </summary>
    public class StableScoreCounter
    {
        public IBindable<long> Total => total;
        private readonly BindableLong total = new BindableLong();

        private readonly ScoreProcessor processor;
        private readonly double multiplier;
        private readonly long recorded;

        private long score;
        private int combo;

        /// <summary>The replay's spinners as stable turns them, when the replay's frames are at hand.</summary>
        private readonly StableSpinners spinners;

        public StableSpinners Spinners => spinners;

        /// <summary>How many of their points have come by now, and what they add up to.</summary>
        private int spinsCounted;
        private long spun;

        /// <summary>What the score and combo were before each judgement, to go back to.</summary>
        private readonly Stack<(long score, int combo)> earlier = new Stack<(long, int)>();

        /// <param name="playable">The beatmap as it is played, mods applied.</param>
        /// <param name="replay">The play's frames, to turn its spinners by.</param>
        /// <param name="recorded">The score the play ended with in stable.</param>
        public StableScoreCounter(ScoreProcessor processor, IWorkingBeatmap working, IBeatmap playable, Ruleset ruleset, IReadOnlyList<Mod> mods, Score replay, long recorded)
        {
            this.processor = processor;
            this.recorded = recorded;

            if (replay.Replay?.Frames.Count > 0)
                spinners = new StableSpinners(playable, mods, replay.Replay.Frames, replay.ScoreInfo.Date < new DateTimeOffset(2019, 5, 10, 0, 0, 0, TimeSpan.Zero));

            // The map as it is without mods, as stable measures it.
            IBeatmap map = working.Beatmap;
            int drainLength = 0;

            if (map.HitObjects.Count > 0)
            {
                int breakLength = map.Breaks.Select(b => (int)Math.Round(b.EndTime) - (int)Math.Round(b.StartTime)).Sum();
                drainLength = ((int)Math.Round(map.HitObjects[^1].StartTime) - (int)Math.Round(map.HitObjects[0].StartTime) - breakLength) / 1000;
            }

            multiplier = LegacyRulesetExtensions.CalculateDifficultyPeppyStars(map.Difficulty, map.HitObjects.Count, drainLength);

            if (ruleset is ILegacyRuleset legacy)
                multiplier *= legacy.CreateLegacyScoreSimulator().GetLegacyScoreMultiplier(mods, LegacyBeatmapConversionDifficultyInfo.FromBeatmap(map));

            processor.NewJudgement += judged;
            processor.JudgementReverted += reverted;
            processor.HasCompleted.BindValueChanged(over =>
            {
                if (over.NewValue)
                {
                    Advance(double.MaxValue);

                    if (score + spun != recorded)
                        Console.WriteLine($"Stable score: {score + spun:N0} as played back here, {recorded:N0} on record.");
                }

                show();
            });
        }

        private void show() => total.Value = processor.HasCompleted.Value ? recorded : score + spun;

        /// <summary>Counts the spinners' points up to a time in the song.</summary>
        public void Advance(double time)
        {
            if (spinners == null)
                return;

            // Gone back: count them again from the start.
            if (spinsCounted > 0 && spinners.Points[spinsCounted - 1].time > time)
            {
                spinsCounted = 0;
                spun = 0;
            }

            while (spinsCounted < spinners.Points.Count && spinners.Points[spinsCounted].time <= time)
                spun += spinners.Points[spinsCounted++].points;

            show();
        }

        private void judged(JudgementResult result)
        {
            earlier.Push((score, combo));

            bool hit = result.IsHit;

            switch (result.HitObject)
            {
                case SliderHeadCircle:
                case SliderRepeat:
                    part(30, hit, true);
                    break;

                // Letting go early costs the points and no more.
                case SliderTailCircle:
                    part(30, hit, false);
                    break;

                case SliderTick:
                    part(10, hit, true);
                    break;

                // Counted from the replay's frames when there are any: lazer turns a spinner its own way.
                case SpinnerBonusTick:
                    if (hit && spinners == null) score += 1100;
                    break;

                case SpinnerTick:
                    if (hit && spinners == null) score += 100;
                    break;

                // Its parts have counted towards the combo already.
                case Slider:
                    whole(result.Type, false);
                    break;

                case Spinner spinner:
                    whole(spinners != null && spinners.Results.TryGetValue(spinner, out var asInStable) ? asInStable : result.Type, true);
                    break;

                case HitCircle:
                    whole(result.Type, true);
                    break;
            }

            show();
        }

        private void part(int points, bool hit, bool missBreaksCombo)
        {
            if (hit)
            {
                score += points;
                combo++;
            }
            else if (missBreaksCombo)
                combo = 0;
        }

        private void whole(HitResult result, bool countsTowardsCombo)
        {
            int points = result switch
            {
                HitResult.Great or HitResult.Perfect => 300,
                HitResult.Ok or HitResult.Good => 100,
                HitResult.Meh => 50,
                _ => 0
            };

            if (points == 0)
            {
                combo = 0;
                return;
            }

            // Whole numbers where stable has them: a twenty-fifth of the points, and what the combo adds.
            score += points + (int)(Math.Max(0, combo - 1) * (points / 25 * multiplier));

            if (countsTowardsCombo) combo++;
        }

        private void reverted(JudgementResult result)
        {
            if (earlier.Count > 0)
                (score, combo) = earlier.Pop();

            show();
        }
    }
}
