using osu.Framework.IO.Stores;
using System;

namespace osu_replay_renderer_netcore.Audio
{
    /// <summary>
    /// The sounds the game's own screens make, which come with the game, and putting new ones
    /// together from them.
    /// </summary>
    static class GameSound
    {
        public const int SAMPLE_RATE = 44100;

        /// <summary>Mix a sound in, starting at a time, played faster and higher by <paramref name="pitch"/>.</summary>
        public static void Mix(AudioBuffer into, float[] sound, double atMilliseconds, double volume, double pitch)
        {
            int start = (int)(atMilliseconds * SAMPLE_RATE / 1000);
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

        /// <summary>One of the game's own sounds, by its place among them, as stereo frames, or null when it is not as expected.</summary>
        public static float[] Read(IResourceStore<byte[]> resources, string name)
        {
            byte[] file = resources.Get($"Samples/{name}.wav");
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
                    if (rate != SAMPLE_RATE || bits != 16 || channels < 1 || channels > 2) return null;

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
