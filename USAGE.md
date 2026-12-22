# Using Epiphyllum Mod Loader

A walk from the release zip to a mod on screen. If something goes wrong, the last section covers what
usually causes it.

## 1. Install

Extract the release zip anywhere you like — Desktop, a games folder, an external drive. Do not
extract it *into* the game folder; Epiphyllum Mod Loader keeps its mods beside itself on purpose, so that a game
update can never touch them.

Run `Epiphyllum Mod Loader.exe`. There is no installer and no runtime to install.

The first thing to check is the bottom-right of the window: it should read **✓ 3DMigoto ready**. That
is the app confirming that the 3DMigoto it ships with is intact. If it says a piece is missing, the
extract was incomplete — re-extract the whole zip.

## 2. Point it at the game

The top of the window shows **Game:** and the folder it found. Steam and standalone installs are
detected automatically, so this is usually already done.

If it says no game folder was found, open **Settings** and pick the folder by hand. It is the one
containing `GF2_Exilium_Data` — for a default Steam install, something like:

```
C:\Program Files (x86)\Steam\steamapps\common\GIRLS' FRONTLINE 2 EXILIUM
```

## 3. Add a mod

Drag the mod onto the window — a folder or a `.zip`, either works — or use **Add mod…**.

What you want to drop is the mod folder itself: the one that has `mod.ini` in it. If the zip you
downloaded holds one folder with everything inside it, drop the zip and Epiphyllum Mod Loader works it out.

The mod appears as a card, **off**. Nothing has changed in the game yet.

