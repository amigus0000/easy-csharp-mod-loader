using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEngine.Networking;

namespace EasyModLoader
{
    /// <summary>
    /// The rules of the Workshop do not allow code. So a mod there only says where on GitHub its code is, in a file called
    /// git_link.text, together with the size and the SHA-256 of every file. Nothing else than exactly those files is accepted,
    /// and they go through the same check as all other code.
    /// </summary>
    internal sealed class GitLink
    {
        private sealed class Part { public string Path, Sha256; public long Size; }

        private const long Largest = 300L << 20;
        private readonly string folder, address;
        private readonly List<Part> parts = new List<Part>(); // those that are not here yet

        public string Repository { get; }
        public string Hash => Loading.Hash(System.Text.Encoding.UTF8.GetBytes(address + string.Join("|", parts.Select(p => p.Path + p.Sha256))));
        public long Size => parts.Sum(p => p.Size);

        private GitLink(string folder, string repository, string address)
        {
            this.folder = folder;
            this.address = address;
            Repository = repository;
        }

        /// <summary>Null when there is no such file, or when everything it names is there already.</summary>
        public static GitLink Read(string folder)
        {
            string file = ModPaths.Find(folder, "git_link.text");
            if (file == null) return null;
            try
            {
                JObject json = JObject.Parse(File.ReadAllText(file));
                if ((int?)json["format"] != 1) throw new InvalidDataException(Text.Say("it needs a newer version of the loader", "нужна более новая версия загрузчика"));
                string repository = (string)json["repo"], branch = (string)json["ref"] ?? "HEAD", path = ((string)json["path"] ?? "").Trim('/');
                if (repository == null || !System.Text.RegularExpressions.Regex.IsMatch(repository, @"^[\w.-]+/[\w.-]+$")) throw new InvalidDataException("repo: " + repository);
                Relative(branch);
                if (path.Length > 0) Relative(path);
                var link = new GitLink(folder, repository, "https://raw.githubusercontent.com/" + repository + "/" + Escape(branch) + "/" + (path.Length > 0 ? Escape(path) + "/" : ""));
                foreach (JToken entry in (JArray)json["files"])
                {
                    var part = new Part { Path = Relative((string)entry["path"]), Sha256 = ((string)entry["sha256"] ?? "").ToLowerInvariant(), Size = (long)entry["size"] };
                    if (part.Sha256.Length != 64) throw new InvalidDataException("sha256: " + part.Path);
                    if (!IsHere(folder, part)) link.parts.Add(part);
                }
                if (link.parts.Count > 500 || link.Size > Largest) throw new InvalidDataException(Text.Say("it is too large", "он слишком большой"));
                return link.parts.Count == 0 ? null : link;
            }
            catch (Exception e) { throw new InvalidDataException(Text.Say("The link to the code of this mod is damaged: ", "Ссылка на код этого мода повреждена: ") + e.Message); }
        }

        private static string Relative(string path)
        {
            if (string.IsNullOrEmpty(path) || path.IndexOfAny(new[] { '\\', ':', '?', '#', '\0' }) >= 0 || path.StartsWith("/") || path.Split('/').Any(p => p == ".." || p == "." || p.Length == 0))
                throw new InvalidDataException("path: " + path);
            return path;
        }

        private static string Escape(string path) => string.Join("/", path.Split('/').Select(Uri.EscapeDataString));

        private static bool IsHere(string folder, Part part)
        {
            var file = new FileInfo(Path.Combine(folder, part.Path));
            return file.Exists && file.Length == part.Size && Sum(File.ReadAllBytes(file.FullName)) == part.Sha256;
        }

        private static string Sum(byte[] data)
        {
            using (SHA256 sha = SHA256.Create()) return Loading.Hex(sha.ComputeHash(data));
        }

        /// <summary>Gets the missing files; runs on the main thread. Nothing is put in place before all of them are right.</summary>
        public IEnumerator Fetch(Action<int> progress, Action<string> done)
        {
            var files = new Dictionary<string, byte[]>();
            long all = Math.Max(1, Size), have = 0;
            foreach (Part part in parts)
            {
                using (UnityWebRequest request = UnityWebRequest.Get(address + Escape(part.Path)))
                {
                    UnityWebRequestAsyncOperation loading = request.SendWebRequest();
                    while (!loading.isDone)
                    {
                        if ((long)request.downloadedBytes > part.Size + 1024) request.Abort(); // not the file that was promised
                        progress((int)(100 * (have + Math.Min(part.Size, (long)request.downloadedBytes)) / all));
                        yield return null;
                    }
                    if (request.result != UnityWebRequest.Result.Success) { done(part.Path + ": " + request.error); yield break; }
                    byte[] data = request.downloadHandler.data ?? new byte[0];
                    if (data.Length != part.Size || Sum(data) != part.Sha256)
                    {
                        done(part.Path + ": " + Text.Say("the file on GitHub is not the one the author named. It has been changed since, so it was not used.",
                            "файл на GitHub не тот, что указал автор. С тех пор его изменили, поэтому он не использован."));
                        yield break;
                    }
                    files[part.Path] = data;
                    have += part.Size;
                }
            }
            string problem = null;
            try
            {
                foreach (KeyValuePair<string, byte[]> file in files)
                {
                    string target = Path.Combine(folder, file.Key);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.WriteAllBytes(target, file.Value);
                }
            }
            catch (Exception e) { problem = e.Message; }
            done(problem);
        }
    }
}
