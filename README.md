# DoW4 Armoury

A BepInEx plugin for Dawn of War IV that adds pieces to the units in the Army Painter: helmets, heads, pauldrons,
back pieces, arms and cockpit parts. Each piece takes the paint of the scheme on show. The pieces show in the Army
Painter (and in DoW4 Painter's Studio screenshots). Battle support is coming soon; for now battles show the stock models.

Download: the release zip on Nexus Mods, https://www.nexusmods.com/warhammer40000dawnofwariv/mods/121. This repo holds the code only; the part
packs (meshes and maps) ship in the Nexus zip. GitHub releases (0.4.2 and later) carry the code only,
`DoW4-Armoury-code-<version>.zip`.

## What's in a release

The panel's groups come from `release.json`: the `first_version` groups ship, in that order. A developer's own
groups (`dev_only`) and held-back packs (`removed_dec22`) go in `release.local.json`, which stays out of this repo and
out of release builds; dev builds embed it and the panel marks those groups "(dev)".

`release.json` `hidden` (0.4.3) holds back pieces of shipped groups that show an empty space where the head should be
(Dec 22: they come back once heads work). package.ps1 leaves them out of the zip, and the panel neither
lists nor puts them on where an earlier zip installed them; their picks stay in `picks.json`, so taking an id off the
list brings it back as it was.

| Group | What | Source of the meshes |
| --- | --- | --- |
| DoW4 Helmets | Space Marine helmets and hoods, the helmet crest | Dawn of War IV's models (crest: our own) |
| DoW4 Pauldrons | Chaplain, Chief Librarian, Phobos Captain, Terminator Captain pauldrons | read from the player's own game at runtime, no files |
| Back | banner, candles | our own models |
| Arms | Cadian Guardsman arms | Dawn of War IV's models |
| Cockpit | Sentinel dashboard on the Warsuit, Warsuit pilot in the Scout Sentinel | Dawn of War IV's models |
| DoW4 Heads | Space Marine heads | Dawn of War IV's models |
| SM2 CHAPTER HELMETS, SM2 HELMETS | Space Marine 2 helmets | converted from Space Marine 2's models |

## Requirements

- Dawn of War IV with the [BepInEx Pack for Dawn of War IV](https://www.nexusmods.com/warhammer40000dawnofwariv/mods/2).
- Optional: [DoW4 Painter](https://dow4painter.com/in-game/). With it, pieces on your own schemes travel with the
  scheme codes you make (through its scheme extras), and Freehand can paint on a picked piece.

## Install

Extract the release zip into the folder that contains `DawnOfWar4.exe`. The files go to
`BepInEx\plugins\DoW4.Armoury` (the DLL, `parts\<id>\` per piece, `parts\packs-version.txt`, README.txt, CREDITS.txt).
Updating: extract the new zip over the old version (your picks stay in `BepInEx\config\DoW4.Armoury`).

## Updates

No auto-update: new versions come from Nexus Mods. 0.4.2 had an auto-updater for the code (a preloader patcher in
`BepInEx\patchers\DoW4.Armoury`) and a "New pieces in x.y.z" line in the panel that read its last check. Nexus Mods
allows no files that connect to the internet unless the mod needs them to work, and an auto-updater doesn't count, so
0.4.3 removed both. At its first start 0.4.3 retires the updater (`RetireUpdater.cs`): `AutoUpdate = false` in
`BepInEx\config\com.dow4painter.armoury.updater.cfg`, the patcher DLL and its folder deleted (renamed to `.old` while
BepInEx has it loaded, deleted at the next start), its files in `BepInEx\cache` (check stamp, latest pack set) and the
`.old`/`.new` files of its last update (directly in `BepInEx\plugins\DoW4.Armoury`, never `parts\`) removed. The old
updater may fetch 0.4.3's code zip from GitHub one last time; after that nothing asks the internet. `parts\packs-version.txt`
stays as plain data: the pack set the zip shipped. Don't add an update check or a "new version" notice that goes online.

## Use

Open the Painter. The Armoury panel sits at the bottom left: open a group, click a piece to put it on the unit on
show, click it again to pick it for the controls (move, turn, size, mirror, colours, click to place, remove). Only
groups with a piece for the unit on show are listed. Picks are kept per scheme and unit type in
`BepInEx\config\DoW4.Armoury\picks.json`.

Settings (`BepInEx\config\com.dow4painter.armoury.cfg`): `[General] Enabled`, `[Panel] Left` and `Bottom`.
`[Dev] Bridge` (off) runs test commands from `BepInEx\config\DoW4.Armoury\dev-cmd.txt`; it is for development only.

## Build

The build needs the interop assemblies BepInEx generates from an installed game, so it runs on a PC with the game
and BepInEx, not in CI.

```
dotnet build Armoury.csproj -c Release -p:SkipCopyToGame=true
```

`Directory.Build.props` sets the target framework and the game references; the game folder defaults to Steam's
(`-p:GameDir=<folder with DawnOfWar4.exe>` for another one). Without `SkipCopyToGame` the build copies the DLL into
`BepInEx\plugins\DoW4.Armoury` (close the game first).

## Releases

`package.ps1` builds the Release DLL (no debug information; it stops if the DLL holds a user folder, a GitHub address
or a Nexus Mods address), collects the packs of the `first_version` groups (by part.json `"group"`, else the same id
rule as `Panel.GroupOf`) without the `hidden` ones, adds `package\README.txt`, `package\CREDITS.txt` and
`parts\packs-version.txt`, and writes two zips with their SHA-256 and `dist\release-notes.md`:

- `dist\DoW4-Armoury-<version>.zip` for Nexus Mods: the plugin and the pieces.
- `dist\DoW4-Armoury-code-<version>.zip` for GitHub: `DoW4.Armoury.dll` only. GitHub never gets pieces. (Installs of
  0.4.2 fetch it once through the notes' SHA-256 line before 0.4.3 retires their updater: keep that line.)

`.\package.ps1 -ListOnly` lists the packs without building. `-Parts <folder>` takes the packs from another folder
than the game's (e.g. the pieces of the last release's zip, extracted). The version comes from `Armoury.csproj` and
must match `Plugin.Version`. `release.json` `packs_version` names the release whose pieces this one ships: set it to
the new version whenever the pieces change (package.ps1 compares them with `dist\DoW4-Armoury-<packs_version>.zip`
when that zip is there).

`nexus-upload.ps1` sends the zip to Nexus Mods (API v3): a new version of the main file, or the first file of a new
mod page.

Steps for a release (the version in the two files above, the changelog in `dist\notes-<version>.md`):

```
.\package.ps1 -Notes dist\notes-<version>.md
git commit -am "DoW4 Armoury <version>"; git push
gh release create v<version> dist\DoW4-Armoury-code-<version>.zip -F dist\release-notes.md --title "DoW4 Armoury <version>"
.\nexus-upload.ps1 -ModId 121 -FileId 8673093
```

## Part packs

One folder per piece in `BepInEx\plugins\DoW4.Armoury\parts\<id>\`: `part.json` (name, group, mounts, the unit types
it goes on, what it replaces or hides, skinning), `LOD0.glb` to `LOD5.glb`, and the maps `materials.png`,
`normal.png`, `ao.png`, `curvature.png` (and `albedo.png` for heads). The folder name is the piece's id.

## Permissions

The source is published so players can check what the mod does and build it themselves. Please ask before reusing
the code or uploading the mod elsewhere: admin@dow4painter.com. See [LICENSE](LICENSE).

Some pieces come from Dawn of War IV's and Space Marine 2's own models; they belong to their owners. Written with
help from Claude (AI). It's a fan project, not made or endorsed by KING Art Games, Deep Silver, Saber Interactive,
Focus Entertainment or Games Workshop.
