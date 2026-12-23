using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace OsuReplayRendererGui
{
    /// <summary>
    /// Runs the renderer program and reports what it says.
    /// </summary>
    public class Renderer
    {
        private Process? running;

        public bool IsRunning => running != null;

        /// <summary>A line of ordinary output.</summary>
        public event Action<string>? Log;

        /// <summary>The renderer moved on to a new stage of its work.</summary>
        public event Action<string>? Stage;

        /// <summary>Frames written so far, and the estimated total.</summary>
        public event Action<long, long>? Progress;

        /// <summary>
        /// Ask the renderer for the replays and skins of the installed game.
        /// </summary>
        /// <param name="lazerFolder">Folder to read, or null to let the renderer find it.</param>
        public async Task<LibraryListing> ListLibraryAsync(string? lazerFolder)
        {
            string output = Path.Combine(Path.GetTempPath(), $"osu-replay-renderer-library-{Guid.NewGuid():N}.json");

            try
            {
                var arguments = new List<string> { "--list-json", output };
                if (!string.IsNullOrWhiteSpace(lazerFolder))
                {
                    arguments.Add("--lazer-dir");
                    arguments.Add(lazerFolder);
                }

                var lines = new List<string>();
                int exitCode = await runAsync(arguments, lines.Add);

                if (!File.Exists(output))
                    throw new InvalidOperationException(lines.Count > 0 ? string.Join(Environment.NewLine, lines) : $"렌더러가 종료 코드 {exitCode}로 끝났습니다.");

                await using FileStream stream = File.OpenRead(output);
                return await JsonSerializer.DeserializeAsync<LibraryListing>(stream) ?? new LibraryListing();
            }
            finally
            {
                try
                {
                    File.Delete(output);
                }
                catch (IOException)
                {
                }
            }
        }

        /// <summary>
        /// Render a replay. Returns the path of the finished video, or null if the
        /// renderer ended without producing one. For the layout editor it is not a path, and
        /// null when the editor never opened.
        /// </summary>
        public async Task<string?> RenderAsync(IEnumerable<string> arguments)
        {
            string? finished = null;

            await runAsync(arguments, line =>
            {
                if (line.StartsWith("@progress ", StringComparison.Ordinal))
                {
                    string[] parts = line.Split(' ');
                    if (parts.Length >= 3 && long.TryParse(parts[1], out long done) && long.TryParse(parts[2], out long total))
                        Progress?.Invoke(done, total);
                }
                else if (line.StartsWith("@stage ", StringComparison.Ordinal))
                    Stage?.Invoke(line["@stage ".Length..]);
                else if (line.StartsWith("@done ", StringComparison.Ordinal))
                    finished = line["@done ".Length..];
                else if (line == "@editing")
                    finished = line;
                else
                    Log?.Invoke(line);
            });

            return finished;
        }

        public void Cancel()
        {
            try
            {
                // The renderer starts FFmpeg itself, so the whole tree has to go.
                running?.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }
        }

        /// <summary>Environment variables to start the renderer with, on top of this program's own.</summary>
        public Dictionary<string, string> Environment_ { get; } = new();

        private async Task<int> runAsync(IEnumerable<string> arguments, Action<string> onLine)
        {
            // The renderer is this same program, started with arguments.
            string self = Environment.ProcessPath ?? throw new InvalidOperationException("이 프로그램의 실행 파일 경로를 알 수 없습니다.");

            var process = new Process
            {
                StartInfo =
                {
                    FileName = self,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                },
                EnableRaisingEvents = true
            };

            foreach (string argument in arguments) process.StartInfo.ArgumentList.Add(argument);

            // Secrets travel in the renderer's environment: a command line can be read by other programs.
            foreach (var variable in Environment_)
                process.StartInfo.Environment[variable.Key] = variable.Value;

            void handle(object _, DataReceivedEventArgs e)
            {
                if (e.Data != null) onLine(e.Data);
            }

            process.OutputDataReceived += handle;
            process.ErrorDataReceived += handle;

            process.Start();
            running = process;

            try
            {
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                await process.WaitForExitAsync();
                return process.ExitCode;
            }
            finally
            {
                running = null;
                process.Dispose();
            }
        }
    }
}
