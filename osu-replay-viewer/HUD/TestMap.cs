using osu.Framework.Audio;
using osu.Game.Audio;
using osu.Framework.Audio.Track;
using osu.Framework.Graphics.Textures;
using osu.Game.Beatmaps;
using osu.Game.Beatmaps.ControlPoints;
using osu.Game.Rulesets.Osu;
using osu.Game.Rulesets.Osu.Objects;
using osu.Game.Skinning;
using osuTK;
using System;
using System.IO;

namespace osu_replay_renderer_netcore.HUD
{
    /// <summary>
    /// The map the layout editor plays. A run of circles in the middle of the field gives the
    /// HUD something to show; then comes a ring of circles standing on the very edge of the
    /// field, all to be hit at the same moment, and the editor stops the clock just before it.
    /// What is then on screen is the furthest that a circle can ever reach.
    /// <para>
    /// The other modes have no such edge: their notes run along a field of a fixed shape. For them
    /// the notes simply keep coming, so that the field is full of them when the clock stops.
    /// </para>
    /// </summary>
    public static class TestMap
    {
        /// <summary>When the circles on the edge are to be hit.</summary>
        public const double EDGE_TIME = 9000;

        /// <summary>How long before <see cref="EDGE_TIME"/> the editor stops the clock.</summary>
        public const double STOP_BEFORE = 30;

        /// <summary>Large circles: a layout that clears these clears any map's.</summary>
        private const float circle_size = 2;

        private static readonly Vector2 field = new Vector2(512, 384);

        /// <summary>How long the notes keep coming after the clock has stopped, for the modes they scroll in.</summary>
        private const double run_on = 4000;

        /// <param name="edge">Whether to end on the ring at the field's edge, as for osu!, rather than run on.</param>
        public static WorkingBeatmap Create(AudioManager audio, bool edge = true)
        {
            var difficulty = new BeatmapDifficulty
            {
                CircleSize = circle_size,
                ApproachRate = 5,
                OverallDifficulty = 5,
                DrainRate = 5,
            };

            var beatmap = new Beatmap { Difficulty = difficulty };

            beatmap.BeatmapInfo.Ruleset = new OsuRuleset().RulesetInfo;
            beatmap.BeatmapInfo.Difficulty = difficulty;
            beatmap.BeatmapInfo.DifficultyName = "CS 2";
            beatmap.BeatmapInfo.Metadata = new BeatmapMetadata { Title = "HUD layout", Artist = "Test map" };
            beatmap.BeatmapInfo.BeatmapSet = new BeatmapSetInfo();
            beatmap.BeatmapInfo.Length = edge ? EDGE_TIME : EDGE_TIME + run_on;
            beatmap.BeatmapInfo.BPM = 200;

            beatmap.ControlPointInfo.Add(0, new TimingControlPoint { BeatLength = 300 });

            // Round and round the middle, two to a beat.
            int count = 0;

            for (double time = 1050; time <= EDGE_TIME - 450; time += 150, count++)
            {
                double angle = count * Math.PI * 2 / 9;

                beatmap.HitObjects.Add(new HitCircle
                {
                    StartTime = time,
                    Position = field / 2 + new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle)) * 90,
                    NewCombo = count % 8 == 0,
                });
            }

            if (!edge)
            {
                // From side to side and back, so that every column and both kinds of drum beat come up.
                for (double time = EDGE_TIME - 300; time <= EDGE_TIME + run_on; time += 150, count++)
                {
                    var circle = new HitCircle
                    {
                        StartTime = time,
                        Position = new Vector2(field.X / 2 + (float)Math.Sin(count * Math.PI * 2 / 14) * 230, field.Y / 2),
                        NewCombo = count % 8 == 0,
                    };

                    if (count % 3 == 0)
                        circle.Samples.Add(new HitSampleInfo(HitSampleInfo.HIT_CLAP));

                    beatmap.HitObjects.Add(circle);
                }

                return new Working(beatmap, audio);
            }

            // Then the edge of the field, a circle every 64 along each side.
            void onEdge(float x, float y) => beatmap.HitObjects.Add(new HitCircle
            {
                StartTime = EDGE_TIME,
                Position = new Vector2(x, y),
                NewCombo = true,
            });

            for (int i = 0; i <= 8; i++) onEdge(i * 64, 0);
            for (int i = 1; i <= 6; i++) onEdge(field.X, i * 64);
            for (int i = 7; i >= 0; i--) onEdge(i * 64, field.Y);
            for (int i = 5; i >= 1; i--) onEdge(0, i * 64);

            return new Working(beatmap, audio);
        }

        /// <summary>A beatmap that is only in memory: no file, no song, no picture.</summary>
        private class Working : WorkingBeatmap
        {
            private readonly IBeatmap beatmap;

            public Working(IBeatmap beatmap, AudioManager audio)
                : base(beatmap.BeatmapInfo, audio)
            {
                this.beatmap = beatmap;
            }

            protected override IBeatmap GetBeatmap() => beatmap;
            public override Texture GetBackground() => null;
            protected override Track GetBeatmapTrack() => null;
            protected override ISkin GetSkin() => null;
            public override Stream GetStream(string storagePath) => null;
        }
    }
}
