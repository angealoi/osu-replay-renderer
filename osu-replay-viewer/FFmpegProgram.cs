using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace osu_replay_renderer_netcore
{
    /// <summary>
    /// The external FFmpeg program that encodes the video and decodes the song.
    /// </summary>
    public static class FFmpegProgram
    {
        /// <summary>What to start: a full path, or just "ffmpeg" to leave the search to the system.</summary>
        public static string Executable { get; set; } = Find(null);

        /// <summary>
        /// Pick the FFmpeg to use: the given one, else one shipped next to this
        /// program, else whichever the system finds on its PATH.
        /// </summary>
        public static string Find(string preferred)
        {
            if (!string.IsNullOrWhiteSpace(preferred) && File.Exists(preferred)) return Path.GetFullPath(preferred);

            string name = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
            string here = AppContext.BaseDirectory;

            foreach (string candidate in new[]
            {
                Path.Combine(here, name),
                Path.Combine(here, "ffmpeg", name),
                Path.Combine(here, "ffmpeg", "bin", name)
            })
            {
                if (File.Exists(candidate)) return candidate;
            }

            return "ffmpeg";
        }

        /// <summary>Whether <see cref="Executable"/> can actually be started.</summary>
        public static bool IsUsable()
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo(Executable)
                {
                    ArgumentList = { "-version" },
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                });

                process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                return process.ExitCode == 0;
            }
            catch (Exception e) when (e is Win32Exception || e is InvalidOperationException)
            {
                return false;
            }
        }
    }
}
