using System.Collections.Generic;
using System.IO;

namespace osu_replay_renderer_netcore.CustomHosts
{
    /// <summary>
    /// The files a render works with beside the video it is making. They are named in one place
    /// because two programs need to know them: the one rendering, and the window that started
    /// it, which has to clear up when the rendering is stopped from outside.
    /// </summary>
    public static class RenderFiles
    {
        /// <summary>The most parts a video is rendered in when the number is left to the program.</summary>
        public const int MOST_PARTS = 6;

        /// <summary>The picture without its sound.</summary>
        public static string Video(string final) => Path.ChangeExtension(final, null) + ".video" + Path.GetExtension(final);

        /// <summary>The video that the part of the given number, from 1, takes for its own.</summary>
        public static string Part(string final, int number) => Path.ChangeExtension(final, null) + $".part{number}" + Path.GetExtension(final);

        /// <summary>The list of stretches to be joined.</summary>
        public static string List(string final) => Video(final) + ".txt";

        /// <summary>The finished video while it is being put together. It takes its own name once it is whole.</summary>
        public static string Joined(string final) => Path.ChangeExtension(final, null) + ".joining" + Path.GetExtension(final);

        /// <summary>The sound of a part.</summary>
        public static string PartAudio(string part) => part + ".f32";

        /// <summary>Which stretch of the video is a part's.</summary>
        public static string Segment(string part) => part + ".segment";

        /// <summary>What the osu! website answered, handed to a part.</summary>
        public static string Answers(string part) => part + ".online";

        /// <summary>What a file is called until it is complete.</summary>
        public static string Unfinished(string path) => path + ".tmp";

        /// <summary>Every file a part may leave behind.</summary>
        public static IEnumerable<string> OfPart(string part)
        {
            yield return Video(part);
            yield return PartAudio(part);
            yield return Segment(part);
            yield return Unfinished(Segment(part));
            yield return Answers(part);
            yield return Unfinished(Answers(part));
        }

        /// <summary>Every file a render that was stopped may leave behind, the video itself aside.</summary>
        public static IEnumerable<string> Of(string final)
        {
            yield return Video(final);
            yield return List(final);
            yield return Joined(final);
            yield return final + ".wav";

            for (int i = 1; i < MOST_PARTS; i++)
            {
                foreach (string file in OfPart(Part(final, i))) yield return file;
            }
        }
    }
}
