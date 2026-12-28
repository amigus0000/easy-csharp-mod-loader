using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace EasyModLoader
{
    /// <summary>Turns the findings of the check into words a player understands.</summary>
    internal static class Permissions
    {
        public sealed class Kind
        {
            public string Id, En, Ru;     // fits behind "it wants to", "allow it to", "did not let it"
            public bool Single;     // can be allowed on its own; the others would open everything
            public bool Quiet;      // worth knowing, but no reason to ask
            public string Say => Text.Say(En, Ru);
        }

        private static readonly Kind[] Kinds =
        {
            new Kind { Id = "internet", Single = true, En = "connect to the internet", Ru = "выходить в интернет" },
            new Kind { Id = "record", Single = true, En = "use the microphone or the camera", Ru = "включать микрофон или камеру" },
            new Kind { Id = "clipboard", Single = true, En = "read and change the clipboard", Ru = "читать и менять буфер обмена" },
            new Kind { Id = "steam", Single = true, En = "use your Steam account", Ru = "обращаться к вашему аккаунту Steam" },
            new Kind { Id = "computer", Single = true, En = "look up details about your computer", Ru = "узнавать данные о вашем компьютере" },
            new Kind { Id = "links", Single = true, En = "open web pages", Ru = "открывать страницы в браузере" },
            new Kind { Id = "files", En = "reach files outside of its own folder", Ru = "трогать файлы за пределами своей папки" },
            new Kind { Id = "programs", En = "start other programs", Ru = "запускать другие программы" },
            new Kind { Id = "native", En = "talk to the system directly, past the game", Ru = "обращаться к системе в обход игры" },
            new Kind { Id = "code", En = "make or load code that cannot be checked", Ru = "создавать или подгружать код, который нельзя проверить" },
            new Kind { Id = "hidden", En = "hide what is inside of it", Ru = "скрывать своё содержимое" },
            new Kind { Id = "loader", En = "interfere with the mod loader", Ru = "вмешиваться в работу загрузчика" },
            new Kind { Id = "unusual", En = "use something mods never need", Ru = "использовать то, что модам не нужно" },
            new Kind { Id = "upload", En = "publish things in the Workshop in your name", Ru = "выкладывать что-то в Мастерскую от вашего имени" },
            new Kind { Id = "virus", En = "behave like a virus", Ru = "вести себя как вирус" },
            new Kind { Id = "missing", Quiet = true, En = "use something that is not there", Ru = "использовать то, чего здесь нет" }
        };

        public static Kind Of(string id) => Kinds.FirstOrDefault(k => k.Id == id) ?? Kinds.First(k => k.Id == "unusual");

        /// <summary>What the player has to decide about, in the order of the list above.</summary>
        public static Kind[] ToDecide(IEnumerable<Finding> findings)
        {
            var ids = new HashSet<string>(findings.Select(f => f.Kind));
            return Kinds.Where(k => ids.Contains(k.Id) && !k.Quiet).ToArray();
        }

        /// <summary>One line per kind, with an example of what was found.</summary>
        public static string Lines(IEnumerable<Finding> findings, IEnumerable<Kind> kinds) => string.Join("\n", kinds.Select(k =>
        {
            string[] what = findings.Where(f => f.Kind == k.Id).Select(f => f.What).Where(w => !string.IsNullOrEmpty(w)).Distinct().ToArray();
            string example = what.Length == 0 ? "" : " (" + string.Join(", ", what.Take(2).Select(Tidy)) + (what.Length > 2 ? ", ..." : "") + ")";
            return "- " + k.Say + example;
        }));

        /// <summary>Names come from the mod. Without line breaks and invisible characters they cannot pretend to be text of the loader.</summary>
        public static string OneLine(string text) => Regex.Replace(text ?? "", @"[\p{C}\p{Zl}\p{Zp}\s]+", " ").Trim();

        private static string Tidy(string text)
        {
            text = OneLine(text).Replace("..ctor", "").Replace("UnityEngine.", "").Replace("System.", "");
            return text.Length > 70 ? text.Substring(0, 70) + "..." : text;
        }
    }
}
