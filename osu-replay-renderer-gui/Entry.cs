using System;
using System.Runtime.InteropServices;
using System.Windows;

namespace OsuReplayRendererGui
{
    /// <summary>
    /// One program, two jobs: started plainly it shows the window; started with
    /// arguments it is the renderer, which is how the window runs each render.
    /// </summary>
    public static class Entry
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length > 0)
            {
                useCallersConsole();
                return osu_replay_renderer_netcore.Program.Main(args);
            }

            if (!osu_replay_renderer_netcore.DataFolder.CanWrite())
            {
                MessageBox.Show(
                    "프로그램이 있는 폴더에 파일을 쓸 수 없어서 실행할 수 없습니다.\n\n"
                    + osu_replay_renderer_netcore.DataFolder.Parent
                    + "\n\n설정과 영상은 프로그램 옆에 저장됩니다. 문서나 바탕 화면처럼 파일을 쓸 수 있는 폴더로 옮긴 뒤 다시 실행해 주세요.",
                    "osu! 리플레이 렌더러", MessageBoxButton.OK, MessageBoxImage.Warning);
                return 1;
            }

            var app = new App();
            app.InitializeComponent();
            return app.Run();
        }

        /// <summary>
        /// A windowed program has no console of its own. When run from a terminal
        /// without its output being collected, borrow the terminal so messages show up.
        /// </summary>
        private static void useCallersConsole()
        {
            const int standard_output = -11;
            const int parent_process = -1;

            IntPtr handle = GetStdHandle(standard_output);
            if (handle == IntPtr.Zero || handle == new IntPtr(-1)) AttachConsole(parent_process);
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetStdHandle(int handle);

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int processId);
    }
}
