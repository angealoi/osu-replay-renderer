using osu.Framework;
using osu.Framework.Configuration;
using osu.Framework.Input.Handlers;
using osu.Framework.Logging;
using osu.Framework.Platform;
using osu.Framework.Timing;
using osu_replay_renderer_netcore.Audio;
using osu_replay_renderer_netcore.CustomHosts.Record;
using osu.Framework.Audio.Sample;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace osu_replay_renderer_netcore.CustomHosts
{
    /// <summary>
    /// Game host that records the game to a video.
    ///
    /// One loop iteration is exactly one video frame:
    ///   1. <see cref="UpdateFrame"/> advances the clock by 1/fps and updates the scene.
    ///   2. The frame is drawn.
    ///   3. <see cref="Swap"/> reads the finished back buffer and hands it to FFmpeg.
    /// The clock is not allowed to advance again until step 3 has happened, so no frame
    /// can be skipped or captured twice, however slow rendering or encoding is.
    ///
    /// The window the game draws into is kept hidden, and nothing is sent to the speakers.
    /// </summary>
    public partial class ReplayRecordGameHost : DesktopGameHost
    {
        // The framework keeps the game's storage in a folder named after the host, under one
        // of these; the host is named so that this comes out as the program's data folder.
        public override IEnumerable<string> UserStoragePaths => new[] { DataFolder.Parent };

        public override bool OpenFileExternally(string filename)
        {
            Logger.Log($"Application has requested file \"{filename}\" to be opened.");
            return true;
        }

        public override bool PresentFileExternally(string filename)
        {
            Logger.Log($"Application has requested file \"{filename}\" to be shown.");
            return true;
        }

        public override void OpenUrlExternally(string url) => Logger.Log($"Application has requested URL \"{url}\" to be opened.");

        private readonly RecordClock recordClock;
        protected override IFrameBasedClock SceneGraphClock => recordClock;
        protected override IWindow CreateWindow(GraphicsSurfaceType preferredSurface) => CrossPlatform.GetWindow(preferredSurface, Options.FriendlyGameName);
        protected override IEnumerable<InputHandler> CreateAvailableInputHandlers() => EditMode ? base.CreateAvailableInputHandlers() : new InputHandler[] { };

        /// <summary>
        /// Show the game in a window at its real speed and take the mouse, writing no video:
        /// used to move the HUD pieces about. Set before the host runs.
        /// </summary>
        public bool EditMode { get; set; }

        /// <summary>Stop time where it is. The scene is still drawn and still takes input.</summary>
        public bool Frozen { get; set; }

        private readonly Stopwatch realTime = new Stopwatch();

        public System.Drawing.Size Resolution { get; set; } = new System.Drawing.Size { Width = 1280, Height = 600 };
        public ExternalFFmpegEncoder Encoder { get; set; }

        /// <summary>Whether drawn frames are currently being sent to the encoder.</summary>
        public bool UsingEncoder { get; private set; }

        private double captureStartTime;

        /// <summary>Frames simulated per second of output, including blended sub-frames.</summary>
        public int FrameRate { get; }

        /// <summary>Position in the output video, in seconds.</summary>
        public double OutputTimeSeconds => (recordClock.CurrentTime - captureStartTime) / 1000.0;

        /// <summary>Which frame of the output video is being drawn. With motion blur several drawn ones in a row go into it.</summary>
        public long OutputFrame => (recordClock.CurrentFrame - captureStartFrame) / step;

        /// <summary>
        /// Begin sending frames to the encoder. Everything drawn before this call
        /// (loading screens) is left out, and output time starts counting from here.
        /// </summary>
        public void StartCapture()
        {
            if (UsingEncoder || EditMode) return;

            captureStartTime = recordClock.CurrentTime;
            captureStartFrame = recordClock.CurrentFrame;
            if (IsPart) awaitSegment();
            UsingEncoder = true;
            Console.WriteLine("@stage Rendering");
        }

        public ReplayRecordGameHost(string gameName = null, int frameRate = 60) : base(gameName, new HostOptions { FriendlyGameName = "osu! replay renderer" })
        {
            FrameRate = frameRate;
            recordClock = new RecordClock(frameRate);
        }

        #region Audio

        public AudioJournal AudioJournal { get; set; } = new();
        public AudioBuffer AudioTrack { get; set; } = null;
        public string AudioOutput { get; set; } = null;

        /// <summary>Loudness of the song in the output, where 1 leaves it as it is.</summary>
        public double MusicVolume { get; set; } = 1;

        /// <summary>Loudness of hit sounds in the output, where 1 leaves them as they are.</summary>
        public double HitSoundVolume { get; set; } = 1;

        /// <summary>Loudness of the sounds that go with the intro and results cards, where 1 leaves them as they are.</summary>
        public double CardVolume { get; set; } = 1;

        /// <summary>
        /// Note that the game started playing a sound, so it ends up in the output audio.
        /// </summary>
        public void SamplePlayed(ISample sample)
        {
            if (!InSegment || sample == null) return;

            AudioBuffer buffer = AudioJournal.BufferOf(sample);
            if (buffer == null) return;

            double pitch = sample.AggregateFrequency.Value == 1 ? 1 : sample.Frequency.Value * sample.AggregateFrequency.Value;
            double volume = sample.Volume.Value * sample.AggregateVolume.Value * HitSoundVolume;
            var (left, right) = sidesOf(sample);

            AudioJournal.BufferAt(AudioTimeSeconds, AudioJournal.Pitched(buffer, pitch), volume * left, volume * right);
        }

        /// <summary>
        /// How loud a sound is on either side: the game puts what is hit at one side of the
        /// field a little to that side. As the audio library does it, the other side is turned down.
        /// </summary>
        private static (double left, double right) sidesOf(ISample sample)
        {
            double balance = Math.Clamp(sample.AggregateBalance.Value, -1, 1);
            return (Math.Min(1, 1 - balance), Math.Min(1, 1 + balance));
        }

        /// <summary>Sounds being repeated at the moment.</summary>
        private readonly List<LoopingSound> loops = new List<LoopingSound>();

        /// <summary>
        /// Note that the game started a sound it repeats until told otherwise. One that begins
        /// ahead of this program's stretch is noted too, since it may last into it.
        /// </summary>
        /// <returns>The sound, to be given to the methods below, or null when there is nothing to hear.</returns>
        public LoopingSound LoopStarted(ISample sample)
        {
            if (!UsingEncoder || sample == null) return null;

            AudioBuffer buffer = AudioJournal.BufferOf(sample);
            if (buffer == null || buffer.Samples == 0) return null;

            var loop = new LoopingSound(buffer, OutputTimeSeconds);
            loops.Add(loop);
            LoopContinues(loop, sample);
            return loop;
        }

        /// <summary>Note how a repeated sound sounds at the moment.</summary>
        public void LoopContinues(LoopingSound loop, ISample sample)
        {
            double volume = sample.AggregateVolume.Value * HitSoundVolume;
            var (left, right) = sidesOf(sample);

            loop.Follow(OutputTimeSeconds, volume * left, volume * right, sample.AggregateFrequency.Value);
        }

        /// <summary>Note that a repeated sound was stopped, and put it into the output audio.</summary>
        public void LoopEnded(LoopingSound loop)
        {
            if (loops.Remove(loop)) placeLoop(loop, true);
        }

        private void placeLoop(LoopingSound loop, bool stopped)
        {
            double now = OutputTimeSeconds;
            double limit = endDrawn == long.MaxValue ? double.MaxValue : (double)endDrawn / FrameRate;
            double from = Math.Max(loop.Start, audioOrigin);
            double to = Math.Min(now, limit);

            // What lies outside this program's stretch is placed by the others.
            if (to > from) AudioJournal.BufferAt(from - audioOrigin, loop.Render(from, to, stopped && now <= limit));
        }

        /// <summary>
        /// Put the beatmap's music into the output audio.
        /// </summary>
        /// <param name="outputSeconds">Output time at which gameplay time is zero.</param>
        /// <param name="frequency">Speed change that also shifts pitch (Nightcore, Daycore).</param>
        /// <param name="tempo">Speed change that keeps pitch (Double Time, Half Time).</param>
        public void PlaceTrack(double outputSeconds, double frequency, double tempo)
        {
            songBegun = true;

            // The music is one piece over the whole video; the first program places it. That one
            // can be done before the song begins, when much comes before it, and is told when it did.
            if (IsPart) Console.WriteLine(FormattableString.Invariant($"@song {outputSeconds:R} {frequency:R} {tempo:R}"));

            if (AudioTrack == null || IsPart) return;

            Console.WriteLine($"Audio Rendering: music starts at {outputSeconds:F3}s (frequency x{frequency:F3}, tempo x{tempo:F3})");

            AudioBuffer track = AudioTrack;
            // Note: only a rate that stays constant for the whole song is handled here.
            if (frequency != 1 || tempo != 1) track = track.Stretched(frequency, tempo);

            if (MusicVolume != 1)
            {
                if (track == AudioTrack) track = track.CreateCopy();
                track.Process(x => x * MusicVolume);
            }

            AudioJournal.BufferAt(Math.Max(0, outputSeconds), track);
        }

        /// <summary>Place a sound of this program's own making at the present moment.</summary>
        public void PlaceSound(AudioBuffer sound)
        {
            if (InSegment) AudioJournal.BufferAt(AudioTimeSeconds, sound);
        }

        /// <summary>Everything placed so far in one piece, not yet kept within what a file can hold.</summary>
        private AudioBuffer mixAudio(double atLeastSeconds)
        {
            // Those still going where this program's stretch ends go on in the next one.
            foreach (var loop in loops) placeLoop(loop, false);
            loops.Clear();

            AudioBuffer buff = AudioBuffer.FromSeconds(new AudioFormat
            {
                Channels = 2,
                SampleRate = 44100,
                PCMSize = 2
            }, Math.Max(atLeastSeconds, Math.Max(AudioJournal.LongestDuration, AudioTimeSeconds)));
            AudioJournal.MixSamples(buff);
            return buff;
        }

        public AudioBuffer FinishAudio(double atLeastSeconds = 0)
        {
            AudioBuffer buff = mixAudio(atLeastSeconds);
            buff.Process(x => Math.Tanh(x));
            return buff;
        }

        #endregion

        protected override void SetupConfig(IDictionary<FrameworkSetting, object> defaultOverrides)
        {
            base.SetupConfig(defaultOverrides);

            // Update and draw must alternate strictly, one of each per video frame.
            Config.SetValue(FrameworkSetting.ExecutionMode, ExecutionMode.SingleThread);
            // Never wait for the monitor.
            Config.SetValue(FrameworkSetting.FrameSync, EditMode ? FrameSync.VSync : FrameSync.Unlimited);
            // The capture code reads the OpenGL back buffer.
            Config.SetValue(FrameworkSetting.Renderer, RendererType.OpenGL);

            Config.SetValue(FrameworkSetting.WindowMode, WindowMode.Windowed);
            Config.SetValue(FrameworkSetting.WindowedSize, Resolution);
        }

        protected override void SetupForRun()
        {
            base.SetupForRun();

            // The parts of a video are programs that use the same folder.
            CacheStorage = new SharedCacheStorage(CacheStorage.GetFullPath(string.Empty), this);

            // In a released build the game shrugs off an error and carries on, which is right
            // for someone playing. Here it would leave a hidden program that never ends.
            if (!EditMode)
            {
                ExceptionThrown += e =>
                {
                    // The video is made: what goes wrong on the way out does it no harm.
                    if (Finished) return true;

                    Fail(e.Message, e);
                    return false;
                };
            }

            if (!EditMode) MaximumDrawHz = MaximumUpdateHz = MaximumInactiveHz = 0;
            silenceSpeakers();
        }

        private volatile bool frameAwaitingCapture;
        private int heldUpdates;

        protected override void UpdateFrame()
        {
            if (EditMode)
            {
                // One step of the clock for each frame's worth of real time that has passed.
                if (!realTime.IsRunning) realTime.Start();

                if (!Frozen && realTime.Elapsed.TotalMilliseconds >= recordClock.FrameTime)
                {
                    // Never try to catch up: a slow frame just makes the replay run slow.
                    realTime.Restart();
                    recordClock.Advance();
                }
                else
                    recordClock.Hold();

                base.UpdateFrame();
                return;
            }

            if (segmentDone && !finishing)
            {
                // This program's stretch of the video is complete; the replay goes on in others.
                finishing = true;
                endedNaturally = false;
                FinishRecording();
                Exit();
                return;
            }

            if (!frameAwaitingCapture)
            {
                long skip = framesToSkip();

                skipping = skip > 0;

                if (skipping)
                {
                    // On the way to this program's stretch: nothing is drawn.
                    recordClock.Advance(skip);
                    keepWindowHidden();
                }
                else
                {
                    recordClock.Advance();
                    frameAwaitingCapture = true;
                }

                heldUpdates = 0;
            }
            else
            {
                recordClock.Hold();
                if (UsingEncoder) extraUpdates++;

                if (++heldUpdates % 2000 == 0)
                    Console.Error.WriteLine($"Recording is stalled: frame #{recordClock.CurrentFrame} has not been drawn yet.");
            }

            long before = Stopwatch.GetTimestamp();
            base.UpdateFrame();
            if (UsingEncoder) updateTicks += Stopwatch.GetTimestamp() - before;
        }

        protected override void DrawFrame()
        {
            if (skipping) return;

            long before = Stopwatch.GetTimestamp();
            base.DrawFrame();
            if (UsingEncoder) drawTicks += Stopwatch.GetTimestamp() - before;
        }

        protected override void Swap()
        {
            if (EditMode)
            {
                base.Swap();
                return;
            }

            keepWindowHidden();

            // The back buffer holds the finished frame only until it is presented.
            captureFrame();
            long before = Stopwatch.GetTimestamp();
            base.Swap();
            if (UsingEncoder) swapTicks += Stopwatch.GetTimestamp() - before;
            frameAwaitingCapture = false;
        }

        private bool windowHidingApplied;

        /// <summary>
        /// The framework creates its window hidden and reveals it once the first frame has
        /// been presented. Marking that first frame as already handled leaves the window
        /// hidden for good; drawing and capture carry on regardless.
        /// </summary>
        private void keepWindowHidden()
        {
            if (windowHidingApplied) return;

            windowHidingApplied = true;

            for (Type type = Window.GetType(); type != null; type = type.BaseType)
            {
                FieldInfo firstDraw = type.GetField("firstDraw", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                if (firstDraw == null) continue;

                firstDraw.SetValue(Window, false);
                return;
            }

            Console.Error.WriteLine("Could not keep the game window hidden; osu!framework internals have changed.");
        }

        /// <summary>
        /// Sounds still have to be "played" for the game to behave normally, and the
        /// recording's audio is built separately from the list of what was played. Turning
        /// the audio library's output level to zero silences the speakers without touching
        /// the volumes the game reports, which the recording relies on.
        /// </summary>
        private static void silenceSpeakers()
        {
            ManagedBass.Bass.GlobalStreamVolume = 0;
            ManagedBass.Bass.GlobalSampleVolume = 0;
            ManagedBass.Bass.GlobalMusicVolume = 0;
        }

        private Func<Image<Rgba32>> takeScreenshot;

        private GpuFrameBlender blender;
        private bool blenderFailed;

        /// <summary>
        /// Blend the frame just drawn into the video's frames on the graphics card.
        /// </summary>
        /// <returns>False when that cannot be done here, and the older way has to be used.</returns>
        private bool captureOnGraphicsCard()
        {
            if (blenderFailed) return false;

            try
            {
                if (blender == null)
                {
                    System.Drawing.Size size = Window.ClientSize;

                    if (size.Width != Encoder.Resolution.Width || size.Height != Encoder.Resolution.Height)
                    {
                        if (!warnedAboutSize)
                        {
                            warnedAboutSize = true;
                            Console.Error.WriteLine($"Frame size is {size.Width}x{size.Height} but the output is {Encoder.Resolution.Width}x{Encoder.Resolution.Height}; frames are dropped until they match.");
                        }

                        return true;
                    }

                    blender = new GpuFrameBlender(size.Width, size.Height, Math.Max(Encoder.FramesBlending, 1), Encoder.FramesBlending > 1 ? Encoder.BlendWindow : 1, Encoder.WriteRaw, discarded, Encoder.Planar);
                }

                blender.Add();
                return true;
            }
            catch (Exception e) when (blender == null || CapturedFrames == 0)
            {
                blenderFailed = true;
                Console.Error.WriteLine("Frames cannot be blended on the graphics card, so they are taken one at a time, without motion blur: " + e.Message);
                return false;
            }
        }

        // Where the time of a recording goes: taking frames off the graphics card, handing them on, and the rest.
        private long firstCapture, readTicks, writeTicks, updateTicks, drawTicks, swapTicks, extraUpdates;

        private void reportTiming()
        {
            if (CapturedFrames == 0) return;

            double ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency / CapturedFrames;
            double all = ms(Stopwatch.GetTimestamp() - firstCapture);

            Console.WriteLine(FormattableString.Invariant($"Timing: {CapturedFrames} frames drawn at {1000 / all:0} a second; per frame {all:0.00} ms, of which taking it off the graphics card {ms(readTicks):0.00}, handing it to FFmpeg {ms(writeTicks):0.00}, the game itself {all - ms(readTicks) - ms(writeTicks):0.00} (update {ms(updateTicks):0.00}, draw with capture {ms(drawTicks):0.00}, presenting {ms(swapTicks):0.00}; {(double)extraUpdates / CapturedFrames:0.00} updates repeated per frame)."));
        }
        private bool warnedAboutSize;

        public long CapturedFrames { get; private set; }

        /// <summary>Rough number of frames the finished video will have, for progress display.</summary>
        public long ExpectedFrames { get; set; }

        private readonly Stopwatch progressTimer = Stopwatch.StartNew();

        /// <summary>
        /// Lines starting with '@' are meant for a program driving this one (the GUI).
        /// </summary>
        private void reportProgress()
        {
            if (progressTimer.ElapsedMilliseconds < 200) return;

            progressTimer.Restart();
            Console.WriteLine($"@progress {CapturedFrames + progressOfParts} {ExpectedFrames}");
        }

        private void captureFrame()
        {
            if (!UsingEncoder || Encoder == null || drawnIndex < firstDrawn || drawnIndex >= endDrawn) return;

            if (drawnIndex == endDrawn - 1) segmentDone = true;

            if (takeScreenshot == null)
            {
                // Renderer.TakeScreenshot() is not public; the public wrapper on GameHost
                // defers to a later frame, which is exactly what must be avoided here.
                MethodInfo method = Renderer.GetType().GetMethod("TakeScreenshot", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                                    ?? throw new InvalidOperationException($"{Renderer.GetType().Name}.TakeScreenshot not found; osu!framework internals have changed.");
                takeScreenshot = method.CreateDelegate<Func<Image<Rgba32>>>(Renderer);
            }

            long before = Stopwatch.GetTimestamp();
            if (firstCapture == 0) firstCapture = before;

            if (Encoder.BlendedBeforehand && captureOnGraphicsCard())
            {
                readTicks += Stopwatch.GetTimestamp() - before;
                CapturedFrames++;
                reportProgress();
                return;
            }

            // The older way, one frame at a time. Where FFmpeg was started expecting finished
            // frames, only every so-many-th drawn frame is one, and there is no motion blur.
            if (Encoder.BlendedBeforehand)
            {
                long drawn = CapturedFrames++;

                // Those drawn ahead of this program's stretch are thrown away here as well.
                if (drawn % step != 0 || drawn / step < discarded) return;
            }

            using Image<Rgba32> frame = takeScreenshot();

            long read = Stopwatch.GetTimestamp();
            readTicks += read - before;

            if (frame.Width != Encoder.Resolution.Width || frame.Height != Encoder.Resolution.Height)
            {
                if (!warnedAboutSize)
                {
                    warnedAboutSize = true;
                    Console.Error.WriteLine($"Frame size is {frame.Width}x{frame.Height} but the output is {Encoder.Resolution.Width}x{Encoder.Resolution.Height}; frames are dropped until they match.");
                }

                return;
            }

            Encoder.WriteFrame(frame);
            writeTicks += Stopwatch.GetTimestamp() - read;
            if (!Encoder.BlendedBeforehand) CapturedFrames++;
            reportProgress();
        }

        /// <summary>Whether the final file was written.</summary>
        public bool Finished { get; private set; }

        /// <summary>
        /// Stop a recording that will not be completed and remove what it left behind.
        /// Does nothing once <see cref="FinishRecording"/> has run.
        /// </summary>
        public void AbortRecording()
        {
            UsingEncoder = false;
            stopParts();
            if (Encoder == null) return;

            string video = Encoder.OutputPath;
            string list = RenderFiles.List(Encoder.FinalOutputPath);
            string joined = RenderFiles.Joined(Encoder.FinalOutputPath);

            try
            {
                Encoder.Finish();
            }
            catch (Exception e) when (e is IOException || e is InvalidOperationException)
            {
                // FFmpeg is gone already, which may be what ended the recording.
            }

            Encoder = null;

            remove(video);
            remove(list);
            if (audioBegun) remove(AudioOutput);
            remove(joined);
        }

        /// <summary>Whether the file at <see cref="AudioOutput"/> is this program's doing.</summary>
        private bool audioBegun;

        private int failed;

        /// <summary>
        /// Give up on the recording: say why, remove what there is of it and end the program.
        /// Does not return.
        /// </summary>
        public void Fail(string why, Exception exception = null)
        {
            // Another thread is already seeing to it, and the program ends with that.
            if (Interlocked.Exchange(ref failed, 1) != 0) Thread.Sleep(Timeout.Infinite);

            // Clearing up waits for other programs; it is not to become a wait without end itself.
            new Thread(() =>
            {
                Thread.Sleep(20000);
                Environment.Exit(5);
            }) { IsBackground = true }.Start();

            if (exception != null) Console.Error.WriteLine(exception);

            try
            {
                AbortRecording();
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("Clearing up failed: " + e.Message);
            }

            // Last, so that it is not lost among what FFmpeg says as it closes.
            Console.WriteLine("@error " + why.ReplaceLineEndings(" "));
            Environment.Exit(5);
        }

        /// <summary>
        /// Close the video stream, write the audio, and combine both into the final file.
        /// </summary>
        public void FinishRecording()
        {
            finishing = true;

            try
            {
                finishRecording();
            }
            catch (Exception e)
            {
                // Whatever went wrong, nothing more is to be drawn into a video that is closed.
                UsingEncoder = false;
                Fail("The video could not be finished: " + e.Message, e);
            }
        }

        /// <summary>
        /// Give the finished video its name. A program that looks through new files can be
        /// holding it for a moment, which is no reason to lose a whole render.
        /// </summary>
        /// <returns>The name it got: another one when a file of that name is there and will not give way.</returns>
        private static string giveName(string joined, string final)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    File.Move(joined, final, true);
                    return final;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    if (attempt < 100)
                    {
                        Thread.Sleep(100);
                        continue;
                    }

                    if (!File.Exists(final)) throw;

                    string other = freeName(final);
                    File.Move(joined, other);
                    Console.Error.WriteLine($"{final} could not be replaced ({e.Message}), so the video has another name.");
                    return other;
                }
            }
        }

        /// <summary>A name like the given one that no file has.</summary>
        private static string freeName(string path)
        {
            string other = path;

            for (int i = 2; File.Exists(other); i++)
                other = Path.Combine(Path.GetDirectoryName(path) ?? "", $"{Path.GetFileNameWithoutExtension(path)} ({i}){Path.GetExtension(path)}");

            return other;
        }

        /// <summary>
        /// Open the file the sound is written to. One of that name from before may be playing
        /// somewhere, which is no reason to lose the video either.
        /// </summary>
        private FileStream createAudioFile()
        {
            FileStream stream;

            try
            {
                stream = new FileStream(AudioOutput, FileMode.Create);
            }
            catch (Exception e) when (File.Exists(AudioOutput) && (e is IOException || e is UnauthorizedAccessException))
            {
                AudioOutput = freeName(AudioOutput);
                stream = new FileStream(AudioOutput, FileMode.CreateNew);
            }

            audioBegun = true;
            return stream;
        }

        private void finishRecording()
        {
            reportTiming();
            double audioSeconds = AudioTimeSeconds;
            if (Encoder == null) return;

            Console.WriteLine("@stage Finishing video");

            // The last frame is still on the graphics card.
            if (blender != null)
            {
                Renderer.GetType().GetMethod("MakeCurrent", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.Invoke(Renderer, null);
                blender.Finish();
            }

            Encoder.Finish();

            // Out of room at the very end, for one: every frame was taken, and yet the file is not whole.
            if (Encoder.ExitCode is not (null or 0))
                throw new IOException($"FFmpeg could not write the video to its end (exit code {Encoder.ExitCode}).");

            Console.WriteLine($"Video: {CapturedFrames} frames written.");
            Console.WriteLine($"Audio: {AudioJournal.JournalElements.Count} sounds placed.");

            if (IsPart)
            {
                finishPart();
                UsingEncoder = false;
                Encoder = null;
                return;
            }

            List<Part> others = gatherParts();

            if (others == null)
            {
                string kept = Encoder.OutputPath;
                UsingEncoder = false;
                Encoder = null;
                stopParts();
                try { File.Delete(kept); } catch (IOException) { }
                return;
            }

            Console.WriteLine("@stage Mixing audio");

            if (!songBegun && parts.Select(p => p.Song).FirstOrDefault(s => s != null) is { } song)
                PlaceTrack(song.at, song.frequency, song.tempo);

            double fps = Encoder.FPS;
            int rate = 44100 * 2;
            double longest = others.Count == 0 ? 0 : others.Max(p => p.Start / fps + (double)audioLength(p) / rate);

            AudioBuffer audio = mixAudio(longest);
            UsingEncoder = false;

            foreach (var part in others) addAudio(audio, part, fps);

            audio.Process(x => Math.Tanh(x));

            using (FileStream stream = createAudioFile())
                audio.WriteWave(stream);

            string video = Encoder.OutputPath;
            string final = Encoder.FinalOutputPath;
            string list = null;

            if (others.Count > 0)
            {
                // The stretches one after another, as they are, without encoding them again.
                list = RenderFiles.List(final);
                File.WriteAllLines(list, new[] { video }.Concat(others.Select(p => p.Video)).Select(p => "file '" + Path.GetFullPath(p).Replace("\\", "/").Replace("'", "'\\''") + "'"));
            }

            if (final != null && final != video)
            {
                Console.WriteLine("@stage Combining video and audio");

                var ffmpeg = new Process
                {
                    StartInfo =
                    {
                        UseShellExecute = false,
                        FileName = FFmpegProgram.Executable,
                        CreateNoWindow = true,
                        RedirectStandardError = true,
                    }
                };

                foreach (string a in list == null
                             ? new[] { "-y", "-loglevel", "error", "-i", video }
                             : new[] { "-y", "-loglevel", "error", "-f", "concat", "-safe", "0", "-i", list })
                    ffmpeg.StartInfo.ArgumentList.Add(a);

                // One cut short is not to be taken for a finished video.
                string joined = RenderFiles.Joined(final);

                foreach (string a in new[] { "-i", AudioOutput, "-c:v", "copy", "-c:a", "aac", "-b:a", "192k", "-shortest", joined })
                    ffmpeg.StartInfo.ArgumentList.Add(a);

                ffmpeg.Start();
                string said = ffmpeg.StandardError.ReadToEnd().Trim();
                ffmpeg.WaitForExit();

                if (said.Length > 0) Console.Error.WriteLine(said);

                if (ffmpeg.ExitCode != 0)
                {
                    remove(joined);

                    // Both are whole, and may be all there is of hours of rendering. The window
                    // clears them away itself, so this is not among what it is told.
                    if (others.Count == 0)
                    {
                        Encoder = null;
                        Console.Error.WriteLine($"Kept: {video}, {AudioOutput}");
                    }

                    throw new IOException($"FFmpeg could not combine the video and the audio (exit code {ffmpeg.ExitCode}). {said.Split('\n')[^1].Trim()}".Trim());
                }

                final = giveName(joined, final);

                // The video is made. What cannot be cleared away now is no reason to call it failed.
                Finished = true;
                remove(video);
                remove(AudioOutput);
                remove(list);
                stopParts();
                Console.WriteLine($"@done {Path.GetFullPath(final)}");
            }

            Encoder = null;
        }
    }
}
