DoW4 Armoury {{VERSION}}
https://dow4painter.com

Adds pieces to the units in Dawn of War IV's Army Painter: helmets, heads, pauldrons, back pieces,
arms and cockpit parts. Each piece takes the paint of the scheme on show, like the unit's own parts.
The pieces show in the Army Painter (and in DoW4 Painter's Studio screenshots, if you have it).
Battle support is coming soon; for now battles show the stock models.


GROUPS IN THIS VERSION

{{GROUPS}}

The panel lists only the groups that have a piece for the unit on show (the Cockpit shows on the
Warsuit and the Scout Sentinel, the helmets and heads on Space Marines). ZC helmets are Star Wars
Zero Company helmets (clone troopers and more) sized for Space Marines.
DoW4 Pauldrons hold no files: the mod reads the hero pauldrons (Chaplain, Chief Librarian, Phobos
Captain, Terminator Captain) from your own game while it runs and keeps a copy in
BepInEx\cache\DoW4Armoury on your PC.


HOW TO USE IT

- Open the Painter. The Armoury panel sits at the bottom left. Drag it by its title row; Minimise
  folds it.
- Open a group and click a piece to put it on the unit on show. Click it again to pick it: the
  controls below the list move, turn, size, mirror, recolour and remove it.
- Click to place: click the unit where the piece goes. It sits on the surface there and moves with
  the bone under it. Bones shows the skeleton and the piece's usual places.
- Colours: each material of the piece takes one of the scheme's colours, or keeps its own.
- Your pieces are kept per scheme and unit type in BepInEx\config\DoW4.Armoury\picks.json.


WITH DOW4 PAINTER (OPTIONAL)

DoW4 Painter (https://dow4painter.com/in-game/) is not needed. With it installed:
- Pieces on your own saved schemes travel with the scheme codes you make. A player with DoW4 Painter
  and the Armoury who redeems the code gets the same pieces; others get the scheme without them.
- Freehand: "Freehand: this piece only" in the Armoury panel keeps Freehand strokes on the picked
  piece.


INSTALL

1. Install the BepInEx Pack for Dawn of War IV:
   https://www.nexusmods.com/warhammer40000dawnofwariv/mods/2
2. Extract this zip into the folder that contains DawnOfWar4.exe
   (Steam: right-click Dawn of War IV > Manage > Browse local files).
   The files go to BepInEx\plugins\DoW4.Armoury (and the updater to BepInEx\patchers\DoW4.Armoury).
3. Start the game and open the Painter.

Updating: the code updates itself (below). For new pieces, extract the new zip over the old version.
Your picks stay.
Turning it off: set Enabled = false in BepInEx\config\com.dow4painter.armoury.cfg.
Removing it: delete BepInEx\plugins\DoW4.Armoury and BepInEx\patchers\DoW4.Armoury (and, if you like,
BepInEx\config\DoW4.Armoury, BepInEx\config\com.dow4painter.armoury.cfg and BepInEx\cache\DoW4Armoury).


UPDATES

Before the game starts, the mod checks GitHub at most every 6 hours and installs a newer version of
its code. It only replaces DoW4.Armoury.dll and the updater; your pieces, picks and settings stay.
New pieces come from Nexus Mods only: when there are some, the Armoury panel shows "New pieces in
x.y.z" with a button to the Nexus Mods page.
To update by hand instead: set AutoUpdate = false in
BepInEx\config\com.dow4painter.armoury.updater.cfg.


SETTINGS (BepInEx\config\com.dow4painter.armoury.cfg)

[General] Enabled   true: the Armoury panel in the Painter.
[Panel] Left, Bottom   where the panel sits (pixels of a 1920 x 1080 screen); dragging it sets them.


A fan project, not made or endorsed by KING Art Games, Deep Silver, Saber Interactive, Focus
Entertainment or Games Workshop. Credits: CREDITS.txt.
