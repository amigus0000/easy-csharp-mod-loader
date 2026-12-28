# For authors of mods

Mods work as they did before the game dropped C#: a folder with `mod.json`, scripts and pictures, and a class with a function `Main` that is called when a map starts. [examples/HelloGear](../examples/HelloGear) is a complete one.

```json
{
  "Name": "Hello Gear",
  "Author": "you",
  "Description": "One new item.",
  "ModVersion": "1.0",
  "GameVersion": "1.28.8",
  "ThumbnailPath": "thumb.png",
  "EntryPoint": "HelloGear.Mod",
  "Scripts": [ "script.cs" ]
}
```

`OnLoad` is called once when the mod is switched on, `Main` on every map, `OnUnload` when it is switched off. While you work on a mod in the `Mods` folder, the loader notices changes by itself; load the map again to see them. Errors of the compiler are on the card of the mod under *Why?*.

## Publishing on GitHub

Put the folder of the mod into a repository. Players press *Add mod* and paste one of these addresses:

| Address | What is taken |
|---|---|
| `github.com/you/repository` | the mod at the top of the repository, or all mods below it |
| `github.com/you/repository/tree/main/MyMod` | the mod in this folder |
| `github.com/you/repository/releases` | the first `.zip` file of the newest release |

Pasting the address again gets the newest version, and so does the *Update* button on the card.

## Publishing in the Workshop

The developer has [asked](https://steamstore-a.akamaihd.net/news/externalpost/steam_community_announcements/1852363463763666) not to upload programs, libraries or C# source to the Workshop, and deletes such items. Many mods therefore keep only their pictures and descriptions there, and their code on GitHub. That has been left alone so far; nobody has promised that it stays so.

Upload the folder without its `.cs` and `.dll` files, and with a file `git_link.text` in it that says where they are:

```json
{
  "format": 1,
  "version": "1.0",
  "repo": "you/repository",
  "ref": "main",
  "path": "MyMod",
  "files": [
    { "path": "script.cs", "size": 1266, "sha256": "..." }
  ]
}
```

[git_link.py](git_link.py) writes it for you:

```bash
python3 git_link.py path/to/MyMod you/repository main MyMod
```

The loader gets exactly these files when a player enables the mod, and refuses them if they are not the ones named here. So whenever you change the code, upload a new `git_link.text` as well. If `ref` is a tag or a commit instead of `main`, players keep a working version until you have done that. Other loaders use the same file.

## What the sandbox means for you

Most mods notice nothing. These habits lead to a question or a refusal:

| Instead of | Use |
|---|---|
| Files in Documents, AppData or the temporary folder | `ModAPI.Metadata.MetaLocation`, `Application.persistentDataPath`: both lead to a folder of your own |
| `Process.Start("https://...")` | `Application.OpenURL("https://...")`: the player sees the address and agrees |
| Functions of Windows (`DllImport`) | nothing, they do not work in the sandbox and never did on Linux |
| Harmony, MonoMod, BepInEx | nothing, they rewrite the game and are not supported |
| Obfuscators and packed libraries | plain code: what cannot be read cannot be checked |

A mod that needs the internet, the clipboard or the microphone can use them. The player is asked once, and your code should cope with a no: the call then throws an exception (`WebException` for the internet, `UnauthorizedAccessException` for files, `SecurityException` for the rest).

Paths may be written as on Windows. On Linux the loader finds `Sprites\Gun.PNG` even if the file is called `sprites/gun.png`.
