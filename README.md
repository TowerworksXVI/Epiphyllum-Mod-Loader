# Epiphyllum Mod Loader

A mod manager for **Girls' Frontline 2: Exilium**. Drop in a 3DMigoto mod, switch it on, launch the
game. Epiphyllum Mod Loader includes its own copy of 3DMigoto, already set up for GFL2, so there is nothing else to
install.

Epiphyllum Mod Loader was called DollMI through version 0.2.0. If you are updating from it, see
[From DollMI](USAGE.md#from-dollmi).

Mods live beside the app, not inside the game. Epiphyllum Mod Loader leaves the game install alone, apart from its
GPU skinning setting when you change it.

**New here? The [usage guide](USAGE.md) goes from extracting the zip to seeing a mod in game.**

## How it works

### Add a mod

Drag a mod folder or a `.zip` anywhere on the window, or use **Add mod…**. A mod is a standard
3DMigoto mod folder, the one with `mod.ini` in it. Mods built by
[Doll Remolding Lab](https://github.com/TowerworksXVI/Doll-Remolding-Lab) work, and so does anything
else made for 3DMigoto in GFL2.

**Paste mod…** makes a mod from ini text you paste in, such as a hide override someone posted, with a
name and an optional character.

New mods start **off**, so nothing changes in game until you switch them on. If a mod with the same
name is already in the library, Epiphyllum Mod Loader asks before replacing it with the new version, and the new
version keeps the old one's on/off state. Hold Shift while dropping to replace without being asked.

You can also copy mods into the mod folder yourself, sorted into folders of your own if you like:
**Open mod folder** opens it, and **Refresh** shows what changed there.

### Switch it on

**Activate** turns a mod on; **Deactivate** turns it off. A mod that's off has `DISABLED_` in front
of its folder name, the usual 3DMigoto convention, so you can see the state in Explorer too.

Press **F10** in game to reload mods without restarting. A mod you switch on or off while the game is
running changes at the next F10. **F6** turns every mod off, and back on. **F1** shows these keys
in game, along with the numpad keys of 3DMigoto's hunting mode.

### Launch

**▶ Launch game** starts the bundled 3DMigoto loader, waits for it, then starts the game. Start the
game from here rather than from Steam: 3DMigoto can't attach to a game that is already running.
Windows asks for administrator rights for the loader. The game itself starts through Steam if that is
where it is installed.

While a game Epiphyllum Mod Loader launched is running, the button stays off. When it's off for any other reason,
hovering over it says why.

### The rest

- **Search**, **Sort** (active first, name, recently added, or character) and a character filter
  find a mod in a long list. The sort is remembered.
- **ⓘ** opens a details drawer: version, author, description, the mod's own `README.txt` if it has
  one, **Reveal folder**, and **Delete**.
- **Delete** removes the mod's folder. Deleting an active mod is allowed and asks first;
  shift-clicking a card's Delete skips the question.
- **Settings** holds the language, the game folder, the 3DMigoto settings, the **3DMigoto build**,
  **GPU skinning**, **Copy diagnostics** (a summary to paste when asking for help, with your account
  name and personal paths removed) and the version.
- Epiphyllum Mod Loader is in English and Simplified Chinese. It follows your Windows display language until you
  pick one in **Settings → Language**.

### GPU skinning

Some mods require GPU skinning. Others can use it and still work with it off.
[Adding a mod](USAGE.md#3-add-a-mod) explains when Epiphyllum Mod Loader asks to turn it on.

You can change it in **Settings → GPU skinning** with the game closed. Epiphyllum Mod Loader
backs up the game's settings file in `backups\` before each change. If a game update turns it
off after you enabled it here, Epiphyllum Mod Loader turns it back on at startup or launch
and tells you.

### Update 3DMigoto

**Settings → 3DMigoto build** shows the build that is installed and the GitHub repository it updates
from. **Update** downloads that repository's latest release and replaces the bundled 3DMigoto with it.
The repository starts as [XXMI-Libs-Package](https://github.com/SpectrumQT/XXMI-Libs-Package) and can
be changed to another 3DMigoto fork. A release that doesn't hold a 3DMigoto build is refused, and your
mods are kept. See [Updating 3DMigoto](USAGE.md#updating-3dmigoto).

### Mod metadata

A mod can include a `gf2mod.json` beside its `mod.ini`, and Epiphyllum Mod Loader shows what it says. Every field is
optional; a mod without one is listed by its folder name, or by its path when it is inside a folder of your own.

```json
{
  "name": "Recolour — winter",
  "character": "who it changes",
  "outfit": "which outfit of theirs",
  "version": "1.0",
  "author": "someone",
  "description": "What this mod changes.",
  "preview": "preview.png",
  "requires_gpu_skinning": true
}
```

Choose the marker that describes your mod.

| Mod behavior | Field in `gf2mod.json` |
|---|---|
| Needs GPU skinning | `"requires_gpu_skinning": true` |
| Uses GPU skinning when available and works with it off | `"supports_gpu_skinning": true` |
| Needs no GPU skinning prompt | `"requires_gpu_skinning": false` |

An explicit requirement takes priority if both flags are true. With neither field present,
Epiphyllum Mod Loader checks the mod's INI files for a resized vertex buffer, custom weights
or a stream-output pass.

`preview` names an image at the root of the mod's own folder. 3DMigoto ignores the image, so it's
safe to include.

## Requirements

- Windows 10 or 11, x64.
- **Girls' Frontline 2: Exilium**, installed. Steam and standalone installs are both detected; the
  folder can also be set by hand in Settings.
- Administrator rights when launching. The bundled 3DMigoto needs them to hook the game.

You don't need to install 3DMigoto or .NET separately.

## Install

Download the release zip, extract it anywhere, and run `Epiphyllum Mod Loader.exe`.

The folder looks like this:

```
Epiphyllum Mod Loader.exe   the app
app\                        its assemblies — nothing in here is yours
3dmigoto\                   the bundled 3DMigoto
  Mods\                     your mod library
app_config.json             your settings, written on first change
library.json                when each mod was added, for the recently added sort
backups\                    the game's settings file as it was before each GPU skinning change
```

Your mods and settings are kept in this folder, so you can move it anywhere as one piece. See
[Updating Epiphyllum Mod Loader](USAGE.md#updating-epiphyllum-mod-loader) for update steps.

## Known limits

- **One mod per character at a time.** Two mods that change the same meshes conflict, and Epiphyllum Mod Loader
  doesn't pick a winner. Switch one off.
- **Mods are built against a game version.** A game update can leave a mod pointing at geometry that
  no longer matches, and it will quietly stop showing. Rebuild it, or ask whoever built it to.

## Disclaimer

Modding a game may violate that game's terms of service. Use this tool at your own risk. The
consequences of using a mod, up to and including action taken against a game account, are the
user's own.

This is an unofficial, non-commercial fan project. It is not affiliated with, endorsed by, or
connected to the publisher or developers of Girls' Frontline 2: Exilium, nor to the 3DMigoto
project. All game assets, characters and trademarks belong to their respective owners. The app
contains no game content.

## License

The app is MIT. See [LICENSE](LICENSE).

The bundled 3DMigoto in `3dmigoto\` (`host\` in this repository) is **not** ours and is **not** MIT:
the loader and proxy DLL are GPL v3, copied byte-identical from official upstream releases, and
Microsoft's HLSL compiler and OpenMP runtime are included under Microsoft's redistribution terms. Per-file sources,
licenses, and hashes are in [host/NOTICE.md](host/NOTICE.md) and `host/LICENSE.GPL.txt`. A build
installed with **Update** comes from the repository you chose, under that project's own license.

Everything else redistributed in the release is listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Credits

- [3DMigoto](https://github.com/bo3b/3Dmigoto) — the mod loader every mod here runs on. Bundled.
- [XXMI-Libs-Package](https://github.com/SpectrumQT/XXMI-Libs-Package) — the maintained 3DMigoto
  build this bundles.
- [GIMI](https://github.com/SilentNightSound/GI-Model-Importer) — the modding lineage whose approach
  the bundled configuration's hook follows.
- [Avalonia](https://avaloniaui.net/) — the UI framework the app is built on.

Beware: `3dmigoto.com` is a phishing site unaffiliated with the real 3Dmigoto project.
