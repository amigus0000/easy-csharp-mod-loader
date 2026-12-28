using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace EasyModLoader
{
    /// <summary>
    /// Takes a mod away when the player presses Delete. What lies in Mods/ moves to Mods/.deleted/ and is erased a week later:
    /// the folder may be the only copy of somebody's own work. A mod from the Workshop is unsubscribed from, and Steam removes
    /// its files once the game has been closed.
    /// </summary>
    internal static class Removal
    {
        private const int Days = 7; // also named in the question to the player
        private static string Bin => Path.Combine(Paths.Mods, ".deleted");

        /// <summary>Moves a folder or file of Mods/ out of the way. Fails when something in it is in use, which Windows does not allow.</summary>
        public static void Move(string path)
        {
            if (IsLink(path)) Unlink(path); // the folder itself lies elsewhere and stays
            else
            {
                Directory.CreateDirectory(Bin);
                string name = Path.GetFileName(path), kept = Path.Combine(Bin, name);
                for (int i = 2; Directory.Exists(kept) || File.Exists(kept); i++) kept = Path.Combine(Bin, name + " (" + i + ")");
                if (Directory.Exists(path)) Directory.Move(path, kept);
                else File.Move(path, kept);
                File.SetLastWriteTimeUtc(kept, DateTime.UtcNow); // the week begins now
            }
            // A folder around the mod that is empty now
            for (string around = Path.GetDirectoryName(path); around.Length > Paths.Mods.Length && !Directory.EnumerateFileSystemEntries(around).Any(); around = Path.GetDirectoryName(around)) Directory.Delete(around);
        }

        /// <summary>At the start of the game, before anybody has looked into Mods/: what was in use when the player wanted it gone.</summary>
        public static void Finish()
        {
            string[] waiting = Settings.Current.DeleteNext.ToArray();
            if (waiting.Length == 0) return;
            foreach (string name in waiting)
            {
                try
                {
                    string path = Path.GetFullPath(Path.Combine(Paths.Mods, name));
                    if (path.StartsWith(Paths.Mods + Path.DirectorySeparatorChar, StringComparison.Ordinal) && (Directory.Exists(path) || File.Exists(path))) Move(path);
                }
                catch (Exception e) { Log.Warn("could not delete '" + name + "': " + e.Message); } // it is in the list again, switched off
            }
            Settings.Change(s => s.DeleteNext.Clear());
        }

        /// <summary>Erases for good what has been lying there for a week.</summary>
        public static void EraseOld()
        {
            if (!Directory.Exists(Bin)) return;
            foreach (string old in Directory.GetFileSystemEntries(Bin).Where(e => DateTime.UtcNow - File.GetLastWriteTimeUtc(e) > TimeSpan.FromDays(Days)))
            {
                try { Erase(old); }
                catch (Exception e) { Log.Warn("could not erase " + old + ": " + e.Message); }
            }
            if (!Directory.EnumerateFileSystemEntries(Bin).Any()) Directory.Delete(Bin);
        }

        /// <summary>Not Directory.Delete(path, true): a link has to go without the folder it leads to.</summary>
        private static void Erase(string path)
        {
            if (IsLink(path)) { Unlink(path); return; }
            if (Directory.Exists(path))
            {
                foreach (string inside in Directory.GetFileSystemEntries(path))
                {
                    try { Erase(inside); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // the rest can go all the same
                }
                Directory.Delete(path); // fails if something is left
                return;
            }
            FileAttributes attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly); // Windows would refuse
            File.Delete(path);
        }

        public static bool IsLink(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

        /// <summary>
        /// Takes away the link and never what it leads to. Fails for links of Linux under Wine. Moving those instead would be
        /// worse: Wine then moves the folder behind the link.
        /// </summary>
        private static void Unlink(string path)
        {
            if (!Directory.Exists(path)) File.Delete(path);
            else if (!Platform.Windows) Directory.Delete(path);
            // On Windows Mono takes a linked folder for a file, which the system refuses.
            else if (!RemoveDirectory(path)) throw new IOException(path + ": error " + Marshal.GetLastWin32Error());
        }

        [DllImport("kernel32", EntryPoint = "RemoveDirectoryW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool RemoveDirectory(string path);

        public static Task<bool> Unsubscribe(string number)
        {
            Func<Task<bool>> end = Subscription(number, out bool connected);
            return connected ? end() : throw new InvalidOperationException(Text.Say("the game is not connected to Steam", "игра не подключена к Steam"));
        }

        /// <summary>The library that talks to Steam has another name on every system, so its functions are looked up.</summary>
        private static Func<Task<bool>> Subscription(string number, out bool connected)
        {
            Assembly steam = Assembly.Load(typeof(SteamWorkshopController).Assembly.GetReferencedAssemblies().First(a => a.Name.StartsWith("Facepunch.Steamworks", StringComparison.Ordinal)));
            connected = (bool)steam.GetType("Steamworks.SteamClient", true).GetProperty("IsValid").GetValue(null);
            object id = steam.GetType("Steamworks.Data.PublishedFileId", true).GetMethod("op_Implicit", new[] { typeof(ulong) }).Invoke(null, new object[] { ulong.Parse(number) });
            object item = Activator.CreateInstance(steam.GetType("Steamworks.Ugc.Item", true), id);
            MethodInfo end = item.GetType().GetMethod("Unsubscribe", Type.EmptyTypes) ?? throw new MissingMethodException("Unsubscribe");
            return () => (Task<bool>)end.Invoke(item, null);
        }
    }
}
