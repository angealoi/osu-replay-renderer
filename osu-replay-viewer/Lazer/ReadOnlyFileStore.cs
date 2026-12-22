using osu.Framework.IO.Stores;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace osu_replay_renderer_netcore.Lazer
{
    /// <summary>
    /// The game keeps every file of every beatmap and skin under a name made from the file's
    /// hash, in a folder called "files". This looks a file up in several such folders, in
    /// order: this program's own, then the installed game's. So a beatmap of the installed
    /// game can be played from where it lies, without being copied here first.
    ///
    /// Nothing is ever written, and files are opened so as not to be in the game's way.
    /// </summary>
    public sealed class ReadOnlyFileStore : IResourceStore<byte[]>
    {
        private readonly string[] folders;

        /// <summary>Files that stand in for a name in the store, such as a downloaded background.</summary>
        private readonly Dictionary<string, string> standIns = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public ReadOnlyFileStore(params string[] folders)
        {
            this.folders = folders.Where(f => !string.IsNullOrEmpty(f)).ToArray();
        }

        private static string normalise(string name) => name.Replace('\\', '/').TrimStart('/');

        /// <summary>The name a file with this hash goes by in the store.</summary>
        public static string NameFor(string hash) => $"{hash[..1]}/{hash[..2]}/{hash}";

        public void StandIn(string name, string path) => standIns[normalise(name)] = path;

        /// <summary>Where the file of this name is on disk, or null when no folder has it.</summary>
        public string Locate(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;

            name = normalise(name);

            if (standIns.TryGetValue(name, out string standIn) && File.Exists(standIn)) return standIn;

            foreach (string folder in folders)
            {
                string path = Path.Combine(folder, name.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(path)) return path;
            }

            return null;
        }

        public Stream GetStream(string name)
        {
            string path = Locate(name);

            try
            {
                return path == null ? null : new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            }
            catch (IOException)
            {
                return null;
            }
        }

        public byte[] Get(string name)
        {
            using Stream stream = GetStream(name);
            if (stream == null) return null;

            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return memory.ToArray();
        }

        public Task<byte[]> GetAsync(string name, CancellationToken cancellationToken = default) => Task.Run(() => Get(name), cancellationToken);

        public IEnumerable<string> GetAvailableResources() => Enumerable.Empty<string>();

        public void Dispose()
        {
        }
    }
}
