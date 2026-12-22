using osu.Framework;
using osu.Framework.Platform;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace osu_replay_renderer_netcore.CustomHosts
{
    public static class CrossPlatform
    {
        public static IEnumerable<string> GetUserStoragePaths()
        {
            switch (RuntimeInfo.OS)
            {
                case RuntimeInfo.Platform.Windows:
                    yield return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                    break;

                case RuntimeInfo.Platform.Linux:
                case RuntimeInfo.Platform.macOS:
                    // https://github.com/ppy/osu-framework/blob/master/osu.Framework/Platform/Linux/LinuxGameHost.cs
                    string xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
                    if (!string.IsNullOrEmpty(xdg)) yield return xdg;
                    yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Personal), ".local", "share");
                    // foreach (string path in baseHost.UserStoragePaths) yield return path;
                    break;

                default: throw new InvalidOperationException($"Unknown platform: {Enum.GetName(typeof(RuntimeInfo.Platform), RuntimeInfo.OS)}");
            }
        }

        /// <summary>
        /// Create the platform window. The concrete window classes are internal to
        /// osu!framework, so they are looked up by name instead of referenced directly.
        /// </summary>
        public static IWindow GetWindow(GraphicsSurfaceType surface, string appName)
        {
            string sdl = FrameworkEnvironment.UseSDL3 ? "SDL3" : "SDL2";

            (string typeName, object[] args) = RuntimeInfo.OS switch
            {
                RuntimeInfo.Platform.Windows => ($"osu.Framework.Platform.Windows.{sdl}WindowsWindow", new object[] { surface, appName }),
                RuntimeInfo.Platform.Linux => ($"osu.Framework.Platform.Linux.{sdl}LinuxWindow", new object[] { surface, appName, false }),
                RuntimeInfo.Platform.macOS => ($"osu.Framework.Platform.MacOS.{sdl}MacOSWindow", new object[] { surface, appName }),
                _ => throw new InvalidOperationException($"Unknown platform: {Enum.GetName(typeof(RuntimeInfo.Platform), RuntimeInfo.OS)}")
            };

            Type type = typeof(GameHost).Assembly.GetType(typeName)
                ?? throw new InvalidOperationException($"Window type not found in osu!framework: {typeName}");

            return (IWindow)Activator.CreateInstance(
                type,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                null, args, null);
        }
    }
}
