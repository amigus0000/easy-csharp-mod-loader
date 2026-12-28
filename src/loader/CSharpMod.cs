using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EasyModLoader
{
    internal enum ModState { Off, Downloading, Checking, Failed, Asking, Dangerous, Running }

    internal sealed class CSharpModInfo : IModInfo
    {
        public string Name { get; set; }
        public string Identifier { get; set; }
        public string[] Authors { get; set; }
        public string Summary { get; set; }
        public string Version { get; set; }
        public string GameVersion { get; set; }
        public string[] Tags { get; set; }
        public string[] Dependencies { get; } = new string[0];
        public string[] LoadBefore { get; } = new string[0];
        public string[] LoadAfter { get; } = new string[0];
    }

    /// <summary>One mod folder: what is on disk, and what of it is running.</summary>
    internal sealed class CSharpMod
    {
        public string Folder;          // full path
        public string Key;             // name in settings.json: "Folder", "Folder/Inner" or "workshop/123"
        public string Broken;          // why there is nothing to run, e.g. a damaged mod.json
        public bool IsFile;            // an archive that could not be unpacked
        public Mod Mod;                // what the game's own list shows
        public ModMetaData Meta;       // what ModAPI hands to the mod
        public CSharpModInfo Info;
        public string[] Sources;       // full paths
        public string[] Libraries;     // finished .dll files, full paths
        public GitLink Link;           // set while code is missing that lies on GitHub
        public string Hash;            // of the code on disk

        public volatile ModState State;
        public string[] Problems = new string[0];
        public CheckResult Check;      // what the check found, once it has run
        public bool Asked;             // the player has just pressed Enable and expects an answer
        public string Progress;
        public Sprite Thumbnail;
        public bool ThumbnailLoaded;

        // The running copy
        public string Running;         // hash and mode it was started with
        public Assembly Assembly;
        public Type EntryType;
        public Sandbox Box;            // null for a mod with full access

        public bool Wanted => Settings.IsEnabled(Key);
        public bool FromWorkshop => Key.StartsWith("workshop/", StringComparison.Ordinal);
        public bool Exists => IsFile ? File.Exists(Folder) : Directory.Exists(Folder);

        /// <summary>A mod that cannot be read is listed too, with the reason: otherwise it would just be missing.</summary>
        public static CSharpMod NotReadable(string path, string key, string reason)
        {
            var meta = new ModMetaData { Name = Path.GetFileName(path), Author = "", Description = reason, EntryPoint = "", Tags = new string[0], MetaPath = path, MetaLocation = path };
            return new CSharpMod
            {
                Folder = path, Key = key, Meta = meta, Broken = reason, Problems = new[] { reason }, State = ModState.Failed, IsFile = File.Exists(path),
                Hash = "broken: " + reason, Sources = new string[0], Libraries = new string[0],
                Info = new CSharpModInfo { Name = meta.Name, Identifier = "csharp." + key, Authors = new[] { "?" }, Summary = "", Version = "", GameVersion = "", Tags = new string[0] }
            };
        }

        public static bool HasScripts(DirectoryInfo folder) => folder.EnumerateFiles("*", SearchOption.AllDirectories).Any(f => f.Extension.Equals(".cs", StringComparison.OrdinalIgnoreCase));

        /// <summary>Null when the folder does not hold a C# mod.</summary>
        public static CSharpMod Read(DirectoryInfo folder, string key)
        {
            string file = ModPaths.Find(folder.FullName, "mod.json");
            if (file == null) return null;
            string text = File.ReadAllText(file);
            JObject json;
            try { json = JObject.Parse(text); }
            catch (JsonException e) { throw new InvalidDataException(Text.Say("mod.json is damaged: ", "Файл mod.json повреждён: ") + e.Message); }
            string[] scripts = (json.GetValue("Scripts", StringComparison.OrdinalIgnoreCase) as JArray)?.Select(s => (string)s).Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
            if (scripts == null || !scripts.Any(s => s.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))) return null;

            ModMetaData meta = JsonConvert.DeserializeObject<ModMetaData>(text);
            meta.Name = string.IsNullOrWhiteSpace(meta.Name) ? folder.Name : meta.Name;
            meta.Author = meta.Author ?? "?";
            meta.Description = meta.Description ?? "";
            meta.EntryPoint = string.IsNullOrWhiteSpace(meta.EntryPoint) ? "Mod.Mod" : meta.EntryPoint.Trim();
            meta.Tags = meta.Tags ?? new string[0];
            meta.MetaPath = file;
            meta.MetaLocation = folder.FullName;

            var mod = new CSharpMod { Folder = folder.FullName, Key = key, Meta = meta, Link = GitLink.Read(folder.FullName) };
            if (mod.Link != null)
            {
                // The code is on GitHub and not here yet. Until then the mod is known by what it is going to get.
                mod.Sources = mod.Libraries = new string[0];
                mod.Hash = "link: " + mod.Link.Hash;
            }
            else
            {
                mod.Sources = scripts.Select(mod.LocateScript).ToArray();
                mod.Libraries = Loading.LibrariesIn(folder.FullName);
                mod.Hash = mod.ComputeHash();
                meta.ContentHash = Convert.ToUInt32(mod.Hash.Substring(0, 8), 16);
            }

            string id = (string)json.GetValue("Identifier", StringComparison.OrdinalIgnoreCase);
            mod.Info = new CSharpModInfo
            {
                Name = meta.Name, Identifier = string.IsNullOrWhiteSpace(id) ? "csharp." + key : id, Authors = new[] { meta.Author }, Summary = meta.Description,
                Version = meta.ModVersion ?? "", GameVersion = meta.GameVersion ?? "", Tags = meta.Tags
            };
            return mod;
        }

        private string LocateScript(string relative) => ModPaths.Find(Folder, relative) ?? throw new FileNotFoundException(
            Text.Say("A script is missing: ", "Не хватает скрипта: ") + relative + Text.Say(". Copy the whole mod folder again.", ". Скопируйте папку мода целиком ещё раз."));

        /// <summary>Covers all of the mod's code, so a decision of the player ends when the code changes, and only then.</summary>
        private string ComputeHash()
        {
            using (var data = new MemoryStream())
            using (var writer = new BinaryWriter(data))
            {
                writer.Write(Meta.EntryPoint);
                foreach (string file in Sources.Concat(Libraries))
                {
                    writer.Write(file.Substring(Folder.Length).Replace('\\', '/'));
                    using (SHA256 sha = SHA256.Create())
                    using (FileStream content = File.OpenRead(file)) writer.Write(sha.ComputeHash(content));
                }
                writer.Flush();
                return Loading.Hash(data.ToArray());
            }
        }
    }
}
