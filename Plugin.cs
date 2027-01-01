using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

[assembly: System.Reflection.AssemblyMetadata("Author", "Uriel1339 (dow4painter.com)")]

namespace DoW4.Armoury;

/// <summary>
/// DoW4 Armoury: add-on parts (banners, seals, crests...) on the Painter's units, painted with the scheme on show.
/// Parts live in BepInEx/plugins/DoW4.Armoury/parts/&lt;id&gt;/ as the modelling handoff describes
/// (dev_docs/plans/2026-12-14_part-mod.md). Phase 1 (Dec 14): one piece on the Painter's model, driven by the dev bridge.
/// Phase 2 (Dec 14 night): the Armoury panel in the Painter (Panel), choices kept per scheme and unit (Picks).
/// 0.3.0 (Dec 14 late): picks travel with scheme codes through DoW4 Painter's scheme extras (Share).
/// 0.3.1 (Dec 15): mounts search near their own spot (a knee piece could find the other knee; the thigh search ran at the hip
/// socket) and only on the body that follows their bone (skin weights measured by moving the bone: the chest seal sat on
/// the Intercessor's rifle, the Assault Intercessor's knee seal on its chainsword); flat pieces face out on side mounts;
/// shoulder pad mounts.
/// 0.3.2 (Dec 15): a piece that arms or a held weapon would cover moves to the nearest clear spot on the same body (the
/// Intercessor's chest seal sat behind its bolt rifle); on by default (Andreas: "always keep stuff on").
/// 0.4.0 (Dec 16): click to place (Attach): a click on the unit puts the picked piece on the surface there, riding the bone
/// that moves that spot (skin weights measured per bone), turned to the surface; kept as the bone and the spot in its axes
/// in picks and scheme codes. The bone view shows the skeleton, the piece's usual places and the spot under the cursor.
/// Usual places are measured in the Painter's default pose whatever animation is on show (a stumble put the helmet crest
/// on the backpack).
/// Dec 20 (dev): hero pauldrons read from the game's own hero models while it runs (GameParts), and the Chaplain's
/// hood as a toggle of its own.
/// 0.4.3 (Dec 22): no auto-update (Nexus Mods allows no files that connect to the internet unless the mod needs them, and
/// an auto-updater doesn't count) and no new-pieces notice; RetireUpdater switches off and deletes
/// the updater of 0.4.2. Pieces that show an empty space where the head should be are held back (release.json hidden).
/// </summary>
[BepInPlugin(Guid, "DoW4 Armoury", Version)]
[BepInDependency("com.dow4painter.ingame", BepInDependency.DependencyFlags.SoftDependency)]
public class Plugin : BasePlugin
{
  public const string Guid = "com.dow4painter.armoury";
  public const string Version = "0.6.1";

  internal static ManualLogSource Logger = null!;
  internal static Settings Cfg = null!;

  public override void Load()
  {
    Logger = Log;
    var retired = RetireUpdater.Run(Paths.BepInExRootPath);
    if (retired.Count > 0)
    {
      Logger.LogInfo("Old auto-updater retired (updates come from Nexus Mods now): " + string.Join("; ", retired));
    }
    Cfg = new Settings(Config);
    ClassInjector.RegisterTypeInIl2Cpp<Driver>();
    var harmony = new Harmony(Guid);
    foreach (var hooks in new[] { typeof(SceneHooks), typeof(PainterHooks), typeof(PlaceInput), typeof(SelWatch), typeof(BattleUnits), typeof(PieceUndo), typeof(PackCopies) })
    {
      try
      {
        harmony.PatchAll(hooks);
      }
      catch (Exception e)
      {
        Logger.LogError($"Armoury: hooks {hooks.Name} not set: {e}");
      }
    }
    AddComponent<Driver>();
    // Its section of the shared Mods in multiplayer menu: pieces in multiplayer battles, on this PC only (BattleUnits).
    MpGuard = DoW4.Shared.MultiplayerMenu.Guard("armoury");
    DoW4.Shared.MultiplayerMenu.Add(Logger, "armoury", 30, "Armoury",
      "At your own risk: your Armoury pieces on units in battles from a private lobby too, on your screen only (other players "
      + "see stock models). Needs [Battle] Pieces on. Off, and in public or ranked games: stock models.",
      () => Cfg.Multiplayer.Value, v => Cfg.Multiplayer.Value = v, () => Cfg.Multiplayer.Value && !MpGuard.Safe,
      () => Cfg.Multiplayer.Value && MpGuard.Use(), () => Cfg.Multiplayer.Value && MpGuard.Safe ? DoW4.Shared.MultiplayerMenu.SafeNote : "");
    Logger.LogInfo($"DoW4 Armoury {Version} loaded ({(Cfg.Enabled.Value ? "on" : "off")})");
  }

  /// <summary>Crash safety for [Multiplayer] Armoury (a session that ended in a multiplayer battle with it on keeps it off
  /// for the next one).</summary>
  internal static DoW4.Shared.MultiplayerMenu.CrashGuard MpGuard = null!;

  /// <summary>For battle support (BattleUnits): pieces stay off in this battle. multiplayer: the battle is a multiplayer
  /// one (the dev bridges' "pretend" makes any battle count); then only [Multiplayer] Armoury on lets them through, on
  /// this PC only. Ask it only from battle code.</summary>
  internal static bool BattleStock(bool multiplayer) =>
    (multiplayer || DoW4.Shared.MultiplayerMenu.Pretend) && !(Cfg.Multiplayer.Value && MpGuard.Use());
}

internal sealed class Settings
{
  internal readonly ConfigEntry<bool> Enabled;
  internal readonly ConfigEntry<bool> Bridge;
  internal readonly ConfigEntry<float> PanelLeft;
  internal readonly ConfigEntry<float> PanelBottom;
  internal readonly ConfigEntry<bool> Multiplayer;
  internal readonly ConfigEntry<bool> BattlePieces;
  internal readonly ConfigEntry<int> MaxUnits;
  internal readonly ConfigEntry<int> MaxTextureMB;
  internal readonly ConfigEntry<PaintDataFrom> PaintData;

  /// <summary>Battle pieces are wanted at all (single player; multiplayer asks for more: BattleUnits.Decide).</summary>
  internal bool InBattle => Enabled.Value && BattlePieces.Value;

  internal Settings(ConfigFile c)
  {
    Enabled = c.Bind("General", "Enabled", true, "Parts on the Painter's units: the Armoury panel in the Painter (bottom left).");
    PanelLeft = c.Bind("Panel", "Left", 16f, "The panel's left edge, in pixels of a 1920 x 1080 screen.");
    PanelBottom = c.Bind("Panel", "Bottom", 110f, "The panel's bottom edge, in pixels of a 1920 x 1080 screen (it grows upwards).");
    Multiplayer = c.Bind("Multiplayer", "Armoury", false, "At your own risk: pieces in battles from a private lobby too, on your screen only (other players see stock models; public and ranked games always do). Needs [Battle] Pieces on. Also a tick box in the game's Settings, Game, Multiplayer & Co-op.");
    BattlePieces = c.Bind("Battle", "Pieces", true, "Your Armoury pieces on units in single-player battles (skirmish, campaign, Last Stand), as the Painter shows them. Open the Painter on a unit once after changing its pieces. Off: battles show stock models.");
    MaxUnits = c.Bind("Battle", "MaxUnits", 200, "Most units with pieces in one battle; the rest stay stock. 0: no limit.");
    MaxTextureMB = c.Bind("Battle", "MaxTextureMB", 1024, "Most graphics memory (MB) the battle pieces' own textures may hold (piece bakes, position and part maps, part mask copies). Near it, painted pieces go to 1024 textures, and new ones wait for room. 0: no limit.");
    PaintData = c.Bind("Battle", "PaintData", PaintDataFrom.Load, "Where battle pieces get a unit's paint data from. Load: the Armoury loads it itself once the battle runs. Seen: kept from the game's own bakes while the battle loads (the older way, for comparing).");
    Bridge = c.Bind("Dev", "Bridge", false, new ConfigDescription("For testing: run commands from BepInEx/config/DoW4.Armoury/dev-cmd.txt.", null, "Advanced"));
  }
}

internal sealed class Driver : MonoBehaviour
{
  public Driver(IntPtr ptr) : base(ptr)
  {
  }

  static string _lastError = "";

  void Update()
  {
    // The shared Mods in multiplayer menu (drawn by one of the mods that carry it).
    DoW4.Shared.MultiplayerMenu.Tick();
    // Dec 26: each step on its own. In one block, a step that failed every frame kept the panel from ever updating.
    if (Plugin.Cfg.Enabled.Value)
    {
      Step("link", Share.Link);
      Step("pieces", Mounts.Tick);
      Step("battle recipes", BattleRecipes.Tick);
      Step("game parts", GameParts.Tick);
      Step("hover", HoverShade.Tick);
      Step("bake", BakeStep);
    }
    // Also with the mod switched off: a battle under way gets its stock models back.
    Step("battle", BattleUnits.Tick);
    Step("bridge", Bridge.Tick);
    Step("selection", SelWatch.Tick);
    Step("undo", PieceUndo.Tick);
    Step("panel", Panel.Tick);
    if (Plugin.Cfg.Enabled.Value)
    {
      Step("placing", Attach.Tick);
    }
  }

