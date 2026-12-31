using osu_replay_renderer_netcore.CLI;
using osu_replay_renderer_netcore.CustomHosts;
using System;
using System.Globalization;
using System.IO;

namespace osu_replay_renderer_netcore
{
    public static class Program
    {
        /// <summary>
        /// Name of the data folder this tool keeps its beatmaps, skins and scores in.
        /// Deliberately not "osu": opening the real osu!lazer database with a different
        /// game version can upgrade it in a way the installed game can no longer read.
        /// </summary>
        public const string STORAGE_NAME = DataFolder.NAME;

        /// <summary>
        /// Render a replay to a video file, or list the installed game's library.
        /// </summary>
        /// <returns>0 when the request was carried out, 1 when the arguments were rejected, 2 when rendering did not complete.</returns>
        /// <summary>
        /// The game learns which rulesets there are from the ruleset libraries it finds as files
        /// beside it, or already loaded. Packed into a single program there are no such files,
        /// and a library is only loaded when something of it is first used; so with a new
        /// database the game would find no rulesets at all. Naming a type of each loads them.
        /// </summary>
        private static readonly System.Reflection.Assembly[] rulesets =
        {
            typeof(osu.Game.Rulesets.Osu.OsuRuleset).Assembly,
            typeof(osu.Game.Rulesets.Taiko.TaikoRuleset).Assembly,
            typeof(osu.Game.Rulesets.Catch.CatchRuleset).Assembly,
            typeof(osu.Game.Rulesets.Mania.ManiaRuleset).Assembly,
        };

