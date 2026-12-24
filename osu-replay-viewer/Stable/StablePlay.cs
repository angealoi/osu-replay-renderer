using osu.Game.Rulesets.Mods;
using osu.Game.Scoring;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace osu_replay_renderer_netcore.Stable
{
    /// <summary>
    /// A play made in osu!stable is shown as it was there: with stable's score, against the
    /// scores made in stable, and without the Classic mod osu!lazer marks such plays with.
    /// Only osu!'s own mode so far; the others keep lazer's ways.
    /// </summary>
    public static class StablePlay
    {
        /// <summary>Whether plays made in stable are shown stable's way at all.</summary>
        public static bool Enabled = true;

        /// <summary>Whether the play being rendered is one of them.</summary>
        public static bool Active { get; private set; }

        /// <summary>The play's score as it rises, while one is being played.</summary>
        public static StableScoreCounter Counter;

        /// <summary>The score the play ended with in stable.</summary>
        public static long Recorded { get; private set; }

        /// <param name="replayPath">The replay's file, when it came from one.</param>
        public static void Begin(ScoreInfo score, string replayPath = null)
        {
            Active = false;
            Counter = null;

            if (!Enabled || score.Ruleset.ShortName != "osu")
                return;

            if (score.IsLegacyScore && score.LegacyTotalScore != null)
            {
                Recorded = score.LegacyTotalScore.Value;
                Active = true;
            }
            // A replay in lazer's form, with the Classic mod, that lazer did not write: a client that
            // plays as stable does saves them so, and the score in it is stable's.
            // The game has turned that score into one of its own by now, so it is read from the file again.
            else if (!score.IsLegacyScore && score.Mods.Any(m => m is ModClassic) && !writtenByLazer(score.ClientVersion)
                     && readScore(replayPath) is long written)
            {
                Recorded = written;
                Active = true;
            }
        }

        /// <summary>The score in a replay file's header, or null when it cannot be read.</summary>
        private static long? readScore(string replayPath)
        {
            if (replayPath == null)
                return null;

            try
            {
                using var reader = new BinaryReader(new FileStream(replayPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));

                reader.ReadByte(); // game mode
                reader.ReadInt32(); // game version

                // The beatmap's hash, the player's name and the replay's hash: a marker byte, then the text if there is any.
                for (int i = 0; i < 3; i++)
                {
                    if (reader.ReadByte() == 0x0b)
                        reader.ReadString();
                }

                // How many of each judgement.
                reader.ReadBytes(6 * sizeof(ushort));

                return reader.ReadInt32();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>lazer signs its replays with its version, "2026.1204.0-lazer", or "local debug" when built by hand. Old ones are not signed.</summary>
        private static bool writtenByLazer(string client)
            => string.IsNullOrEmpty(client) || client.StartsWith("local", StringComparison.Ordinal) || Regex.IsMatch(client, @"^\d+\.\d+\.\d+");

        /// <summary>The mods to show for a play: all of them, but for the one that only says where it was made.</summary>
        public static IReadOnlyList<Mod> Shown(IEnumerable<Mod> mods)
            => Active ? mods.Where(m => m is not ModClassic).ToArray() : mods.ToArray();

        /// <summary>The score to show for a play that is over.</summary>
        public static long ScoreOf(ScoreInfo score)
            => Active ? Recorded : score.TotalScore;
    }
}