  static void BakeStep()
  {
    Bake.Tick();
    // The Painter's baker can be missing for a moment (Dec 14: right after a scheme copy): the bake waits for it.
    if (SceneHooks.BakeAsked && Bake.Auto && Mounts.List.Count > 0 && Mounts.FirstBaker != null)
    {
      SceneHooks.BakeAsked = false;
      Bake.All();
    }
  }

  static readonly HashSet<string> Steps = new();

  static void Step(string name, Action run)
  {
    try
    {
      run();
    }
    catch (Exception e)
    {
      if (Steps.Add(name + "|" + e.Message))
      {
        Plugin.Logger.LogWarning($"Armoury: {name} step (DoW4 Painter {(Share.Painter ? "on" : "not loaded")}): {e}");
      }
    }
  }

  void OnApplicationQuit() => DoW4.Shared.MultiplayerMenu.Quit();

  /// <summary>The bone view after the animation, so its marks sit on this frame's pose.</summary>
  void LateUpdate()
  {
    try
    {
      if (Plugin.Cfg.Enabled.Value)
      {
        Attach.Late();
        Mounts.Late();
      }
      Hide.Late();
    }
    catch (Exception e)
    {
      Told(e);
    }
    Step("battle late", BattleUnits.Late);
  }

  static void Told(Exception e)
  {
    if (e.Message != _lastError)
    {
      _lastError = e.Message;
      Plugin.Logger.LogWarning("Armoury: " + e);
    }
  }
}

internal static class Bridge
{
  static float _next;
  static readonly Dictionary<string, Pack> Packs = new();
  static string Dir => Path.Combine(BepInEx.Paths.ConfigPath, "DoW4.Armoury");

