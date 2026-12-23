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

        private const int sample_rate = 44100;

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

            float[] swoosh = read(resources, "swoosh-up");
            float[] tick = read(resources, "score-tick");
            float[] chime = read(resources, "badge-dink");
            float[] lastChime = read(resources, "badge-dink-max");
            float[] land = read(resources, landing);

            if (swoosh == null || tick == null || chime == null || lastChime == null || land == null) return null;

            var sound = new AudioBuffer(new AudioFormat { Channels = 2, SampleRate = sample_rate, PCMSize = 2 }, (int)(length * sample_rate));

            play(sound, swoosh, 7, 0.4, 1);

            // Fast and low at first, then slower and higher, both easing out.
            for (double t = 0; t < TICKS_LENGTH;)
            {
                double eased = Math.Sin(t / TICKS_LENGTH * Math.PI / 2);

                play(sound, tick, TICKS_START + t, 0.6 + 0.4 * eased, 1 + climb * eased);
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

                play(sound, marks[i] == 1.0 ? lastChime : chime, TICKS_START + Math.Min(at, TICKS_LENGTH * 0.55) + i * 70, 0.9, 1);
            }

            play(sound, land, LANDING, 1, 1);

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

        /// <summary>Mix a sound in, starting at a time, played faster and higher by <paramref name="pitch"/>.</summary>
        private static void play(AudioBuffer into, float[] sound, double atMilliseconds, double volume, double pitch)
        {
            int start = (int)(atMilliseconds * sample_rate / 1000);
            int frames = sound.Length / 2;
            int count = (int)(frames / pitch) - 1;

            for (int i = 0; i < count && start + i < into.Samples; i++)
            {
                double position = i * pitch;
                int whole = (int)position;
                double part = position - whole;

                for (int channel = 0; channel < 2; channel++)
                {
                    double value = sound[2 * whole + channel] * (1 - part) + sound[2 * (whole + 1) + channel] * part;
                    into.Data[2 * (start + i) + channel] += (float)(value * volume);
                }
            }
        }

        /// <summary>One of the game's results sounds as stereo frames, or null when it is not as expected.</summary>
        private static float[] read(IResourceStore<byte[]> resources, string name)
        {
            byte[] file = resources.Get($"Samples/Results/{name}.wav");
            if (file == null || file.Length < 44) return null;

            int channels = 0, rate = 0, bits = 0;

            // A wave file is a run of named chunks; the format comes before the sound itself.
            for (int at = 12; at + 8 <= file.Length;)
            {
                string chunk = System.Text.Encoding.ASCII.GetString(file, at, 4);
                int size = BitConverter.ToInt32(file, at + 4);
                int body = at + 8;

                if (chunk == "fmt ")
                {
                    channels = BitConverter.ToInt16(file, body + 2);
                    rate = BitConverter.ToInt32(file, body + 4);
                    bits = BitConverter.ToInt16(file, body + 14);
                }
                else if (chunk == "data")
                {
                    if (rate != sample_rate || bits != 16 || channels < 1 || channels > 2) return null;

                    int frames = Math.Min(size, file.Length - body) / (2 * channels);
                    float[] sound = new float[frames * 2];

                    for (int i = 0; i < frames; i++)
                    {
                        sound[2 * i] = BitConverter.ToInt16(file, body + 2 * channels * i) / 32768f;
                        sound[2 * i + 1] = BitConverter.ToInt16(file, body + 2 * channels * i + 2 * (channels - 1)) / 32768f;
                    }

                    return sound;
                }

                at = body + size + (size & 1);
            }

            return null;
        }
    }
}
