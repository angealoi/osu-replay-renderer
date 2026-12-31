using osu.Game.Online.API.Requests.Responses;
using osu.Framework.Allocation;
using osu.Framework.Configuration;
using osu.Framework.Graphics.Containers;
using osu.Framework.Input;
using osu.Framework.Platform;
using osu.Framework.Screens;
using osu.Framework.Threading;
using osu.Framework.Timing;
using osu.Game;
using osu.Game.Beatmaps;
using osu.Game.Database;
using osu.Game.Graphics.Containers;
using osu.Game.Graphics.Cursor;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Osu;
using osu.Game.Scoring;
using osu.Game.Scoring.Legacy;
using osu.Game.Screens.Play;
using osu.Game.Screens.Ranking;
using osu.Game.Screens.Ranking.Statistics;
using osu_replay_renderer_netcore.Audio;
using osu_replay_renderer_netcore.Audio.Conversion;
using osu_replay_renderer_netcore.CustomHosts;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using osu.Framework.Logging;
using osu.Game.IO.Archives;
using osu.Game.Skinning;
using osu.Framework.Testing;

namespace osu_replay_renderer_netcore
{
    partial class OsuGameRecorder : OsuGameBase
    {
        public List<string> ModsOverride = new();
        public List<string> ExperimentalFlags = new();

        RecorderScreenStack ScreenStack;
        RecorderReplayPlayer Player;

        public string ReplayViewType;
        public long ReplayOnlineScoreID;
        public Guid ReplayOfflineScoreID;
        public int ReplayAutoBeatmapID;
        public string ReplayFileLocation;

        public SkinAction SkinActionType { get; set; } = SkinAction.Select;
        public string Skin { get; set; } = string.Empty;
        public AudioBuffer DecodedAudio;
        public bool HideOverlaysInPlayer = true;

        /// <summary>
        /// Show the replay in a window to move the HUD pieces about on, instead of rendering it.
        /// </summary>
        public bool HudEditMode;

        /// <summary>The mode whose layout is edited, by its short name.</summary>
        public string HudEditRuleset = HUD.HudLayout.FIRST_MODE;

        /// <summary>Show a row for each key with a tile for every press (<see cref="HUD.KeyHistory"/>).</summary>
        public bool ShowKeyHistory = true;

        /// <summary>
        /// Which side of the screen the key rows are made for: "left" or "right" for every mode,
        /// or one for each mode by its short name, as in "osu=right,taiko=left".
        /// </summary>
        public string KeyHistorySide = "right";

        /// <summary>Whether a mode's key rows are drawn in their form for the left of the screen, and put there.</summary>
        public bool KeyHistoryLeftIn(string mode)
        {
            bool left = false;

            foreach (string part in (KeyHistorySide ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                int at = part.IndexOf('=');
                bool isLeft = part[(at + 1)..].Trim().Equals("left", StringComparison.OrdinalIgnoreCase);

                // One with no mode is for every mode that is not named.
                if (at < 0)
                    left = isLeft;
                else if (part[..at].Trim().Equals(mode, StringComparison.OrdinalIgnoreCase))
                    return isLeft;
            }

            return left;
        }

        /// <summary>Show the combo, hit error bar and pp along the bottom (<see cref="HUD.HitErrorBar"/>).</summary>
        public bool ShowHitErrorBar = true;

        /// <summary>Show the progress bar, score, accuracy and rank at the top (<see cref="HUD.ScorePanel"/>).</summary>
        public bool ShowScorePanel = true;

        /// <summary>Play the sounds that go with the cards (<see cref="Audio.IntroSound"/>, <see cref="Audio.ResultsSound"/>).</summary>
        public bool CardSounds = true;

        /// <summary>osu!lazer settings to apply before the replay loads, by name.</summary>
        public List<(string name, string value)> SettingOverrides = new();

        /// <summary>Settings of the replay's ruleset to apply before the replay loads, by name.</summary>
        public List<(string name, string value)> RulesetSettingOverrides = new();

        /// <summary>How long the intro with the beatmap's details is shown before gameplay. 0 leaves it out.</summary>
        public double IntroSeconds { get; set; }

        /// <summary>How much of the results screen ends up in the video.</summary>
        public double ResultsScreenSeconds { get; set; } = 5;

        private ReplayRecordGameHost recordHost => (ReplayRecordGameHost)Host;

        private static readonly FieldInfo active_channel = typeof(PoolableSkinnableSample).GetField("activeChannel", BindingFlags.NonPublic | BindingFlags.Instance)
                                                           ?? throw new InvalidOperationException("PoolableSkinnableSample.activeChannel not found; osu!lazer internals have changed.");

        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<PoolableSkinnableSample, object> lastChannels = new();

        /// <summary>
        /// Find the sounds the game started during this frame. Every playback gets a
        /// fresh channel, so a sound whose channel differs from the one seen last frame
        /// has just been played. Runs after everything else has updated, in the same frame.
        /// </summary>
        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            if (ScreenStack == null) return;

            // Looking through everything on screen is the costly part, so it is done every
            // so often and what was found is checked on every frame. A sound comes to exist
            // with the object it belongs to, well before that object is hit, so none is
            // found too late to be placed where it was played.
            double now = Clock.CurrentTime;

            if (Math.Abs(now - soundsFoundAt) >= sounds_found_every)
            {
                soundsFoundAt = now;
                sounds.Clear();
                TreeWalk.Visit(ScreenStack, sounds);
            }

            for (int i = loops.Count - 1; i >= 0; i--)
            {
                var (sound, channel, loop) = loops[i];

                if (sound.Looping && sound.Parent != null && sound.Sample != null && ReferenceEquals(active_channel.GetValue(sound), channel))
                {
                    recordHost.LoopContinues(loop, sound.Sample);
                    continue;
                }

                recordHost.LoopEnded(loop);
                loops.RemoveAt(i);
            }

            foreach (var sound in sounds)
            {
                object channel = active_channel.GetValue(sound);
                if (channel == null) continue;
                if (lastChannels.TryGetValue(sound, out object last) && ReferenceEquals(last, channel)) continue;

                lastChannels.AddOrUpdate(sound, channel);

                if (!sound.Looping)
                {
                    recordHost.SamplePlayed(sound.Sample);
                    continue;
                }

                var started = recordHost.LoopStarted(sound.Sample);
                if (started != null) loops.Add((sound, channel, started));
            }
        }

