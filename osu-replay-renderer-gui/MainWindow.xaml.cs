using Microsoft.Win32;
using osu_replay_renderer_netcore;
using osu_replay_renderer_netcore.Online;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OsuReplayRendererGui
{
    public partial class MainWindow : Window
    {
        private readonly Renderer renderer = new();
        private readonly ObservableCollection<ScoreRow> scores = new();
        private readonly ICollectionView scoresView;

        private UserSettings settings = UserSettings.Load();

        /// <summary>A replay picked from disk instead of the list.</summary>
        private string? externalReplay;

        /// <summary>The beatmap archive to go with <see cref="externalReplay"/>, when the game's library cannot supply it.</summary>
        private string? externalBeatmap;

        private readonly SliderEntry dimEntry, blurEntry, cursorEntry, musicEntry, hitSoundEntry, cardEntry;

        private string? lastOutput;
        private bool cancelled;
        private readonly List<string> recentLog = new();

        public MainWindow()
        {
            InitializeComponent();

            scoresView = CollectionViewSource.GetDefaultView(scores);
            scoresView.Filter = row => filter((ScoreRow)row);
            ScoreGrid.ItemsSource = scoresView;

            ResolutionBox.ItemsSource = new[]
            {
                new Choice<(int, int)>("1280 x 720 (HD)", (1280, 720)),
                new Choice<(int, int)>("1920 x 1080 (FHD)", (1920, 1080)),
                new Choice<(int, int)>("2560 x 1440 (QHD)", (2560, 1440)),
                new Choice<(int, int)>("3840 x 2160 (4K)", (3840, 2160))
            };

            FpsBox.ItemsSource = new[]
            {
                new Choice<int>("30 fps", 30),
                new Choice<int>("60 fps", 60),
                new Choice<int>("120 fps", 120)
            };

            // Each encoder has its own names for speed presets.
            EncoderBox.ItemsSource = new[]
            {
                new Choice<(string, string)>("CPU (libx264)", ("libx264", "fast")),
                new Choice<(string, string)>("NVIDIA (h264_nvenc)", ("h264_nvenc", "p5")),
                new Choice<(string, string)>("Intel (h264_qsv)", ("h264_qsv", "medium")),
                new Choice<(string, string)>("AMD (h264_amf)", ("h264_amf", "balanced")),
                new Choice<(string, string)>("CPU HEVC (libx265)", ("libx265", "fast")),
                new Choice<(string, string)>("NVIDIA HEVC (hevc_nvenc)", ("hevc_nvenc", "p5")),
                new Choice<(string, string)>("NVIDIA AV1 (av1_nvenc)", ("av1_nvenc", "p5"))
            };

            // How much time the encoder spends on each frame. What each choice is called
            // depends on the encoder; see presetFor().
            PresetBox.ItemsSource = new[] { "자동 (권장)", "빠름", "균형", "고품질" };

            QualityBox.ItemsSource = new[]
            {
                new Choice<string>("가장 작은 파일 (1 Mbps, AV1 권장)", "1M"),
                new Choice<string>("더 작은 파일 (1.5 Mbps)", "1500k"),
                new Choice<string>("작은 파일 (2 Mbps)", "2M"),
                new Choice<string>("낮음 (5 Mbps)", "5M"),
                new Choice<string>("보통 (12 Mbps)", "12M"),
                new Choice<string>("높음 (24 Mbps)", "24M"),
                new Choice<string>("매우 높음 (50 Mbps)", "50M")
            };

            // How many frames are drawn, and blended, for each frame of the video.
            MotionBlurBox.ItemsSource = new[]
            {
                new Choice<int>("끔", 1),
                new Choice<int>("2배", 2),
                new Choice<int>("4배", 4),
                new Choice<int>("8배", 8),
                new Choice<int>("16배", 16),
                new Choice<int>("32배", 32)
            };

            HudModeBox.ItemsSource = new[]
            {
                new Choice<string>("osu!", "osu"),
                new Choice<string>("taiko", "taiko"),
                new Choice<string>("catch", "fruits"),
                new Choice<string>("mania", "mania")
            };
            HudModeBox.SelectedIndex = 0;

            RulesetBox.ItemsSource = new[]
            {
                new Choice<string?>("모든 룰셋", null),
                new Choice<string?>("osu!", "osu"),
                new Choice<string?>("taiko", "taiko"),
                new Choice<string?>("catch", "fruits"),
                new Choice<string?>("mania", "mania")
            };

            ResolutionBox.SelectedIndex = clamp(settings.Resolution, ResolutionBox);
            FpsBox.SelectedIndex = clamp(settings.Fps, FpsBox);
            EncoderBox.SelectedIndex = clamp(settings.Encoder, EncoderBox);
            QualityBox.SelectedItem = QualityBox.Items.Cast<Choice<string>>().First(c => c.Value == savedQualities[Math.Clamp(settings.Quality, 0, savedQualities.Length - 1)]);
            PresetBox.SelectedIndex = clamp(settings.Preset, PresetBox);
            RulesetBox.SelectedIndex = 0;
            OutputFolderBox.Text = settings.OutputFolder;
            ApiClientIdBox.Text = settings.ApiClientId ?? "";
            ApiClientSecretBox.Password = settings.GetApiClientSecret();
            OfflineProfileBox.Text = settings.OfflineProfile ?? "";

            LeaderboardSortBox.ItemsSource = new[] { "점수 순", "PP 순" };
            KeyHistorySideBox.ItemsSource = new[] { "오른쪽용 (타일이 왼쪽으로 흐름)", "왼쪽용 (타일이 오른쪽으로 흐름)" };

            IntroBox.ItemsSource = new[]
            {
                new Choice<int>("넣지 않음", 0),
                new Choice<int>("2초", 2),
                new Choice<int>("3초", 3),
                new Choice<int>("5초", 5)
            };

            ResultsBox.ItemsSource = new[]
            {
                new Choice<int>("넣지 않음", 0),
                new Choice<int>("3초", 3),
                new Choice<int>("5초", 5),
                new Choice<int>("10초", 10)
            };

            MotionBlurBox.SelectedItem = MotionBlurBox.Items.Cast<Choice<int>>().FirstOrDefault(c => c.Value == settings.MotionBlur) ?? MotionBlurBox.Items[0];

            dimEntry = new SliderEntry(DimSlider, 0);
            blurEntry = new SliderEntry(BlurSlider, 0);
            cursorEntry = new SliderEntry(CursorSlider, 2);
            musicEntry = new SliderEntry(MusicSlider, 0);
            hitSoundEntry = new SliderEntry(HitSoundSlider, 0);
            cardEntry = new SliderEntry(CardSlider, 0);

            showGameSettings(settings.Game);
            showFFmpeg();

            renderer.Log += line => Dispatcher.BeginInvoke(() => rememberLog(line));
            renderer.Stage += stage => Dispatcher.BeginInvoke(() => StatusText.Text = translateStage(stage));
            renderer.Progress += (done, total) => Dispatcher.BeginInvoke(() => showProgress(done, total));

            Loaded += async (_, _) =>
            {
                await refreshLibraryAsync();
                await runDiagnosticsAsync();
            };
            Closing += (_, _) =>
            {
                renderer.Cancel();
                if (rendering != null) removeLeftovers(rendering);
                saveSettings();
            };
        }

        /// <summary>
        /// What each number the quality is saved as stands for. New ones go at the end,
        /// wherever they are in the list on screen.
        /// </summary>
        private static readonly string[] savedQualities = { "12M", "24M", "50M", "5M", "2M", "1500k", "1M" };

        private static int clamp(int index, ComboBox box) => Math.Clamp(index, 0, box.Items.Count - 1);

        /// <summary>
        /// What an encoder calls the fast, balanced and high quality presets (1 to 3), or
        /// null for 0: the preset that comes with the encoder, which the renderer may
        /// swap for a faster one when rendering in parts.
        /// </summary>
        private static string? presetFor(string encoder, int choice)
        {
            if (choice < 1 || choice > 3) return null;

            string[] names = encoder.Contains("nvenc") ? new[] { "p1", "p4", "p7" }
                : encoder.Contains("amf") ? new[] { "speed", "balanced", "quality" }
                : new[] { "veryfast", "medium", "slow" };

            return names[choice - 1];
        }

        #region Library

        /// <summary>Whether the game's library could be read, and so beatmaps can be had from it.</summary>
        private bool libraryRead;

        private async Task refreshLibraryAsync()
        {
            setBusy(true, "osu!lazer 라이브러리를 읽는 중...");
            EmptyText.Visibility = Visibility.Collapsed;

            try
            {
                LibraryListing listing = await renderer.ListLibraryAsync(settings.LazerFolder);

                LazerFolderBox.Text = listing.DataFolder;
                libraryRead = true;

                scores.Clear();
                foreach (ScoreRow row in listing.Scores) scores.Add(row);

                var skins = new List<SkinChoice> { new() { Id = Guid.Empty, Name = "(기본 스킨)" } };
                skins.AddRange(listing.Skins.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase));
                SkinBox.ItemsSource = skins;
                SkinBox.SelectedItem = skins.FirstOrDefault(s => s.Id == settings.Skin) ?? skins[0];

                if (scores.Count == 0) showEmpty("저장된 리플레이가 없습니다.\nosu!lazer에서 플레이한 뒤 새로고침을 눌러 주세요.");

                setBusy(false, "준비됨");
            }
            catch (Exception e)
            {
                scores.Clear();
                libraryRead = false;
                LazerFolderBox.Text = settings.LazerFolder ?? "";
                showEmpty("osu!lazer 라이브러리를 읽지 못했습니다.\n'찾아보기'로 osu!lazer 데이터 폴더(client.realm이 있는 폴더)를 지정하거나, 리플레이 파일을 직접 열어 주세요.");
                setBusy(false, "라이브러리를 읽지 못했습니다: " + firstLine(e.Message));
            }

            updateCount();
            updateSelection();
        }

        private void showEmpty(string message)
        {
            EmptyText.Text = message;
            EmptyText.Visibility = Visibility.Visible;
        }

        private bool filter(ScoreRow row)
        {
            string? ruleset = (RulesetBox.SelectedItem as Choice<string?>)?.Value;
            if (ruleset != null && row.Ruleset != ruleset) return false;

            return row.Matches(SearchBox.Text);
        }

        private void updateCount() => CountText.Text = $"{scoresView.Cast<object>().Count()} / {scores.Count}개";

        private void Filter_Changed(object sender, RoutedEventArgs e)
        {
            // Raised while the window is still being built.
            if (scoresView == null) return;

            scoresView.Refresh();
            updateCount();
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e) => await refreshLibraryAsync();

        private async void BrowseLazer_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog { Title = "osu!lazer 데이터 폴더 선택 (client.realm이 있는 폴더)" };
            if (dialog.ShowDialog(this) != true) return;

            // The game's own folder may only point to where its data was moved, with a storage.ini.
            if (!File.Exists(Path.Combine(dialog.FolderName, "client.realm")) && !File.Exists(Path.Combine(dialog.FolderName, "storage.ini")))
            {
                MessageBox.Show(this, "이 폴더에는 client.realm이 없습니다.\nosu!lazer의 데이터 폴더를 골라 주세요. osu!stable 폴더는 쓸 수 없습니다.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            settings.LazerFolder = dialog.FolderName;
            await refreshLibraryAsync();
        }

        #endregion

        #region Selection

        private void ScoreGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ScoreGrid.SelectedItem != null)
            {
                externalReplay = null;
                externalBeatmap = null;
            }

            updateSelection();
        }

        private void updateSelection()
        {
            if (externalReplay != null)
                SelectionText.Text = "파일: " + Path.GetFileName(externalReplay) + (externalBeatmap != null ? "  ·  비트맵: " + Path.GetFileName(externalBeatmap) : "");
            else if (ScoreGrid.SelectedItem is ScoreRow row)
                SelectionText.Text = $"{row.Song}  ·  {row.Player} · {row.ModsText} · {row.Rank} · {row.AccuracyText} · {row.ComboText}";
            else
                SelectionText.Text = "목록에서 리플레이를 선택하세요.";

            RenderButton.IsEnabled = !renderer.IsRunning && (externalReplay != null || ScoreGrid.SelectedItem != null);
        }

        private void OpenReplayFile_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Title = "리플레이 파일 선택", Filter = "osu! 리플레이 (*.osr)|*.osr" };
            if (dialog.ShowDialog(this) != true) return;

            string? beatmap = null;

            // Without the game's library there is nowhere to get the beatmap from.
            if (!libraryRead)
            {
                var beatmapDialog = new OpenFileDialog { Title = "이 리플레이의 비트맵 파일 선택", Filter = "osu! 비트맵 (*.osz)|*.osz" };
                if (beatmapDialog.ShowDialog(this) != true) return;

                beatmap = beatmapDialog.FileName;
            }

            ScoreGrid.SelectedItem = null;
            externalReplay = dialog.FileName;
            externalBeatmap = beatmap;
            updateSelection();
        }

        private void ScoreGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (RenderButton.IsEnabled && ScoreGrid.SelectedItem != null) Render_Click(sender, e);
        }

        #endregion

        #region Rendering

        private async void Render_Click(object sender, RoutedEventArgs e) => await renderSelectedAsync();

        private async void EditHudLayout_Click(object sender, RoutedEventArgs e)
        {
            await renderSelectedAsync(editHudLayout: true);
        }

        private void ResetHudLayout_Click(object sender, RoutedEventArgs e)
        {
            if (renderer.IsRunning) return;

            try
            {
                var mode = (Choice<string>)HudModeBox.SelectedItem;
                string file = osu_replay_renderer_netcore.HUD.HudLayout.FileFor(mode.Value);

                // The renderer keeps each mode's layout in a file. Without osu!'s the usual places are
                // used; another mode without one would take osu!'s, so it is given an empty one.
                if (mode.Value == osu_replay_renderer_netcore.HUD.HudLayout.FIRST_MODE)
                    File.Delete(file);
                else
                    File.WriteAllText(file, "{}");

                StatusText.Text = $"{mode.Label} 모드의 HUD를 기본 위치로 되돌렸습니다.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "HUD 배치를 되돌릴 수 없습니다.\n" + ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        /// <param name="editHudLayout">
        /// Play the replay in a window to move the HUD pieces about on, instead of making a video.
        /// </param>
        private async Task renderSelectedAsync(bool editHudLayout = false)
        {
            if (renderer.IsRunning) return;

            var row = ScoreGrid.SelectedItem as ScoreRow;
            if (!editHudLayout && externalReplay == null && row == null) return;

            string folder = OutputFolderBox.Text.Trim();

            try
            {
                Directory.CreateDirectory(folder);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "저장 폴더를 만들 수 없습니다.\n" + ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string name = editHudLayout ? "hud" : externalReplay != null
                ? Path.GetFileNameWithoutExtension(externalReplay)
                : $"{row!.Player} - {row.Artist} - {row.Title} [{row.Difficulty}]" + (row.Mods.Length > 0 ? " +" + string.Concat(row.Mods) : "");
            string output = uniquePath(folder, sanitise(name), ".mp4");
            using var claim = claimed;
            claimed = null;

            var resolution = ((Choice<(int width, int height)>)ResolutionBox.SelectedItem).Value;
            var encoder = ((Choice<(string name, string preset)>)EncoderBox.SelectedItem).Value;

            var arguments = new List<string> { "--yes" };
            arguments.AddRange(editHudLayout ? new[] { "--hud-edit", "--hud-edit-ruleset", ((Choice<string>)HudModeBox.SelectedItem).Value } : new[] { "--record-output", output });

            if (editHudLayout)
            {
                // The editor plays its own test map.
            }
            else if (externalReplay != null)
            {
                arguments.AddRange(new[] { "--view", "file", externalReplay });
                if (externalBeatmap != null) arguments.AddRange(new[] { "--beatmap", externalBeatmap });
            }
            else
                arguments.AddRange(new[] { "--view", "lazer", row!.Id.ToString() });

            arguments.AddRange(new[]
            {
                "--record-resolution", resolution.width.ToString(), resolution.height.ToString(),
                "--record-fps", ((Choice<int>)FpsBox.SelectedItem).Value.ToString(),
                "--ffmpeg-encoder", encoder.name,
                "--ffmpeg-preset", presetFor(encoder.name, PresetBox.SelectedIndex) ?? encoder.preset,
                "--ffmpeg-bitrate", ((Choice<string>)QualityBox.SelectedItem).Value
            });

            if (motionBlur() > 1) arguments.AddRange(new[] { "--motion-blur", motionBlur().ToString() });

            if (SkinBox.SelectedItem is SkinChoice skin && skin.Id != Guid.Empty)
                arguments.AddRange(new[] { "--skin", "lazer", skin.Id.ToString() });

            if (!string.IsNullOrEmpty(LazerFolderBox.Text))
                arguments.AddRange(new[] { "--lazer-dir", LazerFolderBox.Text });

            if (!editHudLayout && !FFmpegProgram.IsUsable())
            {
                MessageBox.Show(this, "FFmpeg를 찾을 수 없습니다.\n\n'출력' 탭의 FFmpeg 항목에서 ffmpeg.exe를 지정하거나, ffmpeg.exe를 이 프로그램과 같은 폴더에 넣어 주세요.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!string.IsNullOrEmpty(settings.FFmpegPath)) arguments.AddRange(new[] { "--ffmpeg-path", settings.FFmpegPath });

            GameSettings game = readGameSettings();
            string number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

            // Every setting is sent every time: the renderer remembers the previous run's values otherwise.
            foreach (var (setting, value) in new[]
            {
                ("DimLevel", number(game.Dim / 100)),
                ("BlurLevel", number(game.Blur / 100)),
                ("GameplayCursorSize", number(game.CursorSize)),
                ("AutoCursorSize", "false"),
                ("HUDVisibilityMode", game.Hud ? "Always" : "Never"),
                ("GameplayLeaderboard", game.Leaderboard.ToString()),
                ("HitLighting", game.HitLighting.ToString()),
                ("ShowStoryboard", game.Storyboard.ToString()),
                ("BeatmapSkins", game.BeatmapSkins.ToString()),
                ("BeatmapColours", game.BeatmapColours.ToString()),
                ("FadePlayfieldWhenHealthLow", game.FadeOnLowHealth.ToString()),
                ("LightenDuringBreaks", game.LightenDuringBreaks.ToString()),
                ("BeatmapHitsounds", game.BeatmapHitsounds.ToString())
            })
                arguments.AddRange(new[] { "--setting", setting, value });

            // The osu! ruleset's own settings. Other rulesets pass over the ones they do not have.
            foreach (var (setting, value) in new[]
            {
                ("SnakingInSliders", game.SnakingIn.ToString()),
                ("SnakingOutSliders", game.SnakingOut.ToString()),
                ("HitAnimations", game.HitAnimations.ToString()),
            })
                arguments.AddRange(new[] { "--ruleset-setting", setting, value });

            arguments.AddRange(new[]
            {
                "--volume-music", number(game.MusicVolume),
                "--volume-hitsounds", number(game.HitSoundVolume),
                "--volume-cards", number(game.CardVolume),
                "--results-seconds", game.ResultsSeconds.ToString(),
                "--intro-seconds", game.IntroSeconds.ToString()
            });

            if (!game.DownloadBackgrounds) arguments.Add("--no-background-download");
            if (!game.KeyHistory) arguments.Add("--no-key-history");
            // One for each mode: the renderer takes the one of the replay's mode.
            arguments.AddRange(new[] { "--key-history-side", string.Join(",", HudModeBox.Items.Cast<Choice<string>>().Select(mode => $"{mode.Value}={(game.KeyHistoryLeftModes.Contains(mode.Value) ? "left" : "right")}")) });
            if (!game.HitErrorBar) arguments.Add("--no-hit-error-bar");
            if (!game.ScorePanel) arguments.Add("--no-score-panel");
            if (!game.StableStyle) arguments.Add("--no-stable-style");
            if (!game.CardSounds) arguments.Add("--no-card-sounds");
            if (game.LeaderboardByPp) arguments.Add("--leaderboard-by-pp");
            if (OfflineProfileBox.Text.Trim() is { Length: > 0 } profile) arguments.AddRange(new[] { "--offline-profile", profile });
            renderer.Environment_["OSU_RR_PARTS"] = game.Parts ? "0" : "1";
            // A preset chosen here is not to be swapped for a faster one.
            renderer.Environment_["OSU_RR_KEEP_PRESET"] = PresetBox.SelectedIndex > 0 ? "1" : "0";

            saveSettings();
            recentLog.Clear();
            cancelled = false;
            RenderProgress.Value = 0;
            setBusy(true, editHudLayout ? "HUD 배치 편집 창을 여는 중..." : "렌더러를 시작하는 중...");
            CancelButton.IsEnabled = true;

            string? finished = null;
            string? failure = null;

            try
            {
                applyApiCredentials();
                rendering = editHudLayout ? null : output;
                finished = await renderer.RenderAsync(arguments);
            }
            catch (Exception ex)
            {
                failure = ex.Message;
            }

            CancelButton.IsEnabled = false;

            if (editHudLayout)
            {
                RenderProgress.Value = 0;

                bool opened = failure == null && finished != null;
                setBusy(false, opened ? "HUD 배치를 저장했습니다." : cancelled ? "취소됨" : "HUD 배치 편집 창을 열지 못했습니다.");
                if (!opened && !cancelled) MessageBox.Show(this, "HUD 배치 편집 창을 열지 못했습니다.\n\n" + reasonFor(failure), Title, MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (finished == null) await Task.Run(() => removeLeftovers(output));
            rendering = null;

            if (finished != null)
            {
                lastOutput = finished;
                RenderProgress.Value = 1;
                setBusy(false, "완료: " + finished);
            }
            else if (cancelled)
            {
                RenderProgress.Value = 0;
                setBusy(false, "취소됨");
            }
            else
            {
                RenderProgress.Value = 0;
                setBusy(false, "렌더링에 실패했습니다.");

                MessageBox.Show(this, "렌더링에 실패했습니다.\n\n" + reasonFor(failure), Title, MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>What to tell the user when the renderer gave up.</summary>
        private string reasonFor(string? failure) => failure
            ?? recentLog.LastOrDefault(l => l.StartsWith("@error ", StringComparison.Ordinal))?["@error ".Length..]
            ?? string.Join(Environment.NewLine, recentLog.TakeLast(12));

        /// <summary>
        /// A render that was cancelled or failed leaves its half-written working files
        /// next to where the video would have been.
        /// </summary>
        private static void removeLeftovers(string output)
        {
            string[] left = osu_replay_renderer_netcore.CustomHosts.RenderFiles.Of(output).ToArray();

            // The programs that were writing them take a moment to be gone.
            for (int tries = 0; tries < 50; tries++)
            {
                left = left.Where(file => !removed(file)).ToArray();
                if (left.Length == 0) return;

                System.Threading.Thread.Sleep(100);
            }

            static bool removed(string file)
            {
                try
                {
                    File.Delete(file);
                    return true;
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    return false;
                }
            }
        }

        /// <summary>The video being made, while one is.</summary>
        private string? rendering;

        private int motionBlur() => (MotionBlurBox.SelectedItem as Choice<int>)?.Value ?? 1;

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            cancelled = true;
            renderer.Cancel();
        }

        private void showProgress(long done, long total)
        {
            if (total <= 0) return;

            // The total is an estimate; never claim completion before the renderer does.
            double fraction = Math.Min(0.99, (double)done / total);
            RenderProgress.Value = fraction;
            StatusText.Text = $"렌더링 중... {fraction * 100:F0}% ({done:N0} 프레임)";
        }

        private void rememberLog(string line)
        {
            // FFmpeg and the game both log heavily; only the tail is ever shown.
            recentLog.Add(line);
            if (recentLog.Count > 200) recentLog.RemoveRange(0, 100);
        }

        private static string translateStage(string stage) => stage switch
        {
            "Importing beatmap" => "비트맵을 가져오는 중...",
            "Importing skin" => "스킨을 가져오는 중...",
            "Loading" => "게임을 불러오는 중...",
            "Rendering" => "렌더링 중...",
            "Finishing video" => "영상 인코딩을 마무리하는 중...",
            "Mixing audio" => "오디오를 합성하는 중...",
            "Combining video and audio" => "영상과 오디오를 합치는 중...",
            _ => stage
        };

        #endregion

        #region Output

        private void BrowseOutput_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog { Title = "영상을 저장할 폴더 선택" };
            if (Directory.Exists(OutputFolderBox.Text)) dialog.InitialDirectory = OutputFolderBox.Text;
            if (dialog.ShowDialog(this) == true) OutputFolderBox.Text = dialog.FolderName;
        }

        private void OpenOutput_Click(object sender, RoutedEventArgs e)
        {
            // Point at the finished file when there is one, otherwise just open the folder.
            if (lastOutput != null && File.Exists(lastOutput))
            {
                Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { "/select,", lastOutput } });
                return;
            }

            string folder = OutputFolderBox.Text.Trim();
            if (Directory.Exists(folder)) Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder } });
        }

        private static string sanitise(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');

            name = name.Trim().TrimEnd('.');
            if (name.Length > 150) name = name[..150].Trim();
            return name.Length == 0 ? "replay" : name;
        }

        /// <summary>What <see cref="uniquePath"/> took for the name it gave out, held until the render is over.</summary>
        private IDisposable? claimed;

        /// <summary>
        /// A name no video has, nor any being made: another window may be at work on the same
        /// replay, and its video does not have its name until it is finished.
        /// </summary>
        private string uniquePath(string folder, string name, string extension)
        {
            string path = Path.Combine(folder, name + extension);

            for (int i = 2; ; i++)
            {
                claimed = claim(path);

                // Looked for only once the name is held: until then another window may be finishing it.
                if (claimed != null && !File.Exists(path)) return path;

                claimed?.Dispose();
                path = Path.Combine(folder, $"{name} ({i}){extension}");
            }
        }

        /// <summary>Take a name for this window, or null when another has it. Windows gives it back should this program end.</summary>
        private static IDisposable? claim(string path)
        {
            byte[] id = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant()));

            try
            {
                var name = new System.Threading.Semaphore(1, 1, "osu-replay-renderer-" + Convert.ToHexString(id), out bool isNew);
                if (isNew) return name;

                name.Dispose();
            }
            catch (UnauthorizedAccessException)
            {
                // Held by a window that runs as administrator.
            }

            return null;
        }

        #endregion

        #region Game settings

        private void showGameSettings(GameSettings game)
        {
            DimSlider.Value = game.Dim;
            BlurSlider.Value = game.Blur;
            CursorSlider.Value = game.CursorSize;
            MusicSlider.Value = game.MusicVolume;
            HitSoundSlider.Value = game.HitSoundVolume;
            CardSlider.Value = game.CardVolume;
            IntroBox.SelectedItem = IntroBox.Items.Cast<Choice<int>>().FirstOrDefault(c => c.Value == game.IntroSeconds) ?? IntroBox.Items[1];
            ResultsBox.SelectedItem = ResultsBox.Items.Cast<Choice<int>>().FirstOrDefault(c => c.Value == game.ResultsSeconds) ?? ResultsBox.Items[2];
            CardSoundsCheck.IsChecked = game.CardSounds;
            PartsCheck.IsChecked = game.Parts;
            HudCheck.IsChecked = game.Hud;
            LeaderboardCheck.IsChecked = game.Leaderboard;
            LeaderboardSortBox.SelectedIndex = game.LeaderboardByPp ? 1 : 0;
            HitLightingCheck.IsChecked = game.HitLighting;
            DownloadBackgroundCheck.IsChecked = game.DownloadBackgrounds;
            StoryboardCheck.IsChecked = game.Storyboard;
            BeatmapSkinCheck.IsChecked = game.BeatmapSkins;
            BeatmapColoursCheck.IsChecked = game.BeatmapColours;
            BeatmapHitsoundsCheck.IsChecked = game.BeatmapHitsounds;
            SnakingInCheck.IsChecked = game.SnakingIn;
            SnakingOutCheck.IsChecked = game.SnakingOut;
            HitAnimationsCheck.IsChecked = game.HitAnimations;
            KeyHistoryCheck.IsChecked = game.KeyHistory;
            keyLeftModes.Clear();
            keyLeftModes.UnionWith(game.KeyHistoryLeftModes ?? new List<string>());
            showKeyHistorySide();
            HitErrorBarCheck.IsChecked = game.HitErrorBar;
            ScorePanelCheck.IsChecked = game.ScorePanel;
            StableStyleCheck.IsChecked = game.StableStyle;
            FadeOnLowHealthCheck.IsChecked = game.FadeOnLowHealth;
            LightenDuringBreaksCheck.IsChecked = game.LightenDuringBreaks;
        }

        /// <summary>
        /// The modes whose key rows have their form for the left of the screen. The box shows
        /// the choice for the mode picked beside the layout buttons, and changes that one.
        /// </summary>
        private readonly HashSet<string> keyLeftModes = new HashSet<string>();

        private bool showingKeyHistorySide;

        private void showKeyHistorySide()
        {
            if (HudModeBox?.SelectedItem is not Choice<string> mode || KeyHistorySideBox == null) return;

            showingKeyHistorySide = true;
            KeyHistorySideBox.SelectedIndex = keyLeftModes.Contains(mode.Value) ? 1 : 0;
            showingKeyHistorySide = false;
        }

        private void HudMode_Changed(object sender, SelectionChangedEventArgs e) => showKeyHistorySide();

        private void KeyHistorySide_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (showingKeyHistorySide || HudModeBox?.SelectedItem is not Choice<string> mode) return;

            if (KeyHistorySideBox.SelectedIndex == 1)
                keyLeftModes.Add(mode.Value);
            else
                keyLeftModes.Remove(mode.Value);
        }

        private GameSettings readGameSettings() => new()
        {
            Dim = Math.Round(DimSlider.Value),
            Blur = Math.Round(BlurSlider.Value),
            CursorSize = Math.Round(CursorSlider.Value, 2),
            MusicVolume = Math.Round(MusicSlider.Value),
            HitSoundVolume = Math.Round(HitSoundSlider.Value),
            CardVolume = Math.Round(CardSlider.Value),
            IntroSeconds = (IntroBox.SelectedItem as Choice<int>)?.Value ?? 2,
            ResultsSeconds = (ResultsBox.SelectedItem as Choice<int>)?.Value ?? 5,
            Hud = HudCheck.IsChecked == true,
            Leaderboard = LeaderboardCheck.IsChecked == true,
            LeaderboardByPp = LeaderboardSortBox.SelectedIndex == 1,
            HitLighting = HitLightingCheck.IsChecked == true,
            DownloadBackgrounds = DownloadBackgroundCheck.IsChecked == true,
            Storyboard = StoryboardCheck.IsChecked == true,
            BeatmapSkins = BeatmapSkinCheck.IsChecked == true,
            BeatmapColours = BeatmapColoursCheck.IsChecked == true,
            BeatmapHitsounds = BeatmapHitsoundsCheck.IsChecked == true,
            SnakingIn = SnakingInCheck.IsChecked == true,
            SnakingOut = SnakingOutCheck.IsChecked == true,
            HitAnimations = HitAnimationsCheck.IsChecked == true,
            KeyHistory = KeyHistoryCheck.IsChecked == true,
            KeyHistoryLeftModes = keyLeftModes.OrderBy(mode => mode).ToList(),
            HitErrorBar = HitErrorBarCheck.IsChecked == true,
            ScorePanel = ScorePanelCheck.IsChecked == true,
            StableStyle = StableStyleCheck.IsChecked == true,
            CardSounds = CardSoundsCheck.IsChecked == true,
            Parts = PartsCheck.IsChecked == true,
            FadeOnLowHealth = FadeOnLowHealthCheck.IsChecked == true,
            LightenDuringBreaks = LightenDuringBreaksCheck.IsChecked == true,
        };

        private void ResetGameSettings_Click(object sender, RoutedEventArgs e) => showGameSettings(new GameSettings());

        #endregion

        #region osu! API

        /// <summary>Hand the API application to the renderer, or take it away when the fields are empty.</summary>
        private void applyApiCredentials()
        {
            renderer.Environment_[OsuApi.CLIENT_ID_VARIABLE] = ApiClientIdBox.Text.Trim();
            renderer.Environment_[OsuApi.CLIENT_SECRET_VARIABLE] = ApiClientSecretBox.Password.Trim();
        }

        private async void TestApi_Click(object sender, RoutedEventArgs e)
        {
            string id = ApiClientIdBox.Text.Trim();
            string secret = ApiClientSecretBox.Password.Trim();

            ApiStatusText.Visibility = Visibility.Visible;

            if (id.Length == 0 || secret.Length == 0)
            {
                ApiStatusText.Text = "Client ID와 Client Secret을 모두 입력해 주세요.";
                return;
            }

            ApiStatusText.Text = "확인하는 중…";

            try
            {
                // Any public request will do: it only succeeds once osu! has accepted the application.
                string name = await Task.Run(() =>
                {
                    using var api = new OsuApi(id, secret);
                    return api.LookupUser("peppy", "osu")?.Username;
                });

                ApiStatusText.Text = name != null ? "연결되었습니다." : "연결은 되었지만 응답이 예상과 다릅니다.";
            }
            catch (Exception error)
            {
                ApiStatusText.Text = "연결하지 못했습니다: " + error.Message;
            }
        }

        #endregion

        #region FFmpeg

        private void showFFmpeg()
        {
            FFmpegProgram.Executable = FFmpegProgram.Find(settings.FFmpegPath);

            if (!FFmpegProgram.IsUsable())
                FFmpegBox.Text = "찾을 수 없음 - 직접 지정해 주세요";
            else
                FFmpegBox.Text = Path.IsPathRooted(FFmpegProgram.Executable) ? FFmpegProgram.Executable : "자동 (시스템에 설치된 것 사용)";
        }

        private void BrowseFFmpeg_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Title = "ffmpeg.exe 선택", Filter = "FFmpeg (ffmpeg.exe)|ffmpeg.exe|실행 파일 (*.exe)|*.exe" };
            if (dialog.ShowDialog(this) != true) return;

            settings.FFmpegPath = dialog.FileName;
            showFFmpeg();
        }

        #endregion

        private void setBusy(bool busy, string status)
        {
            StatusText.Text = status;
            RefreshButton.IsEnabled = !busy;
            BrowseLazerButton.IsEnabled = !busy;
            OpenFileButton.IsEnabled = !busy;
            updateSelection();
            if (busy) RenderButton.IsEnabled = false;
        }

        private static string firstLine(string text) => text.Split('\n')[0].Trim();

        private void saveSettings()
        {
            settings.Resolution = ResolutionBox.SelectedIndex;
            settings.Fps = FpsBox.SelectedIndex;
            settings.Encoder = EncoderBox.SelectedIndex;
            settings.Quality = Array.IndexOf(savedQualities, ((Choice<string>)QualityBox.SelectedItem).Value);
            settings.Preset = PresetBox.SelectedIndex;
            settings.MotionBlur = motionBlur();
            settings.OutputFolder = UserSettings.OutputFolderToKeep(OutputFolderBox.Text.Trim());
            settings.OutputFolderChosen = settings.OutputFolder.Length > 0;
            settings.ApiClientId = ApiClientIdBox.Text.Trim();
            settings.SetApiClientSecret(ApiClientSecretBox.Password.Trim());
            settings.OfflineProfile = OfflineProfileBox.Text.Trim();
            if (SkinBox.SelectedItem is SkinChoice skin) settings.Skin = skin.Id;
            settings.Game = readGameSettings();
            settings.Save();
        }

        #region Diagnostics

        /// <summary>
        /// Lets the window be checked without anyone clicking through it.
        ///   OSU_RR_GUI_SNAPSHOT   = file to save a picture of the window to
        ///   OSU_RR_GUI_AUTORENDER = text; the first listed replay containing it is rendered
        ///   OSU_RR_GUI_TAB        = index of the settings tab to show in the picture
        /// When either is set the window closes itself afterwards.
        /// </summary>
        private async Task runDiagnosticsAsync()
        {
            string? snapshot = Environment.GetEnvironmentVariable("OSU_RR_GUI_SNAPSHOT");
            string? autoRender = Environment.GetEnvironmentVariable("OSU_RR_GUI_AUTORENDER");
            if (string.IsNullOrEmpty(snapshot) && string.IsNullOrEmpty(autoRender)) return;

            if (!string.IsNullOrEmpty(autoRender))
            {
                ScoreRow? match = scores.FirstOrDefault(s => s.Song.Contains(autoRender, StringComparison.OrdinalIgnoreCase));

                if (match != null)
                {
                    ScoreGrid.SelectedItem = match;
                    ScoreGrid.ScrollIntoView(match);
                    await renderSelectedAsync();
                }
                else
                    StatusText.Text = "자동 렌더링 대상을 찾지 못했습니다: " + autoRender;
            }

            // "OSU_RR_GUI_TYPE": type a value into two sliders, leaving the first one open.
            if (Environment.GetEnvironmentVariable("OSU_RR_GUI_TYPE") is { Length: > 0 } typed)
            {
                cursorEntry.Begin();
                cursorEntry.Box.Text = typed;
                cursorEntry.End(true);

                dimEntry.Begin();
                dimEntry.Box.Text = typed;
            }

            if (!string.IsNullOrEmpty(snapshot))
            {
                if (int.TryParse(Environment.GetEnvironmentVariable("OSU_RR_GUI_TAB"), out int tab)) SettingsTabs.SelectedIndex = tab;

                // "OSU_RR_GUI_SCROLL": show the bottom of the settings page instead of its top.
                if (Environment.GetEnvironmentVariable("OSU_RR_GUI_SCROLL") != null)
                {
                    await Task.Delay(200);
                    SettingsScroll.ScrollToEnd();
                }

                await Task.Delay(500);
                saveSnapshot(snapshot);
            }

            Close();
        }

        private void saveSnapshot(string path)
        {
            // Capture the whole client area, so the picture shows the margins as they really are.
            var root = (FrameworkElement)Content;
            double width = root.ActualWidth + root.Margin.Left + root.Margin.Right;
            double height = root.ActualHeight + root.Margin.Top + root.Margin.Bottom;
            var bitmap = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);

            // The dark theme draws the window background outside the visual tree, so paint a stand-in first.
            var picture = new DrawingVisual();
            using (DrawingContext context = picture.RenderOpen())
            {
                context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), null, new Rect(0, 0, width, height));
                context.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None }, null, new Rect(root.Margin.Left, root.Margin.Top, root.ActualWidth, root.ActualHeight));
            }

            bitmap.Render(picture);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using FileStream stream = File.Create(path);
            encoder.Save(stream);
        }

        #endregion
    }

    /// <summary>
    /// Lets a slider's value be typed: Ctrl+click swaps the slider for a text box,
    /// Enter (or clicking elsewhere) applies what was typed and Escape discards it.
    /// </summary>
    public class SliderEntry
    {
        public TextBox Box { get; } = new() { Visibility = Visibility.Collapsed, VerticalContentAlignment = VerticalAlignment.Center };

        private readonly Slider slider;
        private readonly int decimals;

        public SliderEntry(Slider slider, int decimals)
        {
            this.slider = slider;
            this.decimals = decimals;

            // Put the text box in the slider's place, on top of it.
            var parent = (Panel)slider.Parent;
            int index = parent.Children.IndexOf(slider);
            parent.Children.RemoveAt(index);

            var holder = new Grid();
            holder.Children.Add(slider);
            holder.Children.Add(Box);
            parent.Children.Insert(index, holder);

            slider.ToolTip = "Ctrl+클릭: 숫자 직접 입력";

            slider.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;

                e.Handled = true;
                Begin();
            };

            Box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) End(true);
                else if (e.Key == Key.Escape) End(false);
                else return;

                e.Handled = true;
            };

            Box.LostKeyboardFocus += (_, _) => End(true);
        }

        public void Begin()
        {
            Box.Text = slider.Value.ToString("F" + decimals, CultureInfo.InvariantCulture);
            slider.Visibility = Visibility.Hidden;
            Box.Visibility = Visibility.Visible;

            // Focus only sticks once the click that got us here has been dealt with.
            Box.Dispatcher.BeginInvoke(() =>
            {
                Box.Focus();
                Box.SelectAll();
            });
        }

        public void End(bool apply)
        {
            if (Box.Visibility != Visibility.Visible) return;

            Box.Visibility = Visibility.Collapsed;
            slider.Visibility = Visibility.Visible;

            if (!apply) return;

            // Accept "35", "35%", "1,5" and "1.5배" alike; anything else leaves the value alone.
            string text = Box.Text.Trim().TrimEnd('%', '배').Trim().Replace(',', '.');
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && !double.IsNaN(value))
                slider.Value = Math.Round(Math.Clamp(value, slider.Minimum, slider.Maximum), decimals);
        }
    }

    /// <summary>
    /// How the game itself looks and sounds in the video. Defaults match osu!lazer's own.
    /// </summary>
    public class GameSettings
    {
        public double Dim { get; set; } = 70;
        public double Blur { get; set; }
        public double CursorSize { get; set; } = 1;
        public double MusicVolume { get; set; } = 100;

        // Saved under the name it had when it was for every sound but the song.
        [System.Text.Json.Serialization.JsonPropertyName("EffectVolume")]
        public double HitSoundVolume { get; set; } = 100;
        public double CardVolume { get; set; } = 100;
        public int IntroSeconds { get; set; } = 2;
        public int ResultsSeconds { get; set; } = 5;
        public bool Hud { get; set; } = true;
        public bool Leaderboard { get; set; } = true;
        /// <summary>Whether the leaderboards are in order of performance points rather than of score.</summary>
        public bool LeaderboardByPp { get; set; }
        public bool HitLighting { get; set; } = true;
        public bool DownloadBackgrounds { get; set; } = true;
        public bool Storyboard { get; set; } = true;
        public bool BeatmapSkins { get; set; } = true;
        public bool BeatmapColours { get; set; } = true;
        public bool BeatmapHitsounds { get; set; } = true;
        public bool SnakingIn { get; set; } = true;
        public bool SnakingOut { get; set; } = true;
        public bool HitAnimations { get; set; } = true;
        public bool KeyHistory { get; set; } = true;

        /// <summary>The modes whose key rows are drawn in their form for the left of the screen.</summary>
        public List<string> KeyHistoryLeftModes { get; set; } = new();
        public bool HitErrorBar { get; set; } = true;
        public bool ScorePanel { get; set; } = true;

        /// <summary>Show plays made in osu!stable with its score and leaderboard.</summary>
        public bool StableStyle { get; set; } = true;
        // Saved under the name it had when only the results card had a sound.
        [System.Text.Json.Serialization.JsonPropertyName("ResultsSound")]
        public bool CardSounds { get; set; } = true;

        /// <summary>Render the video in several stretches at once.</summary>
        public bool Parts { get; set; } = true;
        public bool FadeOnLowHealth { get; set; } = true;
        public bool LightenDuringBreaks { get; set; } = true;
    }

    /// <summary>
    /// Choices remembered between runs.
    /// </summary>
    public class UserSettings
    {
        public string? LazerFolder { get; set; }
        /// <summary>Videos go beside the program, like everything else it keeps.</summary>
        private static string defaultOutputFolder => Path.Combine(osu_replay_renderer_netcore.DataFolder.Parent, "videos");

        /// <summary>Where earlier versions put videos unless told otherwise.</summary>
        private static string earlierOutputFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "osu-replay-renderer");

        public string OutputFolder { get; set; } = defaultOutputFolder;

        /// <summary>
        /// Whether the folder was chosen, and is to be kept whatever it is called. Settings of
        /// earlier versions do not say.
        /// </summary>
        public bool OutputFolderChosen { get; set; }

        /// <summary>
        /// What to write down for a folder: nothing when it is the one beside the program, so
        /// that it is worked out again wherever the program is next started from.
        /// </summary>
        public static string OutputFolderToKeep(string folder)
            => same(folder, defaultOutputFolder) ? "" : folder;

        private static bool same(string a, string b)
            => string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Whether a folder is the "videos" beside a place the program is no longer in: what
        /// earlier versions wrote down in full, and which stays behind when the program is moved.
        /// </summary>
        private static bool leftBehind(string folder)
        {
            try
            {
                string trimmed = folder.TrimEnd('\\', '/');
                string? parent = Path.GetDirectoryName(trimmed);
                string? program = Path.GetFileName(Environment.ProcessPath);

                return parent != null && program != null
                    && string.Equals(Path.GetFileName(trimmed), "videos", StringComparison.OrdinalIgnoreCase)
                    && !same(parent, osu_replay_renderer_netcore.DataFolder.Parent)
                    && !File.Exists(Path.Combine(parent, program));
            }
            catch (Exception)
            {
                return false;
            }
        }
        public int Resolution { get; set; } = 1;
        public int Fps { get; set; } = 1;
        public int Encoder { get; set; }
        public int Quality { get; set; } = 1;
        /// <summary>The encoding preset: 0 leaves it to the program, 1 to 3 are fast, balanced and high quality.</summary>
        public int Preset { get; set; }
        /// <summary>Frames drawn per frame of the video; 1 is off.</summary>
        public int MotionBlur { get; set; } = 1;
        public Guid Skin { get; set; }
        public string? FFmpegPath { get; set; }

        /// <summary>The osu! API application the leaderboard is fetched with.</summary>
        public string? ApiClientId { get; set; }

        /// <summary>The osu! account, by name or number, whose picture goes with plays that name no account.</summary>
        public string? OfflineProfile { get; set; }

        /// <summary>Its secret, encrypted so that only this Windows account can read it back.</summary>
        public string? ApiClientSecretProtected { get; set; }

        public string GetApiClientSecret()
        {
            if (string.IsNullOrEmpty(ApiClientSecretProtected)) return "";

            try
            {
                byte[] plain = System.Security.Cryptography.ProtectedData.Unprotect(Convert.FromBase64String(ApiClientSecretProtected), null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
                return System.Text.Encoding.UTF8.GetString(plain);
            }
            catch (Exception)
            {
                // Saved under another account or damaged: it has to be entered again.
                return "";
            }
        }

        public void SetApiClientSecret(string secret)
        {
            ApiClientSecretProtected = secret.Length == 0
                ? null
                : Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(System.Text.Encoding.UTF8.GetBytes(secret), null, System.Security.Cryptography.DataProtectionScope.CurrentUser));
        }

        public GameSettings Game { get; set; } = new();

        private static string path => Path.Combine(osu_replay_renderer_netcore.DataFolder.Path, "gui.json");

        public static UserSettings Load()
        {
            try
            {
                if (File.Exists(path))
                {
                    var settings = JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(path)) ?? new UserSettings();

                    // A folder that was never chosen, only defaulted to, follows the new default.
                    if (string.IsNullOrWhiteSpace(settings.OutputFolder)
                        || (!settings.OutputFolderChosen && (same(settings.OutputFolder, earlierOutputFolder) || leftBehind(settings.OutputFolder))))
                        settings.OutputFolder = defaultOutputFolder;

                    return settings;
                }
            }
            catch (Exception)
            {
                // A damaged settings file is not worth failing to start over.
            }

            return new UserSettings();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
            }
        }
    }
}
