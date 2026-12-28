using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEngine;

namespace EasyModLoader
{
    public static class Info
    {
        public const string Name = "Easy C# Mod Loader", Version = "1.0.1", Author = "AMIGUS";
        public const string Repository = "https://github.com/amigus0000/easy-csharp-mod-loader";
    }

    /// <summary>Started by EasyModLoader.Boot.dll, which picks the newest version that works.</summary>
    public static class Loader
    {
        internal static ModList List;
        internal static LoaderBehaviour Behaviour;
        internal static Action Confirm; // tells Boot that this version works

        /// <param name="folder">where this version lies</param>
        public static void Start(string folder, Action confirm)
        {
            // Whatever has changed in the game's code, compiled mods must not outlive it.
            Paths.Set(Application.dataPath, folder, typeof(ModAPI).Module.ModuleVersionId.ToString("N").Substring(0, 8) + "-" + Info.Version);
            Confirm = confirm;
            AppDomain.CurrentDomain.AssemblyResolve += FindLibrary;
            Text.Load();
            Settings.Load();

            var host = new GameObject("EasyModLoader") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(host);
            Behaviour = host.AddComponent<LoaderBehaviour>();

            string other = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name).FirstOrDefault(n => n == "PpgLinuxLoader" || n.StartsWith("RE_PPG"));
            if (other != null)
            {
                // Two loaders would start every mod twice.
                Behaviour.Rival = other == "PpgLinuxLoader" ? "C# Mod Loader for Linux" : "RE_PPG";
                Log.Warn(Behaviour.Rival + " is installed as well, so this loader stays out of the way");
                return;
            }

            CrashGuard.Check();
            Loading.References = ModCheck.References();
            Sandbox.Stopped += Ui.OnStopped;
            Loading.Unchecked = StopTheGame;
            Guard.AskToOpen = Ui.AskToOpen;
            Removal.Finish();
            List = new ModList();
            List.Folders = new Folders(List);
            ModLoaderRegistry.AddLoader(List);
            ModLoaderRegistry.OnModLoaded.AddListener(Ui.KeepPlace);
            ModLoaderRegistry.AddSource(List.Folders); // comes before the game's own, so archives are unpacked first
            Task.Run(() => CleanUp());
            Log.Info("version " + Info.Version + " started, game " + GameInfo.Version);
        }

        /// <summary>The last line of defence. No honest mod gets here, and nobody can say what that code would do.</summary>
        private static void StopTheGame(string file)
        {
            Log.Error("a library that nobody has checked was loaded, so the game is closed: " + file);
            CrashGuard.Accuse(List.Owner(file));
            System.Diagnostics.Process.GetCurrentProcess().Kill();
        }

        private static Assembly FindLibrary(object sender, ResolveEventArgs request)
        {
            string name = new AssemblyName(request.Name).Name;
            if (name == "EasyModLoader") return typeof(Loader).Assembly;
            if (name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || name.StartsWith("~") || name.EndsWith(".resources")) return null;
            string file = Path.Combine(Paths.Version, "lib", name + ".dll");
            if (File.Exists(file)) return Assembly.LoadFrom(file);
            return List?.FindLibrary(name, request.RequestingAssembly);
        }

        /// <summary>What was compiled for another version of the game or loader is of no use any more, nor what was deleted a week ago.</summary>
        private static void CleanUp()
        {
            try
            {
                Removal.EraseOld();
                foreach (string old in Directory.GetDirectories(Path.GetDirectoryName(Paths.Cache)).Where(d => d != Paths.Cache)) Directory.Delete(old, true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static class Log
    {
        public static void Info(string text) => Debug.Log("[EasyModLoader] " + text);
        public static void Warn(string text) => Debug.LogWarning("[EasyModLoader] " + text);
        public static void Error(string text) => Debug.LogError("[EasyModLoader] " + text);
    }

    /// <summary>What the player reads. English, or Russian on a Russian system; the game's font has both.</summary>
    internal static class Text
    {
        private static bool russian;

        /// <summary>On Linux the language of the system is asked directly, because Steam's container may lack its locale.</summary>
        public static void Load()
        {
            russian = Application.systemLanguage == SystemLanguage.Russian;
            if (Platform.Windows) return;
            string value = new[] { "LC_ALL", "LC_MESSAGES", "LANG" }.Select(Environment.GetEnvironmentVariable).FirstOrDefault(v => !string.IsNullOrEmpty(v));
            if (value != null) russian = value.StartsWith("ru", StringComparison.OrdinalIgnoreCase);
        }

        public static string Say(string en, string ru) => russian ? ru : en;
    }
}