        /// <summary>Sounds the game is repeating, each with the playback it was started with.</summary>
        private readonly List<(PoolableSkinnableSample sound, object channel, osu_replay_renderer_netcore.Audio.LoopingSound loop)> loops = new();

        private readonly List<PoolableSkinnableSample> sounds = new List<PoolableSkinnableSample>();

        private double soundsFoundAt = double.MinValue;

        /// <summary>Milliseconds between looks for new sounds; shorter than any object is on screen before it is hit.</summary>
        private const double sounds_found_every = 40;

        /// <summary>
        /// Apply <see cref="SettingOverrides"/>. Values are given as text and parsed by
        /// each setting itself, so anything the game has a setting for can be set.
        /// </summary>
        /// <returns>What is wrong with them, or null when all is well.</returns>
        private string applySettings()
        {
            var store = (System.Collections.IDictionary)typeof(osu.Framework.Configuration.ConfigManager<osu.Game.Configuration.OsuSetting>)
                .GetField("ConfigStore", BindingFlags.NonPublic | BindingFlags.Instance)
                .GetValue(LocalConfig);

            // Settings are kept between runs. Start every render from the game's defaults so
            // that the result depends only on what was asked for this time.
            foreach (object setting in store.Values)
                setting.GetType().GetMethod("SetDefault", Type.EmptyTypes)?.Invoke(setting, null);

            foreach (var (name, value) in SettingOverrides)
            {
                if (!Enum.TryParse(name, true, out osu.Game.Configuration.OsuSetting key) || !store.Contains(key))
                {
                    return $"Unknown setting: {name}";
                }

                try
                {
                    ((osu.Framework.Bindables.IParseable)store[key]).Parse(value, System.Globalization.CultureInfo.InvariantCulture);
                }
                catch (Exception e) when (e is FormatException || e is ArgumentException || e is InvalidCastException || e is OverflowException)
                {
                    return $"Setting {name} does not accept the value '{value}': {e.Message}";
                }
            }

            return null;
        }

