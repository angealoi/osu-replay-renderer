using osu.Framework.IO.Stores;
using System.Collections.Generic;

namespace osu_replay_renderer_netcore.Audio
{
    /// <summary>
    /// The sound that goes with the intro card: a tap as the card comes in, one for each of its
    /// bars, each higher than the last, and one more as the bottom line is there. Much quieter
    /// than <see cref="ResultsSound"/>, since the song has yet to begin.
    /// </summary>
    public static class IntroSound
    {
        /// <summary>How much higher each bar's tap is than the one before.</summary>
        private const double climb = 0.12;

        /// <summary>The sound, or null when the game's sounds cannot be read.</summary>
        /// <param name="bars">When each bar's tap is heard, in milliseconds after the card begins to come in.</param>
        /// <param name="last">When the last tap is heard.</param>
        public static AudioBuffer Create(IResourceStore<byte[]> resources, IReadOnlyList<double> bars, double last, double volume)
        {
            float[] card = GameSound.Read(resources, "UI/overlay-pop-in");
            float[] tick = GameSound.Read(resources, "UI/notch-tick");
            float[] end = GameSound.Read(resources, "Results/statistics-panel-pop-in");

            if (card == null || tick == null || end == null) return null;

            const double rings_for = 0.5;
            var sound = new AudioBuffer(new AudioFormat { Channels = 2, SampleRate = GameSound.SAMPLE_RATE, PCMSize = 2 },
                (int)((last / 1000 + rings_for) * GameSound.SAMPLE_RATE));

            GameSound.Mix(sound, card, 0, 0.4 * volume, 1);

            for (int i = 0; i < bars.Count; i++)
                GameSound.Mix(sound, tick, bars[i], 0.4 * volume, 1 + climb * i);

            GameSound.Mix(sound, end, last, 0.7 * volume, 1);
            return sound;
        }
    }
}
