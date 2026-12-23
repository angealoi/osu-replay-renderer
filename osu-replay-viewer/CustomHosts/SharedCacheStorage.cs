using osu.Framework.Platform;
using System;
using System.IO;

namespace osu_replay_renderer_netcore.CustomHosts
{
    /// <summary>
    /// The folder the game keeps prepared fonts and shaders in, made fit for several programs
    /// using it at once, as the parts of a video do. The game writes such a file by deleting
    /// the one there and putting the new one in its place, and another program that wants it
    /// just then finds it missing or in use. The files are named after what is in them, so
    /// one that is there is as good as the one that would replace it.
    /// </summary>
    public class SharedCacheStorage : NativeStorage
    {
        public SharedCacheStorage(string path, GameHost host = null)
            : base(path, host)
        {
        }

        /// <summary>Leaves the file: whatever is to take its place is moved over it.</summary>
        public override void Delete(string path)
        {
        }

        public override void Move(string from, string to)
        {
            string written = GetFullPath(from), wanted = GetFullPath(to);

            try
            {
                File.Move(written, wanted, true);
            }
            catch (Exception e) when ((e is IOException || e is UnauthorizedAccessException) && File.Exists(wanted) && new FileInfo(wanted).Length == new FileInfo(written).Length)
            {
                // Another program has put the same file there and is using it.
                File.Delete(written);
            }
        }

        public override Stream GetStream(string path, FileAccess access = FileAccess.Read, FileMode mode = FileMode.OpenOrCreate)
        {
            if (access != FileAccess.Read) return base.GetStream(path, access, mode);

            path = GetFullPath(path);

            // Others may replace it while it is read; this program goes on with what it opened.
            return File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete) : null;
        }
    }
}
