using osu.Framework.IO.Stores;
using osu.Game.Scoring;
using System;
using System.Collections.Generic;

namespace osu_replay_renderer_netcore.Audio
{
    /// <summary>
    /// The sound that goes with the results card: a swoosh as the card comes up, ticks that
    /// climb in pitch while spreading apart, a chime at each rank passed on the way, and the
    /// rank landing at the end. It is put together from the sounds the game itself plays on
    /// its results screen, which come with the game; there is no applause.
    ///
    /// Which sound it is goes by the rank alone, not by the accuracy: two plays of one rank
    /// sound the same.
    /// </summary>
    public static class ResultsSound
    {
        /// <summary>How long the sound is, whatever the length of the results card.</summary>
        public const double LENGTH = 5;

        private const int sample_rate = GameSound.SAMPLE_RATE;

        /// <summary>The sound fades out over this long at its end, where the card ends before the rank's ring does.</summary>
        private const double fade = 0.3;

        /// <summary>When the ticks begin, in milliseconds. The card counts the score up along with them.</summary>
        public const double TICKS_START = 450;

        /// <summary>How long the ticks go on for. They slow down as a sine does (<c>Easing.OutSine</c>).</summary>
        public const double TICKS_LENGTH = 3000;

        /// <summary>When the rank lands, a moment after the last tick.</summary>
        public const double LANDING = TICKS_START + TICKS_LENGTH + 150;

        /// <summary>How far up the ticks climb for a rank, as an accuracy, and what the rank lands with.</summary>
        private static (double climb, string landing) of(ScoreRank rank)
        {
            switch (rank)
            {
                case ScoreRank.X:
                case ScoreRank.XH:
                    return (1.00, "rank-impact-pass-ss");

                case ScoreRank.S:
                case ScoreRank.SH:
                    return (0.97, "rank-impact-pass");

                case ScoreRank.A:
                    return (0.93, "rank-impact-pass");

                // The game lands these two, and the one below, with sounds of their own.
                case ScoreRank.B:
                    return (0.85, "rank-impact-fail");

                case ScoreRank.C:
                    return (0.75, "rank-impact-fail");

                default:
                    return (0.60, "rank-impact-fail-d");
            }
        }

        /// <summary>
        /// The sound for a rank, or null when the game's sounds cannot be read. It is always the same
        /// five seconds; only where the results card is shown for less, <paramref name="seconds"/>,
        /// is it cut off there, the video ending with the card.
        /// </summary>
        public static AudioBuffer Create(IResourceStore<byte[]> resources, ScoreRank rank, double volume, double seconds)
        {
            double length = Math.Min(LENGTH, seconds);
            if (length <= 0) return null;

            (double climb, string landing) = of(rank);

            float[] swoosh = GameSound.Read(resources, "Results/swoosh-up");
            float[] tick = GameSound.Read(resources, "Results/score-tick");
            float[] chime = GameSound.Read(resources, "Results/badge-dink");
            float[] lastChime = GameSound.Read(resources, "Results/badge-dink-max");
            float[] land = GameSound.Read(resources, $"Results/{landing}");

            if (swoosh == null || tick == null || chime == null || lastChime == null || land == null) return null;

            var sound = new AudioBuffer(new AudioFormat { Channels = 2, SampleRate = sample_rate, PCMSize = 2 }, (int)(length * sample_rate));

            GameSound.Mix(sound, swoosh, 7, 0.4, 1);

            // Fast and low at first, then slower and higher, both easing out.
            for (double t = 0; t < TICKS_LENGTH;)
            {
                double eased = Math.Sin(t / TICKS_LENGTH * Math.PI / 2);

                GameSound.Mix(sound, tick, TICKS_START + t, 0.6 + 0.4 * eased, 1 + climb * eased);
                t += 18 + (300 - 18) * eased;
            }

            // The marks of the ranks passed on the way up. Most of the way is covered early on.
            var marks = new List<double>();

            foreach (double mark in new[] { 0.7, 0.8, 0.9, 0.95, 1.0 })
            {
                if (mark <= climb) marks.Add(mark);
            }

            for (int i = 0; i < marks.Count; i++)
            {
                double part = marks[i] / climb;
                double at = part < 1 ? TICKS_LENGTH * (1 - Math.Pow(1 - part, 0.1)) : TICKS_LENGTH * 0.55;

                GameSound.Mix(sound, marks[i] == 1.0 ? lastChime : chime, TICKS_START + Math.Min(at, TICKS_LENGTH * 0.55) + i * 70, 0.9, 1);
            }

            GameSound.Mix(sound, land, LANDING, 1, 1);

            // Brought under full scale, since everything in the output is mixed as it is.
            float peak = 0;
            foreach (float value in sound.Data) peak = Math.Max(peak, Math.Abs(value));

            double gain = (peak > 0.97f ? 0.97 / peak : 1) * volume;
            int fadeFrom = (int)((length - Math.Min(fade, length)) * sample_rate);

            for (int i = 0; i < sound.Samples; i++)
            {
                double level = gain * (i < fadeFrom ? 1 : 1 - (i - fadeFrom) / (double)(sound.Samples - fadeFrom));

                sound.Data[2 * i] = (float)(sound.Data[2 * i] * level);
                sound.Data[2 * i + 1] = (float)(sound.Data[2 * i + 1] * level);
            }

            return sound;
        }
    }
}
