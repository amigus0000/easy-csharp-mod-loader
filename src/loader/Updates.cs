using System;
using System.Collections;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace EasyModLoader
{
    /// <summary>
    /// Gets new versions of the loader from its GitHub page. Only what has been signed with the author's key is accepted, so
    /// a stolen GitHub account is not enough to reach the players. A new version gets a folder of its own next to the running
    /// one and starts with the next start of the game; if it does not work there, Boot goes back to this one.
    /// </summary>
    internal static class Updates
    {
        private const long Largest = 60L << 20;

        /// <summary>The version that will start next time, or null.</summary>
        public static string Ready { get; private set; }

        private static string Source => Environment.GetEnvironmentVariable("EASYMODLOADER_UPDATES") ?? Info.Repository + "/releases/latest/download/";

        public static IEnumerator Look()
        {
            if (!Settings.Current.AutoUpdate) yield break;
            yield return new WaitForSecondsRealtime(4); // the menu comes first
            string text;
            using (UnityWebRequest request = UnityWebRequest.Get(Source + "update.txt"))
            {
                request.timeout = 30;
                yield return request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success) { Log.Info("no answer about updates: " + request.error); yield break; }
                text = request.downloadHandler.text;
            }

            JObject news;
            string version, package, sum;
            try
            {
                news = Read(text);
                version = (string)news["version"];
                package = (string)news["package"];
                sum = (string)news["sha256"];
                if (new Version(version) <= new Version(Info.Version)) yield break;
                if (package.IndexOfAny(new[] { '/', '\\', ':' }) >= 0) throw new InvalidDataException("package: " + package);
                if (File.Exists(Path.Combine(Paths.Home, version, "complete")))
                {
                    string bad = Path.Combine(Paths.Home, "bad.txt"); // versions that Boot has given up on
                    if (!File.Exists(bad) || !File.ReadAllLines(bad).Contains(version)) Ready = version;
                    yield break;
                }
            }
            catch (Exception e) { Log.Warn("the news about updates cannot be used: " + e.Message); yield break; }

            string file = Path.Combine(Paths.Downloads, "update.zip"), problem = null;
            yield return Web.Get(Source + package, file, Largest, null, p => problem = p);
            if (problem == null)
            {
                Task unpacking = Task.Run(() => Unpack(file, version, sum));
                while (!unpacking.IsCompleted) yield return null;
                problem = unpacking.Exception?.InnerException?.Message;
            }
            if (problem != null) { Log.Warn("update to " + version + " failed: " + problem); yield break; }
            Ready = version;
            Log.Info("version " + version + " is here and starts with the next start of the game");
            Loader.List?.RefreshAll();
        }

        /// <summary>First line: the signature. The rest: what it signs.</summary>
        public static JObject Read(string text)
        {
            int end = text.IndexOf('\n');
            if (end < 0) throw new InvalidDataException("no signature");
            string body = text.Substring(end + 1);
            using (var rsa = new RSACryptoServiceProvider { PersistKeyInCsp = false })
            using (var key = new StreamReader(typeof(Updates).Assembly.GetManifestResourceStream("update-key.xml")))
            {
                rsa.FromXmlString(key.ReadToEnd());
                if (!rsa.VerifyData(Encoding.UTF8.GetBytes(body), "SHA256", Convert.FromBase64String(text.Substring(0, end).Trim()))) throw new InvalidDataException("the signature is not the author's");
            }
            return JObject.Parse(body);
        }

        private static void Unpack(string file, string version, string sum)
        {
            try
            {
                using (SHA256 sha = SHA256.Create())
                using (FileStream content = File.OpenRead(file))
                    if (Loading.Hex(sha.ComputeHash(content)) != sum) throw new InvalidDataException("the file is damaged");

                string folder = Path.Combine(Paths.Home, version), prefix = "EasyModLoader/" + version + "/";
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
                using (FileStream content = File.OpenRead(file))
                using (var zip = new ZipArchive(content, ZipArchiveMode.Read))
                {
                    foreach (ZipArchiveEntry entry in zip.Entries.Where(e => e.FullName.StartsWith(prefix, StringComparison.Ordinal) && !e.FullName.EndsWith("/") && !e.FullName.EndsWith("/complete")))
                    {
                        if (!Archive.IsPlain(entry.FullName)) throw new InvalidDataException(entry.FullName);
                        string target = Path.Combine(folder, entry.FullName.Substring(prefix.Length));
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        using (Stream from = entry.Open())
                        using (FileStream to = File.Create(target)) from.CopyTo(to);
                    }
                }
                if (!File.Exists(Path.Combine(folder, "EasyModLoader.dll"))) throw new InvalidDataException("the package is incomplete");
                File.WriteAllText(Path.Combine(folder, "complete"), version); // last, so that a half finished folder never starts
            }
            finally { File.Delete(file); }
        }
    }
}
