# DoW4 Armoury

A BepInEx plugin for Dawn of War IV that adds pieces to the units in the Army Painter: helmets, heads, pauldrons,
back pieces, arms and cockpit parts. Each piece takes the paint of the scheme on show. The pieces show in the Army
Painter, in DoW4 Painter's Studio screenshots and, since 0.5.0, in single-player battles (skirmish, campaign, Last
Stand).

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

`release.json` `experimental` (0.4.5) names shipped groups whose paint zones aren't finished on every piece: the
panel heads them "(Experimental)", and package.ps1 says so in the README.txt and release notes group lists.

`release.json` `optional_files` (0.4.5) maps shipped groups to an optional Nexus Mods file of their own: package.ps1
leaves them out of the main zip and writes `dist\<zip>-<version>.zip` per group (`version` is the file's own: while its
pieces stay the same, the uploaded file does too, whatever the main zip's version), the group's packs in the same
`BepInEx\plugins\DoW4.Armoury\parts` layout plus `parts\packs-version-<name>.txt` (no DLL, no README, nothing the main
zip holds). With none of the group's pieces installed, the panel still shows its heading on the unit types in `units`
that have the stock part in `replaces`, with a note to download it separately on Nexus Mods. The note is static text:
the mod checks nothing online. 0.4.5 ships SM2 Pauldrons this way (`DoW4-Armoury-SM2-Pauldrons-<version>.zip`).
Shipped `part.json` copies lose the study packs' old "LOCAL USE ONLY" notes; the packs on the build PC keep them.

| Group | What | Source of the meshes |
| --- | --- | --- |
| DoW4 Helmets | Space Marine helmets and hoods, the helmet crest | Dawn of War IV's models (crest: our own) |
| DoW4 Pauldrons | Chaplain, Chief Librarian, Phobos Captain, Terminator Captain pauldrons | read from the player's own game at runtime, no files |
| Back | banner, candles | our own models |
| Arms | Cadian Guardsman arms | Dawn of War IV's models |
| Cockpit | Sentinel dashboard on the Warsuit, Warsuit pilot in the Scout Sentinel | Dawn of War IV's models |
| DoW4 Heads | Space Marine heads | Dawn of War IV's models |
| DoW4 Ork Parts | Buzzsnap's head, back banner, bionic left arm and waist skulls, on other Orks | read from the player's own game at runtime, no files |
| SM2 CHAPTER HELMETS, SM2 HELMETS | Space Marine 2 helmets | converted from Space Marine 2's models |
| SM2 HERO HELMETS, SM2 SCOUT HELMETS | Space Marine 2 open hero helmets, sniper helmets, hoods and masks (a DoW4 head goes on under them) | converted from Space Marine 2's models |
| ZC helmets | Star Wars Zero Company full helmets sized for Space Marines | converted from Star Wars Zero Company's models |
| SM2 Pauldrons (Experimental) | Space Marine 2 left and right shoulder pads; paint zones not finished on every pad; optional file | converted from Space Marine 2's models |

## Requirements

- Dawn of War IV with the [BepInEx Pack for Dawn of War IV](https://www.nexusmods.com/warhammer40000dawnofwariv/mods/2).
- Optional: [DoW4 Painter](https://dow4painter.com/in-game/). With it, pieces on your own schemes travel with the
  scheme codes you make (through its scheme extras), and Freehand can paint on a picked piece.

## Install

Extract the release zip into the folder that contains `DawnOfWar4.exe`. The files go to
`BepInEx\plugins\DoW4.Armoury` (the DLL, `parts\<id>\` per piece, `parts\packs-version.txt`, README.txt, CREDITS.txt).
Updating: extract the new zip over the old version (your picks stay in `BepInEx\config\DoW4.Armoury`).
The SM2 pads are an optional file (0.4.5): extract `DoW4-Armoury-SM2-Pauldrons-<version>.zip` into the same folder
after the main zip. It adds `parts\sm2-pad-*` and `parts\packs-version-SM2-Pauldrons.txt` and replaces nothing.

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

DoW4 Painter isn't needed. The game strips the skeletons off its models; the Armoury brings the shown unit's back
itself (0.4.7, `Mounts.Skeleton`), before that only DoW4 Painter did and pieces had no bone to sit on without it.

Open the Painter. The Armoury panel sits at the bottom left: open a group, click a piece to put it on the unit on
show, click it again to pick it for the controls (move, turn, size, mirror, colours, remove; click to place for pieces that sit on top, not for helmets, heads and pads). Only
groups with a piece for the unit on show are listed. Picks are kept per scheme and unit type in
`BepInEx\config\DoW4.Armoury\picks.json`.

"Apply clicks to" (0.4.6) picks which models of the unit a click changes: This model (the variant
on show), Troopers, Sergeants or Whole unit (the default since 0.5.4; Troopers and Sergeants show when the unit has both). Putting a piece on,
taking it off and the controls then go to every model in that choice; a piece that takes the place of another one
there takes it off. "Copy this piece as it is" puts the picked piece, with its place, size and colours, on the other
models of the choice. Another unit type starts with Whole unit again, or with This model when its models
already wear different pieces or the player picked This model last.

Pieces are lit like the unit (0.4.6: its renderer's rendering layers and light probes; before, the Painter's
key lights missed them), and a painted piece's wear map takes the value proportions of the unit part it takes its
paint from, so the scheme's dirt and wear layers cover it as they cover the unit (`WearMatch` in Bake.cs: edge wear
by the piece's edges, dirt and grime by its ambient occlusion).

"On this model" (0.5.2) lists the pieces that are on, each with its own Remove, and "Back to standard gear" takes
every piece and toggle off the models the choice above reaches. Ctrl+Z brings them back.

Armies whose models another mod draws over the game's units (narfman0's DoW4 Factions) get no
pieces, in the Painter or in battle (`Others.cs`).

Ctrl+Z takes back the last change to the pieces, Ctrl+Y or Ctrl+Shift+Z brings it back (0.4.9, `PieceUndo.cs`): put on,
taken off, moved, turned, sized and coloured pieces of the scheme on show, 60 steps. Only pieces: when
the scheme's paint changed last, the keys go to the game's own undo as before. Choosing another scheme starts over.

In battle (0.5.0; `[Battle] Pieces = false` brings the stock models back), every unit of a scheme with picks on this
PC wears its pieces as the Painter shows them: on the same
bones, following the animations, with the same parts hidden, in the scheme's colours. The Painter writes down how
each unit type wears its pieces (`BepInEx\config\DoW4.Armoury\battle-recipes.json`) while it shows that unit, so
after changing a unit's pieces, open the Painter on that unit once; until then the battle uses its last recipe, or
stock models (the BepInEx log says which). Recipes written by a build before 0.4.7 still work, less exactly: show those
units in the Painter once too. Pieces follow the scheme: an AI army in a scheme with picks wears them
too. A unit shows its stock parts until its pieces are painted and those parts can be hidden, a moment after the
battle starts. Models whose id starts with `csm_` (Chaos Space Marines of the Chaos Rises mod) count as unit types of
their own (`csm_` and the model's name, UnitTypes.cs), in the Painter and in battle: pieces made for `spm_` units stay
off them, and a part.json can name them (`"units": ["csm"]` for all).
Multiplayer battles show stock models unless the lobby is private and you tick Armoury under Settings,
Game, Multiplayer & Co-op; then only you see the pieces. A game that closes during a multiplayer battle with that box ticked keeps it off for the
next session.

Settings (`BepInEx\config\com.dow4painter.armoury.cfg`): `[General] Enabled`, `[Panel] Left` and `Bottom`,
`[Battle] Pieces` (on: your pieces in battle; off: stock models), `[Battle] MaxUnits` (200; units past it stay stock until there
is room),
`[Battle] MaxTextureMB` (1024; graphics memory the battle pieces' own textures may hold; close to it the mod makes them
smaller, and new pieces wait for room), `[Battle] PaintData` (Load; Seen is the older way, for comparing),
`[Multiplayer] Armoury` (off).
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
`parts\packs-version.txt`, and writes the zips with their SHA-256 and `dist\release-notes.md`:

- `dist\DoW4-Armoury-<version>.zip` for Nexus Mods (main file): the plugin and the pieces.
- One `dist\<zip>-<version>.zip` per `optional_files` group for Nexus Mods (optional file): that group's packs only.
- `dist\DoW4-Armoury-code-<version>.zip` for GitHub: `DoW4.Armoury.dll` only. GitHub never gets pieces. (Installs of
  0.4.2 fetch it once through the notes' SHA-256 line before 0.4.3 retires their updater: keep that line.)

`.\package.ps1 -ListOnly` lists the packs without building. `-Parts <folder>` takes the packs from another folder
than the game's (e.g. the pieces of the last release's zip, extracted). The version comes from `Armoury.csproj` and
must match `Plugin.Version`. `release.json` `packs_version` names the release whose pieces this one ships: set it to
the new version whenever the pieces change (package.ps1 compares them with `dist\DoW4-Armoury-<packs_version>.zip`
when that zip is there).

`nexus-upload.ps1` sends a zip to Nexus Mods (API v3): a new version of a file, or a new file. `-Category optional`
(0.4.5) sends an optional file: give `-Zip`, `-Name` and `-Description` (255 characters at most); it leaves the mod's
version alone and adds no changelog unless `-Changelog` is given.

Steps for a release (the version in the two files above, the changelog in `dist\notes-<version>.md`):

```
.\package.ps1 -Notes dist\notes-<version>.md
git commit -am "DoW4 Armoury <version>"; git push
gh release create v<version> dist\DoW4-Armoury-code-<version>.zip -F dist\release-notes.md --title "DoW4 Armoury <version>"
.\nexus-upload.ps1 -ModId 121 -FileId 8673093
.\nexus-upload.ps1 -ModId 121 -FileId <optional file id, or new the first time> -Category optional -Zip dist\DoW4-Armoury-SM2-Pauldrons-<version>.zip `
  -Name "DoW4 Armoury - SM2 Pauldrons (Experimental)" -Description "..."
```

## Part packs

One folder per piece in `BepInEx\plugins\DoW4.Armoury\parts\<id>\`: `part.json` (name, group, mounts, the unit types
it goes on, what it replaces or hides, skinning), `LOD0.glb` to `LOD5.glb`, and the maps `materials.png`,
`normal.png`, `ao.png`, `curvature.png` (and `albedo.png` for heads). The folder name is the piece's id.
`"two_sided": true` marks a pack whose second half of triangles is the first half turned round (back faces: hoods
and cloth that show from both sides; the build PC's two_sided.py makes them, skin weights kept).

## License and credit

Code is [MIT](LICENSE); text and images made for this project are [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
Use it, change it and ship it in your own mod, and credit **Andreas "Uriel1339" Lopez** (https://dow4painter.com).
[NOTICE.md](NOTICE.md) has the details and what the license doesn't cover.

Some pieces come from Dawn of War IV's and Space Marine 2's own models; they belong to their owners. Written with
help from Claude (AI). It's a fan project, not made or endorsed by KING Art Games, Deep Silver, Saber Interactive,
Focus Entertainment or Games Workshop.
