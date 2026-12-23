using osu_replay_renderer_netcore.Audio;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace osu_replay_renderer_netcore.CustomHosts
{
    /// <summary>
    /// Rendering a video in several parts at once.
    ///
    /// The game does its work on one core, and neither the graphics card nor the encoder is
    /// anywhere near busy with one game. So the video is cut into stretches, and each stretch
    /// is rendered by a program of its own, at the same time as the others.
    ///
    /// The program that was started renders the first stretch and starts the others. Each of
    /// those plays the replay from its beginning, as it must for the score, the combo and
    /// everything else that depends on what came before, but without drawing and in long
    /// steps until shortly before its stretch; from there it steps as finely as the video
    /// needs, so that whatever moves by the frame has settled, and at its stretch it draws.
    /// When all are done the first program joins the stretches without encoding them again,
    /// and adds the sounds each of them placed to its own before the audio is written.
    /// </summary>
    public partial class ReplayRecordGameHost
    {
        /// <summary>How many parts to render at once: 1 for no splitting, 0 to choose by the machine and the length.</summary>
        public int Parts { get; set; } = 1;

        /// <summary>Whether this program renders one stretch for another program.</summary>
        public bool IsPart { get; set; }

        /// <summary>The first frame of the video this program renders.</summary>
        public long SegmentStart { get; set; }

        /// <summary>The frame of the video this program stops before.</summary>
        public long SegmentEnd { get; set; } = long.MaxValue;

        /// <summary>Whether the replay came to its end in this program's stretch.</summary>
        private bool endedNaturally = true;

        private long captureStartFrame;
        private bool skipping;
        private bool segmentDone;
        private bool finishing;

        /// <summary>Whether this program has drawn all it was to draw.</summary>
        public bool Finishing => finishing;

        private bool songBegun;
        private readonly Stopwatch skipTimer = new Stopwatch();

        private int step => Math.Max(Encoder?.FramesBlending ?? 1, 1);

        /// <summary>Video frames drawn ahead of the stretch and thrown away, so that its first frame has all the drawn frames blended into it.</summary>
        private int discarded => SegmentStart > 0 && Encoder != null && step > 1 ? (int)Math.Ceiling((Encoder.BlendWindow - step) / (double)step) : 0;

        /// <summary>The drawn frame being worked on, counted from the one the capture began with.</summary>
        private long drawnIndex => recordClock.CurrentFrame - captureStartFrame;

        private long firstDrawn => (SegmentStart - discarded) * step;

        private long endDrawn => SegmentEnd == long.MaxValue ? long.MaxValue : SegmentEnd * step;

        /// <summary>Whether what happens now belongs to this program's stretch of the video.</summary>
        public bool InSegment => UsingEncoder && drawnIndex >= SegmentStart * step && drawnIndex < endDrawn;

        /// <summary>Where this program's audio begins in the video, in seconds.</summary>
        private double audioOrigin => (double)SegmentStart * step / FrameRate;

        /// <summary>Position in this program's audio, in seconds.</summary>
        public double AudioTimeSeconds => Math.Max(0, OutputTimeSeconds - audioOrigin);

        /// <summary>
        /// How many frames to step over without drawing: none once the stretch is reached.
        /// </summary>
        private long framesToSkip()
        {
            if (!UsingEncoder || SegmentStart == 0) return 0;

            long left = firstDrawn - 1 - drawnIndex;

            if (left <= 0)
            {
                if (skipTimer.IsRunning)
                {
                    skipTimer.Stop();
                    Console.WriteLine(FormattableString.Invariant($"Reached frame {SegmentStart} of the video in {skipTimer.Elapsed.TotalSeconds:0.0} s, {(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalSeconds:0.0} s after starting."));
                }

                return 0;
            }

            if (!skipTimer.IsRunning) skipTimer.Start();

            // Until the song has begun, things follow one another by the frame (the intro, the
            // way into the game), and long steps would make each of them late.
            if (!songBegun) return 1;

            // The last two seconds are stepped as finely as the video is.
            long fine = FrameRate * 2L;
            if (left <= fine) return 1;

            // A twentieth of a second at a time: the replay itself is played frame by frame
            // whatever the step, a few frames to each update, and falls behind with longer ones.
            return Math.Min(Math.Max(FrameRate / 20, 1), left - fine);
        }

        #region The program that starts the others

        private sealed class Part
        {
            public Process Process;
            public long Start;
            public string Path, Video, Audio, Word, Answers;
            public long End;
            public long Progress;
            public long Frames = -1;
            public bool Ended;

            /// <summary>When the song began, in seconds of the video, and how fast it is played.</summary>
            public (double at, double frequency, double tempo)? Song;
            public readonly List<string> Errors = new List<string>();
        }

        private readonly List<Part> parts = new List<Part>();

        /// <summary>
        /// Start the programs that will render the other stretches, so that they load the game
        /// while this one does. Where the stretches lie is told to them later, by
        /// <see cref="StartParts"/>, once the length of the video is known.
        /// </summary>
        public void PrepareParts()
        {
            if (IsPart || Encoder == null || !Encoder.BlendedBeforehand || parts.Count > 0) return;

            int count = Parts;

            // Each takes a core for the game and some of another for the encoder and the driver.
            if (count <= 0) count = Math.Clamp(Environment.ProcessorCount / 2 - 2, 1, RenderFiles.MOST_PARTS);

            string exe = Environment.ProcessPath;
            string final = Encoder.FinalOutputPath;

            for (int i = 1; i < count; i++)
            {
                string path = RenderFiles.Part(final, i);

                var info = new ProcessStartInfo(exe)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = System.Text.Encoding.UTF8,
                    StandardErrorEncoding = System.Text.Encoding.UTF8,
                    RedirectStandardInput = true,
                };

                foreach (string argument in Environment.GetCommandLineArgs().Skip(1)) info.ArgumentList.Add(argument);

                info.Environment[SEGMENT_VARIABLE] = string.Join("|", Environment.ProcessId, path);

                var part = new Part
                {
                    Path = path,
                    Video = RenderFiles.Video(path),
                    Audio = RenderFiles.PartAudio(path),
                    Word = RenderFiles.Segment(path),
                    Answers = RenderFiles.Answers(path),
                };

                remove(part.Word);
                remove(part.Answers);

                var process = new Process { StartInfo = info };

                process.OutputDataReceived += (_, e) => read(part, e.Data);
                process.ErrorDataReceived += (_, e) =>
                {
                    if (!string.IsNullOrWhiteSpace(e.Data)) lock (part.Errors) part.Errors.Add(e.Data);
                };

                process.Start();
                process.StandardInput.Close();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                part.Process = process;
                parts.Add(part);
            }
        }

        /// <summary>
        /// Cut the video into stretches and tell each of the other programs which is its own.
        /// </summary>
        /// <param name="seconds">How long the video is expected to be.</param>
        /// <param name="allowed">Whether this replay can be rendered in parts at all.</param>
        public void StartParts(double seconds, bool allowed)
        {
            if (IsPart || parts.Count == 0) return;

            // Playing up to a stretch takes time too; short stretches are not worth it.
            int count = allowed ? Math.Min(parts.Count + 1, (int)(seconds / 15)) : 1;

            while (parts.Count > Math.Max(count - 1, 0))
            {
                tell(parts[^1].Word, "none");
                dismissed.Add(parts[^1]);
                parts.RemoveAt(parts.Count - 1);
            }

            if (count < 2) return;

            // A later stretch is reached later, so it is made shorter by as much as it takes to
            // get there: about a twenty-fifth of the time the video before it lasts.
            double drawnASecond = step == 1 ? 220 : 600;
            double shorter = Math.Clamp(0.04 * drawnASecond / FrameRate, 0, 0.3);

            double[] share = Enumerable.Range(0, count).Select(i => Math.Pow(1 - shorter, i)).ToArray();
            long frames = (long)(seconds * Encoder.FPS);
            long at = 0;

            for (int i = 0; i < count; i++)
            {
                long end = i == count - 1 ? long.MaxValue : at + (long)(frames * share[i] / share.Sum());

                if (i == 0)
                    SegmentEnd = end;
                else
                {
                    parts[i - 1].Start = at;
                    parts[i - 1].End = end;
                    tell(parts[i - 1].Word, FormattableString.Invariant($"{at} {end}"));
                }

                at = end;
            }

            Console.WriteLine($"Rendering in {count} parts at once.");
        }

        /// <summary>Programs that were started and turned out not to be needed.</summary>
        private readonly List<Part> dismissed = new List<Part>();

        /// <summary>
        /// Leave word for a part in a file of its own. Its standard input will not do: the
        /// other programs it starts (FFmpeg) are given the same input and read from it too,
        /// taking characters off the front of what was meant for the part.
        /// </summary>
        private static void tell(string path, string words)
        {
            // A program that looks through new files can be holding this one for a moment. Were
            // it given up on, the part would wait for its word for good.
            for (int tries = 1; ; tries++)
            {
                try
                {
                    File.WriteAllText(RenderFiles.Unfinished(path), words);
                    File.Move(RenderFiles.Unfinished(path), path, true);
                    return;
                }
                catch (Exception e) when (tries < 40 && (e is IOException || e is UnauthorizedAccessException))
                {
                    Thread.Sleep(50);
                }
            }
        }

        /// <summary>
        /// Hand every part what the osu! website answered. Were each to ask for itself, one
        /// that got no answer would leave the leaderboard out of its stretch alone.
        /// </summary>
        /// <param name="answers">The answers, or null when the website was not to be asked.</param>
        public void ShareAnswers(Dictionary<string, string> answers)
        {
            if (IsPart || parts.Count == 0) return;

            string words = Newtonsoft.Json.JsonConvert.SerializeObject(answers);
            foreach (var part in parts) tell(part.Answers, words);
        }

        public const string SEGMENT_VARIABLE = "OSU_RR_SEGMENT";

        private static void read(Part part, string line)
        {
            if (line == null) return;

            string[] words = line.Split(' ');

            if (words[0] == "@progress" && words.Length > 1 && long.TryParse(words[1], out long progress))
                Interlocked.Exchange(ref part.Progress, progress);
            else if (words[0] == "@segment" && words.Length > 2 && long.TryParse(words[1], out long frames))
            {
                part.Ended = words[2] == "1";
                part.Frames = frames;
            }
            else if (words[0] == "@song" && words.Length > 3)
                part.Song = (number(words[1]), number(words[2]), number(words[3]));
            else if (words[0] == "@error")
                lock (part.Errors) part.Errors.Add(line.Substring(7));
            else if (words[0] == "Timing:" || words[0] == "Reached" || words[0] == "Video:")
                Console.WriteLine($"Part from frame {part.Start}: {line}");
        }

        private static double number(string word) => double.Parse(word, CultureInfo.InvariantCulture);

        private long progressOfParts => parts.Sum(p => Interlocked.Read(ref p.Progress));

        private void stopParts()
        {
            foreach (var part in parts.Concat(dismissed).ToArray())
            {
                try
                {
                    if (!part.Process.HasExited) part.Process.Kill(true);
                    part.Process.WaitForExit(5000);
                }
                catch (Exception)
                {
                }

                foreach (string file in RenderFiles.OfPart(part.Path)) remove(file);
            }

            parts.Clear();
            dismissed.Clear();
        }

        private static void remove(string path)
        {
            try
            {
                if (path != null) File.Delete(path);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        /// <summary>
        /// Wait for the other programs and put their stretches after this one's.
        /// </summary>
        /// <returns>The video files in order, or null if a stretch is missing.</returns>
        private List<Part> gatherParts()
        {
            var used = new List<Part>();

            // The replay ended in this program's own stretch: the others have nothing to add.
            if (endedNaturally) return used;

            Console.WriteLine("@stage Rendering");

            foreach (var part in parts)
            {
                while (!part.Process.WaitForExit(250))
                    Console.WriteLine($"@progress {CapturedFrames + progressOfParts} {ExpectedFrames}");

                // Lets what the program wrote last be read.
                part.Process.WaitForExit();

                if (part.Process.ExitCode != 0 || part.Frames < 0)
                {
                    string why;
                    lock (part.Errors)
                    {
                        string[] said = part.Errors.Where(l => (!l.StartsWith(" ") || l.StartsWith("   at ")) && !l.StartsWith("ffmpeg version") && !l.StartsWith("frame=")).ToArray();
                        why = said.Length > 0 ? said[^1].Trim() : $"exit code {part.Process.ExitCode}";
                        Console.WriteLine($"Part from frame {part.Start}: exit code {part.Process.ExitCode}, {part.Frames} frames reported.");
                        foreach (string line in said.TakeLast(15)) Console.WriteLine("Part: " + line);
                    }

                    Console.WriteLine($"@error One of the parts rendered at once failed ({why}). Rendering in one part avoids this.");
                    return null;
                }

                // A stretch of the wrong length would put the rest of the video out of place.
                if (!part.Ended && part.Frames != part.End - part.Start)
                {
                    Console.WriteLine($"@error A part rendered {part.Frames} frames where {part.End - part.Start} were asked for. Rendering in one part avoids this.");
                    return null;
                }

                if (part.Frames > 0) used.Add(part);
                if (part.Ended) break;
            }

            return used;
        }

        /// <summary>Add to the audio what the other programs placed in theirs.</summary>
        private static void addAudio(AudioBuffer to, Part part, double fps)
        {
            if (!File.Exists(part.Audio)) return;

            byte[] bytes = File.ReadAllBytes(part.Audio);
            ReadOnlySpan<float> from = MemoryMarshal.Cast<byte, float>(bytes);

            int channels = to.Format.Channels;
            long offset = (long)Math.Round(part.Start / fps * to.Format.SampleRate) * channels;

            for (int i = 0; i < from.Length && offset + i < to.Data.Length; i++)
                to.Data[offset + i] += from[i];
        }

        private static long audioLength(Part part) => File.Exists(part.Audio) ? new FileInfo(part.Audio).Length / sizeof(float) : 0;

        #endregion

        #region A program that renders one stretch

        /// <summary>
        /// Read what the starting program asked of this one, if this is such a program.
        /// </summary>
        /// <returns>The video file to write, or null if this program was not started by another.</returns>
        public static string ReadSegment(out int parent)
        {
            parent = 0;

            string[] words = Environment.GetEnvironmentVariable(SEGMENT_VARIABLE)?.Split('|', 2);

            if (words == null || words.Length < 2) return null;

            parent = int.Parse(words[0], CultureInfo.InvariantCulture);

            // Nothing this program starts is to take itself for a part as well.
            Environment.SetEnvironmentVariable(SEGMENT_VARIABLE, null);

            return words[1];
        }

        /// <summary>
        /// Wait to be told which stretch of the video is this program's. The program that
        /// started this one knows it at the same point in its own loading.
        /// </summary>
        private void awaitSegment()
        {
            string[] words = hear(RenderFiles.Segment(Encoder.FinalOutputPath)).Trim().Split(' ');

            if (words.Length == 2 && long.TryParse(words[0], out long start) && long.TryParse(words[1], out long end) && start > 0 && end > start)
            {
                SegmentStart = start;
                SegmentEnd = end;
                Console.WriteLine($"Rendering frames {start} to {end}.");
                return;
            }

            // Not needed after all: the video is short, or cannot be rendered in parts.
            AbortRecording();
            Environment.Exit(0);
        }

        /// <summary>
        /// Wait for what the program that started this one learned from the osu! website. By
        /// then it has also fetched the background, if that was missing.
        /// </summary>
        public Dictionary<string, string> AwaitAnswers()
            => Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, string>>(hear(RenderFiles.Answers(Encoder.FinalOutputPath)));

        /// <summary>Wait for word from the program that started this one.</summary>
        private static string hear(string path)
        {
            // The program that started this one is watched; this one ends with it.
            while (true)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        string words = File.ReadAllText(path);
                        remove(path);
                        return words;
                    }
                }
                catch (IOException)
                {
                    // Held by something else for a moment.
                }

                Thread.Sleep(10);
            }
        }

        /// <summary>End this program when the one that started it is gone.</summary>
        public static void FollowParent(int id)
        {
            new Thread(() =>
            {
                try
                {
                    Process.GetProcessById(id).WaitForExit();
                }
                catch (Exception)
                {
                }

                Environment.Exit(3);
            })
            {
                IsBackground = true,
                Name = "Parent watcher",
            }.Start();
        }

        private void finishPart()
        {
            long frames = Math.Max(0, CapturedFrames / step - discarded);

            if (frames > 0)
            {
                AudioBuffer audio = mixAudio(0);

                audioBegun = true;

                using (var stream = new FileStream(AudioOutput, FileMode.Create))
                    stream.Write(MemoryMarshal.AsBytes(audio.Data.AsSpan()));
            }
            else
                remove(Encoder.OutputPath);

            Finished = true;
            Console.WriteLine($"@segment {frames} {(endedNaturally ? 1 : 0)}");
        }

        #endregion
    }
}
