DoW4 Armoury {{VERSION}}
https://dow4painter.com

Adds pieces to the units in Dawn of War IV's Army Painter: helmets, heads, pauldrons, back pieces,
arms and cockpit parts. Each piece takes the paint of the scheme on show, like the unit's own parts.
The pieces show in the Army Painter (and in DoW4 Painter's Studio screenshots, if you have it) and,
since 0.5.0, on your units in single-player battles (IN BATTLE below).


GROUPS IN THIS VERSION

{{GROUPS}}

The panel lists only the groups that have a piece for the unit on show (the Cockpit shows on the
Warsuit and the Scout Sentinel, the helmets and heads on Space Marines, the Ork parts on Orks).
ZC helmets are Star Wars Zero Company helmets (clone troopers and more) sized for Space Marines.
SM2 HERO HELMETS and SM2 SCOUT HELMETS hold the open hero helmets, hoods and masks: they put a DoW4
head on under themselves (Cassius unless you pick another from DoW4 Heads).
SM2 Pauldrons (Experimental): left and right shoulder pads. Their paint zones aren't finished on
every pad yet, so some trims, emblems or panels share a colour they shouldn't. They are an optional
file on Nexus Mods, not in this zip: DoW4 Armoury - SM2 Pauldrons (Experimental) on the Files tab.
Without it the panel shows the group on Space Marines with a note that it's a separate download.
With it, this zip adds the two Deathwatch pads for the right shoulder too (the left ones, turned).
Original 3D Models are made for this mod. The first are the Emperor's Shadows pauldrons, with the sun
and tree or blank for your own decals.
DoW4 Pauldrons and DoW4 Ork Parts hold no files: the mod reads them from your own game while it runs
and keeps a copy in BepInEx\cache\DoW4Armoury on your PC. DoW4 Pauldrons are the hero pauldrons
(Chaplain, Chief Librarian, Phobos Captain, Terminator Captain). DoW4 Ork Parts are Buzzsnap's head,
back banner, bionic left arm and waist skulls for your other Orks, riders and crews included; each
Ork lists the ones that fit it. The first time, they take a moment to load.


HOW TO USE IT

- Open the Painter. The Armoury panel sits at the bottom left. Drag it by its title row; Minimise
  folds it.
- Open a group and click a piece to put it on the unit on show. Click it again to pick it: the
  controls below the list move, turn, size, mirror, recolour and remove it.
- Click to place: click the unit where the piece goes. It sits on the surface there and moves with
  the bone under it. Bones shows the skeleton and the piece's usual places.
- Ctrl+Z takes back your last change to a piece, Ctrl+Y brings it back.
- Colours: each material of the piece takes one of the scheme's colours, or keeps its own.
- Your pieces are kept per scheme and unit type in BepInEx\config\DoW4.Armoury\picks.json.


MIXED HELMETS

- Put a helmet on and switch on Mixed helmets in the panel. Then click the other helmets you want in
  the squad. In battle, each model of the squad wears one of them.
- Standard helmet adds the unit's own helmet to the mix. Random picks a mix from the open group.
- Click a helmet in the mix to see it on the model and paint it. Each helmet keeps its own colours.
- Save as list keeps a mix under a name for other squads, also in your other schemes.
- Troopers and sergeants have a mix each: pick Troopers or Sergeants under Apply clicks to.
- Mixed helmets show in single-player battles.


IN BATTLE

- New in 0.5.0: skirmish, campaign and Last Stand. Not every situation is tested yet; to go back to
  stock models, set [Battle] Pieces to false in the settings file.
- After updating from 0.4.9 or older, show each unit that has pieces in the Painter once.
- Every unit of a scheme with pieces wears them in battle, on the same bones and in the scheme's
  colours, an AI army in that scheme too.
- The Painter writes down how each unit type wears its pieces while it shows that unit
  (BepInEx\config\DoW4.Armoury\battle-recipes.json). After changing a unit's pieces, show that unit
  in the Painter once (each squad member and the sergeant if they differ); until then the battle uses
  the last recipe, or the stock model.
- Switching [Battle] Pieces or the multiplayer box off during a battle brings the stock models back.
- Chaos Space Marines of the Chaos Rises mod are unit types of their own: pieces made for Space Marine
  units stay off them.
- Multiplayer battles show stock models. To see your pieces in games from a
  private lobby (on your screen only), tick
  Armoury under Settings > Game > Multiplayer & Co-op, at your own risk. A game that closes during a
  multiplayer battle with that box ticked keeps it off for the next session.


WITH DOW4 PAINTER (OPTIONAL)

DoW4 Painter (https://dow4painter.com/in-game/) is not needed (0.4.7 fixed helmets and heads that
disappeared without it). With it installed:
- Pieces on your own saved schemes travel with the scheme codes you make. A player with DoW4 Painter
  and the Armoury who redeems the code gets the same pieces; others get the scheme without them.
- Freehand: "Freehand: this piece only" in the Armoury panel keeps Freehand strokes on the picked
  piece.


INSTALL

1. Install the BepInEx Pack for Dawn of War IV:
   https://www.nexusmods.com/warhammer40000dawnofwariv/mods/2
2. Extract the main file (DoW4 Armoury {{MAIN}}) into the folder that contains DawnOfWar4.exe
   (Steam: right-click Dawn of War IV > Manage > Browse local files).
   The files go to BepInEx\plugins\DoW4.Armoury.
3. Extract the Update (DoW4 Armoury Update {{VERSION}}) into the same folder. It goes to
   BepInEx\plugins\DoW4.Armoury.Update, beside the main file, and overwrites nothing.
   The game then uses the Update's program and takes the other pieces from the main file.
4. Optional: extract DoW4-Armoury-SM2-Pauldrons-{{PADS}}.zip into the same folder for the SM2
   pads. It needs DoW4 Armoury {{PADS}} or later and replaces none of this zip's files. An older
   pads file still works, but {{PADS}} adds the simpler models battles use for units further away.
5. Start the game and open the Painter.

Updating: you need the main file once. After that, each new Update is a small download that holds
everything new since the main file: extract it over the last Update. Your picks stay.
Turning it off: set Enabled = false in BepInEx\config\com.dow4painter.armoury.cfg.
Removing it: delete BepInEx\plugins\DoW4.Armoury.Update and BepInEx\plugins\DoW4.Armoury, pads
included (and, if you like,
BepInEx\config\DoW4.Armoury, BepInEx\config\com.dow4painter.armoury.cfg and BepInEx\cache\DoW4Armoury).


UPDATES

The mod doesn't update itself and doesn't connect to the internet. New versions and new pieces are
on Nexus Mods: https://www.nexusmods.com/warhammer40000dawnofwariv/mods/121
0.4.2 had an auto-updater. 0.4.3 switches it off and deletes it at its first start
(BepInEx\patchers\DoW4.Armoury; AutoUpdate = false in
BepInEx\config\com.dow4painter.armoury.updater.cfg).
Some pieces are held back in this version (they show an empty space where the head should be). If
an earlier zip installed them, the panel hides them; your picks keep them for when they come back.


SETTINGS (BepInEx\config\com.dow4painter.armoury.cfg)

[General] Enabled   true: the Armoury panel in the Painter.
[Battle] Pieces   true: your pieces in battle; false: battles show stock models.
[Battle] MaxUnits   200: units past this many stay stock until there is room.
[Battle] MaxTextureMB   1024: graphics memory (MB) for the battle pieces' own textures; past it the
  battle's pieces go off (the BepInEx log says why).
[Battle] PaintData   Load; Seen is the older way of getting a unit's paint data, for comparing.
[Multiplayer] Armoury   false: multiplayer battles show stock models (the settings row above).
[Panel] Left, Bottom   where the panel sits (pixels of a 1920 x 1080 screen); dragging it sets them.


A fan project, not made or endorsed by KING Art Games, Deep Silver, Saber Interactive, Focus
Entertainment or Games Workshop. Credits: CREDITS.txt.
