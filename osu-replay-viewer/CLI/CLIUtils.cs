using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace osu_replay_renderer_netcore.CLI
{
    public static class CLIUtils
    {
        /// <returns>False when the user would rather keep the file.</returns>
        public static bool AskOverwrite(bool yesFlag, string file)
        {
            if (File.Exists(file))
            {
                Console.WriteLine("Warning: \"" + file + "\" already exists!");

                // It stays until the new one is finished and takes its place: much can still go wrong before that.
                if (!AskYNQuestion(yesFlag, "Do you want to replace this file?")) return false;

                // Better known now than after the whole video was made.
                if (!canReplace(file)) throw new CLIException
                {
                    Cause = "Command-line Arguments (Options)",
                    DisplayMessage = $"\"{file}\" cannot be replaced: it is read-only, or open in another program.",
                    Suggestions = new[] { "Close the program that has it open, or choose another name" }
                };
            }
            return true;
        }

        private static bool canReplace(string file)
        {
            try
            {
                if (File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly)) return false;

                // Giving it the name it has changes nothing, but is only allowed when it could be replaced.
                File.Move(file, file);
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                return false;
            }
        }

        public static bool AskYNQuestion(bool yesFlag, string question)
        {
            if (yesFlag) return true;
            Console.WriteLine(question + " [Y/n]?");
            var key = Console.ReadKey(false);
            if (key.Key == ConsoleKey.Y) return true;
            Console.WriteLine("'No' option selected!");
            return false;
        }
    }
}
