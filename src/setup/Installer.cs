using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace EasyModLoader.Setup
{
    /// <summary>What the installer does, without its window.</summary>
    internal static class Installer
    {
        private const string Exe = "People Playground.exe", Helper = "winhttp.dll", HelperConfig = "doorstop_config.ini";

        public static Stream Resource(string name) => Assembly.GetExecutingAssembly().GetManifestResourceStream(name);

        public static bool IsGame(string folder) => !string.IsNullOrEmpty(folder) && File.Exists(Path.Combine(folder, Exe)) && GameFiles.IsGame(folder);

        /// <summary>Looks through all Steam libraries.</summary>
        public static string FindGame()
        {
            var steam = new List<string>
            {
                Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string,
                Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string,
                Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam", "InstallPath", null) as string,
                @"C:\Program Files (x86)\Steam"
            };
            foreach (string folder in steam.Where(s => !string.IsNullOrEmpty(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray())
            {
                string libraries = Path.Combine(folder, "steamapps", "libraryfolders.vdf");
                if (File.Exists(libraries)) steam.AddRange(Regex.Matches(File.ReadAllText(libraries), "\"path\"\\s+\"([^\"]+)\"").Cast<Match>().Select(m => m.Groups[1].Value.Replace(@"\\", @"\")));
            }
            return steam.Where(s => !string.IsNullOrEmpty(s)).Select(s => Path.Combine(s.Replace('/', '\\'), "steamapps", "common", "People Playground")).FirstOrDefault(IsGame);
        }

        /// <summary>The newest version in the game's folder, or null.</summary>
        public static string Installed(string game)
        {
            string home = Path.Combine(game, GameFiles.Home);
            if (!Directory.Exists(home)) return null;
            return Directory.GetDirectories(home).Where(d => File.Exists(Path.Combine(d, "complete"))).Select(Path.GetFileName).Where(n => Version.TryParse(n, out _)).OrderByDescending(n => new Version(n)).FirstOrDefault();
        }

        public static string OwnVersion()
        {
            using (var reader = new StreamReader(Resource("version.txt"))) return reader.ReadToEnd().Trim();
        }

        public static bool IsRunning(string game) => Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Exe)).Length > 0;

        /// <summary>The other loader for C# mods. Both together would start every mod twice.</summary>
        public static bool HasRival(string game)
        {
            string plugins = Path.Combine(game, "BepInEx", "plugins");
            return Directory.Exists(plugins) && Directory.GetFileSystemEntries(plugins, "*RE_PPG*", SearchOption.AllDirectories).Length > 0;
        }

        public static void Install(string game)
        {
            string home = Path.Combine(game, GameFiles.Home);
            bool foreign = HasForeignHelper(game);
            using (var package = new ZipArchive(Resource("package.zip"), ZipArchiveMode.Read))
                foreach (ZipArchiveEntry entry in package.Entries.Where(e => !e.FullName.EndsWith("/")))
                {
                    string name = entry.FullName;
                    if (!name.StartsWith(GameFiles.Home + "/") && (foreign || name != Helper && name != HelperConfig)) continue;
                    string target = Path.Combine(game, name.Replace('/', '\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    using (Stream from = entry.Open())
                    using (FileStream to = File.Create(target)) from.CopyTo(to);
                }
            File.Delete(Path.Combine(home, "bad.txt"));
            Directory.CreateDirectory(Path.Combine(game, "Mods"));
            GameFiles.Repair(game);
        }

        // BepInEx and other tools use the same file name. Theirs stays; then only updates of the game need this installer again.
        private static bool HasForeignHelper(string game)
        {
            string config = Path.Combine(game, HelperConfig);
            return File.Exists(Path.Combine(game, Helper)) && !(File.Exists(config) && File.ReadAllText(config).Contains(GameFiles.Dll));
        }

        public static void Remove(string game)
        {
            GameFiles.Remove(game);
            if (!HasForeignHelper(game))
            {
                File.Delete(Path.Combine(game, Helper));
                File.Delete(Path.Combine(game, HelperConfig));
            }
            Directory.Delete(Path.Combine(game, GameFiles.Home), true);
        }
    }
}
