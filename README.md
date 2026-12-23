# DoW4 Armoury

A BepInEx plugin for Dawn of War IV that adds pieces to the units in the Army Painter: helmets, heads, pauldrons,
back pieces, arms and cockpit parts. Each piece takes the paint of the scheme on show. The pieces show in the Army
Painter (and in DoW4 Painter's Studio screenshots). Battle support is coming soon; for now battles show the stock models.

Download: the release zip on Nexus Mods, https://www.nexusmods.com/warhammer40000dawnofwariv/mods/121. This repo holds the code only; the part
packs (meshes and maps) ship in the Nexus zip. GitHub releases (0.4.2 and later) carry the code only,
`DoW4-Armoury-code-<version>.zip`, for the auto-updater.

## What's in a release

The panel's groups come from `release.json`: the `first_version` groups ship, in that order. A developer's own
groups (`dev_only`) and held-back packs (`removed_dec22`) go in `release.local.json`, which stays out of this repo and
out of release builds; dev builds embed it and the panel marks those groups "(dev)".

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
`BepInEx\plugins\DoW4.Armoury` (the DLL, `parts\<id>\` per piece, `parts\packs-version.txt`, README.txt, CREDITS.txt)
and `BepInEx\patchers\DoW4.Armoury` (the updater).

## Auto-update

From 0.4.2 the code updates itself, the way DoW4 Painter, DoW4 Scheme Picker and DoW4 Beam Colours do; the pieces
don't, since they ship on Nexus Mods only (and Nexus downloads through its API need Premium).

- Before the game loads its plugins, the updater (`BepInEx\patchers\DoW4.Armoury\DoW4.Armoury.Updater.dll`) asks
  GitHub for the latest release of this repo, at most every 6 hours. A newer release's
  `DoW4-Armoury-code-<version>.zip` is downloaded and checked against the SHA-256 in the release notes (or GitHub's
  digest). Only DLLs directly in `BepInEx\plugins\DoW4.Armoury` and the files of `BepInEx\patchers\DoW4.Armoury` are
  written; `parts\`, the config and other mods are never touched, whatever the zip holds. A failed check never stops
  the game; it is tried again an hour later.
- Each release's notes carry a line `Packs: x.y.z`: the release whose pieces it goes with (`packs_version` in
  `release.json`). The updater keeps the latest one in `BepInEx\cache\dow4-armoury-packs-latest.txt`; the Nexus zip
  carries the installed set in `parts\packs-version.txt`. When the installed set is older, the panel shows
  "New pieces in x.y.z" with a button that opens the Nexus Mods page (`PackNotice.cs`). Pieces without
  `packs-version.txt` (zips before 0.4.2, dev installs) show no line.
- Settings (`BepInEx\config\com.dow4painter.armoury.updater.cfg`): `[Updates] AutoUpdate` (true; false to update by
  hand from Nexus Mods, and no check at all) and `CheckHours` (6).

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

`package.ps1` builds the Release DLL and the updater (no debug information), collects the packs of the
`first_version` groups (by part.json `"group"`, else the same id rule as `Panel.GroupOf`), adds `package\README.txt`,
`package\CREDITS.txt` and `parts\packs-version.txt`, and writes two zips with their SHA-256 and
`dist\release-notes.md`:

- `dist\DoW4-Armoury-<version>.zip` for Nexus Mods: the plugin, the pieces and the updater.
- `dist\DoW4-Armoury-code-<version>.zip` for GitHub: `DoW4.Armoury.dll` and the updater only. GitHub never gets pieces.

It then runs the updater's tests (`dotnet run --project Updater\Tests`: a fake GitHub on localhost), the last ones with
these zips and notes. `.\package.ps1 -ListOnly` lists the packs without building. The version comes from
`Armoury.csproj` and must match `Plugin.Version`, `Updater\Armoury.Updater.csproj` and `Updater\Updater.cs`.
`release.json` `packs_version` names the release whose pieces this one ships: set it to the new version whenever the
pieces change (package.ps1 compares them with `dist\DoW4-Armoury-<packs_version>.zip` when that zip is there).

`nexus-upload.ps1` sends the zip to Nexus Mods (API v3): a new version of the main file, or the first file of a new
mod page.

Steps for a release (the version in the four files above, the changelog in `dist\notes-<version>.md`):

```
.\package.ps1 -Notes dist\notes-<version>.md
git commit -am "DoW4 Armoury <version>"; git push
gh release create v<version> dist\DoW4-Armoury-code-<version>.zip -F dist\release-notes.md --title "DoW4 Armoury <version>"
.\nexus-upload.ps1 -ModId 121 -FileId 8673093
```

The GitHub release reaches the players' updaters at once (within their CheckHours); Nexus Mods gets the full zip
with the pieces. Publish both: the panel sends players with older pieces to Nexus Mods (when the pieces changed,
the Nexus upload can go first, so the new file is there when the panel points to it).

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
