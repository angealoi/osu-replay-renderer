using osu.Framework.Audio.Sample;
using osu.Framework.Audio.Track;
using osu.Framework.Graphics.Audio;
using System;
using System.Collections.Generic;

namespace osu_replay_renderer_netcore.Audio
{
    /// <summary>
    /// Samples journal: take notes of every single sample play events.
    /// Simply write the <see cref="ISample"/> using <see cref="SampleAt(double, ISample)"/>,
    /// then you can combine everything by calling <see cref="MixSamples(AudioBuffer)"/>.
    /// The mechanic is similar to digital audio workspace applications
    /// </summary>
    public class AudioJournal
    {
        public readonly List<JournalElement> JournalElements = new();
        public readonly Dictionary<int, AudioBuffer> CachedSampleBuffers = new();
        public readonly Dictionary<int, AudioBuffer> CachedTrackBuffers = new();

        public double LongestDuration { get; private set; } = 0;

        public void SampleAt(double t, ISample sample, Func<AudioBuffer, AudioBuffer> process = null)
        {
            AudioBuffer buff = BufferOf(sample);
            if (buff != null) BufferAt(t, buff, process);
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

        public void BufferAt(double t, AudioBuffer buff, Func<AudioBuffer, AudioBuffer> process = null)
        {
            if (process != null) buff = process(buff);
            JournalElements.Add(new JournalElement { Time = t, Buffer = buff });
            if (LongestDuration < t + buff.Duration) LongestDuration = t + buff.Duration;
        }

        public void MixSamples(AudioBuffer buffer)
        {
            SamplesMixer mixer = new(buffer);
            foreach (var element in JournalElements) mixer.Mix(element.Buffer, element.Time);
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
        }
    }
}
