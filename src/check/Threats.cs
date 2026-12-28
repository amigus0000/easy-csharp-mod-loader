using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace EasyModLoader.Check
{
    /// <summary>
    /// Texts that no mod for a game needs, but programs that steal and destroy do. The sandbox would stop such a mod anyway;
    /// here it is refused as a whole, and the player learns what it was after.
    /// </summary>
    internal static class Threats
    {
        private sealed class Sign { public string What; public Regex Pattern; }

        private static Sign Of(string what, string pattern) => new Sign { What = what, Pattern = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) };

        private static readonly Sign[] Signs =
        {
            Of("sends data to a Discord webhook", @"discord(app)?\.com/api/(v\d+/)?webhooks/"),
            Of("sends data to a Telegram bot", @"api\.telegram\.org/bot"),
            Of("looks for Discord logins", @"dQw4w9WgXcQ:|discord(canary|ptb)?[\\/]+Local (Storage|State)|Local Storage[\\/]+leveldb"),
            Of("looks for passwords in the browser", @"[\\/](Login Data|Web Data|key[34]\.db|logins\.json|cookies\.sqlite)\b|Chrome[\\/]+User Data|Firefox[\\/]+Profiles|BraveSoftware[\\/]|\bmoz_cookies\b|\bencrypted_key\b"),
            Of("looks for Steam logins", @"loginusers\.vdf|\bssfn\d|ConnectCache|[\\/]config[\\/]+config\.vdf"),
            Of("looks for wallets", @"\bwallet\.dat\b|\bExodus[\\/]|\bElectrum[\\/]wallets|\bmetamask\b"),
            Of("looks for keys of other computers", @"[\\/]\.ssh[\\/]|\bid_(rsa|ed25519)\b|/etc/(passwd|shadow)\b"),
            Of("runs commands of the system", @"\bpowershell(\.exe)?\b|\bcmd(\.exe)?\s*/[ck]\b|\bcmd\.exe\b|/bin/(ba|z|da)?sh\b|\b(mshta|regsvr32|rundll32|bitsadmin|certutil|vssadmin|bcdedit|schtasks|wscript|cscript|taskkill)(\.exe)?\s"),
            Of("wants to start together with the computer", @"CurrentVersion[\\/]+Run(Once)?\b|Start Menu[\\/]+Programs[\\/]+Startup|[\\/]autostart[\\/]|\bcrontab\b"),
            Of("carries a hidden program", @"^\s*(TVqQAAMAAAAEAAAA|TVpQAAIAAAAEAA8A|TVoAAAAAAAAAAAAA|4D5A90000300000004|f0VMRgIBAQ|H4sIAAAAAAAA.{20000})")
        };

        // Marks that programs for hiding code leave behind.
        private static readonly string[] Hiders = { "ConfusedByAttribute", "ConfuserVersion", "DotfuscatorAttribute", "PoweredByAttribute", "ObfuscatedByGoliath", "BabelObfuscatorAttribute", "BabelAttribute", "YanoAttribute", "NineRays.Obfuscator.Evaluation" };

        public static void Look(ModuleDefinition module, Action<string, string, bool> report)
        {
            TypeDefinition[] types = module.GetTypes().ToArray();
            foreach (MethodDefinition method in types.SelectMany(t => t.Methods).Where(m => m.HasBody))
            foreach (Instruction at in method.Body.Instructions)
                if (at.Operand is string text && text.Length > 5)
                    foreach (Sign sign in Signs)
                        if (sign.Pattern.IsMatch(text)) report("virus", sign.What, true);

            foreach (FieldDefinition field in types.SelectMany(t => t.Fields).Where(f => f.HasConstant && f.Constant is string))
            foreach (Sign sign in Signs)
                if (sign.Pattern.IsMatch((string)field.Constant)) report("virus", sign.What, true);

            IEnumerable<string> attributes = module.CustomAttributes.Concat(module.Assembly.CustomAttributes).Select(a => a.AttributeType.Name);
            if (types.Select(t => t.Name).Concat(attributes).Any(Hiders.Contains) || types.Length > 5 && types.Count(t => Unreadable(t.Name)) > types.Length / 3)
                report("hidden", "its names are scrambled", false);
        }

        private static bool Unreadable(string name) => name.Length > 0 && name.All(c => c < ' ' || c > 0x2000 && c < 0x2070 || c > 0xE000 && c < 0xF900 || char.IsControl(c));
    }
}