  internal static void Tick()
  {
    if (!Plugin.Cfg.Bridge.Value || Time.unscaledTime < _next)
    {
      return;
    }
    _next = Time.unscaledTime + 0.5f;
    var cmd = Path.Combine(Dir, "dev-cmd.txt");
    if (!File.Exists(cmd))
    {
      return;
    }
    var lines = File.ReadAllLines(cmd);
    File.Delete(cmd);
    var output = new List<string>();
    foreach (var line in lines.Where(l => l.Trim() != ""))
    {
      string result;
      try
      {
        result = Run(line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries));
      }
      catch (Exception e)
      {
        result = "error: " + e;
      }
      output.Add($"[{DateTime.Now:HH:mm:ss}] {line.Trim()}");
      output.Add(result);
    }
    Directory.CreateDirectory(Dir);
    File.WriteAllLines(Path.Combine(Dir, "dev-out.txt"), output);
  }

  static Mounted Last => Mounts.List.LastOrDefault() ?? throw new InvalidOperationException("nothing mounted");

  static float F(string[] a, int i, float d = 0f) => a.Length > i ? float.Parse(a[i], System.Globalization.CultureInfo.InvariantCulture) : d;

  static string V(Vector3 v) => FormattableString.Invariant($"({v.x:F3}, {v.y:F3}, {v.z:F3})");

  static string Run(string[] a)
  {
    switch (a[0])
    {
      case "undo": return PieceUndo.Undo() + "\n" + PieceUndo.State();
      case "redo": return PieceUndo.Redo() + "\n" + PieceUndo.State();
      case "history": PieceUndo.Look(); return PieceUndo.State();
      case "folders": return PackFolders.Describe();
      case "packs":
        return string.Join("\n", PackFolders.All().Select(d => Path.GetFileName(d) + (Packs.ContainsKey(Path.GetFileName(d)) ? " (loaded)" : "")));
      case "hovershade":
        // hovershade on|off|info: the grey hover on piece parts (HoverShade); test <piece id>|off: that piece as hovered
        if (a.Length > 2 && a[1] == "test")
        {
          var tm = Mounts.List.FirstOrDefault(x => x.Alive && x.Pack.Id == a[2]);
          HoverShade.Force = a[2] == "off" || tm == null ? null : PieceParts.PairOf(tm);
          return (a[2] != "off" && tm == null ? "no piece " + a[2] + " on show; " : $"forced {HoverShade.Force}; ") + HoverShade.Info;
        }
        if (a.Length > 1 && a[1] is "on" or "off")
        {
          HoverShade.On = a[1] == "on";
          if (!HoverShade.On)
          {
            HoverShade.Hide();
          }
        }
        return HoverShade.Info;
      case "heropauldrons":
        // heropauldrons [read]: each hero pauldron's state; "read" reads the hero on show again now
        return a.Length > 1 && a[1] == "read" ? GameParts.ReadNow() : GameParts.Describe();
      case "allowed":
      {
        // allowed [archetype]: the pieces the panel offers on that unit type (default the one on show) and the rest
        var arch = a.Length > 1 ? a[1] : Picks.Archetype();
        var all = PackFolders.All().Select(Path.GetFileName).OfType<string>().OrderBy(x => x).ToArray();
        return $"on {(arch == "" ? "(none)" : arch)}: offered [{string.Join(", ", all.Where(id => Picks.Allowed(id, arch)))}]; not offered [{string.Join(", ", all.Where(id => !Picks.Allowed(id, arch)))}]";
      }
      case "load":
      {
        Picks.Forget(a[1]);
        Picks.Rescan();
        var t = System.Diagnostics.Stopwatch.StartNew();
        var p = Pack.Load(PackFolders.Of(a[1]));
        Packs[a[1]] = p;
        return $"{p.Id} '{p.Name}' mount {p.Mount}, map {p.Size}, {p.Lod0.Vertices} vertices, {p.Lod0.Tri.Length / 3} triangles, materials [{string.Join(", ", p.Materials)}]"
          + (p.Problems != "" ? "; problems: " + p.Problems : "") + $" ({t.ElapsedMilliseconds} ms)";
      }
      case "mount":
      {
        if (!Packs.TryGetValue(a[1], out var p))
        {
          Run(new[] { "load", a[1] });
          p = Packs[a[1]];
        }
        return Mounts.Add(p, a.Length > 2 ? a[2] : "");
      }
      case "remap":
      {
        // remap <id> <from> <to>: test only, in memory: texels of one material count as another (mount again after)
        var p = Packs[a[1]];
        var at = Enumerable.Range(0, p.Mat.Length).Select(p.MaterialOf).ToArray();
        var n = 0;
        for (var i = 0; i < at.Length; i++)
        {
          if (at[i] == a[2])
          {
            at[i] = a[3];
            n++;
          }
        }
        p.SetMaterials(at);
        p.PrepareMaterials();
        p.ForgetMaterialTextures();
        return $"{n} texels {a[2]} -> {a[3]}; materials [{string.Join(", ", p.Materials)}]";
      }
      case "hidepart":
      {
        // hidepart <name|number>: hide that body part's own triangles on the unit on show (Hide.cs), Rem-Forge's helmet off
        var model = Mounts.Model ?? throw new InvalidOperationException("no Painter model on show");
        var part = Hide.PartOf(a[1]);
        return part < 0 ? "no body part " + a[1] : Hide.Apply(model, part) + "; centre " + V(Hide.CentreOf("bridge", model));
      }
      case "bindat":
        // bindat <bone>: where that bone is on the model's own mesh at rest, and in the pose on show
        return string.Join("\n", (Mounts.Model ?? throw new InvalidOperationException("no Painter model on show")).GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(r => r.sharedMesh != null).SelectMany(r =>
          r.bones.Select((b, i) => (b, i)).Where(x => x.b != null && x.b.name == a[1]).Select(x => $"{r.sharedMesh.name}: rest {(Vector3)r.sharedMesh.bindposes[x.i].inverse.GetColumn(3)}, now {Mounts.Model!.InverseTransformPoint(x.b.position)}")));
      case "showparts":
        Hide.Reset();
        return "hidden parts back";
      case "fit":
        // fit: the size of the part the last whole helmet replaced (a pack's "fits_m"), the variant key, bare head
        return $"{Mounts.LastFit}; key {Picks.Key}; variant '{Picks.Variant()}'; sub '{PainterHooks.Painter?.SelectedSubModel}'"
          + $" model '{PainterHooks.Painter?.SelectedModel}'; bare head {(Mounts.Model is { } bm ? Hide.BareHead(bm, Hide.PartsOf(Mounts.Heads)).ToString() : "-")}"
          + $"; heads [{string.Join(", ", Hide.PartsOf(Mounts.Heads))}]; types [{string.Join(", ", Mounts.TypeNames().Select((t, k) => $"{k} {t}"))}]";
      case "mips":
        // mips on|off: the pieces' baked maps get mips made after each bake (Bake.Mips); pieces bake again
        Bake.Mips = a.Length < 2 || a[1] != "off";
        foreach (var m in Mounts.List.ToArray())
        {
          Bake.Release(m);
        }
        return "mips " + Bake.Mips + "; " + Bake.All();
      case "near":
      {
        // near <pack> [margin m] [behind m]: the unit's (part, material) pairs under a piece, for its "hides" rule
        var m = Picks.Find(a[1]) ?? throw new InvalidOperationException("no piece " + a[1] + " on show");
        return Hide.Near(m, F(a, 2, 0.01f), F(a, 3, 0.06f));
      }
      case "hides":
      {
        // hides <pack> <part|-> <material|-> [margin] [behind]: try a "hides" rule on a piece on show (until it reloads)
        var m = Picks.Find(a[1]) ?? throw new InvalidOperationException("no piece " + a[1] + " on show");
        m.Pack.Hides = a.Length > 2 && a[2] == "off" ? null : new HideSpec
        {
          Part = a.Length > 2 && a[2] != "-" ? a[2] : "", Material = a.Length > 3 && a[3] != "-" ? a[3] : "",
          Margin = F(a, 4, 0.01f), Behind = F(a, 5, 0.06f),
        };
        if (m.Pack.Hides == null)
        {
          Hide.Clear(m.Pack.Id, m.Model);
        }
        Mounts.Place(m);
        return $"{m.Pack.Id}: {(m.Pack.Hides == null ? "hides nothing" : m.HideNote)}; {m.ConformNote}";
      }
      case "conform":
      {
        // conform <pack> on|off: bend a piece on show to the armour (until it reloads)
        var m = Picks.Find(a[1]) ?? throw new InvalidOperationException("no piece " + a[1] + " on show");
        m.Pack.Conform = a.Length < 3 || a[2] != "off";
        if (!m.Pack.Conform)
        {
          Picks.Rebuild(m, m.MountName, m.PaintAs);
          return a[1] + " flat again";
        }
        Mounts.Place(m);
        return m.ConformNote;
      }
      case "look":
      {
        // look <pack>: the piece's renderer, material, textures and bake state (the grey / blue-gold question, Dec 16)
        var m = Picks.Find(a[1]) ?? throw new InvalidOperationException("no piece " + a[1] + " on show");
        return Look(m);
      }
      case "renderers":
        return Hide.Renderers(Mounts.Model ?? throw new InvalidOperationException("no Painter model on show"));
      case "unmount":
        foreach (var m in Mounts.List.ToArray())
        {
          Mounts.Remove(m);
        }
        return "all removed";
      case "offset":
        Last.Offset = new Vector3(F(a, 1), F(a, 2), F(a, 3));
        Mounts.Place(Last);
        return "offset " + V(Last.Offset);
      case "turn":
        Last.Turn = new Vector3(F(a, 1), F(a, 2), F(a, 3));
        Mounts.Place(Last);
        return "turn " + V(Last.Turn);
      case "scale":
        Last.Scale = F(a, 1, 1f);
        Mounts.Place(Last);
        return "scale " + Last.Scale;
      case "bodypart":
        // bodypart n: the last piece's own part number (this session; the pick keeps its own), baked again
        Last.N = (int)F(a, 1);
        return Bake.Run(Last, "b");
      case "bake":
        return Bake.All(a.Length > 1 ? a[1] : "b");
      case "plain":
        foreach (var m in Mounts.List)
        {
          Bake.Release(m);
        }
        Bake.Auto = false;
        return "own look, no auto bake";
      case "hide":
        Last.Go.SetActive(!Last.Go.activeSelf);
        return "active " + Last.Go.activeSelf;
      case "info":
        return Info();
      case "alphascan":
        // alphascan [shader substring]: alpha test in the body's shader and the loaded materials (Dec 22, plumes)
        return Cutout.Scan(a.Length > 1 ? a[1] : "");
      case "matset":
        return Cutout.MatSet(a);
      case "rtalpha":
        return Cutout.RtAlpha(a[1]);
      case "matdesc":
        return Cutout.MatDesc(a);
      case "cutout":
        // cutout [template|off] [restore on|off]: how cutout packs draw their cards (mount again after a mode change)
        for (var i = 1; i < a.Length; i++)
        {
          if (a[i] is "template" or "off")
          {
            Cutout.Mode = a[i];
          }
          else if (a[i] == "restore" && i + 1 < a.Length)
          {
            Cutout.Restore = a[++i] == "on";
          }
        }
        return $"cutout mode {Cutout.Mode}, restore {(Cutout.Restore ? "on" : "off")}; healed {Cutout.Healed}; {Cutout.Note}";
      case "selbake":
        // selbake on|off: the Painter's selection layer in piece bakes (off by default since Dec 20)
        Bake.WithSelection = a.Length > 1 && a[1] == "on";
        return "selection layer in piece bakes " + (Bake.WithSelection ? "on" : "off");
      case "panel":
        return Panel.Describe();
      case "groups":
        // the group headings the panel shows for the unit on show, in order, with counts ("(dev)": not in the first version)
        return Panel.GroupList();
      case "fits":
        // Dec 22: the pieces the unit type allows that don't fit the model on show (no bone, no part to replace)
        return Picks.FitReport();
      case "settled":
        // Dec 22: PieceParts.Settled and what the Painter's copies would take from beside the model
        return $"settled {PieceParts.Settled()}, key {Picks.Key}, beside {PieceParts.Beside().Length}";
      case "stack":
        return Stacks();
      case "sharestack":
        Bake.ShareStack = a.Length > 1 && a[1] == "on";
        return "share the scene's list: " + Bake.ShareStack;
      case "press":
        return Panel.Press(string.Join(' ', a.Skip(1)));
      case "regions":
        return Regions();
      case "dump":
        return Dump();
      case "save":
        return Save(a.Length > 1 ? a[1] : "ours");
      // 0.4.0, click to place. Screen points in the dev scripts' pixels (2560 x 1440 from the top left).
      case "placing":
      {
        var on = a.Length > 1 ? a[1] == "on" : !Attach.Placing;
        if (on && Panel.Picked == null)
        {
          return "no piece picked (press Piece <id>)";
        }
        Attach.SetPlacing(on);
        return "placing " + Attach.Placing;
      }
      case "bones":
        Attach.Skeleton = a.Length > 1 ? a[1] == "on" : !Attach.Skeleton;
        Panel.Refresh();
        return "skeleton " + Attach.Skeleton;
      case "hit":
      {
        var t = System.Diagnostics.Stopwatch.StartNew();
        var h = Attach.HitAt(Attach.FromDev(F(a, 1), F(a, 2)), true);
        return Attach.Describe(h) + $" ({t.ElapsedMilliseconds} ms)";
      }
      case "placeat":
        return PlaceAt(F(a, 1), F(a, 2));
      case "placebone":
      {
        // placebone <bone or usual place> [dx dy]: a click where it shows on screen, moved by dx dy
        var xy = Attach.Aim(a[1]).Split(' ');
        return PlaceAt(F(xy, 0) + F(a, 2), F(xy, 1) + F(a, 3));
      }
      case "aim":
        return Attach.Aim(a[1]);
      case "check":
        return Attach.Check();
      case "bonemap":
        return BoneMap.Describe();
      case "view":
        return BoneView.Describe() + "; cursor on " + Attach.Describe(Attach.Hover)
          + $"; game in front {Win.GameFocused()}, cursor at dev {Attach.ToDev(Win.Cursor())}; last click: {Attach.LastClick}; part picks taken {Attach.Blocked}";
      case "snapview":
        // snapview <px|off>: circles of that radius around the gold marks (the snap area), for comparison shots only
        Attach.SnapShow = a.Length > 1 && float.TryParse(a[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var px) ? px : 0f;
        return "snap circles " + (Attach.SnapShow > 0 ? Attach.SnapShow + " px" : "off");
      case "pose":
        // pose: how the last named mount (or gold mark) was measured
        return Mounts.DescribePose();
      case "parts":
      {
        // parts: each piece's own part number, the unit's part under it and which part each of its materials paints as
        var (painted, selected) = PartNumbers.Paint(Mounts.Scene?._modelTextureModifiers);
        return $"free body parts on this unit: {string.Join(" ", PartNumbers.Free())}; {painted.Count} pairs painted, {selected.Count} selected; Freehand piece {PieceParts.Selected() ?? "none"}\n"
          + string.Join("\n", Mounts.List.Select(m => $"{m.Pack.Id}: own {m.N}, under it {m.Native} ({m.NativeHow}); {PartNumbers.Describe(m)}; now it would be [{string.Join(" ", PartNumbers.Choose(m, painted, selected).Select((b, k) => (b, k)).Where(x => x.b >= 0).Select(x => $"{x.k}:{x.b}"))}]"));
      }
      case "materials":
      {
        // materials: per material type the unit has, its body parts and which of them the scheme on show paints
        // (Dec 16, cloth: which units have a cloth or parchment layer of their own)
        var (painted, _) = PartNumbers.Paint(Mounts.Scene?._modelTextureModifiers);
        var used = PartNumbers.Used();
        var names = Mounts.TypeNames();
        var parts = Mounts.Scene?._archetype?.BodyPartMapping;
        string Part(int p) => parts != null && p < parts.Length ? parts[p] ?? "?" : "?";
        var rows = Enumerable.Range(0, 32).Where(k => used[k] != 0).Select(k =>
        {
          var on = Enumerable.Range(0, 32).Where(p => (used[k] & (1 << p)) != 0).ToList();
          var pt = on.Where(p => painted.Contains(p * 32 + k)).ToList();
          return $"{k} {(k < names.Length ? names[k] : "?")}: {on.Count} part(s), painted {pt.Count}: {string.Join(" ", on.Select(p => $"{p}{(pt.Contains(p) ? "*" : "")}={Part(p)}"))}";
        });
        return $"{Mounts.Scene?._archetype?.Identifier} scheme {Picks.SchemeId()}: {painted.Count} pairs painted\n" + string.Join("\n", rows);
      }
      case "slots":
      {
        // slots: the scheme's Basic materials on the unit type on show, each with the pairs it targets (by material type),
        // and which Basic material the Primary / Secondary / Tertiary colours link to (Dec 16, cloth)
        var data = PainterHooks.Painter?.SelectedPreset?.SchemeData ?? PainterHooks.Painter?._workingScheme;
        var arch = Mounts.Scene?._archetype?.Identifier ?? "";
        if (data == null || arch == "")
        {
          return "no scheme or unit on show";
        }
        var names = Mounts.TypeNames();
        var o = new List<string> { $"{data.Title} ({data.Identifier}) on {arch}" };
        foreach (var t in new[] { Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter.SimpleColorType.Primary, Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter.SimpleColorType.Secondary, Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter.SimpleColorType.Tertiary })
        {
          o.Add($"{t}: links {data.BaseValues?.GetStructureColorData(t)?.MaterialLink}");
        }
        if (data.TryGetArchetypeData(arch, out var ad) && ad?.BaseMaterialTargets is { } bt)
        {
          for (var i = 0; i < bt.Count; i++)
          {
            var tl = bt[i]?.MaterialTargets;
            var byType = new SortedDictionary<int, List<int>>();
            for (var j = 0; tl != null && j < tl.Count; j++)
            {
              var v = tl[j];
              if (!byType.TryGetValue(v.y, out var l))
              {
                byType[v.y] = l = new List<int>();
              }
              l.Add(v.x);
            }
            o.Add($"{bt[i]?.AssignedMaterialIdentifier}: " + string.Join("; ", byType.Select(kv => $"{(kv.Key < names.Length ? names[kv.Key] : kv.Key.ToString())} [{string.Join(" ", kv.Value)}]")));
          }
        }
        return string.Join("\n", o);
      }
      case "native":
        // native: the part under each piece looked for again (after a move), and baked
        foreach (var m in Mounts.List)
        {
          m.Native = -2;
        }
        return Bake.All();
      case "paintonly":
        // paintonly [id|off]: the panel's "Freehand: this piece only"
        Panel.PaintOnly = a.Length > 1 && a[1] != "off" ? a[1] : "";
        Panel.Refresh();
        return $"Freehand piece: {PieceParts.Selected() ?? "none"}";
      case "tangents":
      {
        // tangents auto|off: flip the tangent handedness of packs whose GLB has w < 0 everywhere; the pieces on show are
        // built again (A/B of the relief under a low side light)
        if (a.Length > 1)
        {
          Pack.TangentFix = a[1] == "auto" ? "auto" : "off";
          foreach (var m in Mounts.List.ToArray())
          {
            Picks.Rebuild(m, m.MountName, m.PaintAs);
          }
          Panel.Refresh();
        }
        return $"tangents {Pack.TangentFix}; " + string.Join(", ", Picks.Packs.Values.Select(p => $"{p.Id} {(p.Lod0.AllNegativeW ? "w<0" : "w mixed or >0")}, UVs want the other w on {p.Lod0.WrongW}/{p.Lod0.CheckedW}{(p.FlipsW ? ", flipped" : "")}"));
      }
      case "watchsel":
        // watchsel on|off: logs every change of the scene's selected parts with the frame, time, hovered part and the
        // managed callers of SetSelectedBodyParts (where the game drops a piece's pair; Dec 16 probe)
        SelWatch.On = a.Length < 2 || a[1] != "off";
        return "selection watch " + (SelWatch.On ? "on (BepInEx log)" : "off");
      case "selected":
      {
        // selected: the Painter scene's selected parts (body part/material type)
        var scene = Mounts.Scene ?? throw new InvalidOperationException("no Painter scene");
        var now = scene.GetSelectedBodyParts();
        return $"{now?.Count ?? 0} selected: " + string.Join(" ", Enumerable.Range(0, now?.Count ?? 0).Select(i => $"{now![i].x}/{now[i].y}"));
      }
      // Step 2 research (pieces as parts of the unit): the unit's part pairs, a pair selected through the game's own
      // calls, the scheme's layers on a pair.
      case "pairs":
        return Pairs();
      case "selpart":
        return SelectPart((int)F(a, 1), (int)F(a, 2));
      case "fxstats":
        // fxstats [part]: the unit's (part, material) pairs: texels, wear map means, baked colour (BakeCheck)
        return BakeCheck.FxStats(a.Length > 1 ? (int)F(a, 1) : -1);
      case "colourcheck":
        // colourcheck <pack>: a piece's baked colour per material beside the unit pair it takes its paint from
        return BakeCheck.Piece(a[1]);
      case "fxset":
        // fxset <pack> <material|all> <r|-> <g|-> <b|-> <a|->: test only, the piece's wear map channels fixed, baked again
        return BakeCheck.FxSet(a);
      case "lookfix":
      {
        // lookfix on|off: Dec 24's piece lighting (Mounts.LightLike) and wear map matching (WearMatch), or the look before
        Mounts.LookFix = a.Length < 2 || a[1] != "off";
        var body = Mounts.BodyOf(Mounts.Model);
        foreach (var m in Mounts.List.Where(m => m.Alive))
        {
          Mounts.LightLike(m.Renderer, body);
          Bake.Release(m);
        }
        return $"look fix {(Mounts.LookFix ? "on" : "off")}; " + Bake.All();
      }
      case "wearmaps":
        // wearmaps <folder>: the unit's part and wear maps and every piece's matched one, as PNG
        return WearMatch.SaveMaps(Mounts.FirstBaker?._modelData, a.Length > 1 ? a[1] : Dir);
      case "wearstats":
        return WearMatch.Stats(Mounts.TypeNames());
      case "weardetail":
        // weardetail [scratches streaks specks hidden]: how much each counts in the pieces' wear (WearDetail), then bakes again
        if (a.Length > 4)
        {
          (WearDetail.Scratches, WearDetail.Streaks, WearDetail.Specks, WearDetail.Hidden) = (F(a, 1), F(a, 2), F(a, 3), F(a, 4));
        }
        foreach (var m in Mounts.List.Where(m => m.Alive))
        {
          Bake.Release(m);
        }
        return $"scratches {WearDetail.Scratches}, streaks {WearDetail.Streaks}, specks {WearDetail.Specks}, hidden {WearDetail.Hidden}; {WearMatch.Times} matched in {WearMatch.Milliseconds} ms, {WearDetail.Count} details in {WearDetail.Milliseconds} ms of it; " + Bake.All();
      case "wearfrom":
        // wearfrom auto|armour|part [more]: whose wear a piece takes (put the piece on again)
        WearMatch.From = a.Length > 1 ? a[1] : "auto";
        if (a.Length > 2)
        {
          WearMatch.DirtMore = F(a, 2);
        }
        foreach (var m in Mounts.List.Where(m => m.Alive))
        {
          Bake.Release(m);
        }
        return $"wear from {WearMatch.From}, more than {WearMatch.DirtMore}\n" + Bake.All();
      case "wearmatch":
        // wearmatch on|off: the pieces' wear matched to the unit's, or their own as made; then bakes again
        WearMatch.On = a.Length < 2 || a[1] != "off";
        foreach (var m in Mounts.List.Where(m => m.Alive))
        {
          Bake.Release(m);
        }
        return $"wear match {WearMatch.On}; " + Bake.All();
      case "rprops":
        // rprops: the body's and the pieces' renderer settings and the body's property block (LookCheck)
        return LookCheck.Props();
      case "rcopy":
        // rcopy: test only, the pieces get the body's renderer settings and property block numbers
        return LookCheck.CopyTo();
      case "variants":
        // variants: the unit's variants (sergeants marked), the one on show, the bulk scope and what it reaches
        return $"on show '{Picks.Variant()}', scope {Picks.Reach} reaches {Picks.ReachedCount()}: "
          + string.Join(", ", Picks.Variants().Select(v => v + (Picks.IsSergeant(v) ? " (sgt)" : "")));
      case "armour":
        // armour: per painted metal the unit's parts with their base colour and the Basic colour they belong to
        return PartNumbers.ArmourBridge();
      case "layers":
        return Layers(a.Length > 2 ? new Vector2Int((int)F(a, 1), (int)F(a, 2)) : null);
      case "pickgrid":
        return PieceParts.Grid(F(a, 1, 6f));
      case "partat":
      {
        // partat x y: the piece part a Painter click there would select (PieceParts, the API designed for step 2)
        var at = Attach.FromDev(F(a, 1), F(a, 2));
        return PieceParts.TryPartAt(at.x, at.y, out var bp, out var mt, out var dist, out var name)
          ? FormattableString.Invariant($"{bp}/{mt} '{name}' at {dist:0.000} m; all piece parts [{string.Join(" ", PieceParts.Parts().Select(p => $"{p / 32}/{p % 32}"))}]")
          : "no piece in front there";
      }
      // Dec 23: slots, search, sub-groups, the bake mesh's space (gradients)
      case "slot":
        // slot <id> [mount]: the piece's slot rule (Slots) and what it would take off now
        return Slots.Describe(a[1], a.Length > 2 ? a[2] : Picks.FitMount(a[1]) ?? "");
      case "search":
        // search [text]: types it into the panel's search box ("search" alone clears it)
        return Panel.Search(string.Join(' ', a.Skip(1)));
      case "searchfocus":
        // searchfocus [on|off]: the search box takes or lets go of the keyboard (TypeGuard check)
        return Panel.SearchFocus(a.Length > 1 ? a[1] : "");
      case "bakespace":
        // bakespace [rest|model|off]: where piece bake meshes sit (gradients); with a mode, every piece baked again.
        // bakespace shift x y z: metres added to the pieces' bake positions, a test that the bake reads them (Dec 23).
        if (a.Length > 1 && a[1] is "rest" or "model" or "off")
        {
          BakeSpace.Mode = a[1];
          return Bake.All() + "\n" + BakeSpace.Describe();
        }
        if (a.Length > 4 && a[1] == "shift")
        {
          BakeSpace.Shift = new Vector3(F(a, 2), F(a, 3), F(a, 4));
          return Bake.All() + "\n" + BakeSpace.Describe();
        }
        return BakeSpace.Describe();
      case "posmap":
        // posmap [on|off]: each piece bake's own position map (gradients, decals; BakeSpace.PosMap); with a value, every
        // piece baked again
        if (a.Length > 1 && a[1] is "on" or "off")
        {
          BakeSpace.PosMap = a[1];
          return $"position map {BakeSpace.PosMap}\n" + Bake.All();
        }
        return $"position map {BakeSpace.PosMap}";
      case "mix":
        // mix [on|off|add <id>|show <id>|remove <id>|random <n> <id prefix>]: the squad's mixed helmets (Mix)
        switch (a.Length > 1 ? a[1] : "")
        {
          case "on":
            Picks.StartMix();
            break;
          case "off":
            Picks.EndMix();
            break;
          case "add":
            Picks.AddHelmet(a[2], Picks.MixCarrier() ?? throw new InvalidOperationException("no mix on show"));
            break;
          case "show":
            Picks.ShowHelmet(a[2]);
            break;
          case "remove":
            Picks.RemoveHelmet(a[2]);
            break;
          case "random":
            Picks.RandomMix(Picks.Available().Where(x => x.StartsWith(a[3], StringComparison.Ordinal)).ToArray(), (int)F(a, 2));
            break;
        }
        Panel.Refresh();
        return Mix.Describe();
      case "lists":
        // lists [save <name>|use <name>|all <name>|drop <name>]: the saved helmet lists (HelmetLists)
        if (a.Length > 2)
        {
          var called = string.Join(' ', a.Skip(2));
          if (a[1] == "save")
          {
            HelmetLists.Add(called, Picks.MixCarrier() ?? throw new InvalidOperationException("no mix on show"), Picks.Archetype());
          }
          else if (HelmetLists.All.FirstOrDefault(l => l.Name == called) is { } list)
          {
            switch (a[1])
            {
              case "use":
                Picks.UseList(list);
                break;
              case "all":
                Picks.UseListOnAll(list);
                break;
              case "drop":
                HelmetLists.Delete(list);
                break;
            }
          }
          Panel.Refresh();
        }
        return HelmetLists.Describe() + (Picks.LastSwap != "" ? "\n" + Picks.LastSwap : "") + "\nto show once: " + string.Join(", ", Picks.Unmeasured());
      case "battle":
        // battle [status|units|probe|recipes|kinds|hide|on|off|reset|perf|puton|takeoff]: battle pieces (BattleUnits)
        return BattleUnits.Bridge(a);
      case "posprobe":
        // posprobe: binds made, each piece's bake mesh and position map, what "_PositionTexture" holds (BakeSpace.Probe)
        return BakeSpace.Probe();
      case "spread":
        // spread [on|off]: zones of a piece that share a stand-in type (armies without misc) get free types of the unit
        // (Mounts.SpreadMode; put the piece on again); lists each piece's zone -> type
        if (a.Length > 1 && a[1] is "on" or "off")
        {
          Mounts.SpreadMode = a[1];
        }
        return $"spread {Mounts.SpreadMode}\n" + string.Join("\n", Mounts.List.Where(x => x.Alive).Select(x =>
          $"{x.Pack.Id}: " + string.Join(" ", x.Pack.Materials.Select(z => $"{z}->{(x.Remap != null && x.Remap.TryGetValue(z, out var t) ? t : z)}"))));
      case "fitturn":
        // fitturn x y z | off: degrees that replace every fit_on "turn" (heads on other armies); put the head on again
        if (a.Length > 3)
        {
          Picks.FitTurnOverride = new Vector3(F(a, 1), F(a, 2), F(a, 3));
        }
        else if (a.Length > 1 && a[1] == "off")
        {
          Picks.FitTurnOverride = null;
        }
        return $"fit turn override {(Picks.FitTurnOverride is { } ft ? FormattableString.Invariant($"({ft.x:0}, {ft.y:0}, {ft.z:0})") : "off")}";
      case "fitneck":
        // fitneck x y z | off: degrees that replace every fit_on "neck_turn" (droid neck rods); put the head on again
        if (a.Length > 3)
        {
          Picks.FitNeckOverride = new Vector3(F(a, 1), F(a, 2), F(a, 3));
        }
        else if (a.Length > 1 && a[1] == "off")
        {
          Picks.FitNeckOverride = null;
        }
        return $"fit neck override {(Picks.FitNeckOverride is { } fn ? FormattableString.Invariant($"({fn.x:0}, {fn.y:0}, {fn.z:0})") : "off")}";
      default:
        return "commands: panel, press <button>, packs, load <id>, mount <id> [mount], unmount, offset x y z, turn x y z, scale s, bodypart n, bake [a|b], plain, hide, info, regions; "
          + "placing [on|off], bones [on|off], hit x y, placeat x y, placebone <bone|mount> [dx dy], aim <bone|mount>, check, bonemap, view, pose; "
          + "pairs, selpart b m, selected, layers [b m], partat x y; parts, native, bodypart n, paintonly [id|off], watchsel on|off, tangents [auto|off]";
    }
  }

  /// <summary>The unit's (body part, material type) pairs over all its bakers: which body parts it uses, their names,
  /// and the pairs free for pieces.</summary>
  static string Pairs()
  {
    var scene = Mounts.Scene ?? throw new InvalidOperationException("no Painter scene");
    var names = Mounts.TypeNames();
    var used = new int[32];
    var bakers = scene._bakers;
    for (var i = 0; bakers != null && i < bakers.Count; i++)
    {
      var lk = bakers[i]?._modelData?._regionMaskLookup;
      for (var k = 0; lk != null && k < lk.Length && k < 32; k++)
      {
        used[k] |= lk[k];
      }
    }
    var bodies = scene._archetype?.BodyPartMapping;
    var any = 0;
    foreach (var u in used)
    {
      any |= u;
    }
    var o = new List<string>
    {
      $"{bakers?.Count ?? 0} bakers; body parts used: " + string.Join(" ", Enumerable.Range(0, 32).Where(b => (any & (1 << b)) != 0).Select(b => $"{b}={(bodies != null && b < bodies.Length ? bodies[b] : "?")}")),
      "body parts with no material on this unit: " + string.Join(" ", Enumerable.Range(0, 32).Where(b => (any & (1 << b)) == 0).Select(b => $"{b}={(bodies != null && b < bodies.Length ? bodies[b] : "?")}")),
      "pairs per material type (body parts that have it): " + string.Join("; ", Enumerable.Range(0, 32).Where(k => used[k] != 0).Select(k => $"{(k < names.Length ? names[k] : k.ToString())}: {Convert.ToString(used[k], 2).Count(c => c == '1')}")),
    };
    return string.Join("\n", o);
  }

  /// <summary>One pair selected as the Painter selects parts (the game's own calls, as DoW4 Painter's Parts.SelectNow).</summary>
  static string SelectPart(int body, int material)
  {
    var scene = Mounts.Scene ?? throw new InvalidOperationException("no Painter scene");
    var vm = PainterHooks.Painter ?? throw new InvalidOperationException("no Painter view model");
    var list = new Il2CppSystem.Collections.Generic.List<Vector2Int>();
    list.Add(new Vector2Int(body, material));
    scene.ClearHighlight();
    scene.ClearAllOutlines();
    scene._selectionModifiers?.Clear();
    scene.SetSelectedBodyParts(list);
    scene.HighlightBodyParts(list, Color.yellow, false);
    vm.AdvancedModule?.OnPartsSelected(new Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter.Messages.BodyPartsSelectedMessage(vm, list, false));
    scene.SetBakerDirty();
    vm.SetPreviewDirty();
    var now = scene.GetSelectedBodyParts();
    return $"selected {body}/{material}; the scene holds {now?.Count ?? 0}: " + string.Join(" ", Enumerable.Range(0, now?.Count ?? 0).Select(i => $"{now![i].x}/{now[i].y}"));
  }

  /// <summary>The scene's modifiers by type; brush layers with their masks and regions (and whether they reach a pair).</summary>
  static string Layers(Vector2Int? pair)
  {
    var scene = Mounts.Scene ?? throw new InvalidOperationException("no Painter scene");
    var mods = scene._modelTextureModifiers;
    var o = new List<string> { $"{mods?.Count ?? 0} modifiers, {scene._selectionModifiers?.Count ?? 0} selection modifiers" };
    for (var i = 0; mods != null && i < mods.Count; i++)
    {
      var mod = mods[i];
      var obj = mod?.Cast<Il2CppSystem.Object>();
      var type = obj?.GetIl2CppType().Name ?? "null";
      var layer = obj?.TryCast<KingArt.Dow.ArmyPainter.ArmyPainterBrushLayer>();
      if (layer == null)
      {
        o.Add($"[{i}] {type}");
        continue;
      }
      var regs = layer._regions;
      var reaches = "";
      if (pair is { } p)
      {
        var inRegions = false;
        for (var r = 0; regs != null && r < regs.Count; r++)
        {
          inRegions |= regs[r] == p;
        }
        var bm = (int)layer.bodyPartMask;
        var mm = (int)layer.materialTypeMask;
        reaches = $" reaches {p.x}/{p.y}: regions {inRegions}, masks {((bm & (1 << p.x)) != 0 && (mm & (1 << p.y)) != 0)}";
      }
      var s = layer.source;
      var fx = layer.effectMask;
      o.Add($"[{i}] {type} colour {layer.color} body {(int)layer.bodyPartMask:X8} material {(int)layer.materialTypeMask:X8} regions {regs?.Count ?? 0}{reaches}"
        + FormattableString.Invariant($"; submesh {layer.submesh}, ignore {layer.ignore}, pattern '{layer.pattern}', tint {layer.tint}, source op {s.opacity:0.##} hue {s.hue:0.##} sat {s.saturation:0.##} bri {s.brightness:0.##}, fx {fx.channels} {fx.threshold:0.##}/{fx.contrast:0.##}, gradient {(layer.gradient == null ? "-" : "yes")}"));
    }
    return string.Join("\n", o);
  }

  /// <summary>A click of the place mode at a point of the dev scripts' screen, on the picked piece.</summary>
  static string PlaceAt(float x, float y)
  {
    var m = Panel.Picked ?? throw new InvalidOperationException("no piece picked (press Piece <id>)");
    var t = System.Diagnostics.Stopwatch.StartNew();
    var r = Attach.PlaceAt(m, Attach.FromDev(x, y));
    Attach.Status = r;
    Panel.Refresh();
    var now = Panel.Picked;
    return FormattableString.Invariant($"{r} ({t.ElapsedMilliseconds} ms)")
      + (now != null ? $"; {now.Pack.Id} {now.MountName} on {now.Bone.name} at {V(now.At)} rot {V(now.Frame.eulerAngles)}, world {V(now.Go.transform.position)}" : "");
  }

  static string Info()
  {
    var o = new List<string>();
    var model = Mounts.Model;
    o.Add($"scene {(Mounts.Scene != null ? "yes" : "no")}, model {(model != null ? model.name + " at " + V(model.position) + " rot " + V(model.rotation.eulerAngles) + " scale " + V(model.lossyScale) : "none")}, baker {(Mounts.FirstBaker?._modelData?.name ?? "none")}");
    foreach (var m in Mounts.List)
    {
      var b = m.Renderer.bounds;
      o.Add($"{m.Pack.Id} on {m.Bone.name} ({m.MountName}): world {V(m.Go.transform.position)} rot {V(m.Go.transform.rotation.eulerAngles)} lossy scale {V(m.Go.transform.lossyScale)}; "
        + $"bounds centre {V(b.center)} size {V(b.size)}; layer {m.Go.layer}; visible {m.Renderer.isVisible}; surface {V(m.Surface)} offset {V(m.Offset)} turn {V(m.Turn)} scale {m.Scale}; "
        + $"material {m.Renderer.sharedMaterial?.name} shader {m.Renderer.sharedMaterial?.shader?.name}; baked {(m.Rt != null ? "yes" : "no")}, own part {m.N}, under it {m.Native}, parts {PartNumbers.Describe(m)}");
      var mat = m.Renderer.sharedMaterial;
      if (mat != null)
      {
        o.Add("  textures: " + string.Join(", ", mat.GetTexturePropertyNames().Select(n => n + "=" + (mat.GetTexture(n)?.name ?? "-"))));
        o.Add("  keywords: " + string.Join(" ", mat.shaderKeywords));
      }
    }
    return string.Join("\n", o);
  }

  /// <summary>The body's material and the game's and our render textures: which textures the bake writes and under
  /// which shader properties (ids matched to the body material's names).</summary>
  static string Dump()
  {
    var o = new List<string>();
    var model = Mounts.Model ?? throw new InvalidOperationException("no model");
    var body = Mounts.BodyOf(model);
    var names = new Dictionary<int, string>();
    if (body?.sharedMaterial is { } bm)
    {
      o.Add($"body {body.name}: material {bm.name} shader {bm.shader?.name} keywords {string.Join(" ", bm.shaderKeywords)}");
      foreach (var n in bm.GetTexturePropertyNames())
      {
        names[Shader.PropertyToID(n)] = n;
        var t = bm.GetTexture(n);
        o.Add($"  {n} = {(t == null ? "-" : $"{t.name} {t.width}x{t.height} {t.GetIl2CppType().Name}")}");
      }
      o.Add($"  materials on the body: {body.sharedMaterials.Length}");
    }
    void Rt(string what, KingArt.Rendering.DecalBaker.ModelRenderTexture? rt)
    {
      if (rt == null)
      {
        o.Add(what + ": none");
        return;
      }
      o.Add($"{what}: material {rt._material?.name} (same as body: {(body != null && rt._material != null && rt._material.Pointer == body.sharedMaterial?.Pointer)})");
      var tex = rt._textures;
      var props = rt._properties;
      for (var i = 0; tex != null && i < tex.Length; i++)
      {
        var t = tex[i];
        var id = props != null && i < props.Length ? props[i] : 0;
        o.Add($"  [{i}] {(t == null ? "-" : $"{t.name} {t.width}x{t.height} {t.GetIl2CppType().Name}")} property {id} {(names.TryGetValue(id, out var n) ? n : "?")}");
      }
      for (var i = props?.Length ?? 0; tex != null && i > tex.Length; i--)
      {
      }
      if (props != null && tex != null && props.Length != tex.Length)
      {
        o.Add($"  {props.Length} properties for {tex.Length} textures: " + string.Join(" ", props.Select(p => p + "=" + (names.TryGetValue(p, out var n) ? n : "?"))));
      }
    }
    Rt("game", Mounts.FirstBaker?.RenderTexture);
    Rt("ours", Mounts.List.LastOrDefault()?.Rt);
    return string.Join("\n", o);
  }

  /// <summary>The bake result as PNGs in BepInEx/config/DoW4.Armoury/ (each render texture blitted to 8 bits).</summary>
  static string Save(string which)
  {
    var rt = which == "game" ? Mounts.FirstBaker?.RenderTexture : Last.Rt;
    var tex = rt?._textures ?? throw new InvalidOperationException("no render texture");
    var o = new List<string>();
    for (var i = 0; i < tex.Length; i++)
    {
      var t = tex[i];
      if (t == null)
      {
        continue;
      }
      var w = Math.Min(t.width, 2048);
      var h = Math.Max(1, t.height * w / Math.Max(1, t.width));
      var tmp = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
      var prev = RenderTexture.active;
      Graphics.Blit(t, tmp);
      RenderTexture.active = tmp;
      var read = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
      read.ReadPixels(new Rect(0, 0, w, h), 0, 0);
      read.Apply();
      RenderTexture.active = prev;
      RenderTexture.ReleaseTemporary(tmp);
      var path = Path.Combine(Dir, $"{which}-{i}.png");
      File.WriteAllBytes(path, ImageConversion.EncodeToPNG(read));
      UnityEngine.Object.Destroy(read);
      o.Add($"{path} ({t.name} {t.width}x{t.height})");
    }
    return string.Join("\n", o);
  }

  /// <summary>The scene's modifier list and every baker's stack (count, and whether it is the scene's list itself).</summary>
  static string Stacks()
  {
    var scene = Mounts.Scene ?? throw new InvalidOperationException("no Painter scene");
    var mods = scene._modelTextureModifiers;
    var o = new List<string> { $"scene modifiers {mods?.Count.ToString() ?? "null"}" };
    var b = scene._bakers;
    for (var i = 0; b != null && i < b.Count; i++)
    {
      var s = b[i]?._stack;
      o.Add($"baker {i} {b[i]?._modelData?.name}: stack {s?.Count.ToString() ?? "null"}{(s != null && mods != null && s.Pointer == mods.Pointer ? " (the scene's list)" : "")}");
    }
    foreach (var m in Mounts.List)
    {
      var s = m.Baker?._stack;
      o.Add($"piece {m.Pack.Id}: stack {s?.Count.ToString() ?? "null"}{(s != null && mods != null && s.Pointer == mods.Pointer ? " (the scene's list)" : "")}");
    }
    return string.Join("\n", o);
  }

  /// <summary>A piece's renderer, material and textures as drawn now, its bake's objects and paint, and the camera's
  /// distance (Dec 16: pieces grey up close and in a blue-gold pattern far away).</summary>
  static string Look(Mounted m)
  {
    var r = m.Renderer;
    var mat = r.sharedMaterial;
    var o = new List<string>
    {
      $"{m.Pack.Id}: renderer {(r.enabled ? "on" : "off")}, visible {r.isVisible}, layer {m.Go.layer}, renderers under it {m.Go.GetComponentsInChildren(Il2CppType.Of<Renderer>(), true).Length}, "
        + $"LOD group {(m.Go.GetComponentInParent(Il2CppType.Of<LODGroup>()) != null ? "yes" : "no")}, camera {(Attach.Cam is { } cam ? (cam.transform.position - m.Go.transform.position).magnitude.ToString("0.00") + " m" : "none")}",
      $"material {mat?.name} ({(mat == null ? "none" : mat == m.Look ? "Look" : m.Rt?.Material == mat ? "the bake's own" : "other")}), shader {mat?.shader?.name}, queue {mat?.renderQueue}, keywords [{string.Join(" ", mat?.shaderKeywords ?? Array.Empty<string>())}]",
      $"bake: data {(m.Data == null ? "none" : m.Data.WasCollected ? "destroyed" : m.Data.name)}, baker {(m.Baker == null ? "none" : "yes")}, rt {(m.Rt == null ? "none" : "yes")}, own part {m.N}, under it {m.Native} ({m.NativeHow}), parts {PartNumbers.Describe(m)}",
    };
    if (mat != null)
    {
      foreach (var n in mat.GetTexturePropertyNames())
      {
        var t = mat.GetTexture(n);
        if (t != null)
        {
          o.Add($"  {n} = {(t.WasCollected ? "destroyed" : $"{t.name} {t.width}x{t.height} {t.GetIl2CppType().Name} mips {t.mipmapCount} {t.filterMode} {t.graphicsFormat}")}");
        }
      }
    }
    var lookup = Mounts.FirstBaker?._modelData?._regionMaskLookup;
    o.Add("scheme lookup for its types: " + string.Join(" ", m.TrianglesPerType.Select((c, k) => (c, k)).Where(x => x.c > 0)
      .Select(x => $"{m.TypeNames[x.k]}={(lookup != null && x.k < lookup.Length ? lookup[x.k] : -1)}")));
    return string.Join("\n", o);
  }

  static string Regions()
  {
    var b = Mounts.FirstBaker ?? throw new InvalidOperationException("no Painter baker");
    var d = b._modelData;
    var lookup = d._regionMaskLookup;
    var o = new List<string> { $"{d.name}: mesh {d._mesh?.name} ({d._mesh?.subMeshCount} submeshes), culling {d._culling}, mips {d._mipmaps}, compression {d._compression}, stack {b._stack?.Count}" };
    o.Add("lookup: " + string.Join(" ", Enumerable.Range(0, lookup?.Length ?? 0).Select(i => $"{i}:{Convert.ToString(lookup![i], 2)}")));
    o.Add("types: " + string.Join(" ", Mounts.TypeNames().Select((n, i) => $"{i}={n}")));
    return string.Join("\n", o);
  }
}

/// <summary>
/// Dec 24 (SW.RC, a Space Wolves player: SM2 helmets came out darker than the armour around them): dev bridge checks of
/// a piece's bake against the unit's own. "fxstats [part]": per (body part, material type) pair of the unit on show, its
/// texels, its wear map (APmaskA) channel means and its baked base colour. "colourcheck &lt;pack&gt;": per material of a
/// piece on show, its baked colour and wear map means beside those of the unit pair it takes its paint from.
/// "fxset &lt;pack&gt; &lt;material|all&gt; &lt;r&gt; &lt;g&gt; &lt;b&gt; &lt;a&gt;" (each 0-255 or -): test only, the piece's wear map with those
/// channels fixed on that material's texels, baked again.
/// </summary>
internal static class BakeCheck
{
  sealed class PairStat
  {
    public long N;
    public double R, G, B, A, Cr, Cg, Cb, Mr, Mg, Mb, Ma;
  }

  static readonly Dictionary<int, PairStat> Unit = new();
  static string _unitKey = "";

  static Color32[] Read(Texture tex, int w, int h, bool srgb) => WearMatch.Read(tex, w, h, srgb);

  static Texture? Baked(KingArt.Rendering.DecalBaker.ModelRenderTexture? rt, string name)
  {
    var mat = rt?.Material;
    return mat != null && !mat.WasCollected && mat.HasProperty(name) ? mat.GetTexture(name) : null;
  }

  /// <summary>Reads the unit's pairs again (every baker's part map, wear map and bake).</summary>
  static string ReadUnit()
  {
    Unit.Clear();
    var bakers = Mounts.Scene?._bakers ?? throw new InvalidOperationException("no Painter scene");
    var notes = new List<string>();
    for (var i = 0; i < bakers.Count; i++)
    {
      var b = bakers[i];
      var md = b?._modelData;
      if (md == null || md.WasCollected || md._regionMaskTexture == null)
      {
        continue;
      }
      var id = md._regionMaskTexture;
      int w = id.width, h = id.height;
      var ids = Read(id, w, h, false);
      var fx = md._effectMaskTexture != null ? Read(md._effectMaskTexture, w, h, false) : null;
      var col = Baked(b!.RenderTexture, "_BaseColorMap") is { } bt ? Read(bt, w, h, true) : null;
      var mask = Baked(b.RenderTexture, "_MaskMap") is { } mt ? Read(mt, w, h, false) : null;
      notes.Add($"{md.name} {w}x{h} fx {(fx != null ? "yes" : "no")} bake {(col != null ? "yes" : "no")}");
      for (var t = 0; t < ids.Length; t++)
      {
        var c = ids[t];
        if (c.a < 128)
        {
          continue;
        }
        var key = ((c.r * 31 + 127) / 255) * 32 + (c.g * 31 + 127) / 255;
        if (!Unit.TryGetValue(key, out var s))
        {
          Unit[key] = s = new PairStat();
        }
        s.N++;
        if (fx != null)
        {
          s.R += fx[t].r; s.G += fx[t].g; s.B += fx[t].b; s.A += fx[t].a;
        }
        if (col != null)
        {
          s.Cr += col[t].r; s.Cg += col[t].g; s.Cb += col[t].b;
        }
        if (mask != null)
        {
          s.Mr += mask[t].r; s.Mg += mask[t].g; s.Mb += mask[t].b; s.Ma += mask[t].a;
        }
      }
    }
    _unitKey = Picks.Key;
    return string.Join("; ", notes);
  }

  static string Fmt(PairStat s) => s.N == 0 ? "none" : FormattableString.Invariant(
    $"n {s.N}, fx {s.R / s.N:0} {s.G / s.N:0} {s.B / s.N:0} {s.A / s.N:0}, baked {s.Cr / s.N:0} {s.Cg / s.N:0} {s.Cb / s.N:0}, mask {s.Mr / s.N:0} {s.Mg / s.N:0} {s.Mb / s.N:0} {s.Ma / s.N:0}");

  internal static string FxStats(int part)
  {
    var note = ReadUnit();
    var names = Mounts.TypeNames();
    string Body(int p)
    {
      var map = Mounts.Scene?._archetype?.BodyPartMapping;
      return map != null && p < map.Length ? map[p] ?? "" : "";
    }
    return note + "\n" + string.Join("\n", Unit.Where(kv => (part < 0 || kv.Key / 32 == part) && kv.Value.N >= 500).OrderBy(kv => kv.Key)
      .Select(kv => $"{kv.Key / 32} {Body(kv.Key / 32)} / {kv.Key % 32} {(kv.Key % 32 < names.Length ? names[kv.Key % 32] : "?")}: {Fmt(kv.Value)}"));
  }

  internal static string Piece(string packId)
  {
    var m = Picks.Find(packId) ?? throw new InvalidOperationException("no piece " + packId + " on show");
    if (m.Rt == null)
    {
      return "not baked yet";
    }
    if (_unitKey != Picks.Key || Unit.Count == 0)
    {
      ReadUnit();
    }
    var p = m.Pack;
    var size = p.Size;
    var col = Baked(m.Rt, "_BaseColorMap") is { } bt ? Read(bt, size, size, true) : throw new InvalidOperationException("no baked colour");
    var mask = Baked(m.Rt, "_MaskMap") is { } mt ? Read(mt, size, size, false) : null;
    var fx = m.FxTex != null ? Read(m.FxTex, size, size, false) : null;
    var own = new Dictionary<int, PairStat>();
    for (var t = 0; t < p.Mat.Length; t++)
    {
      var j = p.Mat[t] - 1;
      if (j < 0)
      {
        continue;
      }
      if (!own.TryGetValue(j, out var s))
      {
        own[j] = s = new PairStat();
      }
      s.N++;
      s.Cr += col[t].r; s.Cg += col[t].g; s.Cb += col[t].b;
      if (fx != null)
      {
        s.R += fx[t].r; s.G += fx[t].g; s.B += fx[t].b; s.A += fx[t].a;
      }
      if (mask != null)
      {
        s.Mr += mask[t].r; s.Mg += mask[t].g; s.Mb += mask[t].b; s.Ma += mask[t].a;
      }
    }
    var o = new List<string> { $"{p.Id}: {PartNumbers.Describe(m)}" };
    foreach (var (j, s) in own.OrderBy(kv => kv.Key))
    {
      var name = p.Materials[j];
      var asName = m.Remap != null && m.Remap.TryGetValue(name, out var to) ? to : name;
      var k = Array.IndexOf(m.TypeNames, asName);
      var b = k >= 0 && k < m.BodyOf.Length ? m.BodyOf[k] : -1;
      var unit = b >= 0 && Unit.TryGetValue(b * 32 + k, out var u) ? Fmt(u) : "no unit texels";
      o.Add($"  {name}: piece {Fmt(s)}\n    unit {b}/{k}: {unit}");
    }
    return string.Join("\n", o);
  }

  internal static string FxSet(string[] a)
  {
    var m = Picks.Find(a[1]) ?? throw new InvalidOperationException("no piece " + a[1] + " on show");
    var p = m.Pack;
    var px = (byte[])p.FxBytes.Clone();
    var j = a[2] == "all" ? -2 : Array.IndexOf(p.Materials, a[2]);
    if (j == -1)
    {
      return "no material " + a[2];
    }
    var set = new int[4];
    for (var c = 0; c < 4; c++)
    {
      set[c] = a.Length > 3 + c && a[3 + c] != "-" ? int.Parse(a[3 + c]) : -1;
    }
    var n = 0;
    for (var t = 0; t < p.Mat.Length; t++)
    {
      if (p.Mat[t] == 0 || (j >= 0 && p.Mat[t] != j + 1))
      {
        continue;
      }
      n++;
      for (var c = 0; c < 4; c++)
      {
        if (set[c] >= 0)
        {
          px[t * 4 + c] = (byte)Math.Clamp(set[c], 0, 255);
        }
      }
    }
    var tex = new Texture2D(p.Size, p.Size, TextureFormat.RGBA32, false, true) { name = $"Armoury_{p.Id}_APmaskA_test", wrapMode = TextureWrapMode.Clamp };
    tex.LoadRawTextureData((Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>)px);
    tex.Apply(false, false);
    m.Owned.Add(tex);
    m.FxTex = tex;
    if (m.Data != null && !m.Data.WasCollected)
    {
      m.Data._effectMaskTexture = tex;
    }
    return $"{n} texels set; " + Bake.Run(m, "b");
  }
}

/// <summary>Dec 24 (SW.RC: SM2 helmets darker and flatter than the stock helmet on the same scheme, the DoW4 packs too):
/// dev bridge "rprops" lists the body's and the pieces' renderer settings and the body's property block; "rcopy" gives
/// the pieces the body's renderer settings and the block's numbers (not its textures) to compare in game.</summary>
internal static class LookCheck
{
  static string Describe(Renderer r)
  {
    var mat = r.sharedMaterial;
    var o = $"{r.gameObject.name}: layer {r.gameObject.layer}, rendering layers {r.renderingLayerMask}, light probes {r.lightProbeUsage}, reflection probes {r.reflectionProbeUsage}, "
      + $"anchor {(r.probeAnchor != null ? r.probeAnchor.name : "-")}, shadows {r.shadowCastingMode}/{r.receiveShadows}, motion {r.motionVectorGenerationMode}, "
      + $"shader {mat?.shader?.name ?? "-"} queue {mat?.renderQueue}, keywords [{(mat != null ? string.Join(" ", mat.shaderKeywords) : "")}], block {r.HasPropertyBlock()}";
    if (r.HasPropertyBlock() && mat != null)
    {
      var b = new MaterialPropertyBlock();
      r.GetPropertyBlock(b);
      var set = new List<string>();
      var sh = mat.shader;
      for (var i = 0; i < sh.GetPropertyCount(); i++)
      {
        var name = sh.GetPropertyName(i);
        if (!b.HasProperty(name))
        {
          continue;
        }
        var kind = sh.GetPropertyType(i);
        set.Add(kind switch
        {
          UnityEngine.Rendering.ShaderPropertyType.Texture => $"{name}=tex {(b.GetTexture(name) is { } t ? t.name : "-")}",
          UnityEngine.Rendering.ShaderPropertyType.Color or UnityEngine.Rendering.ShaderPropertyType.Vector => $"{name}={b.GetVector(name)}",
          _ => FormattableString.Invariant($"{name}={b.GetFloat(name):0.###}"),
        });
      }
      o += " {" + string.Join(", ", set) + "}";
    }
    return o;
  }

  static Renderer Body() => Mounts.BodyOf(Mounts.Model) ?? throw new InvalidOperationException("no Painter model on show");

  internal static string Props() =>
    "body " + Describe(Body()) + "\n" + string.Join("\n", Mounts.List.Where(m => m.Alive).Select(m => "piece " + Describe(m.Renderer)));

  internal static string CopyTo()
  {
    var body = Body();
    var mat = body.sharedMaterial;
    MaterialPropertyBlock? from = null;
    if (body.HasPropertyBlock())
    {
      from = new MaterialPropertyBlock();
      body.GetPropertyBlock(from);
    }
    var n = 0;
    foreach (var m in Mounts.List.Where(m => m.Alive))
    {
      var r = m.Renderer;
      r.renderingLayerMask = body.renderingLayerMask;
      r.lightProbeUsage = body.lightProbeUsage;
      r.reflectionProbeUsage = body.reflectionProbeUsage;
      r.probeAnchor = body.probeAnchor;
      r.receiveShadows = body.receiveShadows;
      if (from != null && mat != null)
      {
        var b = new MaterialPropertyBlock();
        var sh = mat.shader;
        for (var i = 0; i < sh.GetPropertyCount(); i++)
        {
          var name = sh.GetPropertyName(i);
          if (!from.HasProperty(name))
          {
            continue;
          }
          switch (sh.GetPropertyType(i))
          {
            case UnityEngine.Rendering.ShaderPropertyType.Texture:
              break;
            case UnityEngine.Rendering.ShaderPropertyType.Color:
            case UnityEngine.Rendering.ShaderPropertyType.Vector:
              b.SetVector(name, from.GetVector(name));
              break;
            default:
              b.SetFloat(name, from.GetFloat(name));
              break;
          }
        }
        r.SetPropertyBlock(b);
      }
      n++;
    }
    return $"{n} piece(s) given the body's renderer settings" + (from != null ? " and its property block numbers" : "");
  }
}
