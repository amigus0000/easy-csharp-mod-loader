using System.IO;

namespace EasyModLoader
{
    public static class Platform
    {
        public static readonly bool Windows = Path.DirectorySeparatorChar == '\\';
    }

    public static class Paths
    {
        public static string Game, Managed, Mods, Workshop; // the game
        public static string Home, Version, Data, Cache, Settings, Downloads; // the loader

        /// <param name="data">the game's "People Playground_Data" folder</param>
        /// <param name="version">the folder this version of the loader was started from</param>
        /// <param name="tag">changes whenever compiled mods must not be used any longer</param>
        public static void Set(string data, string version, string tag)
        {
            data = Path.GetFullPath(data);
            Game = Path.GetDirectoryName(data);
            Managed = Path.Combine(data, "Managed");
            Mods = Path.Combine(Game, "Mods");
            Workshop = Path.GetFullPath(Path.Combine(Game, "..", "..", "workshop", "content", "1118200"));
            Home = Path.Combine(Game, "EasyModLoader");
            Version = version;
            Data = Path.Combine(Home, "data");
            Cache = Path.Combine(Home, "cache", tag);
            Settings = Path.Combine(Home, "settings.json");
            Downloads = Path.Combine(Home, "downloads");
        }
    }
}
