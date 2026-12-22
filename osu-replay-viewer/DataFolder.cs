using System;
using System.IO;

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