You can also copy mods into `3dmigoto\Mods\` yourself. **Open mod folder** opens it, and **Refresh**
shows what you changed there. A mod copied in by hand is on unless its folder name starts with
`DISABLED`; press F10 if the game is already running.

Mods can be sorted into folders of your own, such as `3dmigoto\Mods\Winter\Jacket`. The first folder
down that has an `.ini` or `.json` file in it is the mod, and everything inside it belongs to that
mod. A mod that doesn't come with a name is listed by its path, `Winter/Jacket`.

If what you have is ini text rather than a folder, such as a hide override posted in a thread, use
**Paste mod…**: give it a name, optionally the character it changes, paste the text, and **Add**.

If a mod by that name is already in the library, Epiphyllum Mod Loader asks before replacing it with the new
version. The replaced mod stays on or off as it was. Hold Shift while dropping to replace without
the question.

When GPU skinning is off, Epiphyllum Mod Loader asks about turning it on once at startup
and when you add mods that can use it. The prompt tells you which mods need it and which
work either way. Only mods that need it can trigger a warning afterward.

Choose **Turn on** with the game closed, **Not now** to leave it off, or **Don't ask again**
to stop the prompts. You can change your choice in **Settings → GPU skinning**.

## 4. Switch it on

Click **Activate** on the card. The badge flips to active.

Behind the scenes this renames the mod's folder: 3DMigoto skips any folder whose name starts with
`DISABLED`, and Epiphyllum Mod Loader turns a mod off by adding `DISABLED_` to its name. You can see it for yourself
with **ⓘ → Reveal folder**.

A mod in a folder of your own is switched by itself. If that whole folder is off, as in
`DISABLED_Winter`, activating one mod in it takes the prefix off the folder and puts it on each of the
other mods, so they stay off.

Only run one mod per character at a time. Two mods that replace the same meshes will fight, and
neither Epiphyllum Mod Loader nor 3DMigoto picks a winner.

## 5. Launch

Click **▶ Launch game**.

- Windows asks for administrator rights. That is 3DMigoto's loader, and it genuinely needs them —
  it has to hook the game as the game starts up. Approve it.
- The loader starts, then the game does. Give it a moment; the line beside the button reports each
  stage.
- The button stays off while the game it launched is running.

**Start the game from Epiphyllum Mod Loader, not from Steam.** 3DMigoto cannot attach to a game that is already
running, so a game started any other way will simply have no mods in it.

Once you are in game, your mod should be visible on the character it was built for.

## 6. Change your mind, in game

**F10** is 3DMigoto's own key: it reloads every mod without restarting the game.

That makes Epiphyllum Mod Loader usable with the game still open. Alt-tab out, activate or deactivate whatever you
like, alt-tab back, press F10, and the change is on screen. No restart, no relaunch.

**F6** turns every mod off at once, for a look at the unmodded character; F6 again brings them back.

**F1** shows the list of these keys over the game; F1 again hides it.

**Numpad 0** turns 3DMigoto's hunting mode on and off. It is for mod makers: the numpad keys step
through the shaders and buffers the game draws, and copy the selected one's hash. The F1 list names
each key.

Under **Settings → 3DMigoto**, **Show warnings and errors in game** is on by default.
Clear it to hide both while keeping informational messages on screen. Warnings and errors
still go to `3dmigoto\d3d11_log.txt`.

The same card lets you show the hunting HUD at launch and add extra detail.
Click **Close** to save, then press F10 in game to apply your changes.

## 7. Housekeeping

- **ⓘ** opens the details drawer — version, author, description, and the mod's own `README.txt` if it
  came with one. Worth a look before asking why a mod does something unexpected.
- **Delete** removes the mod's folder from the library for good. An active mod can be deleted; the
  confirmation says so. Shift-clicking Delete on a card skips the confirmation.
- **Search**, **Sort** and the character menu beside them narrow and order the list once you have
  more mods than fit the window. Sort offers active first, name, recently added and character, and
  Epiphyllum Mod Loader remembers your choice.
- **Settings → Copy diagnostics** puts a redacted summary on your clipboard — app version, your mods
  and their states, and the environment facts that explain most problems. Paste it when asking for
  help; it carries no usernames or personal paths.

## When something doesn't work

**The mod isn't in the game.**
Check, in this order: the card is active; the game was started with **Launch game** rather than from
Steam; and you are looking at the right character. Press F10 in game to force a reload. If it still
does not appear, the mod may have been built for an older version of the game — a game update can
leave a mod pointing at geometry that no longer matches, and the result is a mod that quietly does
nothing. A mod that needs GPU skinning says so in its **ⓘ** drawer while the setting is off. A game
update can turn the setting off; if you had turned it on in Epiphyllum Mod Loader, Epiphyllum Mod Loader turns it on again
when it next starts or launches the game.

**A mod you copied into the mod folder isn't listed.**
Click **Refresh**. If it still isn't there, look at the folder above it: when that one has an `.ini` or
`.json` file of its own, it is listed as one mod with everything inside it.

**A mod won't switch on or off.**
The message says what the file system refused. If it mentions the game holding the files, close the
game and try again.

**"Locate the game folder" and auto-detect fails.**
Set the folder in Settings. Pick the folder containing `GF2_Exilium_Data`, not `GF2_Exilium_Data`
itself and not the Steam `common` folder.

**Launch says another 3DMigoto loader is running.**
Only one 3DMigoto loader can run at a time, whichever game it is for. Close the other loader's
window, then launch again.

**Launch says permission declined.**
The Windows prompt for 3DMigoto was answered No. Launch again and allow it; nothing was started.

**Launch game is greyed out.**
Hover it — it says which half is missing: no game folder, an incomplete bundled 3DMigoto, or the
game Epiphyllum Mod Loader launched still running.

**Two cards for the same mod, marked as a duplicate.**
Two folders in `3dmigoto\Mods\` claim the same name — usually one active and one `DISABLED_` copy
left by hand. Epiphyllum Mod Loader will not guess which you meant. Click **Open mod folder**, delete the one you do
not want, then click **Refresh**.

## Updating 3DMigoto

Epiphyllum Mod Loader includes a 3DMigoto build, and **Settings → 3DMigoto build** replaces it with a newer one or
with another fork.

1. Close the game.
2. Open **Settings**. The **3DMigoto build** card shows the build that is installed and the address
   of a GitHub repository.
3. Leave the address as it is to update from XXMI-Libs-Package, or paste the address of another
   3DMigoto fork's repository. A repository address means its latest release. The address of one
   release's page, ending in `/releases/tag/` and the release's name, means that release.
4. Click **Update**. The line under the address reports the download, then the result. **Stop** ends
   an update that is still downloading.

Epiphyllum Mod Loader installs a release only when one of its zip files holds a `d3d11.dll` that is a 64-bit
3DMigoto build the loader can start. It takes that DLL and the DLLs it needs from the same zip, and
nothing else in the zip. The shader compiler, `d3dcompiler_47.dll`, is taken only when it is
Microsoft's own; otherwise the one already installed stays. A release whose DLL needs a file that
neither the zip nor Windows has is refused. A refused update leaves the installed build as it was.

An update leaves `3dmigoto\Mods\`, the loader and `d3dx_user.ini` alone. It rebuilds
`3dmigoto\d3dx.ini`: when the release has a `d3dx.ini` written for `d3d11.dll`, the sections
Epiphyllum Mod Loader needs replace the sections of the same name in it, and its other sections stay. Otherwise
Epiphyllum Mod Loader's own `d3dx.ini` is used. Changes made to `d3dx.ini` by hand are not carried over. The
file as it was before the update is saved as `d3dx.previous.ini`.

## Updating Epiphyllum Mod Loader

Close Epiphyllum Mod Loader, then extract the new zip into the folder containing your existing `Epiphyllum Mod Loader` folder.
Allow it to replace existing files when prompted. Your `3dmigoto\Mods\` folder, your
`app_config.json` settings and `library.json` stay in place.

The zip includes its own 3DMigoto build, which replaces the installed one. If you had installed
another with **Settings → 3DMigoto build**, click **Update** there again.

Extracting over an existing installation can leave files that the new version no longer uses.
For a clean installation, extract into a fresh location, then copy `3dmigoto\Mods\`,
`app_config.json` and `library.json` (where present) from the old installation before starting
Epiphyllum Mod Loader. `library.json` holds when each mod was added, for the recently added sort.

### From DollMI

Epiphyllum Mod Loader was called DollMI through version 0.2.0, and its folder was `DollMI`. Close
DollMI, rename that folder to `Epiphyllum Mod Loader`, then extract the new zip over it as above. Start
`Epiphyllum Mod Loader.exe` from then on. It removes the old `DollMI.exe` the first time it runs.
