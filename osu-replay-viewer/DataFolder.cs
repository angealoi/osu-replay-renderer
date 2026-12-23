using System;
using System.IO;
using System.Linq;

namespace osu_replay_renderer_netcore
{
    /// <summary>
    /// Where everything this program keeps is kept: its settings, the HUD layout, and the
    /// game's own database and files. It is a folder beside the program, so that the program
    /// and what it has gathered move, and are removed, together.
    /// </summary>
    public static class DataFolder
    {
        /// <summary>The folder's name. It is also the name the game host is given, which is what the framework names its storage after.</summary>
        public const string NAME = "data";

        /// <summary>The folder the program itself is in.</summary>
        public static string Parent => AppContext.BaseDirectory.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);

        private static string path;

        public static string Path
        {
            get
            {
                if (path != null) return path;

                string folder = System.IO.Path.Combine(Parent, NAME);
                bringOver(folder);
                Directory.CreateDirectory(folder);

                return path = folder;
            }
        }

        /// <summary>Whether anything can be kept there: not when the program is in a folder like "Program Files".</summary>
        public static bool CanWrite()
        {
            try
            {
                string file = System.IO.Path.Combine(Path, $"_{Guid.NewGuid():N}.try");
                using (new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>How many runs' worth of the game's logs are kept.</summary>
        private const int runs_of_logs_kept = 3;

        /// <summary>
        /// Remove what the game leaves behind and nobody reads: the logs of all but the last
        /// few runs, and the temporary copies of its settings files that stay when a program
        /// is ended while saving them. Called as a render starts, by the one program that
        /// oversees it; whatever cannot be removed is left for next time.
        /// </summary>
        public static void Tidy()
        {
            try
            {
                string logs = System.IO.Path.Combine(Path, "logs");

                if (Directory.Exists(logs))
                {
                    // A log is named after the second its program started, "<seconds>.<kind>.log".
                    // Programs started within a minute of each other belong to one run: the
                    // parts of a render each keep logs of their own.
                    var files = new DirectoryInfo(logs).GetFiles("*.log").OrderByDescending(started).ToList();
                    int runs = 0;
                    long? previous = null;

                    foreach (FileInfo file in files)
                    {
                        long at = started(file);

                        if (previous == null || previous.Value - at > 60) runs++;
                        previous = at;

                        if (runs > runs_of_logs_kept) remove(file);
                    }
                }

                // Named like "_game.ini_<id>"; one being written right now is left alone.
                foreach (FileInfo file in new DirectoryInfo(Path).GetFiles("_*.ini_*"))
                {
                    if (DateTime.UtcNow - file.LastWriteTimeUtc > TimeSpan.FromMinutes(10)) remove(file);
                }
            }
            catch (Exception)
            {
                // Tidying is never worth failing over.
            }
        }

        /// <summary>When the program that wrote a log started, in seconds.</summary>
        private static long started(FileInfo log)
        {
            string name = log.Name;
            int dot = name.IndexOf('.');

            return dot > 0 && long.TryParse(name.Substring(0, dot), out long seconds)
                ? seconds
                : new DateTimeOffset(log.LastWriteTimeUtc).ToUnixTimeSeconds();
        }

        private static void remove(FileInfo file)
        {
            try
            {
                file.Delete();
            }
            catch (Exception)
            {
                // In use by another program that is running.
            }
        }

        /// <summary>
        /// Earlier versions kept everything under the user's roaming application data. What
        /// is there is moved here the first time, when nothing is here yet.
        /// </summary>
        private static void bringOver(string folder)
        {
            try
            {
                if (Directory.Exists(folder)) return;

                string old = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "osu-replay-renderer");
                if (!Directory.Exists(old)) return;

                try
                {
                    Directory.Move(old, folder);
                }
                catch (IOException)
                {
                    // Another drive: copied whole first, and only then removed from where it was.
                    string partial = folder + ".moving";

                    if (Directory.Exists(partial)) Directory.Delete(partial, true);
                    copy(old, partial);
                    Directory.Move(partial, folder);
                    Directory.Delete(old, true);
                }

                Console.WriteLine($"Moved the data folder from {old} to {folder}.");
            }
            catch (Exception e)
            {
                // Whatever could not be moved stays where it was; the program starts afresh here.
                Console.WriteLine($"The earlier data folder could not be moved here: {e.Message}");
            }
        }

        private static void copy(string from, string to)
        {
            Directory.CreateDirectory(to);

            foreach (string file in Directory.GetFiles(from))
                File.Copy(file, System.IO.Path.Combine(to, System.IO.Path.GetFileName(file)));

            foreach (string directory in Directory.GetDirectories(from))
                copy(directory, System.IO.Path.Combine(to, System.IO.Path.GetFileName(directory)));
        }
    }
}
