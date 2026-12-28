<p align="center"><picture><source media="(prefers-color-scheme: dark)" srcset="art/logo-dark.svg"><img src="art/logo-light.svg" width="420" alt="Easy C# mod loader"></picture></p>

<p align="center">C# mods for People Playground, on Windows and Linux.<br>Every mod is checked first and then runs in a sandbox.</p>

<p align="center"><a href="README.ru.md">По-русски</a></p>

## Install

**Windows.** Download [EasyModLoader-Setup.exe](https://github.com/amigus0000/easy-csharp-mod-loader/releases/latest/download/EasyModLoader-Setup.exe), start it, press *Install*.

The installer is not signed, because such a signature costs money every year. So Windows may say that it protected your PC: press *More info* and *Run anyway*. If you would rather not, take the `.zip` file from the [newest release](https://github.com/amigus0000/easy-csharp-mod-loader/releases/latest) and unpack it into the folder of the game. That does the same.

**Linux and Steam Deck.** One command in a terminal, for the Linux version of the game:

```bash
curl -fsSL https://github.com/amigus0000/easy-csharp-mod-loader/releases/latest/download/install.sh | sh
```

At the end it shows a line for the launch options in Steam. That line is optional: it puts the loader back in place when an update of the game has pushed it out. On Windows this happens by itself.

## Add mods

1. Open *mods* in the game and press *Add mod*. Paste a link from GitHub or choose a `.zip` file. C# mods you subscribe to in the Workshop appear by themselves.
2. Press *Enable* on the card of the mod.
3. Load a map.

![The list of mods, a question about the internet, and a mod that was refused](docs/screens.png)

*Delete* on the card takes a mod away again. Its folder moves to `Mods/.deleted` and is erased after 7 days, so a wrong click costs nothing. From a mod of the Workshop it unsubscribes you.

## What a mod may do

| | |
|---|---|
| **Always** | Everything in the game, its own folder, reading the files of the game |
| **Only if you allow it** | Internet, microphone and camera, clipboard, your Steam account, details about your computer, opening web pages |
| **Not in the sandbox** | Your other files, starting programs, functions of the operating system, uploading to the Workshop, code that nobody has checked |

The loader does not trust what a mod says about itself. It goes through the finished code, instruction by instruction, and puts a question to the sandbox in front of every call that could do harm. What is not on the list of allowed things is refused, so a trick nobody has thought of yet is more likely to fail than to work.

A mod that shows signs of a virus does not start at all. For a mod that you know and that needs more, there is *full access*: two extra clicks, and then no protection for this one mod.

No protection is perfect. [SECURITY.md](SECURITY.md) says what it cannot do.

## Updates

New versions of the loader arrive by themselves and start with the next start of the game. Each one is signed with the author's key, which is not on GitHub, so somebody who breaks into the GitHub account cannot send you anything. If a new version does not start, the one before comes back.

To switch this off, set `"AutoUpdate": false` in `EasyModLoader/settings.json`.

## Good to know

- **The developer of the game advises** to wait for the official mod system, which is not ready yet, and to be careful with everything that comes from outside of Steam. That includes this loader.
- **Not every mod works.** Of 105 C# mods from the Workshop, 104 compile and pass the check, two of them with a question about the internet. That is not the same as having played them all. Mods that need Harmony or BepInEx do not work.
- **One loader at a time.** If RE_PPG is installed as well, this loader stays off, because every mod would run twice.
- **Tested** with version 1.28.81 of the game: the Linux version as it is, the Windows version under Wine.
- **Remove it** with the same installer, or on Linux with `sh EasyModLoader/install.sh uninstall` in the folder of the game. Your mods stay, and the files of the game are as they were.

## For authors of mods

[docs/mod-authors.md](docs/mod-authors.md) says how to publish a mod so that others can add it with a link, and how to do that in the Workshop without breaking its rules. [examples/HelloGear](examples/HelloGear) is a small complete mod.

## Build it yourself

Needs bash, curl, python3, a C# compiler (Roslyn) and the game.

```bash
CSC="dotnet /usr/share/dotnet/sdk/10.0.100/Roslyn/bincore/csc.dll" GAME="/path/to/People Playground" ./build.sh
```

`tests/run.sh` runs the loader in a copy of the game together with a mod that tries to break out in every way we could think of.

[MIT License](LICENSE). It uses [Roslyn](https://github.com/dotnet/roslyn), [Mono.Cecil](https://github.com/jbevain/cecil) and, on Windows, [Unity Doorstop](https://github.com/NeighTools/UnityDoorstop), see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt). Not made or endorsed by Studio Minus, the makers of People Playground.
