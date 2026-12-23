using Realms;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace osu_replay_renderer_netcore.Lazer
{
    /// <summary>
    /// Finds the osu!lazer data folder on this machine.
    /// </summary>
    public static class LazerLocator
    {
        public const string DATABASE_NAME = "client.realm";

        /// <summary>
        /// Return the data folder, or null when none is found.
        /// </summary>
        /// <param name="preferred">A folder chosen by the user; tried first.</param>
        public static string Find(string preferred = null)
        {
            foreach (string candidate in candidates(preferred))
            {
                string resolved = followStorageConfig(candidate);
                if (resolved != null && File.Exists(Path.Combine(resolved, DATABASE_NAME))) return resolved;
            }

            return null;
        }

        private static IEnumerable<string> candidates(string preferred)
        {
            if (!string.IsNullOrWhiteSpace(preferred)) yield return preferred;

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrEmpty(appData)) yield return Path.Combine(appData, "osu");

            string xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            if (!string.IsNullOrEmpty(xdg)) yield return Path.Combine(xdg, "osu");

            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(home))
            {
                yield return Path.Combine(home, ".local", "share", "osu");
                yield return Path.Combine(home, "Library", "Application Support", "osu");
            }
        }

        /// <summary>
        /// The game lets users move their data elsewhere; the default folder then only
        /// holds a storage.ini pointing at the real location.
        /// </summary>
        private static string followStorageConfig(string folder)
        {
            if (!Directory.Exists(folder)) return null;

            string config = Path.Combine(folder, "storage.ini");
            if (!File.Exists(config)) return folder;

            foreach (string line in File.ReadLines(config))
            {
                int separator = line.IndexOf('=');
                if (separator < 0) continue;
                if (line[..separator].Trim() != "FullPath") continue;

                string custom = line[(separator + 1)..].Trim();
                if (custom.Length > 0 && Directory.Exists(custom)) return custom;
            }

            return folder;
        }
    }

    public class LazerScoreEntry
    {
        public Guid Id { get; set; }
        public string Title { get; set; }
        public string Artist { get; set; }
        public string Difficulty { get; set; }
        public string Mapper { get; set; }
        public string Player { get; set; }
        public string Ruleset { get; set; }
        public string[] Mods { get; set; }
        public long TotalScore { get; set; }
        public double Accuracy { get; set; }
        public int MaxCombo { get; set; }
        public double? PP { get; set; }
        public string Rank { get; set; }
        public double StarRating { get; set; }
        public double LengthSeconds { get; set; }
        public DateTimeOffset Date { get; set; }
    }

    public class LazerSkinEntry
    {
        public Guid Id { get; set; }
        public string Name { get; set; }
    }

    /// <summary>What the installed game knows of one difficulty, and the files of the set it belongs to.</summary>
    public class LazerBeatmapEntry
    {
        public string Md5 { get; set; }

        /// <summary>The hash of the difficulty's own file, which is how it is told from the set's other files.</summary>
        public string Hash { get; set; }

        public int OnlineId { get; set; }
        public int SetOnlineId { get; set; }
        public int Status { get; set; }
        public double Length { get; set; }
        public double Bpm { get; set; }
        public double StarRating { get; set; }

        /// <summary>Every file of the set: the name the beatmap knows it by, and its hash in the file store.</summary>
        public List<(string name, string hash)> Files { get; set; } = new();
    }

    /// <summary>What the installed game knows of one skin, and its files.</summary>
    public class LazerSkinFiles
    {
        public string Name { get; set; }
        public string Creator { get; set; }

        /// <summary>Which kind of skin the game makes of it.</summary>
        public string InstantiationInfo { get; set; }

        /// <summary>Every file of the skin: its name in the skin, and its hash in the file store.</summary>
        public List<(string name, string hash)> Files { get; set; } = new();
    }

    public class LazerLibraryListing
    {
        public string DataFolder { get; set; }
        public List<LazerScoreEntry> Scores { get; set; } = new();
        public List<LazerSkinEntry> Skins { get; set; } = new();
    }

    /// <summary>
    /// Read-only view of an osu!lazer installation's library.
    ///
    /// The installed game's database is never opened directly: it is copied into this
    /// program's data folder first and only the copy is read. That keeps the original safe
    /// even if the game is running, and whatever version of the game wrote it. The copy is
    /// kept, and made anew only when the game's database has changed since.
    /// </summary>
    public sealed class LazerLibrary : IDisposable
    {
        private static readonly string[] rank_names = { "F", "D", "C", "B", "A", "S", "S+", "SS", "SS+" };

        public string DataFolder { get; }

        /// <summary>A folder holding a copy made for this use alone, to be removed after it; null when the kept copy is in use.</summary>
        private readonly string ownFolder;

        private readonly Realm realm;

        private LazerLibrary(string dataFolder, string ownFolder, Realm realm)
        {
            DataFolder = dataFolder;
            this.ownFolder = ownFolder;
            this.realm = realm;
        }

        /// <summary>What the folders of copies made for one use alone are called, before their number.</summary>
        public const string OWN_COPY_PREFIX = "in-use-";

        /// <summary>Where the copy of the installed game's database is kept.</summary>
        public static string CopyFolder => Path.Combine(osu_replay_renderer_netcore.DataFolder.Path, "lazer-db");

        /// <param name="dataFolder">The installed game's data folder.</param>
        public static LazerLibrary Open(string dataFolder)
        {
            string source = Path.Combine(dataFolder, LazerLocator.DATABASE_NAME);
            string kept = Path.Combine(CopyFolder, LazerLocator.DATABASE_NAME);

            Directory.CreateDirectory(CopyFolder);

            try
            {
                // The parts of a render all come here at once; one of them makes the copy for all.
                using var turn = osu_replay_renderer_netcore.DataFolder.OneAtATime();
                refresh(source, kept);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // The kept copy is open elsewhere, in this program or in another running copy
                // of it, and cannot be written over.
                return openOwn(dataFolder, source);
            }

            try
            {
                return new LazerLibrary(dataFolder, null, read(kept));
            }
            catch
            {
                // Another part of a render may have put a newer one in its place at this moment.
                return openOwn(dataFolder, source);
            }
        }

        /// <summary>Open a copy made for this use alone, which goes away with it.</summary>
        private static LazerLibrary openOwn(string dataFolder, string source)
        {
            string folder = Path.Combine(CopyFolder, OWN_COPY_PREFIX + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                string own = Path.Combine(folder, LazerLocator.DATABASE_NAME);
                copy(source, own);
                return new LazerLibrary(dataFolder, folder, read(own));
            }
            catch
            {
                tryDelete(folder);
                throw;
            }
        }

        // Dynamic mode reads whatever structure the file has, so no knowledge of
        // (or upgrade to) a particular game version is needed.
        private static Realm read(string path) => Realm.GetInstance(new RealmConfiguration(path) { IsDynamic = true, IsReadOnly = true });

        /// <summary>
        /// Bring the kept copy up to date, unless it is the same as the game's database. They are
        /// compared to the last byte, which takes a fraction of a second. The time of a file does
        /// not do: the game writes through memory, and Windows may note that only once the game
        /// closes the file. And a damaged copy must not be opened at all, since the database
        /// library then ends the whole program.
        /// </summary>
        private static void refresh(string source, string kept)
        {
            var original = new FileInfo(source);
            var existing = new FileInfo(kept);

            if (existing.Exists && existing.Length == original.Length && same(source, kept)) return;

            // Put in place only when it is whole: another part of a render may open it at any moment.
            string folder = Path.Combine(CopyFolder, OWN_COPY_PREFIX + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                string fresh = Path.Combine(folder, LazerLocator.DATABASE_NAME);
                copy(source, fresh);
                File.Move(fresh, kept, true);
            }
            finally
            {
                tryDelete(folder);
            }
        }

        private static void copy(string source, string target)
        {
            for (int attempt = 1; ; attempt++)
            {
                byte[] head = headOf(source);

                using (var input = open(source))
                using (var output = new FileStream(target, FileMode.Create, FileAccess.Write))
                    input.CopyTo(output);

                // The game wrote while it was being copied, so parts of it may not belong together.
                if (attempt >= 5 || headOf(source).AsSpan().SequenceEqual(head)) return;
            }
        }

        /// <summary>
        /// The start of a database, which says where in the file its latest state is found and so
        /// changes with every change made to it.
        /// </summary>
        private static byte[] headOf(string path)
        {
            byte[] head = new byte[24];
            using var file = open(path);
            file.ReadAtLeast(head, head.Length, false);
            return head;
        }

        private static bool same(string one, string other)
        {
            using var a = open(one);
            using var b = open(other);

            byte[] fromA = new byte[1 << 20], fromB = new byte[1 << 20];

            while (true)
            {
                int read = a.ReadAtLeast(fromA, fromA.Length, false);
                if (b.ReadAtLeast(fromB, fromB.Length, false) != read || !fromA.AsSpan(0, read).SequenceEqual(fromB.AsSpan(0, read))) return false;
                if (read < fromA.Length) return true;
            }
        }

        // The game keeps the database open while running, so ask for the most
        // permissive sharing instead of an exclusive read.
        private static FileStream open(string path) => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        public void Dispose()
        {
            realm.Dispose();
            if (ownFolder != null) tryDelete(ownFolder);
        }

        private static void tryDelete(string folder)
        {
            try
            {
                Directory.Delete(folder, true);
            }
            catch
            {
                // A leftover temporary copy is harmless.
            }
        }

        #region Listing

        public LazerLibraryListing CreateListing()
        {
            var listing = new LazerLibraryListing { DataFolder = DataFolder };

            foreach (IRealmObject score in realm.DynamicApi.All("Score"))
            {
                LazerScoreEntry entry = describe(score);
                if (entry != null) listing.Scores.Add(entry);
            }

            listing.Scores.Sort((a, b) => b.Date.CompareTo(a.Date));

            foreach (IRealmObject skin in realm.DynamicApi.All("Skin"))
            {
                if (skin.DynamicApi.Get<bool>("DeletePending")) continue;

                listing.Skins.Add(new LazerSkinEntry
                {
                    Id = skin.DynamicApi.Get<Guid>("ID"),
                    Name = skin.DynamicApi.Get<string>("Name")
                });
            }

            return listing;
        }

        private LazerScoreEntry describe(IRealmObject score)
        {
            if (score.DynamicApi.Get<bool>("DeletePending")) return null;

            // Without a stored replay file there is nothing to play back.
            if (!score.DynamicApi.GetList<IEmbeddedObject>("Files").Any()) return null;

            var beatmap = score.DynamicApi.Get<IRealmObject>("BeatmapInfo");
            if (beatmap == null) return null;
            if (beatmap.DynamicApi.Get<IRealmObject>("BeatmapSet") == null) return null;

            var metadata = beatmap.DynamicApi.Get<IRealmObject>("Metadata");
            var author = metadata?.DynamicApi.Get<IEmbeddedObject>("Author");
            var user = score.DynamicApi.Get<IEmbeddedObject>("User");
            var ruleset = score.DynamicApi.Get<IRealmObject>("Ruleset");

            int rank = score.DynamicApi.Get<int>("Rank");

            return new LazerScoreEntry
            {
                Id = score.DynamicApi.Get<Guid>("ID"),
                Title = metadata?.DynamicApi.Get<string>("Title") ?? "",
                Artist = metadata?.DynamicApi.Get<string>("Artist") ?? "",
                Difficulty = beatmap.DynamicApi.Get<string>("DifficultyName") ?? "",
                Mapper = author?.DynamicApi.Get<string>("Username") ?? "",
                Player = user?.DynamicApi.Get<string>("Username") ?? "",
                Ruleset = ruleset?.DynamicApi.Get<string>("ShortName") ?? "",
                Mods = parseModAcronyms(score.DynamicApi.Get<string>("Mods")),
                TotalScore = score.DynamicApi.Get<long>("TotalScore"),
                Accuracy = score.DynamicApi.Get<double>("Accuracy"),
                MaxCombo = score.DynamicApi.Get<int>("MaxCombo"),
                PP = score.DynamicApi.Get<double?>("PP"),
                Rank = rank >= -1 && rank + 1 < rank_names.Length ? rank_names[rank + 1] : "?",
                StarRating = beatmap.DynamicApi.Get<double>("StarRating"),
                LengthSeconds = beatmap.DynamicApi.Get<double>("Length") / 1000.0,
                Date = score.DynamicApi.Get<DateTimeOffset>("Date")
            };
        }

        private static string[] parseModAcronyms(string modsJson)
        {
            if (string.IsNullOrWhiteSpace(modsJson)) return Array.Empty<string>();

            try
            {
                using var document = JsonDocument.Parse(modsJson);
                return document.RootElement.EnumerateArray()
                               .Select(mod => mod.TryGetProperty("acronym", out var acronym) ? acronym.GetString() : null)
                               .Where(acronym => !string.IsNullOrEmpty(acronym))
                               .ToArray();
            }
            catch (JsonException)
            {
                return Array.Empty<string>();
            }
        }

        #endregion

        #region Extracting content

        /// <summary>Location of a stored file inside the game's content-addressed file store.</summary>
        private string storedFilePath(string hash) => Path.Combine(DataFolder, "files", hash[..1], hash[..2], hash);

        private IEnumerable<(string name, string path)> namedFiles(IRealmObject owner)
        {
            foreach (IEmbeddedObject usage in owner.DynamicApi.GetList<IEmbeddedObject>("Files"))
            {
                string name = usage.DynamicApi.Get<string>("Filename");
                string hash = usage.DynamicApi.Get<IRealmObject>("File")?.DynamicApi.Get<string>("Hash");
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(hash)) continue;

                yield return (name, storedFilePath(hash));
            }
        }

        /// <summary>Pack an item's files back into the archive form the game imports.</summary>
        private MemoryStream createArchive(IRealmObject owner)
        {
            var memory = new MemoryStream();

            using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach ((string name, string path) in namedFiles(owner))
                {
                    if (!File.Exists(path)) continue;

                    ZipArchiveEntry entry = zip.CreateEntry(name.Replace('\\', '/'), CompressionLevel.NoCompression);
                    using Stream target = entry.Open();
                    using FileStream file = File.OpenRead(path);
                    file.CopyTo(target);
                }
            }

            memory.Position = 0;
            return memory;
        }

        private IRealmObject findScore(Guid scoreId) =>
            realm.DynamicApi.All("Score").AsEnumerable().FirstOrDefault(s => s.DynamicApi.Get<Guid>("ID") == scoreId);

        /// <summary>
        /// The same difficulty can be in the library more than once: a set that was deleted
        /// and added again stays behind until the game cleans up. The copy in use, and of
        /// those the one with the most files, is the one to take.
        /// </summary>
        private IRealmObject findBeatmapByHash(string md5) =>
            realm.DynamicApi.All("Beatmap").AsEnumerable()
                 .Where(b => string.Equals(b.DynamicApi.Get<string>("MD5Hash"), md5, StringComparison.OrdinalIgnoreCase))
                 .Select(b => (beatmap: b, set: b.DynamicApi.Get<IRealmObject>("BeatmapSet")))
                 .Where(found => found.set != null)
                 .OrderBy(found => found.set.DynamicApi.Get<bool>("DeletePending"))
                 .ThenByDescending(found => found.set.DynamicApi.GetList<IEmbeddedObject>("Files").Count)
                 .Select(found => found.beatmap)
                 .FirstOrDefault();

        /// <summary>
        /// Path of the replay file belonging to a score, or null when there is none.
        /// </summary>
        public string GetReplayPath(Guid scoreId)
        {
            IRealmObject score = findScore(scoreId);
            if (score == null) return null;

            return namedFiles(score).Select(f => f.path).FirstOrDefault(File.Exists);
        }

        /// <summary>
        /// The website's number for whoever set a score, or 0 when the game did not record one.
        /// A replay file does not always carry it, while the game's own library does.
        /// </summary>
        public int GetScoreUserId(Guid scoreId)
        {
            var user = findScore(scoreId)?.DynamicApi.Get<IEmbeddedObject>("User");
            return user == null ? 0 : user.DynamicApi.Get<int>("OnlineID");
        }

        /// <summary>
        /// Where the installed game keeps a file of the beatmap set holding the given difficulty,
        /// or null when the set has no such file. The file is only ever read.
        /// </summary>
        public string GetBeatmapFilePath(string beatmapMd5, string filename)
        {
            IRealmObject set = findBeatmapByHash(beatmapMd5)?.DynamicApi.Get<IRealmObject>("BeatmapSet");
            if (set == null) return null;

            return namedFiles(set).Where(f => string.Equals(f.name, filename, StringComparison.OrdinalIgnoreCase))
                                  .Select(f => f.path)
                                  .FirstOrDefault(File.Exists);
        }

        /// <summary>
        /// What is needed to play a difficulty from where the installed game keeps it, or null
        /// when the game does not have it.
        /// </summary>
        public LazerBeatmapEntry DescribeBeatmap(string beatmapMd5)
        {
            IRealmObject beatmap = findBeatmapByHash(beatmapMd5);
            IRealmObject set = beatmap?.DynamicApi.Get<IRealmObject>("BeatmapSet");
            if (set == null) return null;

            T read<T>(IRealmObject from, string property, T otherwise = default)
            {
                try
                {
                    return from.DynamicApi.Get<T>(property);
                }
                catch
                {
                    // A version of the game that names or types it differently.
                    return otherwise;
                }
            }

            var entry = new LazerBeatmapEntry
            {
                Md5 = beatmapMd5,
                Hash = read<string>(beatmap, "Hash"),
                OnlineId = read(beatmap, "OnlineID", -1),
                SetOnlineId = read(set, "OnlineID", -1),
                Status = read(beatmap, "Status", -3),
                Length = read<double>(beatmap, "Length"),
                Bpm = read<double>(beatmap, "BPM"),
                StarRating = read<double>(beatmap, "StarRating"),
            };

            foreach (IEmbeddedObject usage in set.DynamicApi.GetList<IEmbeddedObject>("Files"))
            {
                string name = usage.DynamicApi.Get<string>("Filename");
                string hash = usage.DynamicApi.Get<IRealmObject>("File")?.DynamicApi.Get<string>("Hash");

                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(hash))
                    entry.Files.Add((name, hash));
            }

            return entry;
        }

        /// <summary>
        /// Beatmap archive (.osz) containing the difficulty with the given hash, or null.
        /// </summary>
        public MemoryStream CreateBeatmapArchive(string beatmapMd5)
        {
            IRealmObject set = findBeatmapByHash(beatmapMd5)?.DynamicApi.Get<IRealmObject>("BeatmapSet");
            return set == null ? null : createArchive(set);
        }

        /// <summary>
        /// What is needed to use a skin from where the installed game keeps it, or null when
        /// the game has no such skin. Built-in skins have no files.
        /// </summary>
        public LazerSkinFiles DescribeSkin(Guid skinId)
        {
            IRealmObject skin = realm.DynamicApi.All("Skin").AsEnumerable().FirstOrDefault(s => s.DynamicApi.Get<Guid>("ID") == skinId);
            if (skin == null) return null;

            var described = new LazerSkinFiles
            {
                Name = skin.DynamicApi.Get<string>("Name"),
                Creator = skin.DynamicApi.Get<string>("Creator"),
                InstantiationInfo = skin.DynamicApi.Get<string>("InstantiationInfo"),
            };

            // The game keeps names as they were written; of names that differ only by case, the first is kept.
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (IEmbeddedObject usage in skin.DynamicApi.GetList<IEmbeddedObject>("Files"))
            {
                string name = usage.DynamicApi.Get<string>("Filename");
                string hash = usage.DynamicApi.Get<IRealmObject>("File")?.DynamicApi.Get<string>("Hash");

                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(hash) && seen.Add(name))
                    described.Files.Add((name, hash));
            }

            return described;
        }

        /// <summary>
        /// Skin archive (.osk) for the given skin, or null. Built-in skins have no files
        /// and give an empty archive.
        /// </summary>
        public MemoryStream CreateSkinArchive(Guid skinId, out string name)
        {
            IRealmObject skin = realm.DynamicApi.All("Skin").AsEnumerable().FirstOrDefault(s => s.DynamicApi.Get<Guid>("ID") == skinId);
            name = skin?.DynamicApi.Get<string>("Name");
            return skin == null ? null : createArchive(skin);
        }

        #endregion

        /// <summary>
        /// Read the beatmap hash out of a replay file's header.
        /// </summary>
        public static string ReadReplayBeatmapHash(string replayPath)
        {
            using var reader = new BinaryReader(File.OpenRead(replayPath));

            reader.ReadByte(); // game mode
            reader.ReadInt32(); // game version

            // osu! strings: a marker byte, then a length-prefixed UTF-8 string.
            if (reader.ReadByte() != 0x0b) return null;
            return reader.ReadString();
        }
    }
}
