using System;
using System.Collections.Generic;

namespace osu_replay_renderer_netcore.Audio
{
    /// <summary>
    /// A sound the game repeats until it stops it: a slider being followed, a spinner turning,
    /// a long note held. Its loudness and speed are noted as it plays, since the game changes
    /// them on the way, and it is put together once it is known when it ended.
    /// </summary>
    public class LoopingSound
    {
        private const int sample_rate = 44100;

        /// <summary>Seconds over which it dies away when stopped, so that the cut is not heard as a click.</summary>
        private const double fade = 0.005;

        private readonly AudioBuffer source;
        private readonly List<(double time, double left, double right, double frequency)> points = new();

        /// <summary>When it began, in seconds of the video.</summary>
        public double Start { get; }

        public LoopingSound(AudioBuffer source, double start)
        {
            this.source = source;
            Start = start;
        }

        /// <summary>Note how it sounds at a moment.</summary>
        public void Follow(double time, double left, double right, double frequency)
        {
            if (points.Count > 0 && time <= points[^1].time) points.RemoveAt(points.Count - 1);
            points.Add((time, left, right, frequency));
        }

        /// <summary>
        /// The sound between two moments of the video, where in its repetition it would be had
        /// it been playing since it began.
        /// </summary>
        /// <param name="from">The first moment, in seconds.</param>
        /// <param name="to">The last moment, in seconds.</param>
        /// <param name="stops">Whether it stops there, rather than going on elsewhere.</param>
        public AudioBuffer Render(double from, double to, bool stops)
        {
            var result = AudioBuffer.FromSeconds(new AudioFormat { Channels = 2, SampleRate = sample_rate, PCMSize = 2 }, to - from);
            if (points.Count == 0) return result;

            long before = (long)Math.Round((from - Start) * sample_rate);
            double step = (double)source.Format.SampleRate / sample_rate;
            double position = 0;
            int next = 0;

            for (long i = -before; i < result.Samples; i++)
            {
                double time = from + (double)i / sample_rate;
                while (next < points.Count && points[next].time <= time) next++;

                var a = points[Math.Max(next - 1, 0)];
                var b = points[Math.Min(next, points.Count - 1)];
                double part = b.time > a.time ? Math.Clamp((time - a.time) / (b.time - a.time), 0, 1) : 0;

                if (i >= 0)
                {
                    double left = a.left + (b.left - a.left) * part;
                    double right = a.right + (b.right - a.right) * part;
                    double ending = stops ? Math.Min(1, (double)(result.Samples - i) / (fade * sample_rate)) : 1;

                    int at = (int)position;
                    int after = at + 1 < source.Samples ? at + 1 : 0;
                    double mix = position - at;

                    for (int channel = 0; channel < 2; channel++)
                    {
                        int c = Math.Min(channel, source.Format.Channels - 1);
                        result[channel, (int)i] = (float)((source[c, at] * (1 - mix) + source[c, after] * mix) * (channel == 0 ? left : right) * ending);
                    }
                }

                position = (position + step * Math.Max(0, a.frequency + (b.frequency - a.frequency) * part)) % source.Samples;
            }

            return result;
        }
    }
}
