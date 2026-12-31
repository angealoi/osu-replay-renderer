using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace osu_replay_renderer_netcore.HUD
{
    /// <summary>
    /// Where the renderer's own HUD pieces go. The places are chosen in the layout editor
    /// (<see cref="HudLayoutEditor"/>) and kept in a file, which every render then reads.
    /// Each mode has a layout of its own: their fields differ in shape and in where they stand.
    /// </summary>
    public static class HudLayout
    {
        /// <summary>
        /// A piece's bottom-left corner as fractions of the screen, and how large it is drawn.
        /// </summary>
        public class Placement
        {
            public float X { get; set; }
            public float Y { get; set; }
            public float Scale { get; set; } = 1;
        }

        /// <summary>The mode whose layout only osu!'s field is part of, and the one the others start from.</summary>
        public const string FIRST_MODE = "osu";

        /// <summary>The piece that is osu!'s field.</summary>
        public const string FIELD = "playfield";

        private static string mode = FIRST_MODE;

        /// <summary>The file of the mode in use.</summary>
        public static string FilePath => FileFor(mode);

        /// <summary>
        /// The file a mode's layout is kept in, by the mode's short name. osu!'s has the name the
        /// only layout had when there was one for all of them.
        /// </summary>
        public static string FileFor(string mode)
        {
            mode = string.Concat((mode ?? FIRST_MODE).Where(char.IsLetterOrDigit));

            return Path.Combine(DataFolder.Path, mode.Length == 0 || mode == FIRST_MODE ? "hud-layout.json" : $"hud-layout-{mode}.json");
        }

        /// <summary>Take the layout of a mode from here on.</summary>
        public static void Use(string mode)
        {
            mode ??= FIRST_MODE;

            if (mode == HudLayout.mode) return;

            HudLayout.mode = mode;
            entries = null;
        }

        private static Dictionary<string, Placement> entries;

        private static Dictionary<string, Placement> load()
        {
            if (entries != null) return entries;

            try
            {
                if (File.Exists(FilePath))
                    entries = JsonSerializer.Deserialize<Dictionary<string, Placement>>(File.ReadAllText(FilePath));
                else if (mode != FIRST_MODE && File.Exists(FileFor(FIRST_MODE)))
                {
                    // A mode with no layout of its own yet starts from osu!'s, as all of them had it
                    // before. Once it is changed it is kept apart.
                    entries = JsonSerializer.Deserialize<Dictionary<string, Placement>>(File.ReadAllText(FileFor(FIRST_MODE)));
                    entries?.Remove(FIELD);
                }
            }
            catch (Exception e)
            {
                Console.WriteLine($"The HUD layout could not be read, so the usual one is used: {e.Message}");
            }

            return entries ??= new Dictionary<string, Placement>();
        }

        /// <summary>The place chosen for a piece, or null to leave it where it usually stands.</summary>
        public static Placement Get(string piece)
        {
            if (!load().TryGetValue(piece, out var placement) || placement == null) return null;

            if (!float.IsFinite(placement.X) || !float.IsFinite(placement.Y) || !float.IsFinite(placement.Scale)) return null;

            placement.Scale = Math.Clamp(placement.Scale, 0.3f, 3f);
            return placement;
        }

        public static void Set(string piece, Placement placement)
        {
            load()[piece] = placement;
            save();
        }

        public static void Reset(string piece)
        {
            if (load().Remove(piece)) save();
        }

        /// <summary>Keep changes in memory only, leaving the file as it is.</summary>
        public static bool ReadOnly { get; set; }

        private static void save()
        {
            if (ReadOnly) return;

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception e)
            {
                Console.WriteLine($"The HUD layout could not be saved: {e.Message}");
            }
        }
    }
}
