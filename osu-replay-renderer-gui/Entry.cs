using System;
using System.Runtime.InteropServices;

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
