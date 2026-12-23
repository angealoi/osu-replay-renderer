using osu.Framework.Audio.Sample;
using osu.Framework.Audio.Track;
using osu.Framework.Graphics.Audio;
using System;
using System.Collections.Generic;

namespace osu_replay_renderer_netcore.Audio
{
    /// <summary>
    /// Samples journal: take notes of every single sample play events.
    /// Simply write what <see cref="BufferOf"/> gives for the <see cref="ISample"/> using
    /// <see cref="BufferAt"/>, then you can combine everything by calling <see cref="MixSamples(AudioBuffer)"/>.
    /// The mechanic is similar to digital audio workspace applications
    /// </summary>
    public class AudioJournal
    {
        public readonly List<JournalElement> JournalElements = new();
        public readonly Dictionary<int, AudioBuffer> CachedSampleBuffers = new();
        public readonly Dictionary<int, AudioBuffer> CachedTrackBuffers = new();

        public double LongestDuration { get; private set; } = 0;

        private readonly Dictionary<(AudioBuffer, double), AudioBuffer> pitched = new();

        /// <summary>
        /// A sound at another pitch. Kept as well: a mod that changes the speed gives every
        /// sound the same one, and a copy for each time a sound is played fills the memory.
        /// </summary>
        public AudioBuffer Pitched(AudioBuffer buff, double pitch)
        {
            if (pitch == 1) return buff;

            if (!pitched.TryGetValue((buff, pitch), out AudioBuffer result))
                pitched[(buff, pitch)] = result = buff.CreateCopy().SoundTouchAll(p => p.Pitch = pitch);

            return result;
        }

        /// <summary>What a sample sounds like, or null when it is silent or cannot be read. Not to be changed: it is kept for the next time.</summary>
        public AudioBuffer BufferOf(ISample sample)
        {
            int recursionAllowed = 50;
            while (sample is DrawableSample sample2 && recursionAllowed > 0)
            {
                sample = sample2.GetUnderlaying();
                recursionAllowed--;
            }

            if (sample is SampleVirtual) return null;
            if (recursionAllowed <= 0) throw new Exception($"Recursion exceed while getting SampleBass instance");
            if (!sample.IsSampleBass()) throw new Exception($"The given sample doesn't have SampleBass instance");

            var bass = sample.AsSampleBass();
            // A skin silences a sound by giving an empty file for it.
            if (bass.SampleId == 0) return null;

            AudioBuffer buff;
            if (!CachedSampleBuffers.ContainsKey(bass.SampleId))
            {
                buff = bass.AsAudioBuffer();
                if (buff == null) { why("its data could not be read"); return null; }

                CachedSampleBuffers.Add(bass.SampleId, buff);
            }
            else buff = CachedSampleBuffers[bass.SampleId];
            return buff;
        }

        private readonly HashSet<string> said = new();
        private void why(string reason) { if (said.Add(reason)) Console.WriteLine("A sound was left out of the video: " + reason); }

        /// <param name="t">When it is heard, in seconds.</param>
        /// <param name="buff">The sound. It is not copied, so the same one can be placed any number of times.</param>
        /// <param name="left">How loud it is on the left, where 1 leaves it as it is.</param>
        /// <param name="right">How loud it is on the right.</param>
        public void BufferAt(double t, AudioBuffer buff, double left = 1, double right = 1)
        {
            JournalElements.Add(new JournalElement { Time = t, Buffer = buff, Left = left, Right = right });
            if (LongestDuration < t + buff.Duration) LongestDuration = t + buff.Duration;
        }

        public void MixSamples(AudioBuffer buffer)
        {
            SamplesMixer mixer = new(buffer);
            foreach (var element in JournalElements) mixer.Mix(element.Buffer, element.Time, element.Left, element.Right);
        }

        public void Reset()
        {
            JournalElements.Clear();
            LongestDuration = 0;
        }

        public struct JournalElement
        {
            public AudioBuffer Buffer;
            public double Time;
            public double Left, Right;
        }
    }
}
