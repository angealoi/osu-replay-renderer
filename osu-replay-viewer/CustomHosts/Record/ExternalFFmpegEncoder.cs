using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace osu_replay_renderer_netcore.CustomHosts.Record
{
    /// <summary>
    /// Video encoder that pipes frames into an external FFmpeg process.
    /// </summary>
    public class ExternalFFmpegEncoder
    {
        public Process FFmpeg { get; private set; }
        public Stream InputStream { get; private set; }
        public JpegEncoder JpegEncoder { get; private set; }

        public bool UsingJPEG { get; set; } = false;
        public int FPS { get; set; } = 60;
        public System.Drawing.Size Resolution { get; set; }

        /// <summary>The file the finished recording (video and audio) ends up in.</summary>
        public string FinalOutputPath { get; set; } = "output.mp4";

        /// <summary>The intermediate video-only file FFmpeg writes while recording.</summary>
        public string OutputPath
        {
            get
            {
                string extension = Path.GetExtension(FinalOutputPath);
                return Path.ChangeExtension(FinalOutputPath, null) + ".video" + extension;
            }
        }

        public string Preset { get; set; } = "slow";
        public string Encoder { get; set; } = "libx264";
        public string Bitrate { get; set; } = "100M";
        public bool MotionInterpolation { get; set; } = false;

        /// <summary>
        /// Motion blur: how many frames are drawn for every frame of the video. 1 turns
        /// it off. Rendering takes about this many times longer.
        /// </summary>
        public int FramesBlending { get; set; } = 1;

        /// <summary>
        /// Motion blur: how many of those drawn frames are blended into one video frame.
        /// Equal to <see cref="FramesBlending"/> is what a film camera does; fewer gives
        /// a shorter blur, more makes it trail into the next frame. 0 means one and a half
        /// times as many as are drawn, which is what danser does and looks more like blur.
        /// </summary>
        public int BlendedFrames { get; set; }

        /// <summary>
        /// The filter that blends <paramref name="frames"/> drawn frames into each one, counting
        /// those in the middle most and those at both ends least, so that the blur fades out
        /// instead of ending in an edge.
        ///
        /// A bell curve is what danser weighs them by. FFmpeg can be given such weights, but
        /// then blends many times slower than when every frame counts the same. Two plain
        /// blends, one after the other, weigh the frames along a triangle instead, which is
        /// close to the bell and costs about twice a plain blend rather than fourteen times.
        /// </summary>
        private static string blendFilter(int frames)
        {
            if (frames < 3) return $"tmix=frames={frames}";

            int first = frames / 2;
            int second = frames - first + 1;

            return $"tmix=frames={first},tmix=frames={second}";
        }

        /// <summary>
        /// Whether the frames that arrive are already those of the video, blended where they
        /// were drawn (<see cref="GpuFrameBlender"/>), leaving FFmpeg only the encoding.
        /// </summary>
        public bool BlendedBeforehand { get; set; }

        /// <summary>How many drawn frames go into one frame of the video.</summary>
        public int BlendWindow => Math.Clamp(BlendedFrames > 0 ? BlendedFrames : (int)Math.Round(Math.Max(FramesBlending, 1) * 1.5), 1, 128);

        public IEnumerable<string> FFmpegArguments
        {
            get
            {
                int actualFramesBlending = BlendedBeforehand ? 1 : Math.Max(FramesBlending, 1);
                string inputFramerate = (FPS * actualFramesBlending).ToString();

                yield return "-y";

                if (UsingJPEG)
                {
                    foreach (string a in new[] { "-f", "image2pipe", "-vcodec", "mjpeg", "-framerate", inputFramerate, "-i", "pipe:" }) yield return a;
                }
                else
                {
                    // Frames blended beforehand arrive in the form the encoder takes, so FFmpeg has no converting to do.
                    if (Planar)
                    {
                        foreach (string a in colour) yield return a;
                    }

                    foreach (string a in new[] { "-f", "rawvideo", "-pixel_format", Planar ? "nv12" : "rgba", "-video_size", $"{Resolution.Width}x{Resolution.Height}", "-framerate", inputFramerate, "-i", "pipe:" }) yield return a;
                }

                if (actualFramesBlending > 1)
                {
                    // Blend a sliding window of drawn frames, then keep one result per video frame.
                    int window = BlendWindow;
                    foreach (string a in new[] { "-vf", $"{blendFilter(window)},framestep={actualFramesBlending}", "-r", FPS.ToString() }) yield return a;
                }
                else if (MotionInterpolation)
                {
                    foreach (string a in new[] { "-vf", $"minterpolate=fps={FPS * 4}" }) yield return a;
                }

                // yuv420p keeps the file playable in ordinary players and browsers.
                if (Planar)
                {
                    foreach (string a in colour) yield return a;
                }

                // Encoders on the graphics card take the frames as they come; the others want the planes apart.
                bool hardware = Encoder.Contains("nvenc") || Encoder.Contains("qsv") || Encoder.Contains("amf");

                foreach (string a in new[] { "-pix_fmt", Planar && hardware ? "nv12" : "yuv420p", "-b:v", Bitrate, "-c:v", Encoder, "-preset", Preset, OutputPath }) yield return a;
            }
        }

        private byte[] buffer;

        public void StartFFmpeg()
        {
            buffer = new byte[Resolution.Width * Resolution.Height * 4];

            FFmpeg = new Process
            {
                StartInfo =
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    FileName = FFmpegProgram.Executable,
                    RedirectStandardInput = true
                }
            };
            foreach (string argument in FFmpegArguments) FFmpeg.StartInfo.ArgumentList.Add(argument);

            Console.WriteLine("Starting FFmpeg process with arguments: " + string.Join(" ", FFmpeg.StartInfo.ArgumentList));
            FFmpeg.Start();
            InputStream = FFmpeg.StandardInput.BaseStream;
            if (UsingJPEG) JpegEncoder = new();
        }

        public void WriteFrame(Image<Rgba32> image)
        {
            if (!UsingJPEG) WriteRGBA(image);
            else image.SaveAsJpeg(InputStream, JpegEncoder);
        }

        /// <summary>Hand over a frame as it is: rows from the top, four bytes a pixel.</summary>
        public void WriteRaw(byte[] frame) => InputStream.Write(frame, 0, frame.Length);

        /// <summary>
        /// Whether frames are handed over as brightness and colour apart (NV12), each colour
        /// value shared by four pixels, which is what goes into the video anyway: less than
        /// half as much to move, and nothing for FFmpeg to convert.
        /// </summary>
        public bool Planar => BlendedBeforehand && Resolution.Width % 2 == 0 && Resolution.Height % 2 == 0;

        /// <summary>Says which rule the colours were converted by, so that players turn them back by the same.</summary>
        private static readonly string[] colour = { "-color_range", "tv", "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709" };

        private byte[] planes;

        /// <summary>The same conversion as is done on the graphics card, for frames that could not be converted there.</summary>
        private void writePlanar(Image<Rgba32> image)
        {
            int w = Resolution.Width, h = Resolution.Height;

            planes ??= new byte[w * h * 3 / 2];
            image.CopyPixelDataTo(buffer);

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int i = (y * w + x) * 4;
                    planes[y * w + x] = (byte)(16.5 + 0.1826 * buffer[i] + 0.6142 * buffer[i + 1] + 0.0620 * buffer[i + 2]);
                }
            }

            for (int y = 0; y < h; y += 2)
            {
                for (int x = 0; x < w; x += 2)
                {
                    int r = 0, g = 0, b = 0;

                    for (int k = 0; k < 4; k++)
                    {
                        int i = ((y + k / 2) * w + x + k % 2) * 4;
                        r += buffer[i];
                        g += buffer[i + 1];
                        b += buffer[i + 2];
                    }

                    int o = w * h + y / 2 * w + x;
                    planes[o] = (byte)(128.5 + (-0.1006 * r - 0.3386 * g + 0.4392 * b) / 4);
                    planes[o + 1] = (byte)(128.5 + (0.4392 * r - 0.3989 * g - 0.0403 * b) / 4);
                }
            }

            InputStream.Write(planes, 0, planes.Length);
        }

        public void WriteRGBA(Image<Rgba32> image)
        {
            if (image.Width != Resolution.Width || image.Height != Resolution.Height) throw new ArgumentException("Invaild image size");

            if (Planar)
            {
                writePlanar(image);
                return;
            }

            image.CopyPixelDataTo(buffer);
            InputStream.Write(buffer);
        }

        /// <summary>What FFmpeg ended with, once it has: anything but 0 means the video is not whole.</summary>
        public int? ExitCode { get; private set; }

        /// <summary>
        /// Signal the end of the video and wait until FFmpeg has finished writing it.
        /// </summary>
        public void Finish()
        {
            if (FFmpeg == null) return;

            InputStream.Flush();
            FFmpeg.StandardInput.Close();
            FFmpeg.WaitForExit();
            ExitCode = FFmpeg.ExitCode;
            FFmpeg = null;
        }
    }
}