        public static int Main(string[] args)
        {
            GC.KeepAlive(rulesets);

            try
            {
                // Song titles are frequently not representable in the console's default code page.
                Console.OutputEncoding = System.Text.Encoding.UTF8;
            }
            catch (IOException)
            {
                // No console attached; nothing to configure.
            }

            OptionDescription alwaysYes;
            OptionDescription modOverride;
            OptionDescription query;

            OptionDescription generalHelp;
            OptionDescription generalView;

            OptionDescription recordOutput;
            OptionDescription recordResolution;
            OptionDescription recordFPS;
            OptionDescription recordAudioOutput;
            OptionDescription recordJpegMode;
            OptionDescription resultsSeconds;
            OptionDescription introSeconds;
            OptionDescription noBackgroundDownload;

            OptionDescription ffmpegPath;
            OptionDescription ffmpegPreset;
            OptionDescription ffmpegFramesBlending;
            OptionDescription ffmpegMotionInterpolation;
            OptionDescription motionBlurFrames;
            OptionDescription ffmpegVideoEncoder;
            OptionDescription ffmpegBitrate;

            OptionDescription experimental;
            OptionDescription overrideOverlayOptions;
            OptionDescription applySkin;
            OptionDescription gameSetting;
            OptionDescription rulesetSetting;
            OptionDescription hudEdit;
            OptionDescription hudEditRuleset;
            OptionDescription noKeyHistory;
            OptionDescription keyHistorySide;
            OptionDescription noHitErrorBar;
            OptionDescription noScorePanel;
            OptionDescription noCardSounds;
            OptionDescription noStableStyle;
            OptionDescription leaderboardByPp;
            OptionDescription offlineProfile;
            OptionDescription musicVolume;
            OptionDescription hitSoundVolume;
            OptionDescription cardVolume;
            OptionDescription test;
            OptionDescription importBeatmap;
            OptionDescription lazerDirectory;
            OptionDescription listJson;

            CommandLineProcessor cli = new()
            {
                Options = new[]
                {
                    // General
                    alwaysYes = new()
                    {
                        Name = "Always Yes",
                        Description = "Always answer yes to all prompts. Similar to 'command | yes'",
                        DoubleDashes = new[] { "yes" }
                    },
                    modOverride = new()
                    {
                        Name = "Mod Override",
                        Description = "Override Mod(s). You can use 'no-mod' or 'acronyms:NM' to clear all mods",
                        DoubleDashes = new[] { "mod-override" },
                        SingleDash = new[] { "MOD" },
                        Parameters = new[] { "<Mod Name/acronyms:AC>" }
                    },
                    query = new()
                    {
                        Name = "Query",
                        Description = "Find something in the help index",
                        DoubleDashes = new[] { "query" },
                        SingleDash = new[] { "q" },
                        Parameters = new[] { "Keyword" }
                    },
                    generalView = new()
                    {
                        Name = "Replay",
                        Description = "The replay to render. Always required, except with --list-json",
                        DoubleDashes = new[] { "view" },
                        SingleDash = new[] { "view", "i" },
                        Parameters = new[] { "Type (lazer/local/online/file/auto)", "Score GUID/Beatmap ID (auto)/File.osr" }
                    },
                    generalHelp = new()
                    {
                        Name = "Help Index",
                        Description = "View help with details",
                        DoubleDashes = new[] { "help" },
                        SingleDash = new[] { "h" }
                    },
                    new()
                    {
                        Name = "Record Mode",
                        Description = "Accepted for compatibility; rendering to a file is the only mode",
                        DoubleDashes = new[] { "record" },
                        SingleDash = new[] { "R" }
                    },

                    // Output
                    recordOutput = new()
                    {
                        Name = "Output",
                        Description = "The video file to write",
                        DoubleDashes = new[] { "record-output" },
                        SingleDash = new[] { "O" },
                        Parameters = new[] { "Output = osu-replay.mp4" },
                        ProcessedParameters = new[] { "osu-replay.mp4" }
                    },
                    recordAudioOutput = new()
                    {
                        Name = "Audio Output",
                        Description = "Where the intermediate audio is written (always RIFF Wave)",
                        DoubleDashes = new[] { "record-audio", "record-audio-output" },
                        SingleDash = new[] { "AO" },
                        Parameters = new[] { "Output = <--record-output>.wav" }
                    },
                    recordResolution = new()
                    {
                        Name = "Resolution",
                        Description = "Set the output resolution",
                        DoubleDashes = new[] { "record-resolution" },
                        SingleDash = new[] { "RSL" },
                        Parameters = new[] { "Width = 1280", "Height = 720" },
                        ProcessedParameters = new[] { "1280", "720" }
                    },
                    recordFPS = new()
                    {
                        Name = "FPS",
                        Description = "Set the output FPS",
                        DoubleDashes = new[] { "record-fps" },
                        SingleDash = new[] { "FPS" },
                        Parameters = new[] { "FPS = 60" },
                        ProcessedParameters = new[] { "60" }
                    },
                    recordJpegMode = new()
                    {
                        Name = "Jpeg Output Mode",
                        Description = "Send Jpeg data to FFmpeg process instead of raw pixels",
                        DoubleDashes = new[] { "jpeg" },
                        SingleDash = new[] { "JPG" }
                    },
                    introSeconds = new()
                    {
                        Name = "Intro Duration",
                        Description = "Seconds to show the song's details (difficulty settings, BPM, length) before gameplay. 0 leaves the intro out",
                        DoubleDashes = new[] { "intro-seconds" },
                        Parameters = new[] { "Seconds = 0" },
                        ProcessedParameters = new[] { "0" }
                    },
                    resultsSeconds = new()
                    {
                        Name = "Results Screen Duration",
                        Description = "Seconds of the results screen to include at the end. 0 ends the video when the results screen appears",
                        DoubleDashes = new[] { "results-seconds" },
                        Parameters = new[] { "Seconds = 5" },
                        ProcessedParameters = new[] { "5" }
                    },

                    // FFmpeg options
                    ffmpegPath = new()
                    {
                        Name = "FFmpeg Location",
                        Description = "The FFmpeg program to use. Without this, one next to this program or on the PATH is used",
                        DoubleDashes = new[] { "ffmpeg-path" },
                        Parameters = new[] { "ffmpeg.exe" }
                    },
                    ffmpegPreset = new()
                    {
                        Name = "FFmpeg H264 Encoding Preset",
                        Description = "Set the FFmpeg H264 Encoding preset",
                        DoubleDashes = new[] { "ffmpeg-preset" },
                        SingleDash = new[] { "FPR" },
                        Parameters = new[] { "Preset = slow" },
                        ProcessedParameters = new[] { "slow" }
                    },
                    ffmpegFramesBlending = new()
                    {
                        Name = "Motion Blur Quality",
                        Description = "Motion blur: draw this many frames for every frame of the video and blend them. 1 turns it off; rendering takes about this many times longer",
                        DoubleDashes = new[] { "motion-blur", "ffmpeg-frames-blending" },
                        SingleDash = new[] { "FBL" },
                        Parameters = new[] { "Blending = 1" },
                        ProcessedParameters = new[] { "1" }
                    },
                    noBackgroundDownload = new()
                    {
                        Name = "No Background Download",
                        Description = "Do not fetch a beatmap's missing background picture from the osu! website",
                        DoubleDashes = new[] { "no-background-download" }
                    },
                    motionBlurFrames = new()
                    {
                        Name = "Motion Blur Length",
                        Description = "Motion blur: how many of the drawn frames go into one video frame. Defaults to one and a half times the motion blur quality; lower is a shorter blur, higher a longer one",
                        DoubleDashes = new[] { "motion-blur-frames" },
                        Parameters = new[] { "Frames = 0" },
                        ProcessedParameters = new[] { "0" }
                    },
                    ffmpegMotionInterpolation = new()
                    {
                        Name = "FFmpeg Motion Interpolation",
                        Description = "Use motion interpolation to create smooth transition",
                        DoubleDashes = new[] { "ffmpeg-minterpolation" },
                        SingleDash = new[] { "FMI" }
                    },
                    ffmpegVideoEncoder = new()
                    {
                        Name = "FFmpeg Video Encoder",
                        Description = "Set video encoder for FFmpeg. 'ffmpeg -encoders' for the list",
                        DoubleDashes = new[] { "ffmpeg-encoder" },
                        SingleDash = new[] { "FENC" },
                        Parameters = new[] { "Encoder = libx264" },
                        ProcessedParameters = new[] { "libx264" }
                    },
                    ffmpegBitrate = new()
                    {
                        Name = "FFmpeg Global Quality",
                        Description = "Set the max bitrate for output video",
                        DoubleDashes = new[] { "ffmpeg-bitrate" },
                        SingleDash = new[] { "FQ" },
                        Parameters = new[] { "Bitrate = 100M" },
                        ProcessedParameters = new[] { "100M" }
                    },

                    // Look and sound
                    gameSetting = new()
                    {
                        Name = "Game Setting",
                        Description = "Set one of osu!lazer's own settings by name, such as 'DimLevel 0.8' or 'HUDVisibilityMode Never'. Can be repeated",
                        DoubleDashes = new[] { "setting" },
                        Parameters = new[] { "Name", "Value" }
                    },
                    noKeyHistory = new()
                    {
                        Name = "No Key History",
                        Description = "Leave out the rows that show each key's presses as tiles",
                        DoubleDashes = new[] { "no-key-history" }
                    },
                    keyHistorySide = new()
                    {
                        Name = "Key History Side",
                        Description = "Which side of the screen the key rows are made for: right (names at the right, tiles drifting left) or left (the mirror image). Each has its own place in the HUD layout. One for each mode can be given, as in 'osu=right,taiko=left'",
                        DoubleDashes = new[] { "key-history-side" },
                        Parameters = new[] { "Side = right" },
                        ProcessedParameters = new[] { "right" }
                    },
                    noHitErrorBar = new()
                    {
                        Name = "No Hit Error Bar",
                        Description = "Leave out the strip with the combo, hit error bar, unstable rate and pp, and keep the game's own hit error meters",
                        DoubleDashes = new[] { "no-hit-error-bar" }
                    },
                    noCardSounds = new()
                    {
                        Name = "No Card Sounds",
                        Description = "Leave out the sounds that go with the intro and results cards",
                        DoubleDashes = new[] { "no-card-sounds", "no-results-sound" }
                    },
                    leaderboardByPp = new()
                    {
                        Name = "Leaderboard By PP",
                        Description = "Put the leaderboards, during play and on the results card, in order of performance points instead of score",
                        DoubleDashes = new[] { "leaderboard-by-pp" }
                    },
                    offlineProfile = new()
                    {
                        Name = "Offline Profile",
                        Description = "The osu! account whose picture and flag go with plays that name no account, such as ones made offline. By name, which takes an osu! API application, or by number",
                        DoubleDashes = new[] { "offline-profile" },
                        Parameters = new[] { "Name or number" }
                    },
                    noScorePanel = new()
                    {
                        Name = "No Score Panel",
                        Description = "Leave out the progress bar, score, accuracy and rank at the top of the screen",
                        DoubleDashes = new[] { "no-score-panel" }
                    },
                    noStableStyle = new()
                    {
                        Name = "No Stable Style",
                        Description = "Show a play made in osu!stable as osu!lazer does: with lazer's score, on lazer's leaderboard and with the Classic mod",
                        DoubleDashes = new[] { "no-stable-style" }
                    },
                    hudEdit = new()
                    {
                        Name = "HUD Layout Editor",
                        Description = "Instead of rendering, play the replay in a window where the renderer's own HUD pieces can be dragged to where they should be. The layout is kept for later renders",
                        DoubleDashes = new[] { "hud-edit" }
                    },
                    hudEditRuleset = new()
                    {
                        Name = "HUD Layout Editor Ruleset",
                        Description = "The mode whose layout the editor opens: osu, taiko, fruits or mania. Each has its own",
                        DoubleDashes = new[] { "hud-edit-ruleset" },
                        Parameters = new[] { "Ruleset = osu" },
                        ProcessedParameters = new[] { "osu" }
                    },
                    rulesetSetting = new()
                    {
                        Name = "Ruleset Setting",
                        Description = "Set one of the replay's ruleset's own settings by name, e.g. SnakingOutSliders false. Ignored by rulesets without that setting. Can be given more than once",
                        DoubleDashes = new[] { "ruleset-setting" },
                        Parameters = new[] { "Name", "Value" }
                    },
                    musicVolume = new()
                    {
                        Name = "Music Volume",
                        Description = "Loudness of the song in the video, in percent",
                        DoubleDashes = new[] { "volume-music" },
                        Parameters = new[] { "Percent = 100" },
                        ProcessedParameters = new[] { "100" }
                    },
                    hitSoundVolume = new()
                    {
                        Name = "Hit Sound Volume",
                        Description = "Loudness of hit sounds in the video, in percent",
                        DoubleDashes = new[] { "volume-hitsounds", "volume-effects" },
                        Parameters = new[] { "Percent = 100" },
                        ProcessedParameters = new[] { "100" }
                    },
                    cardVolume = new()
                    {
                        Name = "Card Volume",
                        Description = "Loudness of the sounds that go with the intro and results cards, in percent",
                        DoubleDashes = new[] { "volume-cards" },
                        Parameters = new[] { "Percent = 100" },
                        ProcessedParameters = new[] { "100" }
                    },
                    overrideOverlayOptions = new()
                    {
                        Name = "Hide Player Overlays",
                        Description = "Hide the replay controls and skip prompt. On unless set to false",
                        DoubleDashes = new[] { "overlay-override" },
                        SingleDash = new[] { "overlay" },
                        Parameters = new[] { "true/false" }
                    },
                    applySkin = new()
                    {
                        Name = "Select Skin",
                        Description = "Select a skin to use in replay",
                        DoubleDashes = new[] { "skin" },
                        SingleDash = new[] { "skin", "s" },
                        Parameters = new[] { "Type (import/select/lazer)", "Skin name/File.osk/Skin GUID (lazer)" }
                    },

                    // Sources
                    importBeatmap = new()
                    {
                        Name = "Import Beatmap",
                        Description = "Import a beatmap archive before opening the replay. With '--view auto 0' the hardest difficulty of this archive is played",
                        DoubleDashes = new[] { "beatmap" },
                        SingleDash = new[] { "b" },
                        Parameters = new[] { "File.osz" }
                    },
                    lazerDirectory = new()
                    {
                        Name = "osu!lazer Data Folder",
                        Description = "Folder of the installed osu!lazer to read replays, beatmaps and skins from. Found automatically when omitted",
                        DoubleDashes = new[] { "lazer-dir" },
                        Parameters = new[] { "Folder" }
                    },
                    listJson = new()
                    {
                        Name = "List Library As JSON",
                        Description = "Write the replays and skins of the installed osu!lazer to a JSON file, then exit",
                        DoubleDashes = new[] { "list-json" },
                        Parameters = new[] { "Output.json" }
                    },

                    // Misc
                    experimental = new()
                    {
                        Name = "Experimental Toggle",
                        Description = "Toggle experimental feature",
                        DoubleDashes = new[] { "experimental" },
                        SingleDash = new[] { "experimental" },
                        Parameters = new[] { "Flag" }
                    },
                    test = new()
                    {
                        Name = "Test Mode",
                        Description = "Test various stuffs (offline audio mixing for now)",
                        DoubleDashes = new[] { "test" },
                        Parameters = new[] { "Test Type (see SimpleTest.cs)" }
                    }
                }
            };

            var game = new OsuGameRecorder();
            modOverride.OnOptions += (args) => { game.ModsOverride.Add(args[0]); };
            experimental.OnOptions += (args) => { game.ExperimentalFlags.Add(args[0]); };
            gameSetting.OnOptions += (args) => { game.SettingOverrides.Add((args[0], args[1])); };
            rulesetSetting.OnOptions += (args) => { game.RulesetSettingOverrides.Add((args[0], args[1])); };
            test.OnOptions += (args) => { SimpleTest.ExecuteTest(args[0]); };
            ReplayRecordGameHost host;

            try
            {
                cli.ProcessOptionsAndFilter(args);
                if (test.Triggered) return 0;
                game.OfflineProfile = offlineProfile.Triggered ? offlineProfile[0] : null;
                game.LazerDataFolder = Lazer.LazerLocator.Find(lazerDirectory.Triggered ? lazerDirectory[0] : null);

                if (listJson.Triggered)
                {
                    if (game.LazerDataFolder == null) throw new CLIException
                    {
                        Cause = "osu!lazer",
                        DisplayMessage = "No osu!lazer data folder was found",
                        Suggestions = new[] { "Pass its location with --lazer-dir <Folder>" }
                    };

                    using var library = Lazer.LazerLibrary.Open(game.LazerDataFolder);
                    var listing = library.CreateListing();
                    File.WriteAllText(listJson[0], System.Text.Json.JsonSerializer.Serialize(listing));
                    Console.WriteLine($"Listed {listing.Scores.Count} replays and {listing.Skins.Count} skins from {listing.DataFolder}");
                    return 0;
                }

                if (args.Length == 0 || generalHelp.Triggered)
                {
                    Console.WriteLine("Usage:");
                    Console.WriteLine("  osu-replay-renderer --view <Type> <Replay> --record-output <Video.mp4> [options...]");
                    Console.WriteLine();
                    cli.PrintHelp(generalHelp.Triggered, query.Triggered ? query[0] : null);
                    return 0;
                }

                // The layout editor plays its own map.
                if (hudEdit.Triggered)
                    game.ReplayViewType = "testmap";
                else
                {
                if (!generalView.Triggered) throw new CLIException
                {
                    Cause = "General Problem",
                    DisplayMessage = "--view must be present",
                    Suggestions = new[] { "Add --view <Type> <ID/Path> to your command" }
                };

                string path = generalView[1];
                bool isValidInteger = long.TryParse(generalView[1], out long id);
                bool isValidGuid = Guid.TryParse(generalView[1], out var guid);

                if (
                    ((generalView[0].Equals("local") || generalView[0].Equals("lazer")) && !isValidGuid) ||
                    ((generalView[0].Equals("auto") || generalView[0].Equals("online")) && !isValidInteger)
                ) throw new CLIException
                {
                    Cause = "Command-line Arguments (Parsing)",
                    DisplayMessage = $"Value {generalView[1]} is invaild"
                };

                switch (generalView[0])
                {
                    case "local":
                        game.ReplayOfflineScoreID = guid;
                        break;

                    case "auto":
                        if (id >= int.MaxValue) throw new CLIException
                        {
                            Cause = "Command-line Arguments (Parsing)",
                            DisplayMessage = $"{id} exceed int32 limit (larger than {int.MaxValue})",
                            Suggestions = new[] { "Keep the number lower than the limit" }
                        };
                        game.ReplayAutoBeatmapID = (int)id;
                        break;

                    case "online": game.ReplayOnlineScoreID = id; break;

                    case "lazer":
                        if (game.LazerDataFolder == null) throw new CLIException
                        {
                            Cause = "osu!lazer",
                            DisplayMessage = "No osu!lazer data folder was found",
                            Suggestions = new[] { "Pass its location with --lazer-dir <Folder>" }
                        };
                        game.ReplayOfflineScoreID = guid;
                        break;

                    case "file":
                        if (!File.Exists(path)) throw new CLIException
                        {
                            Cause = "Files",
                            DisplayMessage = $"{path} doesn't exists"
                        };
                        game.ReplayFileLocation = path;
                        break;

                    default:
                        throw new CLIException
                        {
                            Cause = "Command-line Arguments (Options)",
                            DisplayMessage = $"Unknown type: {generalView[0]}",
                            Suggestions = new[] { "Available types: lazer/local/online/file/auto" }
                        };
                }
                game.ReplayViewType = generalView[0];
                }

                if (importBeatmap.Triggered)
                {
                    if (!File.Exists(importBeatmap[0])) throw new CLIException
                    {
                        Cause = "Files",
                        DisplayMessage = $"{importBeatmap[0]} doesn't exists"
                    };
                    game.BeatmapImportPath = Path.GetFullPath(importBeatmap[0]);
                }

                bool editing = hudEdit.Triggered;
                game.HudEditMode = editing;
                game.HudEditRuleset = hudEditRuleset[0];
                game.ShowKeyHistory = !noKeyHistory.Triggered;
                game.KeyHistorySide = keyHistorySide[0];
                game.ShowHitErrorBar = !noHitErrorBar.Triggered;
                game.ShowScorePanel = !noScorePanel.Triggered;
                game.CardSounds = !noCardSounds.Triggered;
                osu_replay_renderer_netcore.Stable.StablePlay.Enabled = !noStableStyle.Triggered;
                osu_replay_renderer_netcore.Online.OnlineContext.ByPerformance = leaderboardByPp.Triggered;

                FFmpegProgram.Executable = FFmpegProgram.Find(ffmpegPath.Triggered ? ffmpegPath[0] : null);
                if (!editing && !FFmpegProgram.IsUsable()) throw new CLIException
                {
                    Cause = "FFmpeg",
                    DisplayMessage = $"FFmpeg could not be started ({FFmpegProgram.Executable})",
                    Suggestions = new[]
                    {
                        "Put ffmpeg.exe next to this program",
                        "Pass its location with --ffmpeg-path <ffmpeg.exe>"
                    }
                };

                string audioOutput = null;

                int parent = 0;
                string segment = editing ? null : ReplayRecordGameHost.ReadSegment(out parent);

                if (!editing)
                {
                    audioOutput = recordAudioOutput.ProcessedParameters.Length > 0 ? recordAudioOutput[0] : (recordOutput[0] + ".wav");

                    // The parts write neither file, and the one that started them has asked.
                    if (segment == null
                        && !(CLIUtils.AskOverwrite(alwaysYes.Triggered, recordOutput[0]) && CLIUtils.AskOverwrite(alwaysYes.Triggered, audioOutput))) return 0;
                }

                game.ResultsScreenSeconds = Math.Max(0, ParseNumberOrThrow(resultsSeconds[0]));
                game.IntroSeconds = editing ? 0 : Math.Max(0, ParseNumberOrThrow(introSeconds[0]));
                game.DownloadBackgrounds = !noBackgroundDownload.Triggered;
                game.HideOverlaysInPlayer = !overrideOverlayOptions.Triggered || ParseBoolOrThrow(overrideOverlayOptions[0]);

                if (applySkin.Triggered)
                {
                    if (!Enum.TryParse(applySkin[0], true, out SkinAction action)) throw new CLIException
                    {
                        Cause = "Command-line Arguments (Options)",
                        DisplayMessage = $"Unknown skin type: {applySkin[0]}",
                        Suggestions = new[] { "Available types: " + string.Join("/", Enum.GetNames<SkinAction>()).ToLowerInvariant() }
                    };

                    game.SkinActionType = action;
                    game.Skin = applySkin[1];
                }

                // The game's window is never smaller than this, and the video is made of the
                // window's frames: at a smaller size every frame would be the wrong size and dropped.
                const int least_width = 640, least_height = 480;

                if (!editing && (ParseIntOrThrow(recordResolution[0]) < least_width || ParseIntOrThrow(recordResolution[1]) < least_height))
                {
                    Console.WriteLine($"@error The output resolution {recordResolution[0]}x{recordResolution[1]} is too small: the least is {least_width}x{least_height}.");
                    return 1;
                }

                int fps = editing ? 60 : ParseIntOrThrow(recordFPS[0]);
                int blending = editing ? 1 : Math.Clamp(ParseIntOrThrow(ffmpegFramesBlending[0]), 1, 64);
                // What an earlier version kept elsewhere is brought over before the game opens it.
                _ = DataFolder.Path;

                // Once for a render, before its parts have anything of their own there.
                if (segment == null) DataFolder.Tidy();
                if (segment != null) ReplayRecordGameHost.FollowParent(parent);

                host = new ReplayRecordGameHost(STORAGE_NAME, fps * blending)
                {
                    IsPart = segment != null,
                    Parts = segment != null ? 1 : int.TryParse(Environment.GetEnvironmentVariable("OSU_RR_PARTS"), out int wanted) ? wanted : 0,
                    EditMode = editing,
                    // The editor's window has the video's shape; places are kept as fractions of it.
                    Resolution = editing
                        ? new System.Drawing.Size(1280, 720)
                        : new System.Drawing.Size
                        {
                            Width = ParseIntOrThrow(recordResolution[0]),
                            Height = ParseIntOrThrow(recordResolution[1])
                        },
                    AudioOutput = segment != null ? segment + ".f32" : audioOutput,
                    MusicVolume = ParseNumberOrThrow(musicVolume[0]) / 100,
                    HitSoundVolume = ParseNumberOrThrow(hitSoundVolume[0]) / 100,
                    CardVolume = ParseNumberOrThrow(cardVolume[0]) / 100
                };
                if (!editing) host.Encoder = new CustomHosts.Record.ExternalFFmpegEncoder()
                {
                    FPS = fps,
                    Resolution = host.Resolution,
                    FinalOutputPath = segment ?? recordOutput[0],
                    Preset = ffmpegPreset[0],
                    Encoder = ffmpegVideoEncoder[0],
                    Bitrate = ffmpegBitrate[0],
                    UsingJPEG = recordJpegMode.Triggered,

                    // Smoothing options
                    FramesBlending = blending,
                    BlendedFrames = ParseIntOrThrow(motionBlurFrames[0]),
                    MotionInterpolation = ffmpegMotionInterpolation.Triggered,

                    // Frames are blended on the graphics card unless the older way is asked for.
                    BlendedBeforehand = !recordJpegMode.Triggered && Environment.GetEnvironmentVariable("OSU_RR_CAPTURE") != "classic",
                };

                // With several parts at once the graphics card's encoder is what holds them up
                // at its slower settings, unless motion blur leaves it few frames to encode.
                // A preset that was chosen on purpose is left as it is.
                bool chosen = Environment.GetEnvironmentVariable("OSU_RR_KEEP_PRESET") == "1";

                if (!chosen && host.Encoder != null && (host.Parts != 1 || host.IsPart) && blending < 4 && host.Encoder.Encoder.Contains("nvenc")
                    && host.Encoder.Preset is "p2" or "p3" or "p4" or "p5" or "p6" or "p7" or "slow" or "medium" or "fast")
                {
                    Console.WriteLine($"Encoder preset {host.Encoder.Preset} would hold up rendering in parts; p1 is used.");
                    host.Encoder.Preset = "p1";
                }

                host.Encoder?.StartFFmpeg();
                host.PrepareParts();
            }
            catch (CLIException cliException)
            {
                Console.WriteLine("Error while processing CLI arguments:");
                Console.WriteLine($"  Cause:      {cliException.Cause}");
                Console.WriteLine($"  Message:    {cliException.DisplayMessage}");
                if (cliException.Suggestions.Length == 1) Console.WriteLine($"  Suggestion: {cliException.Suggestions[0]}");
                else if (cliException.Suggestions.Length > 1)
                {
                    Console.WriteLine("  Suggestions:");
                    for (int i = 0; i < cliException.Suggestions.Length; i++) Console.WriteLine("  - " + cliException.Suggestions[i]);
                }
                return 1;
            }

            host.Run(game);

            // Anything that ended the game early (an unknown setting, a missing beatmap) lands here.
            bool finished = host.Finished || host.EditMode;
            host.AbortRecording();
            host.Dispose();
            return finished ? 0 : 2;
        }

        static int ParseIntOrThrow(string str)
        {
            if (!int.TryParse(str, out int val)) throw new CLIException
            {
                Cause = "Command-line Arguments (Parsing)",
                DisplayMessage = $"Invalid integer: {str}"
            };
            return val;
        }

        static double ParseNumberOrThrow(string str)
        {
            if (!double.TryParse(str, NumberStyles.Float, CultureInfo.InvariantCulture, out double val)) throw new CLIException
            {
                Cause = "Command-line Arguments (Parsing)",
                DisplayMessage = $"Invalid number: {str}"
            };
            return val;
        }

        static bool ParseBoolOrThrow(string str)
        {
            str = str.ToLower();
            return str switch {
                "true" or "yes" or "1" => true,
                "false" or "no" or "0" => false,
                _ => throw new CLIException
                {
                    Cause = "Command-line Arguments (Parsing)",
                    DisplayMessage = $"Invaild boolean: {str}",
                    Suggestions = new[] { "Allowed values: true/yes/1 or false/no/0" }
                }
            };
        }
    }
}