        /// <summary>
        /// Apply <see cref="RulesetSettingOverrides"/> to the settings the given ruleset keeps for
        /// itself, after putting those back to their defaults. Each ruleset has its own set, so a
        /// name this one does not know is passed over rather than treated as a mistake.
        /// </summary>
        private void applyRulesetSettings(Ruleset ruleset)
        {
            IRulesetConfigCache cache = Dependencies.Get<IRulesetConfigCache>();

            // The rulesets' settings become readable only once the game has finished loading, some
            // frames after the replay is opened. Gameplay starts loading later still, and follows
            // the settings as they stand then.
            if (cache is osu.Framework.Graphics.Drawable loading && !loading.IsLoaded)
            {
                Schedule(() => applyRulesetSettings(ruleset));
                return;
            }

            object manager;

            try
            {
                manager = cache?.GetConfigFor(ruleset);
            }
            catch (InvalidOperationException e)
            {
                // A ruleset the game does not know keeps its own settings; nothing else depends on these.
                Console.WriteLine("The ruleset's settings could not be applied: " + e.Message);
                return;
            }

            if (manager == null) return;

            // The settings sit in ConfigManager<TSetting>, some way up from the ruleset's own class.
            Type type = manager.GetType();
            while (type != null && !(type.IsGenericType && type.GetGenericTypeDefinition() == typeof(osu.Framework.Configuration.ConfigManager<>)))
                type = type.BaseType;

            if (type?.GetField("ConfigStore", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(manager) is not System.Collections.IDictionary store) return;

            Type keys = type.GetGenericArguments()[0];

            foreach (object setting in store.Values)
                setting.GetType().GetMethod("SetDefault", Type.EmptyTypes)?.Invoke(setting, null);

            foreach (var (name, value) in RulesetSettingOverrides)
            {
                if (!Enum.TryParse(keys, name, true, out object key) || !store.Contains(key))
                {
                    Console.WriteLine($"{ruleset.ShortName} has no setting named {name}.");
                    continue;
                }

                try
                {
                    ((osu.Framework.Bindables.IParseable)store[key]).Parse(value, System.Globalization.CultureInfo.InvariantCulture);
                }
                catch (Exception e) when (e is FormatException || e is ArgumentException || e is InvalidCastException || e is OverflowException)
                {
                    Console.Error.WriteLine($"Setting {name} does not accept the value '{value}': {e.Message}");
                }
            }
        }

        /// <summary>Data folder of the installed osu!lazer, or null when there is none.</summary>
        public string LazerDataFolder { get; set; }

        /// <summary>
        /// Copy the beatmap with the given hash from the installed osu!lazer into this
        /// tool's own library, unless it is already there.
        /// </summary>
        private void ensureBeatmapFromLazer(Lazer.LazerLibrary library, string beatmapMd5)
        {
            if (string.IsNullOrEmpty(beatmapMd5)) return;

            // Played from where the installed game keeps it, when that can be done.
            if (playInPlace(library, beatmapMd5)) return;

            using var turn = DataFolder.OneAtATime();
            // Another part of this render may have brought it in while this one waited.
            refreshDatabase();

            var known = BeatmapManager.QueryBeatmap(b => b.MD5Hash == beatmapMd5);

            if (known != null)
            {
                // The database can name a beatmap whose files are gone from the store, after a
                // folder was copied in part or cleaned up. Importing it again puts them back.
                if (hasItsFiles(known)) return;

                Console.WriteLine("Files of this beatmap are missing from the data folder; fetching them again.");
            }

            using var archive = library.CreateBeatmapArchive(beatmapMd5);
            if (archive == null)
            {
                Console.Error.WriteLine($"The beatmap of this replay ({beatmapMd5}) is not in the osu!lazer library.");
                return;
            }

            Console.WriteLine("@stage Importing beatmap");
            BeatmapManager.Import(new KeptImport(archive, beatmapMd5 + ".osz")).GetAwaiter().GetResult();
            refreshDatabase();
        }

        #region Beatmaps played from the installed game's own files

        /// <summary>Looks files up in this program's store, then in the installed game's. Null until it is in use.</summary>
        private Lazer.ReadOnlyFileStore fileStore;

        /// <summary>Whether the game now reads beatmaps, and skins, through <see cref="fileStore"/>.</summary>
        private bool beatmapsInPlace, skinsInPlace;

        /// <summary>The beatmaps that are in no database of ours, only in the installed game's, by hash.</summary>
        private readonly Dictionary<string, BeatmapInfo> inPlace = new Dictionary<string, BeatmapInfo>(StringComparer.OrdinalIgnoreCase);

        private bool isInPlace(BeatmapInfo beatmap) => beatmap != null && inPlace.Values.Any(b => b.ID == beatmap.ID);

        /// <summary>
        /// The game opens a beatmap's files by their hashes, from its own file store. Here the
        /// place it looks in is widened to the installed game's file store as well, which is laid
        /// out the same way. The game's beatmap manager makes its own reader of that store and
        /// offers no way to give it another, so the reader is exchanged where it is kept.
        /// </summary>
        private void widenFileStore()
        {
            if (LazerDataFolder == null || fileStore != null) return;

            fileStore = new Lazer.ReadOnlyFileStore(Storage.GetFullPath("files"), Path.Combine(LazerDataFolder, "files"));

            try
            {
                // The skin manager hands skins the store their files are read from.
                var field = typeof(osu.Game.Skinning.SkinManager).GetField("userFiles", BindingFlags.Instance | BindingFlags.NonPublic);

                if (field == null || !field.FieldType.IsInstanceOfType(fileStore))
                    throw new InvalidOperationException("this version of the game keeps its skin files elsewhere");

                field.SetValue(SkinManager, fileStore);
                skinsInPlace = true;
            }
            catch (Exception e)
            {
                Console.WriteLine("Skins cannot be used from the osu!lazer folder directly, so they are copied instead: " + e.Message);
            }

            try
            {
                var field = typeof(BeatmapManager).GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                                                  .FirstOrDefault(f => typeof(WorkingBeatmapCache).IsAssignableFrom(f.FieldType));

                if (field?.GetValue(BeatmapManager) is not WorkingBeatmapCache original)
                    throw new InvalidOperationException("this version of the game keeps its beatmap reader elsewhere");

                var widened = new WorkingBeatmapCache(Audio.GetTrackStore(fileStore), Audio, Resources, fileStore, original.DefaultBeatmap, Host);

                field.SetValue(BeatmapManager, widened);
                beatmapsInPlace = true;
            }
            catch (Exception e)
            {
                Console.WriteLine("Beatmaps cannot be played from the osu!lazer folder directly, so they are copied instead: " + e.Message);
            }
        }

        /// <summary>
        /// Make a beatmap of the installed game known to this run without copying it: its
        /// difficulty file is read where it lies, and its set is described by the names and
        /// hashes of the files, which is all the game needs to find them.
        /// </summary>
        /// <returns>Whether the beatmap can now be played.</returns>
        private bool playInPlace(Lazer.LazerLibrary library, string beatmapMd5)
        {
            if (!beatmapsInPlace) return false;
            if (inPlace.ContainsKey(beatmapMd5)) return true;

            try
            {
                Lazer.LazerBeatmapEntry entry = library.DescribeBeatmap(beatmapMd5);
                if (entry == null || string.IsNullOrEmpty(entry.Hash)) return false;

                // Everything the beatmap is made of has to be there, or it is not worth playing from there.
                if (entry.Files.Any(f => fileStore.Locate(Lazer.ReadOnlyFileStore.NameFor(f.hash)) == null))
                {
                    Console.WriteLine("Some files of this beatmap are missing from the osu!lazer folder.");
                    return false;
                }

                Beatmap decoded;

                using (Stream stream = fileStore.GetStream(Lazer.ReadOnlyFileStore.NameFor(entry.Hash)))
                using (var reader = new osu.Game.IO.LineBufferedReader(stream))
                    decoded = osu.Game.Beatmaps.Formats.Decoder.GetDecoder<Beatmap>(reader).Decode(reader);

                BeatmapInfo info = decoded.BeatmapInfo;
                RulesetInfo ruleset = RulesetStore.GetRuleset(info.Ruleset.OnlineID);
                if (ruleset == null) return false;

                info.Ruleset = ruleset;
                info.Hash = entry.Hash;
                info.MD5Hash = beatmapMd5;
                info.Length = entry.Length;
                info.BPM = entry.Bpm;
                info.StarRating = entry.StarRating;
                info.Status = (BeatmapOnlineStatus)entry.Status;
                info.TotalObjectCount = decoded.HitObjects.Count;
                info.EndTimeObjectCount = decoded.HitObjects.Count(h => h is osu.Game.Rulesets.Objects.Types.IHasDuration);
                if (entry.OnlineId > 0) info.OnlineID = entry.OnlineId;

                var set = new BeatmapSetInfo { OnlineID = entry.SetOnlineId, Status = info.Status };

                foreach ((string name, string hash) in entry.Files)
                    set.Files.Add(new osu.Game.Models.RealmNamedFileUsage(new osu.Game.Models.RealmFile { Hash = hash }, name));

                set.Beatmaps.Add(info);
                info.BeatmapSet = set;

                inPlace[beatmapMd5] = info;
                Console.WriteLine("Playing the beatmap from the osu!lazer folder, without copying it.");
                return true;
            }
            catch (Exception e)
            {
                Console.WriteLine("The beatmap could not be played from the osu!lazer folder, so it is copied instead: " + e.Message);
                return false;
            }
        }

        /// <summary>Reads a replay, taking its beatmap from the installed game's files when it is played from there.</summary>
        private class ReplayDecoder : LegacyScoreDecoder
        {
            private readonly OsuGameRecorder game;

            public ReplayDecoder(OsuGameRecorder game)
            {
                this.game = game;
            }

            protected override Ruleset GetRuleset(int rulesetId) => game.RulesetStore.GetRuleset(rulesetId)?.CreateInstance();

            protected override WorkingBeatmap GetBeatmap(string md5Hash) =>
                game.BeatmapManager.GetWorkingBeatmap(game.inPlace.GetValueOrDefault(md5Hash) ?? game.BeatmapManager.QueryBeatmap(b => b.MD5Hash == md5Hash));
        }

        #endregion

        /// <summary>Whether a background missing from a beatmap may be fetched from the osu! website.</summary>
        public bool DownloadBackgrounds { get; set; } = true;

        /// <summary>
        /// Give a beatmap whose background picture is missing its picture back: from the installed
        /// game when that has it, otherwise from the osu! website, which serves the background of
        /// every uploaded beatmap set. The picture goes into this tool's own copy of the beatmap
        /// under the name the beatmap asks for; the installed game is left as it is.
        /// </summary>
        /// <returns>Whether the beatmap changed.</returns>
        private bool restoreBackground(BeatmapInfo beatmap)
        {
            string filename = beatmap?.Metadata.BackgroundFile;
            BeatmapSetInfo set = beatmap?.BeatmapSet;

            // A beatmap that names no background has nowhere to put one.
            if (string.IsNullOrEmpty(filename) || set == null)
            {
                if (set != null) Console.WriteLine("The beatmap names no background.");
                return false;
            }
            if (set.Files.Any(f => string.Equals(f.Filename, filename, StringComparison.OrdinalIgnoreCase))) return false;

            string source = null;

            if (LazerDataFolder != null && !isInPlace(beatmap))
            {
                try
                {
                    using var library = Lazer.LazerLibrary.Open(LazerDataFolder);
                    source = library.GetBeatmapFilePath(beatmap.MD5Hash, filename);
                }
                catch (Exception e)
                {
                    Console.Error.WriteLine("Could not look for the background in osu!lazer: " + e.Message);
                }
            }

            if (source == null && DownloadBackgrounds && set.OnlineID > 0)
                source = downloadBackground(set.OnlineID);

            if (source == null)
            {
                if (set.OnlineID <= 0) Console.WriteLine("Background missing, and the beatmap was never uploaded: nothing to fetch.");
                return false;
            }

            if (isInPlace(beatmap))
            {
                // Nothing is added to the installed game: the picture stands in under a name of its own.
                string standIn = "background-" + set.OnlineID;

                fileStore.StandIn(Lazer.ReadOnlyFileStore.NameFor(standIn), source);
                set.Files.Add(new osu.Game.Models.RealmNamedFileUsage(new osu.Game.Models.RealmFile { Hash = standIn }, filename));
                Console.WriteLine("Background restored: " + filename);
                return false;
            }

            try
            {
                using var turn = DataFolder.OneAtATime();
                using FileStream picture = File.OpenRead(source);
                BeatmapManager.AddFile(set, picture, filename);
                Console.WriteLine("Background restored: " + filename);
                return true;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("Could not add the background to the beatmap: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Fetch the background of a beatmap set from the osu! website, once: it is kept in this
        /// tool's own folder afterwards. Only the set's number is sent.
        /// </summary>
        /// <returns>Path of the picture, or null when there is none to be had.</returns>
        private string downloadBackground(int beatmapSetId)
        {
            string path = Storage.GetStorageForDirectory("backgrounds").GetFullPath($"{beatmapSetId}.jpg");
            if (File.Exists(path) && new FileInfo(path).Length > 0) return path;

            // The program that started this one has been through here already.
            if (recordHost.IsPart) return null;

            Console.WriteLine("@stage Downloading background");

            try
            {
                using var client = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(15) };
                client.DefaultRequestHeaders.UserAgent.ParseAdd("osu-replay-renderer");

                using var response = client.GetAsync($"https://assets.ppy.sh/beatmaps/{beatmapSetId}/covers/fullsize.jpg").GetAwaiter().GetResult();

                if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType?.StartsWith("image/") != true)
                {
                    Console.WriteLine($"No background online for beatmap set {beatmapSetId} ({(int)response.StatusCode}).");
                    return null;
                }

                byte[] picture = response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                if (picture.Length == 0) return null;

                // Written under another name first, so that a download cut short is never taken for a picture.
                string partial = path + ".part";
                File.WriteAllBytes(partial, picture);
                File.Move(partial, path, true);
                return path;
            }
            catch (Exception e)
            {
                Console.WriteLine("Background download failed: " + e.Message);
                return null;
            }
        }

        /// <summary>A beatmap archive (.osz) to import before the replay is opened.</summary>
        public string BeatmapImportPath { get; set; }

        /// <summary>Whether every file of a beatmap's set is in the file store.</summary>
        private bool hasItsFiles(BeatmapInfo beatmap)
        {
            var store = Storage.GetStorageForDirectory("files");

            return beatmap.BeatmapSet?.Files.All(f => store.Exists(osu.Game.Extensions.ModelExtensions.GetStoragePath(f.File))) ?? false;
        }

        private void GracefullyExit() => Exit();

        /// <summary>
        /// Imports are written from a background thread. The update thread keeps its own
        /// view of the database, which only catches up between frames, so anything
        /// queried right after an import needs this first.
        /// </summary>
        private void refreshDatabase() => Dependencies.Get<RealmAccess>().Run(realm => { realm.Refresh(); });

        /// <summary>
        /// Bring a skin over from the installed osu!lazer. Built-in skins are matched by
        /// name instead, as they have no files to copy.
        /// </summary>
        private Live<SkinInfo> importSkinFromLazer(string skinId)
        {
            if (LazerDataFolder == null || !Guid.TryParse(skinId, out Guid id)) return null;

            using var library = Lazer.LazerLibrary.Open(LazerDataFolder);

            // Used from where the installed game keeps it, when that can be done: the skin is
            // described by the names and hashes of its files, and nothing is copied.
            if (skinsInPlace)
            {
                try
                {
                    Lazer.LazerSkinFiles described = library.DescribeSkin(id);

                    if (described != null && described.Files.Count > 0 && described.Files.All(f => fileStore.Locate(Lazer.ReadOnlyFileStore.NameFor(f.hash)) != null))
                    {
                        var info = new SkinInfo
                        {
                            ID = id,
                            Name = described.Name ?? string.Empty,
                            Creator = described.Creator ?? string.Empty,
                            InstantiationInfo = described.InstantiationInfo ?? string.Empty,
                        };

                        foreach ((string file, string hash) in described.Files)
                            info.Files.Add(new osu.Game.Models.RealmNamedFileUsage(new osu.Game.Models.RealmFile { Hash = hash }, file));

                        Console.WriteLine("Using the skin from the osu!lazer folder, without copying it.");
                        return info.ToLiveUnmanaged();
                    }
                }
                catch (Exception e)
                {
                    Console.WriteLine("The skin could not be used from the osu!lazer folder, so it is copied instead: " + e.Message);
                }
            }

            using var archive = library.CreateSkinArchive(id, out string name);
            if (archive == null) return null;

            // An archive without entries is 22 bytes: just the end-of-archive record.
            if (archive.Length <= 22) return SkinManager.Query(s => s.Name == name);

            Console.WriteLine("@stage Importing skin");
            using var turn = DataFolder.OneAtATime();
            var imported = SkinManager.Import(new KeptImport(archive, name + ".osk")).GetAwaiter().GetResult();
            refreshDatabase();
            return imported;
        }

        /// <summary>
        /// An import that leaves every file where it is. The game deletes what it has imported,
        /// and even when handed a stream it looks for a file of that name in the current folder.
        /// </summary>
        private class KeptImport : ImportTask
        {
            public KeptImport(Stream stream, string filename)
                : base(stream, filename)
            {
            }

            public override void DeleteFile()
            {
            }
        }

        private Live<BeatmapSetInfo> importBeatmap(string path)
        {
            Console.WriteLine($"Importing beatmap: {path}");
            // Importing by path makes the game delete the source file afterwards;
            // handing over a stream leaves the user's file where it is.
            using var turn = DataFolder.OneAtATime();
            using var stream = File.OpenRead(path);
            var imported = BeatmapManager.Import(new KeptImport(stream, Path.GetFileName(path))).GetAwaiter().GetResult();
            refreshDatabase();
            return imported;
        }

        public OsuGameRecorder()
        {}
        
        public Live<SkinInfo> ImportSkin(string skinPath)
        {
            if (!File.Exists(skinPath)) return null;

            using var turn = DataFolder.OneAtATime();
            using var stream = File.OpenRead(skinPath);
            var skin = SkinManager.Import(new KeptImport(stream, Path.GetFileName(skinPath))).GetAwaiter().GetResult();
            return skin;
        }
        
        public void SelectSkin(Live<SkinInfo> skin)
        {
            SkinManager.CurrentSkinInfo.Value = skin;
        }

        public string GetCurrentBeatmapAudioPath()
        {
            string name = Beatmap.Value.BeatmapSetInfo.GetPathForFile(Beatmap.Value.Metadata.AudioFile);

            return fileStore?.Locate(name) ?? Storage.GetFullPath(@"files" + Path.DirectorySeparatorChar + name);
        }

        public WorkingBeatmap WorkingBeatmap { get => Beatmap.Value; }

        protected override void LoadComplete()
        {
            widenFileStore();

            Live<BeatmapSetInfo> importedSet = null;
            if (!string.IsNullOrEmpty(BeatmapImportPath))
            {
                importedSet = importBeatmap(BeatmapImportPath);
                if (importedSet == null)
                {
                    recordHost.Fail("The beatmap file could not be imported; it may be damaged.");
                    return;
                }
            }

            Score score;
            ScoreInfo scoreInfo = null;
            switch (ReplayViewType)
            {
                case "local":
                    scoreInfo = ScoreManager.Query(v => v.ID == ReplayOfflineScoreID);
                    if (scoreInfo == null)
                    {
                        recordHost.Fail($"Replay {ReplayOfflineScoreID} is not in this program's own library.");
                        return;
                    }
                    score = ScoreManager.GetScore(scoreInfo);
                    break;
                case "online":
                    scoreInfo = ScoreManager.Query(v => v.OnlineID == ReplayOnlineScoreID);
                    if (scoreInfo == null)
                    {
                        recordHost.Fail($"The replay with online ID {ReplayOnlineScoreID} is not in this program's own library.");
                        return;
                    }
                    score = ScoreManager.GetScore(scoreInfo);
                    break;
                case "auto":
                    var ruleset = new OsuRuleset();

                    // With an imported archive and no usable ID, play its hardest difficulty.
                    var beatmapInfo = importedSet != null && ReplayAutoBeatmapID <= 0
                        ? importedSet.PerformRead(set => set.Beatmaps.OrderByDescending(b => b.StarRating).First().Detach())
                        : BeatmapManager.QueryBeatmap(v => v.OnlineID == ReplayAutoBeatmapID);
                    if (beatmapInfo == null)
                    {
                        recordHost.Fail($"Beatmap {ReplayAutoBeatmapID} is not in this program's own library.");
                        return;
                    }

                    var working = BeatmapManager.GetWorkingBeatmap(beatmapInfo);
                    var beatmap = working.GetPlayableBeatmap(ruleset.RulesetInfo, new[] { ruleset.GetAutoplayMod() });
                    score = ruleset.GetAutoplayMod().CreateScoreFromReplayData(beatmap, new[] { ruleset.GetAutoplayMod() });
                    score.ScoreInfo.BeatmapInfo = beatmapInfo;
                    score.ScoreInfo.Mods = new[] { ruleset.GetAutoplayMod() };
                    score.ScoreInfo.Ruleset = ruleset.RulesetInfo;
                    break;
                case "testmap":
                    // The layout editor's own map, played by the game itself.
                    // For another mode it is turned into that mode's notes, as any osu! map can be.
                    Ruleset testRuleset = RulesetStore.AvailableRulesets.FirstOrDefault(r => r.ShortName == HudEditRuleset)?.CreateInstance() ?? new OsuRuleset();
                    var testAutoplay = testRuleset.GetAutoplayMod();

                    testWorking = HUD.TestMap.Create(Audio, testRuleset is OsuRuleset);
                    score = testAutoplay.CreateScoreFromReplayData(testWorking.GetPlayableBeatmap(testRuleset.RulesetInfo, new[] { testAutoplay }), new[] { testAutoplay });
                    score.ScoreInfo.BeatmapInfo = testWorking.BeatmapInfo;
                    score.ScoreInfo.Mods = new[] { testAutoplay };
                    score.ScoreInfo.Ruleset = testRuleset.RulesetInfo;
                    break;
                case "lazer":
                    using (var library = Lazer.LazerLibrary.Open(LazerDataFolder))
                    {
                        ReplayFileLocation = library.GetReplayPath(ReplayOfflineScoreID);

                        if (ReplayFileLocation != null)
                        {
                            ensureBeatmapFromLazer(library, Lazer.LazerLibrary.ReadReplayBeatmapHash(ReplayFileLocation));
                            lazerUserId = library.GetScoreUserId(ReplayOfflineScoreID);
                        }
                    }

                    // Not until the library is closed: this ends the program, and the library may have a copy to clear away.
                    if (ReplayFileLocation == null)
                    {
                        recordHost.Fail("osu!lazer no longer has the file of this replay. Refreshing the list shows what it has.");
                        return;
                    }

                    goto case "file";

                case "file":
                    // A replay only names its beatmap by hash; fetch it from the installed game when possible.
                    if (ReplayViewType == "file" && LazerDataFolder != null)
                    {
                        using var library = Lazer.LazerLibrary.Open(LazerDataFolder);
                        ensureBeatmapFromLazer(library, Lazer.LazerLibrary.ReadReplayBeatmapHash(ReplayFileLocation));
                    }

                    // ReplayFileLocation is already checked at CLI stage
                    using (FileStream stream = new(ReplayFileLocation, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        var decoder = new ReplayDecoder(this);
                        try
                        {
                            // The decoder already resolves the beatmap by its hash.
                            score = decoder.Parse(stream);
                        }
                        catch (LegacyScoreDecoder.BeatmapNotFoundException e)
                        {
                            recordHost.Fail("The beatmap of this replay was not found. It has to be in osu!lazer, or be given as an .osz file.", e);
                            return;
                        }
                        catch (Exception e)
                        {
                            recordHost.Fail("The replay file could not be read; it may be damaged.", e);
                            return;
                        }
                    }
                    break;
                default: throw new Exception($"Unknown type {ReplayViewType}");
            }

            if (score == null)
            {
                recordHost.Fail("The replay could not be opened: its file is missing.");
                return;
            }

            if (ModsOverride.Count > 0)
            {
                List<Mod> mods = new();
                foreach (var mod in score.ScoreInfo.Ruleset.CreateInstance().AllMods)
                {
                    if (mod is Mod mm && ModsOverride.Any(v => v.StartsWith("acronyms:") ? v[9..] == mod.Acronym : v == mod.Name)) mods.Add(mm);
                }
                score.ScoreInfo.Mods = mods.ToArray();
            }

            LoadViewer(score);
        }

        /// <summary>The player's number on the website as the installed game recorded it, if it did.</summary>
        private int lazerUserId;

        /// <summary>
        /// The osu! account, by name or number, whose picture and flag go with plays that name no
        /// account: ones made signed out or in a client that is not connected. Null for none.
        /// </summary>
        public string OfflineProfile { get; set; }

        /// <summary>
        /// Find out who the player is on the osu! website and, when an API application was
        /// given, how the beatmap's leaderboard stands. All of it is optional: whatever fails
        /// is reported and left out, and the video is made without it.
        /// </summary>
        /// <param name="api">What answers for the website, or null when it is not to be asked.</param>
        private void gatherOnlineData(Score score, BeatmapInfo beatmap, Online.OsuApi api)
        {
            Online.OnlineContext.Player = null;
            Online.OnlineContext.PlayerAssigned = false;
            Online.OnlineContext.Leaderboard = null;
            Online.OnlineContext.Status = beatmap.Status == BeatmapOnlineStatus.None || beatmap.Status == BeatmapOnlineStatus.LocallyModified ? null : beatmap.Status;

            APIUser player = score.ScoreInfo.User;
            int userId = player.OnlineID > 1 ? player.OnlineID : lazerUserId;
            string ruleset = score.ScoreInfo.Ruleset.ShortName;

            if (api != null)
            {
                Console.WriteLine("@stage Fetching online data");

                try
                {
                    int beatmapId = beatmap.OnlineID;

                    if (beatmapId <= 0 || Online.OnlineContext.Status == null)
                    {
                        var found = api.LookupBeatmap(beatmap.MD5Hash);

                        if (found != null)
                        {
                            beatmapId = found.OnlineID;
                            Online.OnlineContext.Status = found.Status;
                        }
                    }

                    if (beatmapId > 0)
                    {
                        bool stable = Stable.StablePlay.Active;
                        var scores = api.GetScores(beatmapId, ruleset, stable);

                        if (stable)
                        {
                            // Each goes by the score it had in stable from here on.
                            foreach (var entry in scores)
                                entry.TotalScore = entry.LegacyTotalScore ?? entry.TotalScore;

                            scores = scores.OrderByDescending(s => s.TotalScore).ToList();
                        }

                        Online.OnlineContext.Leaderboard = scores;
                        Console.WriteLine($"Leaderboard: {scores.Count} scores{(stable ? ", of those made in osu!stable" : "")}.");
                    }
                    else
                        Console.WriteLine("Leaderboard: the beatmap is not on the osu! website.");

                    // Who made a play is told by a number only: the account's, which the replay holds when
                    // it was made signed in, or the one the website gave the play itself. The name in a
                    // replay is whatever was typed in, and the website may well have someone else of it.
                    var board = Online.OnlineContext.Leaderboard;
                    long onlineId = score.ScoreInfo.OnlineID, legacyId = score.ScoreInfo.LegacyOnlineID;

                    // The leaderboard already describes the player when the play, or another of theirs, is on it.
                    APIUser known = userId > 1
                        ? board?.Select(s => s.User).FirstOrDefault(u => u != null && u.OnlineID == userId)
                        : board?.FirstOrDefault(s => (onlineId > 0 && s.ID == (ulong)onlineId) || (legacyId > 0 && s.LegacyScoreId == (ulong)legacyId))?.User;

                    if (known != null)
                    {
                        userId = known.OnlineID;
                        player = known;
                    }
                }
                catch (Exception e)
                {
                    Console.Error.WriteLine("Online data could not be fetched: " + e.Message);
                }
            }

            // A play that names no account goes with the one chosen for such plays, but stays its own:
            // it keeps the name it was made under, and none of that account's scores are taken for it.
            if (userId <= 1 && !string.IsNullOrWhiteSpace(OfflineProfile) && chosenProfile(api, ruleset) is APIUser chosen)
            {
                userId = chosen.OnlineID;
                player = new APIUser { Id = chosen.OnlineID, Username = player.Username, CountryCode = chosen.CountryCode, AvatarUrl = chosen.AvatarUrl };
                Online.OnlineContext.PlayerAssigned = true;
            }

            if (userId > 1)
            {
                // The game finds the avatar itself once it knows which user this is.
                if (player.OnlineID != userId)
                    player = new APIUser { Id = userId, Username = player.Username, CountryCode = player.CountryCode };

                score.ScoreInfo.User = player;
                Online.OnlineContext.Player = player;
            }

            Console.WriteLine($"Player: {player.Username} (id {userId}); beatmap status: {Online.OnlineContext.Status?.ToString() ?? "unknown"}.");
        }

        /// <summary>The account chosen for plays that name none, or null when it cannot be found.</summary>
        private APIUser chosenProfile(Online.OsuApi api, string ruleset)
        {
            string profile = OfflineProfile.Trim();
            bool byNumber = int.TryParse(profile, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int id) && id > 1;

            if (api != null)
            {
                try
                {
                    APIUser found = byNumber ? api.GetUser(id, ruleset) : api.LookupUser(profile, ruleset);

                    if (found != null)
                        return found;

                    Console.WriteLine($"The profile for plays without an account: osu! has no user {profile}.");
                    return null;
                }
                catch (Exception e)
                {
                    Console.Error.WriteLine("The profile for plays without an account could not be fetched: " + e.Message);
                }
            }
            else if (!byNumber)
                Console.WriteLine("The profile for plays without an account is given by name, which takes an osu! API application to look up. Its number works without one.");

            // The picture is found by the number alone.
            return byNumber ? new APIUser { Id = id } : null;
        }

        [Resolved]
        private FrameworkConfigManager config { get; set; }

        /// <summary>The layout editor's map, which is in no database.</summary>
        private WorkingBeatmap testWorking;

        private void LoadViewer(Score score)
        {
            

            Console.WriteLine("@stage Loading");

            Stable.StablePlay.Begin(score.ScoreInfo, ReplayViewType is "file" or "lazer" ? ReplayFileLocation : null);

            // Apply some stuffs
            config.SetValue(FrameworkSetting.ConfineMouseMode, ConfineMouseMode.Never);
            Audio.Balance.Value = 0;

            string wrongSetting = applySettings();

            if (wrongSetting != null)
            {
                recordHost.Fail(wrongSetting);
                return;
            }
            
            
            ScreenStack = new RecorderScreenStack();
            LoadComponent(ScreenStack);
            Add(ScreenStack);
            
            var rulesetInfo = score.ScoreInfo.Ruleset;
            Ruleset.Value = rulesetInfo;
            applyRulesetSettings(rulesetInfo.CreateInstance());

            var working = testWorking;

            if (working == null)
            {
                // The website is asked once for the whole video, by the first program, which by
                // then has also added a missing background.
                var answers = recordHost.IsPart ? recordHost.AwaitAnswers() : null;
                if (recordHost.IsPart) refreshDatabase();

                // One played from the installed game's files is in no database of ours. And one
                // that another part has brought in again meanwhile, now that it has a background,
                // is not found either, but can still be played.
                BeatmapInfo find() => BeatmapManager.QueryBeatmap(b => b.ID == score.ScoreInfo.BeatmapInfo.ID) ?? score.ScoreInfo.BeatmapInfo;

                var beatmap = find();

                if (restoreBackground(beatmap))
                {
                    refreshDatabase();
                    beatmap = find();
                }

                using (Online.OsuApi api = !recordHost.IsPart ? Online.OsuApi.FromEnvironment() : answers != null ? new Online.OsuApi(answers) : null)
                {
                    gatherOnlineData(score, beatmap, api);
                    recordHost.ShareAnswers(api?.Answers);
                }

                working = BeatmapManager.GetWorkingBeatmap(beatmap, true);

                // A beatmap that cannot be read comes back empty, and the player would leave
                // at once with nothing to say why; better to stop here and say it.
                if (working.Beatmap.HitObjects.Count == 0)
                {
                    recordHost.Fail("The beatmap could not be read: its file is missing from the data folder or holds no notes. Deleting the 'data' folder beside the program makes it fetch everything afresh.");
                    return;
                }
            }

            Beatmap.Value = working;
            SelectedMods.Value = score.ScoreInfo.Mods;
            
            // The layout editor writes no audio, and only the first of a video's parts places the
            // song: an hour of it takes more than a gigabyte, which is not to be held by each.
            bool placesSong = !HudEditMode && !recordHost.IsPart;
            if (placesSong) Console.WriteLine("Decoding audio...");
            DecodedAudio = !placesSong ? null : FFmpegAudioDecoder.Decode(GetCurrentBeatmapAudioPath());
            recordHost.AudioTrack = DecodedAudio;

            Player = new RecorderReplayPlayer(score)
            {
                HideOverlays = HideOverlaysInPlayer
            };

            if (!string.IsNullOrEmpty(Skin))
            {
                Live<SkinInfo> skin;
                if (SkinActionType == SkinAction.Import)
                {
                    skin = ImportSkin(Skin);
                }
                else if (SkinActionType == SkinAction.Lazer)
                {
                    skin = importSkinFromLazer(Skin);
                }
                else
                {
                    Logger.Log($"Using skin {Skin}");
                    skin = SkinManager.Query(c => c.Name == Skin);
                }

                if (skin is null)
                {
                    recordHost.Fail($"The skin was not found: {Skin}");
                    return;
                }
                SelectSkin(skin);
            }
            
            RecorderReplayPlayerLoader loader = new RecorderReplayPlayerLoader(Player) { IntroSeconds = IntroSeconds, SoundsFrom = CardSounds ? Resources : null };
            ScreenStack.Push(loader);
            ScreenStack.ScreenPushed += ScreenStack_ScreenPushed;

            // The game leaves a play it cannot start, and with it the last screen there is.
            ScreenStack.ScreenExited += (_, next) =>
            {
                if (next != null || HudEditMode || recordHost.Finishing) return;

                string[] unknown = SelectedMods.Value.OfType<UnknownMod>().Select(m => m.OriginalAcronym).ToArray();

                recordHost.Fail(unknown.Length > 0
                    ? $"The play uses a mod this version does not know: {string.Join(", ", unknown)}."
                    : "The game could not start this play: the beatmap may not work in its game mode.");
            };
        }

        private void ScreenStack_ScreenPushed(IScreen lastScreen, IScreen newScreen)
        {
            Console.WriteLine("screen push: " + newScreen.GetType());
            ScreenStack.Parallax = 0.0f;

            if (newScreen is RecorderReplayPlayer)
            {
                var capturingHost = recordHost;
                // Song length at the played speed, plus lead-in and the results screen.
                double rate = osu.Game.Utils.ModUtils.CalculateRateWithMods(SelectedMods.Value);
                double length = Math.Min(Beatmap.Value.BeatmapInfo.Length, Player.FailedAfter ?? double.MaxValue);
                double seconds = length / 1000.0 / Math.Max(rate, 0.01) + 3 + ResultsScreenSeconds + (IntroSeconds > 0 ? IntroSeconds + 1.6 : 0);
                capturingHost.ExpectedFrames = (long)(seconds * capturingHost.FrameRate);

                capturingHost.StartCapture();

                // Mods that change the speed as the song goes on are played in one part: how
                // far the song has got would come out slightly differently in long steps.
                capturingHost.StartParts(seconds, !SelectedMods.Value.Any(m => m is osu.Game.Rulesets.Mods.ModTimeRamp || m is osu.Game.Rulesets.Mods.ModAdaptiveSpeed));
            }

            if (newScreen is ResultsScreen)
            {
                if (newScreen is RecorderResultsScreen shown)
                {
                    shown.Seconds = ResultsScreenSeconds;
                    shown.StartedAt = Time.Current;
                }

                if (CardSounds && ResultsScreenSeconds > 0 && newScreen is RecorderResultsScreen results)
                {
                    var sound = osu_replay_renderer_netcore.Audio.ResultsSound.Create(Resources, results.Rank, recordHost.CardVolume, ResultsScreenSeconds);

                    if (sound != null)
                    {
                        recordHost.PlaceSound(sound);
                        results.HasSound = true;
                    }
                    else
                        Console.WriteLine("The sound of the results card could not be made: the game's results sounds are not as expected.");
                }

                Scheduler.AddDelayed(() =>
                {
                    recordHost.FinishRecording();
                    GracefullyExit();
                }, ResultsScreenSeconds * 1000);
            }
        }

    }

    internal enum SkinAction
    {
        Import,
        Select,
        Lazer
    }
}
