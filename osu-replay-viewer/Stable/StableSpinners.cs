using osu.Game.Beatmaps;
using osu.Game.Rulesets.Replays;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Osu;
using osu.Game.Rulesets.Osu.Mods;
using osu.Game.Rulesets.Osu.Objects;
using osu.Game.Rulesets.Osu.Replays;
using osu.Game.Rulesets.Osu.UI;
using osu.Game.Rulesets.Scoring;
using System;
using System.Collections.Generic;
using System.Linq;

namespace osu_replay_renderer_netcore.Stable
{
    /// <summary>
    /// What a replay's spinners are worth in osu!stable, which turns a spinner otherwise than
    /// osu!lazer: the disc is heavy, taking time to pick up and to lose speed, never turns
    /// faster than 477 times a minute, and counts half turns. Every other half turn gives 100,
    /// or 1,100 once the spinner is cleared, for as long as it is spun.
    ///
    /// Worked out from the replay's own frames as danser-go (GPL-3.0) does it in
    /// app/rulesets/osu/spinner.go, which follows stable.
    /// </summary>
    public class StableSpinners
    {
        /// <summary>The points given while spinning and when, in the order they come.</summary>
        public readonly List<(double time, int points)> Points = new List<(double, int)>();

        /// <summary>When each spinner gives its bonus, a thousand a time on top of the turn's hundred.</summary>
        public readonly Dictionary<Spinner, List<double>> Bonuses = new Dictionary<Spinner, List<double>>();

        /// <summary>What each spinner ends as.</summary>
        public readonly Dictionary<Spinner, HitResult> Results = new Dictionary<Spinner, HitResult>();

        private const double frame_time = 1000.0 / 60;

        /// <summary>The fastest the disc turns, in radians a millisecond: 477 turns a minute.</summary>
        private const double fastest = 0.05;

        /// <param name="playable">The beatmap as it is played, mods applied.</param>
        /// <param name="oldRules">Whether the play is from before 10 May 2019, when stable changed how spinners are counted.</param>
        public StableSpinners(IBeatmap playable, IReadOnlyList<Mod> mods, IEnumerable<ReplayFrame> frames, bool oldRules)
        {
            var moves = frames.OfType<OsuReplayFrame>().ToList();
            var spinners = playable.HitObjects.OfType<Spinner>().ToList();

            if (moves.Count == 0 || spinners.Count == 0)
                return;

            double speed = 1;
            foreach (var rate in mods.OfType<ModRateAdjust>())
                speed *= rate.SpeedChange.Value;

            // Half turns a second it takes to clear one.
            double needed = IBeatmapDifficultyInfo.DifficultyRange(playable.Difficulty.OverallDifficulty, 3, 5, 7.5);

            bool spunForThem = mods.Any(m => m is OsuModSpunOut or OsuModAutopilot);
            bool relaxed = mods.Any(m => m is OsuModRelax);

            foreach (var spinner in spinners)
                work(spinner, moves, speed, needed, spunForThem, relaxed, oldRules);

            Points.Sort((a, b) => a.time.CompareTo(b.time));
        }

        private void work(Spinner spinner, List<OsuReplayFrame> moves, double speed, double needed, bool spunForThem, bool relaxed, bool oldRules)
        {
            long start = (long)spinner.StartTime;
            long end = (long)spinner.EndTime;
            long length = end - start;

            long requirement = (long)(length / 1000.0 * needed);

            // A short spinner's disc is lighter.
            double pull = 0.00008 + Math.Max(0, (5000 - (double)length) / 1000 / 2000);

            double lastAngle = 0;
            bool begun = false;
            double variance = frame_time;
            double wanted = 0;
            double velocity = 0;
            int still = 0;
            float turned = 0;
            long lastHalfTurns = 0;
            long counted = 0;

            long lastTime = 0;

            var bonuses = Bonuses[spinner] = new List<double>();

            foreach (var move in moves)
            {
                long time = (long)move.Time;

                if (time >= end)
                    break;

                double elapsed = lastTime == 0 ? frame_time : time - lastTime;
                lastTime = time;

                if (time <= start)
                    continue;

                double pullNow = pull * elapsed / speed;

                if (spunForThem)
                    velocity = 0.03;
                else if (wanted > velocity)
                    velocity += Math.Min(wanted - velocity, velocity < 0 && relaxed ? pullNow / 4 : pullNow);
                else
                    velocity += Math.Max(wanted - velocity, velocity > 0 && relaxed ? -pullNow / 4 : -pullNow);

                velocity = Math.Clamp(velocity, -fastest, fastest);

                double angle = Math.Atan2(move.Position.Y - OsuPlayfield.BASE_SIZE.Y / 2, move.Position.X - OsuPlayfield.BASE_SIZE.X / 2);

                if (!oldRules && !begun)
                {
                    lastAngle = angle;
                    begun = true;
                }

                double moved = angle - lastAngle;

                if (angle - lastAngle < -Math.PI)
                    moved = 2 * Math.PI + angle - lastAngle;
                else if (lastAngle - angle < -Math.PI)
                    moved = -2 * Math.PI - lastAngle + angle;

                double decay = Math.Pow(0.999, elapsed);
                variance = decay * variance + (1 - decay) * elapsed;

                if (moved == 0)
                {
                    wanted = ++still < 2 ? wanted / 3 : 0;
                }
                else
                {
                    still = 0;

                    bool held = move.Actions.Contains(OsuAction.LeftButton) || move.Actions.Contains(OsuAction.RightButton);

                    if (!held && !relaxed)
                        moved = 0;

                    if (Math.Abs(moved) < Math.PI)
                    {
                        // Frames far apart go by their own length, the usual ones by a sixtieth of a second.
                        if (variance / speed > frame_time * 1.04)
                            wanted = elapsed > 0 ? moved / (elapsed / speed) : 0;
                        else
                            wanted = moved / frame_time;
                    }
                    else
                        wanted = 0;
                }

                lastAngle = angle;

                turned += (float)(Math.Abs((double)(float)(velocity * elapsed)) / Math.PI);

                long halfTurns = (long)turned;

                if (halfTurns == lastHalfTurns)
                    continue;

                lastHalfTurns = halfTurns;
                counted++;

                if (counted > requirement + 3 && (counted - (requirement + 3)) % 2 == 0)
                {
                    Points.Add((time, 1100));
                    bonuses.Add(time);
                }
                else if (counted > 1 && counted % 2 == 0)
                    Points.Add((time, 100));
            }

            if ((!oldRules && requirement == 0) || counted >= (oldRules ? requirement + 2 : requirement + 1))
                Results[spinner] = HitResult.Great;
            else if (counted >= (oldRules ? requirement + 1 : requirement - 1))
                Results[spinner] = HitResult.Ok;
            else if (counted >= (oldRules ? requirement : requirement / 4))
                Results[spinner] = HitResult.Meh;
            else
                Results[spinner] = HitResult.Miss;
        }
    }
}
