using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine.Networking;

namespace EasyModLoader
{
    /// <summary>Mods that are added by a link to GitHub.</summary>
    internal static class Web
    {
        public const long Largest = 1L << 30;

        public static bool IsLink(string text) => text != null && Regex.IsMatch(text.Trim(), @"^(https?://)?(www\.)?github\.com/[\w.-]+/[\w.-]+", RegexOptions.IgnoreCase);

        /// <summary>Gets the mod a link leads to and puts it into Mods/. Runs on the main thread; "done" gets the names, or null and a problem.</summary>
        public static IEnumerator Install(string link, Action<string> progress, Action<string[], string> done)
        {
            Match parts = Regex.Match(link.Trim(), @"github\.com/([\w.-]+)/([\w.-]+?)(?:\.git)?(?:/(.*?))?/?(?:[?#].*)?$", RegexOptions.IgnoreCase);
            if (!parts.Success) { done(null, Text.Say("this is not a link to a mod on GitHub", "это не ссылка на мод на GitHub")); yield break; }
            string repository = parts.Groups[1].Value + "/" + parts.Groups[2].Value, rest = parts.Groups[3].Value, within = null, address;

            Match page = Regex.Match(rest, @"^(?:tree|blob)/([^/]+)(?:/(.+))?$");
            if (rest.StartsWith("releases/download/") && rest.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) address = "https://github.com/" + repository + "/" + rest;
            else if (rest == "releases" || rest.StartsWith("releases/"))
            {
                string which = rest.StartsWith("releases/tag/") ? "tags/" + rest.Substring("releases/tag/".Length) : "latest";
                address = null;
                using (UnityWebRequest request = UnityWebRequest.Get("https://api.github.com/repos/" + repository + "/releases/" + which))
                {
                    request.SetRequestHeader("User-Agent", "EasyModLoader");
                    yield return request.SendWebRequest();
                    if (request.result != UnityWebRequest.Result.Success) { done(null, request.error); yield break; }
                    try { address = JObject.Parse(request.downloadHandler.text)["assets"]?.Select(a => (string)a["browser_download_url"]).FirstOrDefault(a => a.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)); }
                    catch (Exception e) { Log.Warn("GitHub: " + e.Message); }
                }
                if (address == null) { done(null, Text.Say("this release has no .zip file", "в этом выпуске нет файла .zip")); yield break; }
            }
            else if (rest.Length == 0 || page.Success)
            {
                within = page.Success ? page.Groups[2].Value : "";
                if (within.EndsWith("mod.json", StringComparison.OrdinalIgnoreCase)) within = within.Substring(0, within.Length - "mod.json".Length).TrimEnd('/');
                address = "https://github.com/" + repository + "/archive/" + (page.Success ? page.Groups[1].Value : "HEAD") + ".zip";
            }
            else { done(null, Text.Say("copy the address of the mod's main page on GitHub", "скопируйте адрес главной страницы мода на GitHub")); yield break; }

            string file = Path.Combine(Paths.Downloads, "mod-" + Guid.NewGuid().ToString("N") + ".zip"), problem = null;
            yield return Get(address, file, Largest, progress, p => problem = p);
            if (problem != null) { done(null, problem); yield break; }

            Task<string[]> unpacking = Task.Run(() =>
            {
                try { return Archive.Unpack(file, within, parts.Groups[2].Value).ToArray(); }
                finally { File.Delete(file); }
            });
            while (!unpacking.IsCompleted) yield return null;
            if (unpacking.IsFaulted) { done(null, unpacking.Exception.InnerException.Message); yield break; }
            Settings.Change(s => { foreach (string name in unpacking.Result) s.Links[name] = link.Trim(); });
            done(unpacking.Result, null);
        }

        /// <summary>Downloads into a file. "done" gets null, or what went wrong.</summary>
        public static IEnumerator Get(string address, string file, long largest, Action<string> progress, Action<string> done)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            using (var request = new UnityWebRequest(address, UnityWebRequest.kHttpVerbGET, new DownloadHandlerFile(file) { removeFileOnAbort = true }, null))
            {
                request.SetRequestHeader("User-Agent", "EasyModLoader");
                UnityWebRequestAsyncOperation loading = request.SendWebRequest();
                while (!loading.isDone)
                {
                    if ((long)request.downloadedBytes > largest) request.Abort();
                    progress?.Invoke(request.downloadedBytes < 1 << 20 ? "..." : request.downloadProgress > 0 && request.downloadProgress < 1 ? (int)(request.downloadProgress * 100) + "%" : (request.downloadedBytes >> 20) + " MB");
                    yield return null;
                }
                done(request.result == UnityWebRequest.Result.Success ? null : (request.responseCode == 404 ? Text.Say("there is nothing at this address", "по этому адресу ничего нет") : request.error));
            }
        }
    }
}
