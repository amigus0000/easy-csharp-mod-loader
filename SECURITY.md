# Security

In September 2026 a virus spread through mods for this game. A mod written in C# is a program and can do whatever the player can do, so the game no longer runs such mods itself. This loader does, and this page says what stands between a mod and your computer, and what does not.

## What happens to a mod

1. **Its code is read, not its description.** Scripts are compiled inside the game. The check then goes through the finished instructions of the mod and of every library (`.dll`) it brings along. Comments, odd names and tricks in the source hide nothing there.
2. **Signs of a virus end it.** Discord webhooks, places where browsers and Steam keep passwords, commands of the system, programs hidden in text, uploads to the Workshop in your name: such a mod does not start, and there is no button to start it anyway.
3. **Everything else runs in the sandbox.** The check writes a second version of the mod in which every call that could do harm goes past the sandbox first. The rules are in [policy.txt](src/loader/Security/policy.txt). They are a list of what is allowed; whatever is not on it is refused.
4. **Detours are covered too.** Reflection, delegates, expressions, JSON, asset bundles, libraries that are loaded later, and functions of the game that would do something for the mod are judged by the same rules.
5. **Libraries written by hand** could pretend that a text is a number and reach any place in memory from there. The runtime of the game can tell such code apart, so every library is shown to it, and functions that break the rules are cut out.
6. **The last line.** If a library that nobody has checked gets loaded in spite of all this, the game closes before any of it runs, and the mod stays off.

A decision of yours belongs to exactly the code you made it for. When the mod changes, you are asked again. The buttons that give something away only react to a real mouse click, not to a mod that presses them.

`tests/mods/Attack` tries to get out in 176 ways, on both versions of the game. All of them have to fail before a version is published.

## What it does not do

- **It does not keep a mod from spoiling the game.** A mod can freeze it, crash it, or delete what is on the map. If one does that while it starts, it is off the next time.
- **It does not protect you from a mod with full access.** That is what full access means.
- **It does not judge what a mod does in the game,** or what it does with a permission. A mod that may use the internet can send away what it knows: what happens in the game, and the files in the folder of the game.
- **It is not a wall made by the operating system.** Mod and game are one program. The developer of the game has [written](https://steamstore-a.akamaihd.net/news/externalpost/steam_community_announcements/1844751498221566) that a true sandbox for C# inside of Unity is impossible without such a wall. This one is code, and code has mistakes. Somebody will find a way out one day; then an update has to close it.
- **It knows this version of the game.** When the game changes, new functions may appear that the rules do not know. Unknown functions of the system are refused, but new functions of the game itself are allowed until somebody has looked at them.

So the old advice still holds: take mods from people you have a reason to trust.

## What the loader itself does

- When the game starts, it asks GitHub for a newer version of itself, unless you have switched that off. It sends nothing about you.
- It downloads a mod when you paste a link, or when you enable a mod from the Workshop whose code is on GitHub. In the second case the author has written down the SHA-256 of every file, and a file that does not match is not used.
- It runs an update only with the signature of the author, whose public key is in [keys/](keys). The private key is not on GitHub.
- It adds one line to each of two lists in the folder of the game that say what to load at the start. No other file of the game is changed.

## Found a way out?

Please do not describe it in public right away. Open an [issue](https://github.com/amigus0000/easy-csharp-mod-loader/issues) that only says that you have found something and how you can be reached.
