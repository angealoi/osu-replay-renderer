using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace osu_replay_renderer_netcore.HUD
{
    /// <summary>
    /// Where the renderer's own HUD pieces go. The places are chosen in the layout editor
    /// (<see cref="HudLayoutEditor"/>) and kept in a file, which every render then reads.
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

        public static string FilePath => Path.Combine(DataFolder.Path, "hud-layout.json");

        private static Dictionary<string, Placement> entries;

        private static Dictionary<string, Placement> load()
        {
            if (entries != null) return entries;

            try
            {
                if (File.Exists(FilePath))
                    entries = JsonSerializer.Deserialize<Dictionary<string, Placement>>(File.ReadAllText(FilePath));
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
