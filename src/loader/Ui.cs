using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace EasyModLoader
{
    /// <summary>Everything the player sees: the loader's own card, the cards of the mods, and the questions.</summary>
    internal static class Ui
    {
        private static readonly Color Good = new Color(0.45f, 0.85f, 0.45f), Wait = new Color(1f, 0.75f, 0.2f), Bad = new Color(1f, 0.35f, 0.3f), Dim = Color.gray;
        private static string cardStatus = "";
        private static ModEntryUiBehaviour cardUi;

        // ---- the loader's own card ----

        public static Mod CreateCard() => new Mod(new CSharpModInfo
        {
            Name = Info.Name, Identifier = "easy-csharp-mod-loader", Authors = new[] { Info.Author }, Version = Info.Version, GameVersion = GameInfo.Version.ToString(),
            Tags = new string[0], Summary = Text.Say("Adds C# mods. Checks every mod and keeps it in a sandbox.", "Добавляет C#-моды. Проверяет каждый мод и держит его в песочнице.")
        }, null, null, new FileInfo(Path.Combine(Paths.Home, "README.md")));

        /// <summary>The game has just filled in the card like any other mod's.</summary>
        public static void DecorateCard(ModEntryUiBehaviour ui)
        {
            cardUi = ui;
            ui.TitleText.text = "Easy C# <color=#E8743B>mod</color> loader";
            ui.SubtitleText.text = Info.Version + "  |  " + (Updates.Ready != null ? Text.Say("version " + Updates.Ready + " starts next time", "версия " + Updates.Ready + " включится при следующем запуске")
                : Settings.Current.AutoUpdate ? Text.Say("updates itself", "обновляется сам") : Text.Say("updates are off", "обновления выключены"));
            Clear(ui);
            CardStatus(cardStatus);
            ui.AddButton(Text.Say("Add mod", "Добавить мод"), AskForMod);
            ui.AddButton(Text.Say("Help", "Помощь"), () => Tell(Help));
        }

        private static void CardStatus(string text)
        {
            cardStatus = text;
            if (!cardUi) return;
            cardUi.StatusText.text = text.Length > 0 ? text : Text.Say("ON", "ВКЛЮЧЁН");
            cardUi.StatusText.color = text.Length > 0 ? Wait : Good;
        }

        private static string Help => Text.Say(
            "How to add a C# mod\n\n1. Press Add mod and paste a link from GitHub or choose a .zip file. Mods you subscribe to in the Workshop appear by themselves.\n2. Press Enable on the mod's card.\n3. Load a map.\n\nDelete on the card takes a mod away again.\n\n" +
            "Every mod is checked first and then runs in a sandbox: it sees its own folder and the game, not your files and not the internet. If it wants more, you are asked.",
            "Как добавить C#-мод\n\n1. Нажмите \"Добавить мод\" и вставьте ссылку с GitHub или выберите файл .zip. Моды из Мастерской, на которые вы подписаны, появятся сами.\n2. Нажмите Enable на карточке мода.\n3. Загрузите карту.\n\nЛишний мод убирает кнопка \"Удалить\" на его карточке.\n\n" +
            "Каждый мод сначала проверяется, а потом работает в песочнице: ему видны его папка и игра, но не ваши файлы и не интернет. Если моду нужно больше, загрузчик спросит вас.");

        // ---- adding mods ----

        private static void AskForMod()
        {
            string copied = GUIUtility.systemCopyBuffer;
            DialogBox box = null;
            box = Remember(DialogBoxManager.TextEntry(Text.Say("Paste a link to the mod on GitHub, or choose a file", "Вставьте ссылку на мод с GitHub или выберите файл"), "https://github.com/...",
                Careful(Text.Say("Download", "Скачать"), () => Download(box.EnteredText)),
                Careful(Text.Say("Choose a file", "Выбрать файл"), ChooseFile),
                new DialogButton(Text.Say("Cancel", "Отмена"), true)));
            if (Web.IsLink(copied) && copied.Length < 300) Loader.Behaviour.NextFrame(() => { if (box) box.EnteredText = copied.Trim(); });
        }

        public static void Download(string link)
        {
            if (!Web.IsLink(link)) { Tell(Text.Say("This is not a link to a mod on GitHub.", "Это не ссылка на мод на GitHub.")); return; }
            CardStatus("...");
            Loader.Behaviour.StartCoroutine(Web.Install(link, CardStatus, (added, problem) =>
            {
                CardStatus("");
                Report(added, problem == null ? new string[0] : new[] { problem });
            }));
        }

        /// <summary>The game's own file window; copies or unpacks the choice into Mods/.</summary>
        private static void ChooseFile() => FilePicker.OpenFile(new[] { new FilePicker.Filter(Text.Say("Mods (.zip or mod.json)", "Моды (.zip или mod.json)"), new[] { "zip", "json" }) }, true, files =>
        {
            if (files == null || files.Length == 0) return;
            Task.Run(() =>
            {
                var added = new List<string>();
                var problems = new List<string>();
                foreach (string file in files.Where(f => !string.IsNullOrWhiteSpace(f)))
                {
                    try { added.AddRange(Path.GetFileName(file).Equals("mod.json", StringComparison.OrdinalIgnoreCase) ? Archive.Copy(file) : Archive.Unpack(file)); }
                    catch (Exception e)
                    {
                        Log.Error("could not add " + file + ": " + e);
                        problems.Add(Path.GetFileName(file) + ": " + e.Message);
                    }
                }
                Loader.List.Later(() => Report(added, problems));
            });
        });

        private static void Report(ICollection<string> added, ICollection<string> problems)
        {
            Loader.List.Folders.LookAgain();
            if ((added?.Count ?? 0) + problems.Count == 0) return;
            string text = added == null || added.Count == 0 ? "" : Text.Say("Added: ", "Добавлено: ") + string.Join(", ", added) + Text.Say("\n\nNow press Enable on the mod's card.", "\n\nТеперь нажмите Enable на карточке мода.");
            if (problems.Count > 0) text += (text.Length > 0 ? "\n\n" : "") + Text.Say("Not added:\n", "Не добавлено:\n") + string.Join("\n", problems.Select(p => "- " + p));
            Tell(Clean(text));
        }

        // ---- the cards of the mods ----

        public static void Decorate(ModEntryUiBehaviour ui, CSharpMod mod)
        {
            if (mod.FromWorkshop) ui.SubtitleText.text += Text.Say("  |  Workshop", "  |  Мастерская");
            if (mod.Link != null) ui.SubtitleText.text += Text.Say("  |  code on GitHub", "  |  код на GitHub");
            Status(ui, mod);
            var buttons = new List<Button>();
            void Add(string label, UnityEngine.Events.UnityAction action) => buttons.Add(ui.AddButton(label, action));
            bool runs = mod.Broken == null && mod.State != ModState.Dangerous;
            if (!runs || mod.State == ModState.Asking) Clear(ui); // nothing here can be enabled
            else buttons.Add(ui.ButtonContainer.GetChild(ui.ButtonContainer.childCount - 1).GetComponent<Button>()); // the game's own: Enable or Disable

            if (mod.State == ModState.Dangerous) Add(Text.Say("Why?", "Почему?"), () => ShowDanger(mod));
            else if (mod.State == ModState.Failed) Add(Text.Say("Why?", "Почему?"), () => ShowError(mod));
            else if (mod.State == ModState.Asking) Add(Text.Say("Decide", "Решить"), () => Ask(mod));
            if (runs && mod.State != ModState.Failed && mod.Check != null) Add(Text.Say("Check", "Проверка"), () => ShowCheck(mod));
            if (runs && Settings.Current.Links.TryGetValue(mod.Key, out string link)) Add(Text.Say("Update", "Обновить"), () => Download(link));
            if (mod.State != ModState.Checking && mod.State != ModState.Downloading)
            {
                Add(mod.FromWorkshop ? Unsubscribe : Delete, () => AskToDelete(mod));
                buttons.Last().GetComponentInChildren<TextMeshProUGUI>().color = Dim;
            }
            Fit(ui, buttons);
        }

        /// <summary>A card has room for three buttons of the game's size.</summary>
        private static void Fit(ModEntryUiBehaviour ui, List<Button> buttons)
        {
            var column = ui.ButtonContainer.GetComponent<VerticalLayoutGroup>();
            if (!column) return;
            bool many = buttons.Count > 3;
            column.spacing = many ? 4 : 5;
            if (!many) return;
            float height = Mathf.Floor((ui.ButtonContainer.rect.height - column.spacing * (buttons.Count - 1)) / buttons.Count);
            if (height < 20) return; // not laid out yet
            foreach (Button button in buttons) ((RectTransform)button.transform).SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
        }

        public static void Status(ModEntryUiBehaviour ui, CSharpMod mod)
        {
            void Show(string text, Color color) { ui.StatusText.text = text; ui.StatusText.color = color; }
            switch (mod.State) // the field holds eight letters
            {
                case ModState.Downloading: Show(mod.Progress ?? "...", Wait); break;
                case ModState.Checking: Show(Text.Say("CHECKING", "ПРОВЕРКА"), Wait); break;
                case ModState.Failed: Show(Text.Say("ERROR", "ОШИБКА"), Bad); break;
                case ModState.Asking: Show(Text.Say("QUESTION", "ВОПРОС"), Wait); break;
                case ModState.Dangerous: Show(Text.Say("DANGER", "ОПАСЕН"), Bad); break;
                case ModState.Running when mod.Box == null: Show(Text.Say("TRUSTED", "ДОВЕРЕН"), Wait); break;
                case ModState.Running: Show(Text.Say("SANDBOX", "В ЗАЩИТЕ"), Good); break;
                default: Show(Text.Say("OFF", "ВЫКЛЮЧЕН"), Dim); break;
            }
        }

        private static void Clear(ModEntryUiBehaviour ui)
        {
            foreach (Transform button in ui.ButtonContainer) Object.Destroy(button.gameObject);
        }

        // ---- deleting a mod ----

        private static string Delete => Text.Say("Delete", "Удалить");
        private static string Unsubscribe => Text.Say("Unsubscribe", "Отписаться");

        private static void AskToDelete(CSharpMod mod)
        {
            string name = "\"" + Named(mod.Meta.Name) + "\"";
            string text = mod.FromWorkshop ? Text.Say("Unsubscribe from " + name + " in the Workshop?\n\nSteam deletes its files when you have closed the game.", "Отписаться от мода " + name + " в Мастерской?\n\nSteam удалит его файлы, когда вы закроете игру.")
                : mod.Exists && Removal.IsLink(mod.Folder) ? Text.Say("Delete " + name + "?\n\nIn Mods there is only a link to its folder. The link is deleted, the folder stays.", "Удалить мод " + name + "?\n\nВ Mods лежит только ссылка на его папку. Удалится ссылка, а сама папка останется.")
                : Text.Say("Delete " + name + "?\n\nIt moves to Mods/.deleted and is erased after 7 days. Until then you can move it back.", "Удалить мод " + name + "?\n\nОн переедет в Mods/.deleted и через 7 дней сотрётся. До этого его можно вернуть обратно.");
            Show(text, Careful(mod.FromWorkshop ? Unsubscribe : Delete, () => Loader.List.Remove(mod)), new DialogButton(Text.Say("Cancel", "Отмена"), true));
        }

        /// <summary>The game builds its list anew whenever a folder changes, and scrolls to the top. The player stays where they were.</summary>
        public static void KeepPlace()
        {
            foreach (ModListUiBehaviour list in Object.FindObjectsOfType<ModListUiBehaviour>())
            {
                float place = list.ScrollRect && list.ScrollRect.content ? list.ScrollRect.content.anchoredPosition.y : 0;
                if (place > 1) Loader.Behaviour.StartCoroutine(GoBack(list.ScrollRect, place));
            }
        }

        private static IEnumerator GoBack(ScrollRect list, float place)
        {
            yield return new WaitForEndOfFrame(); // this is when the game scrolls
            yield return null;
            if (!list) yield break;
            float last = Mathf.Max(0, list.content.rect.height - ((RectTransform)list.transform).rect.height);
            list.content.anchoredPosition = new Vector2(list.content.anchoredPosition.x, Mathf.Min(place, last));
        }

        // ---- questions about a mod ----

        /// <summary>The mod wants more than usual. Running it without that is always possible and always the first answer.</summary>
        public static void Ask(CSharpMod mod)
        {
            if (mod.Check == null) return;
            Permissions.Kind[] wants = Permissions.ToDecide(mod.Check.Findings), single = wants.Where(k => k.Single).ToArray();
            bool all = single.Length < wants.Length;
            string text = Text.Say("\"" + Named(mod.Meta.Name) + "\" wants to do more than a mod usually needs:\n\n", "Мод \"" + Named(mod.Meta.Name) + "\" хочет больше, чем обычно нужно модам:\n\n") +
                Clean(Permissions.Lines(mod.Check.Findings, wants)) + Text.Say("\n\nIn the sandbox it runs without this. Some of it may then not work.", "\n\nВ песочнице он запустится без этого. Что-то в нём может не работать.");
            var buttons = new List<DialogButton> { new DialogButton(Text.Say("Run in the sandbox", "Запустить в песочнице"), true, () => Loader.List.Decide(mod, new string[0])) };
            if (all) buttons.Add(Careful(Text.Say("Give full access...", "Дать полный доступ..."), () => AskForEverything(mod)));
            else buttons.Add(Careful(Text.Say("Allow this", "Разрешить это"), () => Loader.List.Decide(mod, single.Select(k => k.Id).ToArray())));
            buttons.Add(new DialogButton(Text.Say("Do not run", "Не запускать"), true, () => Refuse(mod)));
            Show(text, buttons.ToArray());
        }

        private static void AskForEverything(CSharpMod mod) => Show(
            Text.Say("With full access \"" + Named(mod.Meta.Name) + "\" can do everything you can: read your files and passwords, use the internet, start programs. This is how players caught viruses in 2026.\n\nOnly do this if you know the author and trust them.",
                "С полным доступом \"" + Named(mod.Meta.Name) + "\" сможет всё, что можете вы: читать ваши файлы и пароли, выходить в интернет, запускать программы. Именно так игроки ловили вирусы в 2026 году.\n\nСоглашайтесь, только если знаете автора и доверяете ему."),
            new DialogButton(Text.Say("Back", "Назад"), true, () => Ask(mod)),
            Careful(Text.Say("I trust the author", "Я доверяю автору"), () => Loader.List.Decide(mod, new[] { Settings.Everything })));

        private static void Refuse(CSharpMod mod)
        {
            Settings.SetEnabled(mod.Key, false);
            mod.State = ModState.Off;
            Loader.List.Refresh(mod);
        }

        public static void ShowDanger(CSharpMod mod)
        {
            IEnumerable<Finding> found = mod.Check?.Findings.Where(f => f.Virus) ?? new Finding[0];
            Show(Text.Say("\"" + Named(mod.Meta.Name) + "\" looks like a virus, so it will not run. It wants to:\n\n", "Мод \"" + Named(mod.Meta.Name) + "\" похож на вирус, поэтому он не запустится. Он собирался:\n\n") +
                Clean(string.Join("\n", found.Select(f => "- " + (f.Kind == "virus" ? Threat(f.What) : Permissions.Of(f.Kind).Say)).Distinct())) +
                Text.Say("\n\nBetter delete it and tell others.", "\n\nЛучше удалите его и предупредите других."),
                Careful(mod.FromWorkshop ? Unsubscribe : Delete, () => Loader.List.Remove(mod)), new DialogButton("OK", true));
        }

        private static string Threat(string what)
        {
            switch (what)
            {
                case "sends data to a Discord webhook": return Text.Say("send data to a hidden Discord channel", "отправлять данные в скрытый канал Discord");
                case "sends data to a Telegram bot": return Text.Say("send data to a Telegram bot", "отправлять данные боту в Telegram");
                case "looks for Discord logins": return Text.Say("look for your Discord login", "искать вход в ваш Discord");
                case "looks for passwords in the browser": return Text.Say("look for passwords in your browser", "искать пароли в вашем браузере");
                case "looks for Steam logins": return Text.Say("look for your Steam login", "искать вход в ваш Steam");
                case "looks for wallets": return Text.Say("look for crypto wallets", "искать криптокошельки");
                case "looks for keys of other computers": return Text.Say("look for system passwords and keys", "искать системные пароли и ключи");
                case "runs commands of the system": return Text.Say("run commands of the system", "выполнять команды системы");
                case "wants to start together with the computer": return Text.Say("start together with the computer", "запускаться вместе с компьютером");
                case "carries a hidden program": return Text.Say("hide a program inside of itself", "прятать внутри себя программу");
                default: return what;
            }
        }

        /// <summary>What is known about a mod: what the check found, and what the sandbox has stopped since the game started.</summary>
        public static void ShowCheck(CSharpMod mod)
        {
            if (mod.Check == null) return;
            string[] allowed = Settings.AllowedFor(mod.Hash) ?? new string[0], stopped = mod.Box?.Refused ?? new string[0];
            bool full = allowed.Contains(Settings.Everything);
            Permissions.Kind[] wants = Permissions.ToDecide(mod.Check.Findings).Where(k => !full && !allowed.Contains(k.Id)).ToArray(); // and may not
            Finding[] missing = mod.Check.Findings.Where(f => f.Kind == "missing").ToArray();
            var lines = new List<string>
            {
                "\"" + Named(mod.Meta.Name) + "\"\n",
                full ? Text.Say("- Runs with full access, because you allowed it", "- Работает с полным доступом: вы его разрешили")
                    : allowed.Length == 0 ? Text.Say("- Runs in the sandbox: sees its folder and the game, nothing else", "- Работает в песочнице: видит свою папку и игру, больше ничего")
                    : Text.Say("- Runs in the sandbox: sees its folder and the game\n- You also allow it to ", "- Работает в песочнице: видит свою папку и игру\n- Вы разрешили ещё ") + string.Join(", ", allowed.Select(k => Permissions.Of(k).Say)),
                Text.Say("- No signs of a virus found", "- Признаков вируса не найдено")
            };
            if (mod.Libraries.Length > 0) lines.Add(Text.Say("- Brings ready-made libraries (.dll). They are checked too, but an expert could hide something in one", "- Приносит готовые библиотеки (.dll). Они тоже проверены, но мастер своего дела мог бы что-то спрятать"));
            if (wants.Length > 0) lines.Add(Text.Say("\nWould like to, but may not:\n", "\nХотел бы, но не может:\n") + Clean(Permissions.Lines(mod.Check.Findings, wants)));
            if (stopped.Length > 0) lines.Add(Text.Say("\nSince the start of the game the sandbox did not let it\n", "\nС начала игры песочница не дала ему\n") + Clean(string.Join("\n", stopped.Take(5).Select(Stopped))) + (stopped.Length > 5 ? "\n..." : ""));
            if (missing.Length > 0) lines.Add(Text.Say("\nMay not fully work, the game does not have: ", "\nМожет работать не полностью, в игре нет: ") + Clean(string.Join(", ", missing.Take(3).Select(m => m.What))) + (missing.Length > 3 ? "..." : ""));

            var buttons = new List<DialogButton> { new DialogButton("OK", true) };
            string[] could = stopped.Select(s => s.Split('|')[0]).Concat(wants.Select(w => w.Id)).Distinct().Where(k => Permissions.Of(k).Single && Permissions.Of(k).Id == k && !allowed.Contains(k)).ToArray();
            if (!full && could.Length > 0)
                buttons.Add(Careful(Text.Say("Allow: ", "Разрешить: ") + string.Join(", ", could.Select(k => Permissions.Of(k).Say)), () => Loader.List.Decide(mod, allowed.Concat(could).ToArray())));
            if (allowed.Length > 0) buttons.Add(new DialogButton(Text.Say("Take back what I allowed", "Забрать разрешения"), true, () => Loader.List.Decide(mod, new string[0])));
            Show(string.Join("\n", lines), buttons.ToArray());
        }

        private static string Stopped(string entry)
        {
            string[] parts = entry.Split(new[] { '|' }, 2);
            string what = Permissions.OneLine(parts[1]);
            if (what.Length > 90) what = what.Substring(0, 90) + "...";
            return "- " + Permissions.Of(parts[0]).Say + " (" + what + ")";
        }

        public static void ShowError(CSharpMod mod)
        {
            string title = mod.Broken != null || mod.Check == null || mod.Check.Errors.Length == 0
                ? Text.Say("\"" + Named(mod.Meta.Name) + "\" cannot be loaded:", "Мод \"" + Named(mod.Meta.Name) + "\" не загружается:")
                : Text.Say("\"" + Named(mod.Meta.Name) + "\" does not fit this version of the game. Look for a newer version of the mod or show this to its author:",
                    "Мод \"" + Named(mod.Meta.Name) + "\" не подходит к этой версии игры. Поищите версию новее или покажите это автору мода:");
            const int shown = 6;
            string text = string.Join("\n", mod.Problems.Take(shown).Select(l => "- " + Clean(l.Length > 160 ? l.Substring(0, 160) + "..." : l)));
            if (mod.Problems.Length > shown) text += "\n" + Text.Say("More in Player.log: ", "Ещё в Player.log: ") + (mod.Problems.Length - shown);
            Tell(title + "\n\n" + text);
        }

        /// <summary>The next step of a mod that ended the last session.</summary>
        public static void TellAboutCrash()
        {
            string key = CrashGuard.StoppedKey, name = CrashGuard.StoppedName;
            if (key == null) return;
            CrashGuard.StoppedKey = null;
            if (CrashGuard.WasHostile)
            {
                Show(Text.Say("\"" + Named(name) + "\" tried to get past the check with a library of its own. The game was closed before any harm was done, and this mod has been switched off.\n\nBetter delete it and tell others.",
                    "Мод \"" + Named(name) + "\" пытался обойти проверку с помощью своей библиотеки. Игра закрылась раньше, чем он успел навредить, а мод выключен.\n\nЛучше удалите его и предупредите других."),
                    Careful(key.StartsWith("workshop/", StringComparison.Ordinal) ? Unsubscribe : Delete, () => { if (Loader.List.Find(key) is CSharpMod mod) Loader.List.Remove(mod); }), new DialogButton("OK", true));
                return;
            }
            Show(Text.Say("The game closed while \"" + Named(name) + "\" was starting, so this mod has been switched off.\n\nIf you closed the game yourself, just switch it on again.",
                    "Игра закрылась, пока запускался мод \"" + Named(name) + "\", поэтому он выключен.\n\nЕсли вы закрыли игру сами, просто включите его снова."),
                new DialogButton("OK", true),
                new DialogButton(Text.Say("Switch it on", "Включить"), true, () => { if (Loader.List.Find(key) is CSharpMod mod) Loader.List.Enable(mod.Mod); }));
        }

        // ---- while mods run ----

        /// <summary>The sandbox has stopped something. On any thread.</summary>
        public static void OnStopped(Sandbox box, string kind, string what)
        {
            Log.Warn("stopped '" + box.Name + "': " + kind + ", " + what);
            Loader.List?.Later(() =>
            {
                // One message per mod and kind is enough; the rest is in the mod's check.
                if (!told.Add(box.Key + "|" + kind) || kind == "missing") return;
                if (CatalogBehaviour.Main) ModAPI.Notify(Text.Say("The sandbox did not let \"" + Named(box.Name) + "\" ", "Песочница не дала моду \"" + Named(box.Name) + "\" ") + Permissions.Of(kind).Say);
            });
        }

        private static readonly HashSet<string> told = new HashSet<string>();
        private static DialogBox link;

        /// <summary>A mod wants to open a web page. The player sees the address first.</summary>
        public static void AskToOpen(Sandbox box, string address) => Loader.List.Later(() =>
        {
            if (link || !DialogBoxManager.Main) return; // one question at a time
            string shown = Permissions.OneLine(address);
            if (shown.Length > 200) shown = shown.Substring(0, 200) + "...";
            link = Show(Text.Say("\"" + Named(box.Name) + "\" wants to open a page in your browser:\n\n", "Мод \"" + Named(box.Name) + "\" хочет открыть страницу в браузере:\n\n") + Clean(shown),
                Careful(Text.Say("Open", "Открыть"), () => Application.OpenURL(address)), new DialogButton(Text.Say("Cancel", "Отмена"), true));
        });

        // ---- helpers ----

        /// <summary>
        /// A button that gives something away. Mods can press buttons too: they find them on the screen and call them. So this
        /// one only counts when a real mouse has been released over it and no code of a mod is behind the click.
        /// </summary>
        private static DialogButton Careful(string label, Action action) => new DialogButton(label, true, () =>
        {
            if (IsRealClick(label)) action();
            else Log.Warn("a click on \"" + label + "\" that did not come from the mouse was ignored");
        });

        private static bool IsRealClick(string label)
        {
            if (!Input.GetMouseButtonUp(0)) return false;
            if ((new StackTrace().GetFrames() ?? new StackFrame[0]).Any(f => f.GetMethod()?.Module.Assembly is System.Reflection.Assembly by && Sandbox.IsMod(by))) return false;
            // A mod could also have written something else above the button.
            IEnumerable<DialogBox> unchanged = Object.FindObjectsOfType<DialogBox>().Where(d => asked.TryGetValue(d, out string text) && d.TextMesh.isActiveAndEnabled && d.TextMesh.text == text);
            return unchanged.SelectMany(d => d.GetComponentsInChildren<Button>()).Any(b =>
            {
                var area = b.transform as RectTransform;
                Canvas canvas = b.GetComponentInParent<Canvas>();
                Camera camera = canvas && canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.rootCanvas.worldCamera : null;
                return b.GetComponentInChildren<TextMeshProUGUI>()?.text == label && area && RectTransformUtility.RectangleContainsScreenPoint(area, Input.mousePosition, camera);
            });
        }

        public static void Tell(string text) => Show(text, new DialogButton("OK", true));

        private static DialogBox Show(string text, params DialogButton[] buttons)
        {
            DialogBox box = Remember(DialogBoxManager.Dialog(Wrap(text), buttons));
            if (text.Contains("\n- ") || text.Contains("\n1. ")) box.TextMesh.alignment = TextAlignmentOptions.TopLeft;
            return box;
        }

        private const char Open = '\uE000', Close = '\uE001'; // stand for the marks of Utils.EscapeRichText, so that no line break lands inside of one

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DialogBox, string> asked = new System.Runtime.CompilerServices.ConditionalWeakTable<DialogBox, string>();

        private static DialogBox Remember(DialogBox box)
        {
            asked.Add(box, box.Title);
            return box;
        }

        /// <summary>The game's box grows with the longest line, even past the edge of the screen. So long lines are broken here.</summary>
        private static string Wrap(string text)
        {
            const int width = 72;
            int Seen(string part) => part.Count(c => c != Open && c != Close);
            var lines = new List<string>();
            foreach (string whole in text.Replace("<noparse>", Open.ToString()).Replace("</noparse>", Close.ToString()).Split('\n'))
            {
                string line = "";
                foreach (string part in whole.Split(' '))
                {
                    string word = part;
                    if (line.Length > 0 && Seen(line) + 1 + Seen(word) > width) { lines.Add(line); line = ""; }
                    for (; Seen(word) > width; word = word.Substring(width)) lines.Add(word.Substring(0, width)); // an address or a path
                    line += (line.Length > 0 ? " " : "") + word;
                }
                lines.Add(line);
            }
            return string.Join("\n", lines).Replace(Open.ToString(), "<noparse>").Replace(Close.ToString(), "</noparse>");
        }

        // Names of mods and messages of the compiler may hold "<...>", which TextMeshPro would treat as markup.
        private static string Clean(string text) => Utils.EscapeRichText((text ?? "").Replace(Open, ' ').Replace(Close, ' '));

        /// <summary>A name as it may stand in a question: one line and not too long, so that it cannot pass for a part of the text around it.</summary>
        private static string Named(string name)
        {
            string line = Permissions.OneLine(name);
            return Clean(line.Length > 50 ? line.Substring(0, 50) + "..." : line);
        }

        private static Sprite logo, nothing;
        public static Sprite Logo() => logo ? logo : logo = LoadThumbnail(Path.Combine(Paths.Version, "icon.png"), Info.Name);

        public static Sprite LoadThumbnail(string file, string name)
        {
            Sprite sprite = null;
            try
            {
                if (file != null && File.Exists(file)) sprite = Utils.LoadSprite(file, FilterMode.Bilinear, 100f, true);
            }
            catch (Exception e) { Log.Warn("no thumbnail for '" + name + "': " + e.Message); }
            return sprite ? sprite : Nothing();
        }

        /// <summary>Without a sprite the list would show a bright white square.</summary>
        private static Sprite Nothing()
        {
            if (nothing) return nothing;
            var texture = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            texture.SetPixel(0, 0, new Color(0.1f, 0.1f, 0.12f));
            texture.Apply();
            nothing = Sprite.Create(texture, new Rect(0, 0, 1, 1), Vector2.zero);
            nothing.hideFlags = HideFlags.HideAndDontSave;
            return nothing;
        }
    }
}
