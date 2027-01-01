using Assets.Code.ArmyPainter;
using HarmonyLib;
using Il2CppInterop.Runtime;
using KingArt.BattleLib.Config;
using KingArt.Dow.ArmyPainter;
using KingArt.Dow.Pool;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoW4.Armoury;

/// <summary>A battle unit the Armoury looks after: its model, its recipe, the pieces on it and what it hid.</summary>
internal sealed class BattleUnit
{
  public ModelInstance Inst = null!;
  public IntPtr Ptr;
  public int Entity;
  public string Sig = "";
  public Transform Model = null!;
  public ModelLODController? Ctrl;
  /// <summary>The controller's address (ByCtrl's key; the controller itself may be destroyed before we let go).</summary>
  public IntPtr CtrlPtr;
  public string Scheme = "", Archetype = "", Why = "";
  public Recipe? Recipe;
  public readonly List<BattlePiece> Pieces = new();
  public Dictionary<string, Transform>? Bones;
  public BattleHideSet? Set;
  /// <summary>Per entry of the LOD controller: the game mesh our copy stands in for (null: the game's own on show).</summary>
  public Mesh?[] Swapped = Array.Empty<Mesh?>();
  public readonly HashSet<int> Waiting = new();
  public Renderer? Body;
  public GameObject? BodyGo;
  public int BodyIndex = -1;
  /// <summary>Every skinned body of the unit with its entry: a Bladeguard has one per combat style ("main", "main_alt"),
  /// and only the one in use is active. Body is the one on show.</summary>
  public readonly List<(Renderer R, GameObject Go, int Index)> Bodies = new();
  /// <summary>The material the game draws the unit with instead of its own for now (Infiltrators' stealth), zero when none.</summary>
  public IntPtr Over;
  /// <summary>Its pieces carry values from its body's property block (Cloak).</summary>
  public bool Blocked;
  public bool Vis;
  public int Lod = -1;
  public readonly List<(Transform Bone, Vector3 Scale)> Shrunk = new();
  public readonly List<Renderer> Muted = new();
  public float NextCheck, NextLook;
  /// <summary>Its pieces' packs were still being read: set up again once they are.</summary>
  public bool Retry;
  /// <summary>Looks at a unit without a scheme yet, and looks while its packs were read.</summary>
  public int Tries, Waits;
  /// <summary>Over [Battle] MaxUnits: set up once there is room.</summary>
  public bool Capped;
  /// <summary>When the game's list stopped naming it while its model still stood (dying); 0: it is listed.</summary>
  public float Left;
  /// <summary>The scheme slot the unit was set up with ("index|archetype"); another one: set up again.</summary>
  public string SlotText = "";
  public float NextSlot, Found;
  /// <summary>Our hide copies are on and the pieces that need them show (Settle: both or neither).</summary>
  public bool On;
  public bool Dressed;
  public bool HasPieces => Pieces.Count > 0;
}

internal sealed class BattlePiece
{
  public BattleKind K = null!;
  public GameObject Go = null!;
  public Renderer R = null!;
  public MeshFilter? Mf;
  public SkinnedMeshRenderer? Smr;
  public Mesh? Mesh;
  public RecipePiece Part = null!;
  /// <summary>Painted and with a mesh.</summary>
  public bool Can;
  /// <summary>Its paint failed: the unit is drawn as if it weren't picked.</summary>
  public bool Out;
  /// <summary>Shown (while the unit is): it can be, and what it replaces is hidden.</summary>
  public bool Ready;
  /// <summary>The kind's materials it was last given (a kind baked again has new ones).</summary>
  public Material[]? Worn;
  public bool Hides => Part.Hide != null || Part.Shrink is { Length: > 0 };
  public bool Alive => Go != null && !Go.WasCollected;
}

/// <summary>
/// Battle support (Dec 23): in single-player battles (skirmish, campaign, Last Stand) every unit whose scheme has
/// Armoury picks on this PC wears its pieces as in the Painter: the recipe the Painter wrote down (BattleRecipes) puts
/// each piece on the same bones (rigid pieces under their bone, skinned ones on the unit's own bones), BattleHide hides
/// what they replace in every level of detail, BattleKinds paints them with the scheme's modifier list for the unit's
/// slot, from paint data it loads itself (BattleSource). A piece and the hiding of what it replaces go on together: until
/// the piece is painted and the hide copies are made, the unit stays stock (Dec 26, Settle). Units are found in the
/// game's model factory (entity id to model) four times a second and when one is taken out; a unit whose model goes back
/// to the pool (ModelInstance.Unbind) or is reused for another entity loses its pieces at once. Each frame the pieces show
/// only while the unit's own renderer does (fog of war, culling), and take the unit's level of detail (the pack's
/// LOD0-5). Multiplayer battles stay stock unless [Multiplayer] Armoury is on and the lobby was private (Plugin.BattleStock,
/// BattleLobby: then only this PC sees them, and a crash there keeps it off next session). Presentation only: the
/// simulation never sees any of it. Settings: [Battle] Pieces (off: stock battles), MaxUnits, MaxTextureMB,
/// PaintData.
/// </summary>
[HarmonyPatch]
internal static class BattleUnits
{
  static readonly Dictionary<IntPtr, BattleUnit> Units = new();
  static readonly Dictionary<IntPtr, BattleUnit> ByCtrl = new();
  static readonly Queue<(BattleUnit U, int Index)> Builds = new();
  static readonly Queue<(BattleUnit U, BattleKind K)> Paints = new();
  static readonly Dictionary<string, Dictionary<string, List<Pick>>> PicksCache = new();
  static readonly HashSet<string> Told = new();
  static IntPtr _battle;
  static bool _on;
  static string _why = "no battle yet";
  /// <summary>This battle is a multiplayer one (Decide).</summary>
  static bool _multi;
  static float _nextPoll, _nextClean, _nextBudget;
  /// <summary>Set when the battle pieces' textures would go past [Battle] MaxTextureMB (Overload): the next frame turns
  /// pieces off for the rest of the battle.</summary>
  static string _overload = "";
  static int _withPieces, _capped;
  static bool? _remForge;
  // Performance (dev bridge "battle perf"): our own time in Update and LateUpdate, frames and their time.
  static double _tickMs, _lateMs, _hookMs, _maxFrameMs;
  static int _frames;
  static float _frameTime;
  static int _hooks;
  static string _lastPoll = "";
  /// <summary>Frames in a row under 100 ms: the hide copies (their part mask read back from the graphics card) wait for
  /// 30 of them, so they don't wait on the battle's loading work (Dec 23: the first read during the load took 12 s).</summary>
  static int _smooth;
  /// <summary>The battle has run smoothly once (its load is over): from then on a few smooth frames are enough.</summary>
  static bool _settled;

  static Settings Cfg => Plugin.Cfg;

  /// <summary>Every frame (Driver.Update): the battle's start and end, new and gone units four times a second, each unit's
  /// upkeep and queued work in a time budget.</summary>
  internal static void Tick()
  {
    var clock = System.Diagnostics.Stopwatch.StartNew();
    try
    {
      BattleSource.Tick();
      Run();
#if DEVTOOLS
      BattlePuppet.Tick();
#endif
    }
    catch (Exception e)
    {
      Once("tick " + e.Message, "Armoury: battle: " + e);
    }
    var ms = clock.Elapsed.TotalMilliseconds;
    _smooth = Time.unscaledDeltaTime < 0.1f ? Math.Min(_smooth + 1, 1000) : 0;
    _tickMs += ms;
    _frames++;
    _frameTime += Time.unscaledDeltaTime;
    _maxFrameMs = Math.Max(_maxFrameMs, ms);
  }

  static void Run()
  {
    var battle = KingArt.BattleLib.Battle.Instance;
    if (battle == null || battle.WasCollected)
    {
      if (_battle != IntPtr.Zero)
      {
        End("battle over");
      }
      BattleLobby.Tick();
      return;
    }
    if (battle.Pointer != _battle)
    {
      if (_battle != IntPtr.Zero)
      {
        End("another battle");
      }
      _battle = battle.Pointer;
      _overload = "";
      _settled = false;
      _smooth = 0;
      _on = Decide(battle, out _why);
      Plugin.Logger.LogInfo("Armoury: battle " + (_on ? "pieces on: " : "stays stock: ") + _why);
      BattleBudget.Log("at the start");
      BattleRecipes.Reload();
      PicksCache.Clear();
    }
    // Switched off meanwhile; or single player at the start and a multiplayer game after all: stock models then.
    if (_on && (!Cfg.InBattle || (_multi ? !Cfg.Multiplayer.Value : Multiplayer())))
    {
      _on = false;
      _why = !Cfg.InBattle ? "[Battle] Pieces off" : _multi ? "[Multiplayer] Armoury off" : "a multiplayer game";
      Plugin.Logger.LogInfo("Armoury: battle pieces off: " + _why);
      Drop();
      BattleKinds.Clear();
      BattleHide.Clear();
      BattleSource.Clear();
      BattleKinds.Forget();
      BattleHide.ForgetMasks();
    }
    if (_on && _overload != "")
    {
      // over [Battle] MaxTextureMB: stock models for the rest of this battle, everything made for it let go of
      _on = false;
      _why = "over the texture budget: " + _overload;
      Plugin.Logger.LogWarning("Armoury: battle pieces off for this battle: " + _overload);
      Drop();
      BattleKinds.Clear();
      BattleHide.Clear();
      BattleSource.Clear();
      BattleBudget.Log("after turning pieces off");
    }
    if (!_on)
    {
      return;
    }
    var now = Time.unscaledTime;
    if (now >= _nextPoll)
    {
      _nextPoll = now + 0.25f;
      Poll(now);
    }
    if (now >= _nextClean)
    {
      _nextClean = now + 10f;
      BattleHide.Clean();
    }
    if (now >= _nextBudget)
    {
      _nextBudget = now + 2f;
      BattleKinds.HealCards();
      if (BattleBudget.Short())
      {
        BattleKinds.Shrink();
      }
      BattleKinds.FreeOld();
      if (BattleBudget.Check() is { Length: > 0 } over)
      {
        Overload(over);
      }
    }
    Upkeep(now);
    if (BattleKinds.Verify() is { } blank)
    {
      Soon(x => x.Pieces.Any(p => p.K == blank));
    }
    Work();
  }

  static bool Multiplayer()
  {
    try
    {
      return KingArt.BattleLib.Battle.IsMultiplayerGame;
    }
    catch (Exception)
    {
      return false;
    }
  }

  /// <summary>
  /// Every frame, at most 2 ms (one unit at least): units whose time has come. Each has its own clock (Look four times a
  /// second, Check and the scheme slot once), so 200 units don't all fall on one frame, nor does setting them up when their
  /// packs are read (bones brought out: 0.6 to 2 ms a unit).
  /// </summary>
  static void Upkeep(float now)
  {
    var clock = System.Diagnostics.Stopwatch.StartNew();
    foreach (var u in Units.Values)
    {
      var due = false;
      try
      {
        due = u.Left <= 0f && Keep(u, now);
      }
      catch (Exception e)
      {
        // (its clocks moved on before the work: the other units still get their turn)
        Once("keep " + e.Message, "Armoury: battle unit: " + e);
      }
      if (due && clock.Elapsed.TotalMilliseconds > 2.0)
      {
        return;
      }
    }
  }

  /// <summary>One unit's upkeep; false when nothing of it was due.</summary>
  static bool Keep(BattleUnit u, float now)
  {
    var due = false;
    if (u.Retry)
    {
      if (now >= u.NextCheck)
      {
        due = true;
        u.NextCheck = now + 0.5f;
        Again(u);
      }
    }
    else if (now >= u.NextSlot)
    {
      due = true;
      u.NextSlot = now + 1f;
      if (SlotOf(u.Inst) != u.SlotText)
      {
        // the game gave the unit another scheme since: its pieces go by that one
        Redo(u);
      }
    }
    if (!u.Retry && u.HasPieces)
    {
      if (now >= u.NextCheck)
      {
        due = true;
        u.NextCheck = now + 1f;
        Check(u);
      }
      if (now >= u.NextLook)
      {
        due = true;
        u.NextLook = now + 0.25f;
        Look(u);
      }
    }
    return due;
  }

  /// <summary>Pieces in this battle? Single player: yes. Multiplayer: only from a private lobby and with [Multiplayer]
  /// Armoury on (and not after a crash there); the dev "pretend" makes single player ask for the setting too. Neither
  /// (a replay): no.</summary>
  static bool Decide(KingArt.BattleLib.Battle battle, out string why)
  {
    _multi = false;
    if (!Cfg.InBattle)
    {
      why = "[Battle] Pieces off";
      return false;
    }
    ScenarioModes modes = 0;
    try
    {
      modes = battle.BattleSetup?.ScenarioModes ?? default;
    }
    catch (Exception)
    {
    }
    if (modes == 0 && DoW4.Shared.MultiplayerMenu.ScreenHook.Manager is { } lm && !lm.WasCollected && lm._currentBattleSetup is { } setup)
    {
      modes = setup.ScenarioModes;
    }
    var multiplayer = (modes & ScenarioModes.Multiplayer) != 0 || Multiplayer();
    _multi = multiplayer;
    var single = (modes & ScenarioModes.Singleplayer) != 0;
    if (!multiplayer && !single && !DoW4.Shared.MultiplayerMenu.Pretend)
    {
      why = $"neither single player nor multiplayer ({modes})";
      return false;
    }
    var lobby = "";
    if (multiplayer && Cfg.Multiplayer.Value && !BattleLobby.Private(out lobby))
    {
      why = $"multiplayer ({modes}): pieces are for private lobbies only ({lobby})";
      return false;
    }
    if (Plugin.BattleStock(multiplayer))
    {
      why = $"multiplayer ({modes}{(DoW4.Shared.MultiplayerMenu.Pretend ? ", pretend" : "")}): [Multiplayer] Armoury off"
        + (Cfg.Multiplayer.Value && Plugin.MpGuard.Safe ? " for this session (the last multiplayer game closed unexpectedly)" : "");
      return false;
    }
    why = multiplayer ? $"multiplayer with [Multiplayer] Armoury on, {lobby}, this PC only ({modes})" : $"single player ({modes})";
    return true;
  }

  /// <summary>The name of the model an entity shows; null without one.</summary>
  internal static string? NameOf(int entity)
  {
    var all = ModelInstance.ModelFactory?.Value?.TryCast<ModelFactory>()?._entityIdToModelInstance;
    return all != null && all.TryGetValue(entity, out var inst) && inst != null && !inst.WasCollected ? inst.Descriptor?.Identifier : null;
  }

  /// <summary>The model factory's units: new ones looked at, reused or gone ones let go of.</summary>
  static void Poll(float now)
  {
    var mf = ModelInstance.ModelFactory?.Value?.TryCast<ModelFactory>();
    var all = mf?._entityIdToModelInstance;
    if (all == null)
    {
      _lastPoll = "no model factory";
      return;
    }
    BattleMix.Remember();
    var seen = new HashSet<IntPtr>();
    var clock = System.Diagnostics.Stopwatch.StartNew();
    var added = 0;
    foreach (var kv in all)
    {
      var inst = kv.Value;
      if (inst == null || inst.WasCollected)
      {
        continue;
      }
      var ptr = inst.Pointer;
      seen.Add(ptr);
      var entity = kv.Key;
      if (Units.TryGetValue(ptr, out var u))
      {
        if (u.Entity == entity)
        {
          // (kept up to date in Upkeep)
          u.Left = 0f;
          continue;
        }
        // the pooled model now shows another entity
        Remove(u, "reused");
      }
      // A battle's first poll meets every unit: the rest wait for the next frames (2 ms a frame).
      if (clock.Elapsed.TotalMilliseconds > 2.0)
      {
        seen.Remove(ptr);
        _nextPoll = now;
        continue;
      }
      Add(inst, entity);
      added++;
    }
    foreach (var u in Units.Values.Where(x => !seen.Contains(x.Ptr)).ToList())
    {
      if (!Lingers(u, now))
      {
        Remove(u, "gone");
      }
    }
    _lastPoll = $"{all.Count} models, {Units.Count} looked at, {_withPieces} with pieces, {added} new";
  }

  /// <summary>A unit the game's list no longer names while its model still stands (dying): it keeps its pieces until the
  /// model goes back to the pool (Unbound) or is switched off, 20 seconds at most, so its own head doesn't pop up on the
  /// falling body.</summary>
  static bool Lingers(BattleUnit u, float now)
  {
    if (!u.HasPieces || u.Model == null || u.Model.WasCollected || !u.Model.gameObject.activeInHierarchy)
    {
      return false;
    }
    if (u.Left <= 0f)
    {
      u.Left = now;
      Once("lingers", $"Armoury: battle: {u.Archetype} left the game's list with its model still up: its pieces stay until the model goes");
    }
    return now - u.Left < 20f;
  }

  /// <summary>A unit whose packs were loading: set up once they are all read (after 15 seconds without the ones that still
  /// aren't). One over [Battle] MaxUnits: once there is room.</summary>
  static void Again(BattleUnit u)
  {
    if (u.Capped)
    {
      if (Cfg.MaxUnits.Value > 0 && _withPieces >= Cfg.MaxUnits.Value)
      {
        u.NextCheck = Time.unscaledTime + 2f;
        return;
      }
    }
    else if (u.Recipe != null && ++u.Waits < 30 && u.Recipe.Pieces.Any(p => !Ready(p.Pack)))
    {
      return;
    }
    Redo(u);
  }

  /// <summary>A unit set up from the start again.</summary>
  static void Redo(BattleUnit u)
  {
    u.Retry = false;
    u.Capped = false;
    try
    {
      Strip(u);
      Setup(u);
    }
    catch (Exception e)
    {
      u.Why = "error " + e.Message;
      Once("again " + e.Message, "Armoury: battle unit: " + e);
      Strip(u);
    }
  }

  /// <summary>Not ready yet (no model, no scheme): looked at again, more and more slowly, at most every 5 seconds.</summary>
  static void Later(BattleUnit u, string why)
  {
    u.Why = why;
    u.Retry = true;
    u.Tries++;
    u.NextCheck = Time.unscaledTime + Math.Min(5f, 0.25f * u.Tries);
  }

  static string SlotOf(ModelInstance inst)
  {
    var id = inst.SchemeID;
    return id == null ? "" : $"{id.FactionScheme._index}|{id.Archetype}";
  }

  /// <summary>Packs that can't come: their folder is gone, or a hero's pauldron never read (GameParts).</summary>
  static readonly Dictionary<string, bool> Absent = new();

  static bool IsAbsent(string id)
  {
    if (!Absent.TryGetValue(id, out var gone))
    {
      Absent[id] = gone = GameParts.Owns(id) ? !GameParts.Captured(id) : !PackFolders.Has(id);
    }
    return gone;
  }

  /// <summary>A pack ready to go on (read on a worker thread meanwhile); a pack that can't be read counts as ready (it is
  /// left out, and logged, when the unit is set up).</summary>
  static bool Ready(string id)
  {
    try
    {
      return IsAbsent(id) || Picks.Ready(id);
    }
    catch (Exception)
    {
      return true;
    }
  }

  static void Add(ModelInstance inst, int entity)
  {
    var now = Time.unscaledTime;
    // their quarter seconds spread over the frames
    var u = new BattleUnit { Inst = inst, Ptr = inst.Pointer, Entity = entity, Found = now, NextLook = now + (entity & 15) / 64f };
    Units[u.Ptr] = u;
    try
    {
      Setup(u);
    }
    catch (Exception e)
    {
      u.Why = "error " + e.Message;
      Once("add " + e.Message, "Armoury: battle unit: " + e);
      Strip(u);
    }
  }

  static void Setup(BattleUnit u)
  {
    var inst = u.Inst;
    u.Recipe = null;
    u.SlotText = SlotOf(inst);
    u.NextSlot = Time.unscaledTime + 1f + (u.Entity & 15) / 16f;
    var model = inst.transform;
    if (model == null)
    {
      Later(u, "no model");
      return;
    }
    u.Model = model;
    if (Others.InBattle(u.Entity))
    {
      u.Why = "another mod draws this army";
      return;
    }
    var schemeId = inst.SchemeID;
    var d = inst.Descriptor;
    u.Archetype = UnitTypes.Of(d?.ArchetypeIdentifier is { Length: > 0 } a ? a : schemeId?.Archetype ?? "", d?.Identifier, model.name);
    var svc = IArmyPainterSchemeService.Instance?.TryCast<ArmyPainterSchemeService>();
    if (svc == null || schemeId == null || !svc.TryGetScheme(schemeId, out var data) || data == null || string.IsNullOrEmpty(data.Identifier))
    {
      Later(u, "no scheme");
      return;
    }
    u.Scheme = data.Identifier;
    if (!Picks.Has(u.Scheme))
    {
      u.Why = "scheme without picks";
      return;
    }
    u.Ctrl = inst._modelLODController?._controller?.TryCast<ModelLODController>();
    if (u.Ctrl == null && inst.Instance is { } go && go != null)
    {
      u.Ctrl = go.GetComponentInChildren<ModelLODController>(true);
    }
    // A "csm_" body can also sit on a stock model (its mesh swapped in): its own unit type too.
    if (!UnitTypes.IsChaos(u.Archetype) && ChaosMesh(u) is { } chaos)
    {
      u.Archetype = UnitTypes.Of(u.Archetype, chaos);
    }
    var recipe = BattleRecipes.Find(u.Scheme, u.Archetype, d?.Identifier ?? "", d?.InstanceKey ?? "", d?.Reference?.AssetGUID ?? "", PicksOf,
      helmets => BattleMix.Choose(u.Entity, u.Scheme + "|" + u.Archetype, Picks.IsSergeant(d?.Identifier ?? ""), helmets), out var why);
    u.Why = why;
    if (recipe == null || recipe.Pieces.Count == 0)
    {
      if (recipe == null && !why.StartsWith("no pieces", StringComparison.Ordinal))
      {
        Once("recipe " + u.Scheme + u.Archetype, $"Armoury: battle: {u.Archetype} ({data.Title}) stays stock: {why}");
      }
      return;
    }
    if (why.Contains("older", StringComparison.Ordinal))
    {
      Once("stale " + recipe.Key, $"Armoury: battle: {why}");
    }
    if (u.Waits < 30 && recipe.Pieces.Any(p => !Ready(p.Pack)))
    {
      u.Recipe = recipe;
      u.Retry = true;
      u.NextCheck = Time.unscaledTime + 0.5f;
      u.Why += "; pieces loading";
      return;
    }
    if (Cfg.MaxUnits.Value > 0 && _withPieces >= Cfg.MaxUnits.Value)
    {
      _capped++;
      u.Capped = true;
      u.Retry = true;
      u.NextCheck = Time.unscaledTime + 2f;
      u.Why = $"over [Battle] MaxUnits ({Cfg.MaxUnits.Value})";
      Once("cap", $"Armoury: battle: more than {Cfg.MaxUnits.Value} units with pieces ([Battle] MaxUnits): the rest stay stock until there is room");
      return;
    }
    u.Recipe = recipe;
    var bones = BonesOf(model);
    // The game strips battle models' skeletons as it does the Painter's (Dec 23: an Infiltrator has only root_JNT,
    // spline03_JNT and a few more as objects). The Painter's one unit gets its whole skeleton back (Mounts.Skeleton);
    // here only the bones the pieces need are brought out, once a model, so the animator doesn't write a hundred
    // transforms a unit every frame.
    var missing = Needed(recipe).Where(n => !bones.ContainsKey(n)).ToList();
    if (missing.Count > 0 && Expose(u, missing))
    {
      bones = BonesOf(model);
    }
    u.Bones = bones;
    var slotText = $"{schemeId.FactionScheme._index}|{u.Archetype}";
    foreach (var r in recipe.Pieces)
    {
      if (Make(u, r, schemeId, slotText) is { } p)
      {
        u.Pieces.Add(p);
      }
    }
    if (u.Pieces.Count == 0)
    {
      u.Why += "; no piece could go on";
      return;
    }
    _withPieces++;
    Rules(u);
    if (u.Ctrl != null)
    {
      u.CtrlPtr = u.Ctrl.Pointer;
      ByCtrl[u.CtrlPtr] = u;
      var entries = u.Ctrl._entries;
      u.Swapped = new Mesh?[entries?.Length ?? 0];
      for (var i = 0; entries != null && i < entries.Length; i++)
      {
        var target = entries[i]?.Target;
        if (target != null && target.TryCast<SkinnedMeshRenderer>() != null)
        {
          u.Bodies.Add((target, target.gameObject, i));
          if (u.Body == null)
          {
            u.Body = target;
            u.BodyIndex = i;
          }
        }
      }
      if (u.Body == null && entries != null && entries.Length > 0)
      {
        u.Body = entries[0]?.Target;
        u.BodyIndex = 0;
      }
      u.BodyGo = u.Body != null ? u.Body.gameObject : null;
    }
    Check(u);
  }

  /// <summary>The name of a "csm_" mesh on the unit, null without one.</summary>
  static string? ChaosMesh(BattleUnit u)
  {
    var entries = u.Ctrl?._entries;
    for (var i = 0; entries != null && i < entries.Length; i++)
    {
      if (entries[i]?.Target is { } r && BattleHide.MeshOf(r) is { } mesh && UnitTypes.IsChaos(mesh.name))
      {
        return mesh.name;
      }
    }
    return null;
  }

  /// <summary>What the unit's pieces hide (their rules as one set) and which bones they shrink: only the pieces that are
  /// there and not Out.</summary>
  static void Rules(BattleUnit u)
  {
    u.Set = null;
    u.Shrunk.Clear();
    var there = u.Pieces.Where(p => !p.Out).Select(p => p.Part).ToList();
    var rules = there.Where(p => p.Hide != null).Select(p => p.Hide!).ToList();
    if (rules.Count > 0)
    {
      // by what is hidden, not by the pieces: the helmets of a mix (and of any two units) that hide the same share the copies
      u.Set = new BattleHideSet { Key = u.Archetype + "|" + BattleRecipes.Print(rules), Rules = rules, Mute = rules.Any(x => x.Mute) };
    }
    foreach (var name in there.SelectMany(p => p.Shrink ?? Array.Empty<string>()))
    {
      if (u.Bones!.TryGetValue(name, out var t) && u.Shrunk.All(x => x.Bone.Pointer != t.Pointer))
      {
        u.Shrunk.Add((t, t.localScale));
      }
    }
  }

  static Dictionary<string, Transform> BonesOf(Transform model)
  {
    var bones = new Dictionary<string, Transform>();
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<Transform>(), true))
    {
      var t = c.Cast<Transform>();
      bones.TryAdd(t.name, t);
    }
    return bones;
  }

  /// <summary>The bones a recipe's pieces go on (rigid: its bone; skinned: its joints and root bone) and hide.</summary>
  static HashSet<string> Needed(Recipe r)
  {
    var need = new HashSet<string>();
    foreach (var p in r.Pieces)
    {
      if (!p.Undrawn)
      {
        if (!p.Skin)
        {
          need.Add(p.Bone);
        }
        foreach (var b in p.Bones ?? Array.Empty<string>())
        {
          need.Add(b);
        }
        need.Add(p.Root);
      }
      if (p.Hide?.Head != null)
      {
        need.Add("head_JNT");
      }
      foreach (var b in p.Hide?.Bones ?? Array.Empty<string>())
      {
        need.Add(b);
      }
      foreach (var b in p.Shrink ?? Array.Empty<string>())
      {
        need.Add(b);
      }
    }
    need.Remove("");
    return need;
  }

  /// <summary>How missing bones are brought out (dev bridge "battle expose"): "expose" (default: the hierarchy made whole,
  /// then optimized again with the game's own exposed bones and ours, so the animator still drives the skin itself),
  /// "deopt" (left whole) or "off" (pieces on missing bones stay off).</summary>
  internal static string ExposeMode = "expose";
  static int _exposed;
  /// <summary>Bodies given their root bone back after their bones were brought out.</summary>
  static int _rooted;
  static double _exposeMs;
  static string _exposeNote = "";
  /// <summary>Bones a skeleton (avatar) turned out not to have: not looked for again.</summary>
  static readonly HashSet<(int Avatar, string Bone)> NotThere = new();

  /// <summary>Brings out a unit's missing bones as objects the animator moves (AnimatorUtility; Unity's own, no hook).
  /// The pooled model keeps them for its next unit. False when it couldn't.</summary>
  static bool Expose(BattleUnit u, List<string> missing)
  {
    if (ExposeMode == "off")
    {
      return false;
    }
    var anim = u.Model.gameObject.GetComponent<Animator>();
    if (anim == null || anim.avatar == null)
    {
      // on an object below the model (as Mounts.Skeleton allows for)
      anim = u.Model.GetComponentsInChildren<Animator>(true).FirstOrDefault(x => x != null && x.avatar != null);
    }
    if (anim == null)
    {
      Once("noanim " + u.Archetype, $"Armoury: battle: {u.Archetype}: no animator to bring out bones with ({string.Join(", ", missing.Take(4))})");
      return false;
    }
    // Whole already (the Painter had this model): what is missing isn't in its skeleton, and optimizing it now would only
    // take bones away. The same for bones this skeleton was found without.
    var avatar = anim.avatar.GetInstanceID();
    missing.RemoveAll(n => NotThere.Contains((avatar, n)));
    if (missing.Count == 0 || anim.hasTransformHierarchy)
    {
      return false;
    }
    var go = anim.gameObject;
    var top = go.transform;
    var before = new List<(Transform T, string Name)>();
    for (var i = 0; i < top.childCount; i++)
    {
      var t = top.GetChild(i);
      before.Add((t, t.name));
    }
    // Dec 28 (clone helmets hanging over headless Outriders): a body whose mesh the game is still loading loses its
    // root bone here, and the unit sank by that bone's place (0.7 m down, 0.5 m forward) under pieces that were right.
    var roots = top.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(r => r.rootBone != null).Select(r => (Skin: r, Bone: r.rootBone.name)).ToList();
    var clock = System.Diagnostics.Stopwatch.StartNew();
    // Dec 31: both calls empty the animator (AnimatorKeep).
    var held = AnimatorKeep.Of(anim);
    AnimatorUtility.DeoptimizeTransformHierarchy(go);
    var whole = BonesOf(top);
    foreach (var n in missing.Where(n => !whole.ContainsKey(n)))
    {
      NotThere.Add((avatar, n));
      Once("nobone " + u.Archetype + n, $"Armoury: battle: {u.Archetype}: its skeleton has no {n}");
    }
    if (ExposeMode == "expose")
    {
      var names = before.Select(x => x.Name).Concat(missing).Concat(roots.Select(x => x.Bone)).Distinct().ToArray();
      AnimatorUtility.OptimizeTransformHierarchy(go, names);
    }
    if (roots.Any(x => x.Skin.rootBone == null))
    {
      var now = BonesOf(top);
      foreach (var (skin, bone) in roots)
      {
        if (skin.rootBone == null && now.TryGetValue(bone, out var t))
        {
          skin.rootBone = t;
          _rooted++;
        }
      }
    }
    held?.Back(anim);
    var ms = clock.Elapsed.TotalMilliseconds;
    _exposed++;
    _exposeMs += ms;
    var kept = before.Count(x => x.T != null && !x.T.WasCollected);
    var under = before.Where(x => x.T != null && !x.T.WasCollected && x.T.parent != null && x.T.parent.Pointer != top.Pointer).Select(x => x.Name).ToList();
    _exposeNote = $"{u.Archetype}: {missing.Count} bone(s) {ExposeMode} in {ms:F1} ms; the model's {before.Count} objects kept {kept}, {held?.Values ?? 0} animator value(s) put back"
      + (under.Count > 0 ? $", moved under bones: {string.Join(", ", under.Take(6))}" : "");
    Once("expose " + u.Archetype + ExposeMode, "Armoury: battle: " + _exposeNote + $" ({string.Join(", ", missing.Take(8))})");
    return true;
  }

  static Dictionary<string, List<Pick>> PicksOf(string scheme)
  {
    if (!PicksCache.TryGetValue(scheme, out var units))
    {
      PicksCache[scheme] = units = Picks.Of(scheme);
    }
    return units;
  }

  /// <summary>One piece's object on the unit (drawn once its kind is painted).</summary>
  static BattlePiece? Make(BattleUnit u, RecipePiece r, KingArt.BattleLib.Factions.ModelSchemeID slot, string slotText)
  {
    if (IsAbsent(r.Pack))
    {
      // 0.4.5: an optional file's pack (SM2 Pauldrons) that is no longer installed; the unit's other pieces go on
      var what = GameParts.Owns(r.Pack) ? "is not read from its hero yet (show him in the Painter once)" : "is not installed";
      Once("missing " + r.Pack, $"Armoury: battle: {r.Pack} {what}; that piece stays off");
      u.Why += $"; {r.Pack} {what}";
      return null;
    }
    BattleKind? k;
    try
    {
      k = BattleKinds.Get(r, slot, slotText);
    }
    catch (Exception e)
    {
      Once("pack " + r.Pack, $"Armoury: battle: {r.Pack} not read: {e.Message}");
      return null;
    }
    if (k == null)
    {
      // its pack is being read: the unit is looked at again when it comes back from the pool or by "battle reset"
      Once("loading " + r.Pack, $"Armoury: battle: {r.Pack} still loading when a unit needed it");
      u.Why += $"; {r.Pack} loading";
      return null;
    }
    var bones = u.Bones!;
    var go = new GameObject("Armoury_" + r.Pack);
    var p = new BattlePiece { K = k, Go = go, Part = r };
    if (r.Undrawn)
    {
      // only its hiding counts: a renderer that stays off
      go.transform.SetParent(SkinRoot, false);
      p.R = go.AddComponent<MeshRenderer>();
    }
    else if (!r.Skin)
    {
      var bone = u.Model;
      if (r.Bone != "" && !bones.TryGetValue(r.Bone, out bone))
      {
        Object.Destroy(go);
        Once("bone " + u.Archetype + r.Bone, $"Armoury: battle: {u.Archetype} has no bone {r.Bone} for {r.Pack}");
        return null;
      }
      go.layer = bone.gameObject.layer;
      go.transform.SetParent(bone, false);
      if (r.Local.Length == 10)
      {
        go.transform.localPosition = new Vector3(r.Local[0], r.Local[1], r.Local[2]);
        go.transform.localRotation = new Quaternion(r.Local[3], r.Local[4], r.Local[5], r.Local[6]);
        go.transform.localScale = new Vector3(r.Local[7], r.Local[8], r.Local[9]);
      }
      p.Mf = go.AddComponent<MeshFilter>();
      p.R = go.AddComponent<MeshRenderer>();
    }
    else
    {
      var names = r.Bones ?? Array.Empty<string>();
      var list = new Transform[names.Length];
      for (var i = 0; i < names.Length; i++)
      {
        list[i] = names[i] != "" && bones.TryGetValue(names[i], out var t) ? t : u.Model;
      }
      // Outside the unit's hierarchy: its animator (optimized) binds the skins under it by bone name hashes our meshes
      // don't have; ours reads the bones it is given.
      go.layer = u.Model.gameObject.layer;
      go.transform.SetParent(SkinRoot, false);
      var smr = go.AddComponent<SkinnedMeshRenderer>();
      smr.bones = list;
      var root = r.Root != "" && bones.TryGetValue(r.Root, out var rt) ? rt : u.Model;
      smr.rootBone = root;
      // Our own bounds (round the root bone, 4 m a side): no per-frame bounds update.
      smr.updateWhenOffscreen = false;
      smr.localBounds = new Bounds(Vector3.zero, Vector3.one * 4f);
      p.Smr = smr;
      p.R = smr;
    }
    // (off until the unit is painted, hidden and on screen: Settle, Late)
    p.R.enabled = false;
    return p;
  }

  static GameObject? _skinRoot;

  /// <summary>Holds the skinned pieces (in the battle's scene; gone with it).</summary>
  static Transform SkinRoot
  {
    get
    {
      if (_skinRoot == null || _skinRoot.WasCollected)
      {
        _skinRoot = new GameObject("Armoury_battle_pieces");
      }
      return _skinRoot.transform;
    }
  }

  /// <summary>A unit's renderers and pieces brought up to date (once a second, and on each level of detail change):
  /// its level of detail, our copies on its renderers, its pieces' meshes and materials.</summary>
  static void Check(BattleUnit u)
  {
    var entries = u.Ctrl?._entries;
    if (entries == null)
    {
      return;
    }
    // The body's level (as Rebound takes it), else the finest of its parts.
    var lod = u.Body != null && !u.Body.WasCollected && BattleHide.MeshOf(u.Body) is { } worn ? LodOf((BattleHide.SourceOf(worn) ?? worn).name) : -1;
    for (var i = 0; lod < 0 && i < entries.Length; i++)
    {
      if (entries[i]?.Target is { } r && BattleHide.MeshOf(r) is { } mesh)
      {
        var l = LodOf((BattleHide.SourceOf(mesh) ?? mesh).name);
        if (l >= 0 && (lod < 0 || l < lod))
        {
          lod = l;
        }
      }
    }
    if (lod >= 0)
    {
      SetLod(u, lod);
    }
    Paint(u);
    Settle(u);
  }

  /// <summary>
  /// The unit as it should be drawn now, all of it or none (Dec 26): once every piece that hides something is painted and
  /// every mesh the unit shows has its hide copy (or needs none), the copies go on the renderers and those pieces show;
  /// before that, and when a copy can't be made, the unit's own parts stay and those pieces wait. A piece that hides
  /// nothing shows as soon as it is painted. A piece whose paint failed is left out, its rules with it.
  /// </summary>
  static void Settle(BattleUnit u)
  {
    var entries = u.Ctrl?._entries;
    if (entries == null)
    {
      return;
    }
    if (u.Swapped.Length != entries.Length)
    {
      u.Swapped = new Mesh?[entries.Length];
    }
    if (u.Pieces.Any(p => p.K.Failed && !p.Out && !p.Part.Undrawn))
    {
      Unhide(u);
      foreach (var p in u.Pieces.Where(p => p.K.Failed && !p.Out && !p.Part.Undrawn))
      {
        p.Out = true;
        u.Why += $"; {p.K.Pack.Id} left out ({p.K.Note})";
      }
      Rules(u);
    }
    var on = u.Pieces.All(p => p.Out || !p.Hides || p.Can || p.Part.Undrawn);
    var want = new Mesh?[entries.Length];
    for (var i = 0; i < entries.Length; i++)
    {
      if (entries[i]?.Target is not { } r || BattleHide.MeshOf(r) is not { } mesh)
      {
        continue;
      }
      var src = BattleHide.SourceOf(mesh) ?? mesh;
      if (u.Set == null)
      {
        continue;
      }
      var (known, copy, failed) = BattleHide.Lookup(src, u.Set);
      if (!known && u.Waiting.Add(i))
      {
        Builds.Enqueue((u, i));
      }
      on &= known && !failed;
      want[i] = copy;
    }
    for (var i = 0; i < entries.Length; i++)
    {
      if (entries[i]?.Target is not { } r || BattleHide.MeshOf(r) is not { } mesh)
      {
        continue;
      }
      var src = BattleHide.SourceOf(mesh) ?? mesh;
      var copy = on ? want[i] : null;
      var show = copy ?? src;
      if (show.Pointer != mesh.Pointer)
      {
        BattleHide.SetMesh(r, show);
      }
      u.Swapped[i] = copy != null ? src : null;
    }
    if (u.On && !on)
    {
      Unhide(u);
    }
    if (on && !u.On)
    {
      u.On = true;
      if (u.Set?.Mute == true)
      {
        Mute(u);
      }
    }
    foreach (var p in u.Pieces)
    {
      if (!p.Alive)
      {
        continue;
      }
      var ready = p.Can && !p.Out && (on || !p.Hides);
      if (ready && (!p.Ready || p.Worn != p.K.Mats))
      {
        Dress(u, p);
        Mirror(u, p);
      }
      p.Ready = ready;
      p.R.enabled = ready && u.Vis;
    }
    if (!u.Dressed && u.Pieces.Any(p => p.Ready || p.Part.Undrawn && on) && u.Pieces.All(p => p.Out || p.Ready || p.Part.Undrawn))
    {
      u.Dressed = true;
      Once("on " + u.Archetype + u.Recipe?.Key, $"Armoury: battle: first {u.Archetype} with its pieces: {string.Join(", ", u.Pieces.Where(p => p.Ready || p.Part.Undrawn).Select(p => p.K.Pack.Id))}, LOD {u.Lod}, {Time.unscaledTime - u.Found:F1} s after it was found");
    }
  }

  /// <summary>Shrunk bones and Rem-Forge's helmet back as they were (the unit's own parts show again).</summary>
  static void Unhide(BattleUnit u)
  {
    u.On = false;
    foreach (var (t, size) in u.Shrunk)
    {
      if (t != null && !t.WasCollected)
      {
        t.localScale = size;
      }
    }
    foreach (var r in u.Muted)
    {
      if (r != null && !r.WasCollected)
      {
        r.forceRenderingOff = false;
        r.enabled = true;
      }
    }
    u.Muted.Clear();
  }

  /// <summary>A piece lit and layered like the unit's body.</summary>
  static void Mirror(BattleUnit u, BattlePiece p)
  {
    if (u.Body == null || u.Body.WasCollected)
    {
      return;
    }
    Mounts.LightLike(p.R, u.Body);
    p.R.shadowCastingMode = u.Body.shadowCastingMode;
    if (u.BodyGo != null && p.Go.layer != u.BodyGo.layer)
    {
      p.Go.layer = u.BodyGo.layer;
    }
  }

  /// <summary>The level of detail of a game mesh by its name ("..._LOD3"), -1 when it has none.</summary>
  static int LodOf(string name)
  {
    var at = name.LastIndexOf("_LOD", StringComparison.Ordinal);
    return at >= 0 && at + 4 < name.Length && char.IsDigit(name[at + 4]) ? name[at + 4] - '0' : -1;
  }

  static void SetLod(BattleUnit u, int lod)
  {
    if (lod == u.Lod)
    {
      return;
    }
    u.Lod = lod;
    foreach (var p in u.Pieces)
    {
      p.Mesh = null;
    }
  }

  /// <summary>Each piece's mesh for the unit's level of detail, and its kind asked to be painted.</summary>
  static void Paint(BattleUnit u)
  {
    foreach (var p in u.Pieces)
    {
      if (!p.Alive || p.Part.Undrawn)
      {
        continue;
      }
      var k = p.K;
      if (k.Mats == null && !k.Failed)
      {
        // painted from Work, one kind a frame; looked at again soon
        if (!k.Queued && Time.unscaledTime >= k.NextTry)
        {
          k.Queued = true;
          Paints.Enqueue((u, k));
        }
        u.NextCheck = Math.Min(u.NextCheck, Time.unscaledTime + 0.25f);
      }
      var mesh = BattleKinds.MeshFor(k, u.Lod < 0 ? 3 : u.Lod);
      if (mesh != null && (p.Mesh == null || p.Mesh.Pointer != mesh.Pointer))
      {
        p.Mesh = mesh;
        if (p.Smr != null)
        {
          p.Smr.sharedMesh = mesh;
        }
        else if (p.Mf != null)
        {
          p.Mf.sharedMesh = mesh;
        }
        if (mesh.name.EndsWith("_LOD" + Math.Clamp(u.Lod < 0 ? 3 : u.Lod, 0, 5), StringComparison.Ordinal) == false)
        {
          // a finer level stands in while the right one is read: look again soon
          u.NextCheck = Math.Min(u.NextCheck, Time.unscaledTime + 0.3f);
        }
      }
      p.Can = k.Mats != null && p.Mesh != null;
    }
  }

  /// <summary>A piece's materials: its kind's, or the material the game draws the unit with for now (stealth) on every
  /// part of it.</summary>
  static void Dress(BattleUnit u, BattlePiece p)
  {
    if (p.K.Mats == null)
    {
      return;
    }
    p.Worn = p.K.Mats;
    if (u.Over != IntPtr.Zero && OverOf(u) is { } over)
    {
      var n = Math.Max(1, p.Mesh?.subMeshCount ?? p.K.Mats.Length);
      var arr = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material>(n);
      for (var i = 0; i < n; i++)
      {
        arr[i] = over;
      }
      p.R.sharedMaterials = arr;
      _block ??= new MaterialPropertyBlock();
      _block.Clear();
      OwnMaps(p, _block);
      p.R.SetPropertyBlock(_block);
      return;
    }
    p.R.sharedMaterials = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material>(p.K.Mats);
    p.R.SetPropertyBlock(null);
  }

  /// <summary>Dev bridge "battle cloak": what a cloaked unit's body and pieces are drawn with.</summary>
  static string Cloaked()
  {
    var o = new System.Text.StringBuilder();
    foreach (var u in Units.Values.Where(u => u.HasPieces && u.Over != IntPtr.Zero && u.Body != null).Take(2))
    {
      o.AppendLine($"{u.Entity} {u.Archetype} body {u.Body!.name} block {u.Body.HasPropertyBlock()} layer {u.BodyGo?.layer} mask {u.Body.renderingLayerMask} sort {u.Body.sortingOrder} prio {u.Body.rendererPriority}");
      void One(string who, Renderer r)
      {
        foreach (var x in r.sharedMaterials)
        {
          o.Append($"  {who}: {x?.name} {x?.shader?.name} q {x?.renderQueue} ");
          var b = new MaterialPropertyBlock();
          r.GetPropertyBlock(b);
          foreach (var id in MapIds)
          {
            var t = x != null && x.HasProperty(id) ? x.GetTexture(id) : null;
            var bt = b.GetTexture(id);
            o.Append($"| mat {t?.name} {Mean(t)} block {bt?.name} {Mean(bt)} ");
          }
          o.AppendLine();
        }
      }
      One("body", u.Body);
      foreach (var p in u.Pieces.Where(p => p.Alive))
      {
        o.AppendLine($"  piece {p.Go.name} layer {p.Go.layer} mask {p.R.renderingLayerMask} on {p.R.enabled} ready {p.Ready} mesh {p.Mesh?.name} colours {p.Mesh?.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Color)} uv1 {p.Mesh?.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord1)}");
        One("piece", p.R);
        o.AppendLine("  own: " + string.Join(", ", p.K.Mats?.Select(x => $"{x?.name} {x?.shader?.name} q {x?.renderQueue}") ?? Array.Empty<string>()));
      }
      var bm = (u.Body as SkinnedMeshRenderer ?? u.Body.TryCast<SkinnedMeshRenderer>())?.sharedMesh;
      o.AppendLine($"  body mesh {bm?.name} colours {bm?.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Color)}");
    }
    return o.Length == 0 ? "no cloaked unit with pieces" : o.ToString();
  }

  /// <summary>A texture's mean colour and alpha (drawn into 8 x 8), for the dev bridge.</summary>
  static string Mean(Texture? t)
  {
    if (t == null)
    {
      return "-";
    }
    var rt = RenderTexture.GetTemporary(8, 8, 0, RenderTextureFormat.ARGB32);
    var was = RenderTexture.active;
    Graphics.Blit(t, rt);
    RenderTexture.active = rt;
    var tex = new Texture2D(8, 8, TextureFormat.RGBA32, false);
    tex.ReadPixels(new Rect(0, 0, 8, 8), 0, 0);
    RenderTexture.active = was;
    RenderTexture.ReleaseTemporary(rt);
    var c = Color.clear;
    for (var i = 0; i < 64; i++)
    {
      c += tex.GetPixel(i % 8, i / 8);
    }
    UnityEngine.Object.Destroy(tex);
    return $"({c.r / 64f:0.00} {c.g / 64f:0.00} {c.b / 64f:0.00} a {c.a / 64f:0.00})";
  }

  static MaterialPropertyBlock? _block;
  static readonly int[] MapIds = { Shader.PropertyToID("_BaseColorMap"), Shader.PropertyToID("_NormalMap"), Shader.PropertyToID("_MaskMap") };

  /// <summary>A piece's own maps into a property block, so it keeps them under an effect's material: that one carries the
  /// body's maps, and the piece's UVs would read them anywhere (mostly where the body's sheet is transparent).</summary>
  static void OwnMaps(BattlePiece p, MaterialPropertyBlock block)
  {
    if (p.K.Mats is not { Length: > 0 } mats || mats[0] == null || mats[0].WasCollected)
    {
      return;
    }
    foreach (var id in MapIds)
    {
      if (mats[0].HasProperty(id) && mats[0].GetTexture(id) is { } t)
      {
        block.SetTexture(id, t);
      }
    }
  }

  /// <summary>A unit drawn with an effect's material: its values are in the material (stealth), which its pieces share, or
  /// in its body's property block, which they take each frame with their own maps in place of the body's.</summary>
  static void Cloak(BattleUnit u)
  {
    if (u.Body == null || u.Body.WasCollected)
    {
      return;
    }
    var has = u.Body.HasPropertyBlock();
    if (!has && !u.Blocked)
    {
      return;
    }
    u.Blocked = has;
    _block ??= new MaterialPropertyBlock();
    foreach (var p in u.Pieces)
    {
      if (!p.Alive || !p.Ready)
      {
        continue;
      }
      _block.Clear();
      if (has)
      {
        u.Body.GetPropertyBlock(_block);
      }
      OwnMaps(p, _block);
      p.R.SetPropertyBlock(_block);
    }
  }

  static bool Shown(Renderer? r, GameObject? go) =>
    r != null && !r.WasCollected && r.enabled && !r.forceRenderingOff && go != null && go.activeInHierarchy;

  static Material? OverOf(BattleUnit u)
  {
    var entries = u.Ctrl?._entries;
    var e = entries != null && u.BodyIndex >= 0 && u.BodyIndex < entries.Length ? entries[u.BodyIndex] : null;
    return e?._override ?? (u.Body != null && !u.Body.WasCollected ? u.Body.sharedMaterial : null);
  }

  /// <summary>Four times a second: the unit drawn with another material than its own (Infiltrators' stealth, effects)?
  /// Its pieces take that material too while it lasts. The body's light and shadow settings are taken over again too (the
  /// game changes them per level of detail).</summary>
  static void Look(BattleUnit u)
  {
    var entries = u.Ctrl?._entries;
    if (u.Body == null || u.Body.WasCollected || entries == null || u.BodyIndex < 0 || u.BodyIndex >= entries.Length)
    {
      return;
    }
    foreach (var p in u.Pieces)
    {
      if (p.Alive && p.Ready)
      {
        Mirror(u, p);
      }
    }
    // The entry's own override (MaterialOverrideController sets it), else the renderer's material against the entry's own.
    var e = entries[u.BodyIndex];
    var cur = e?._override;
    if (cur == null)
    {
      var shown = u.Body.sharedMaterial;
      var own = e?._material;
      cur = shown != null && (own != null ? shown.Pointer != own.Pointer : (shown.name ?? "").StartsWith("eff_", StringComparison.Ordinal)) ? shown : null;
    }
    var ptr = cur?.Pointer ?? IntPtr.Zero;
    if (ptr == u.Over)
    {
      return;
    }
    u.Over = ptr;
    foreach (var p in u.Pieces)
    {
      if (p.Alive && p.Ready)
      {
        Dress(u, p);
      }
    }
  }

  /// <summary>A kind painted with this unit's paint data: loaded for it (BattleSource), or (PaintData = Seen) kept from
  /// the unit's own battle bake; tried again later while there is none.</summary>
  static void BakeKind(BattleUnit u, BattleKind k)
  {
    var entries = u.Ctrl?._entries;
    k.UnitIds = entries == null ? Array.Empty<string>() : entries.Select(BattleSource.FirstId).Where(x => x != "").Distinct().ToArray();
    if (BattleSource.On)
    {
      var e = entries != null && u.BodyIndex >= 0 && u.BodyIndex < entries.Length ? entries[u.BodyIndex] : null;
      if (e?.Target is not { } body)
      {
        k.NextTry = Time.unscaledTime + 1f;
        k.Note = "waiting for the unit's renderer";
        return;
      }
      // The far levels' data: the same library and material types as LOD0's at a fraction of the size, and the one most
      // units on screen need for hiding.
      var (data, failed) = BattleSource.For(e, 3);
      if (data != null)
      {
        BattleKinds.Bake(k, body, e._material ?? body.sharedMaterial, data);
      }
      else if (failed)
      {
        k.Failed = true;
        k.Note = "its unit's paint data can't be loaded";
      }
      else
      {
        k.NextTry = Time.unscaledTime + 0.1f;
        k.Note = "waiting for the unit's paint data";
      }
      return;
    }
    for (var i = 0; entries != null && i < entries.Length; i++)
    {
      var e = entries[i];
      if (e?.Target is { } target && BattleKinds.DataFor(e, target, u.Archetype) is { } seen)
      {
        if (BattleKinds.Bake(k, target, e._material ?? target.sharedMaterial, seen))
        {
          return;
        }
      }
    }
    k.Tries++;
    k.NextTry = Time.unscaledTime + 1f;
    k.Note = $"waiting for the unit's own bake ({k.Tries} tries)";
    if (k.Tries == 20)
    {
      k.Failed = true;
      k.Note = "the unit's own bake wasn't seen";
    }
  }

  /// <summary>Asked-for paint (one kind a frame) and hide copies (within 4 ms a frame, at least one), once the battle's load
  /// is over and frames are smooth.</summary>
  static void Work()
  {
    if (Builds.Count == 0 && Paints.Count == 0 || _smooth < (_settled ? 3 : 30))
    {
      return;
    }
    _settled = true;
    if (Paints.Count > 0)
    {
      var (u, k) = Paints.Dequeue();
      k.Queued = false;
      if (Units.TryGetValue(u.Ptr, out var now) && now == u && k.Mats == null && !k.Failed)
      {
        BakeKind(u, k);
        if (k.Mats != null || k.Failed)
        {
          Once("painted " + k.Key, $"Armoury: battle: {k.Pack.Id} on {k.SlotText}: {(k.Failed ? "stays off, " : "")}{k.Note}");
          Soon(x => x.Pieces.Any(p => p.K == k));
          return;
        }
      }
    }
    var clock = System.Diagnostics.Stopwatch.StartNew();
    for (var left = Builds.Count; left > 0 && clock.Elapsed.TotalMilliseconds < 4.0; left--)
    {
      var (u, index) = Builds.Dequeue();
      u.Waiting.Remove(index);
      if (!Units.TryGetValue(u.Ptr, out var now) || now != u || u.Set == null || u.Ctrl == null || u.Ctrl.WasCollected)
      {
        continue;
      }
      var entries = u.Ctrl._entries;
      if (entries == null || index >= entries.Length || entries[index]?.Target is not { } r || BattleHide.MeshOf(r) is not { } mesh)
      {
        continue;
      }
      var src = BattleHide.SourceOf(mesh) ?? mesh;
      if (BattleHide.Lookup(src, u.Set).Known)
      {
        // another unit of its kind had it made meanwhile
        u.NextCheck = 0f;
        continue;
      }
      BakeInputs? data;
      if (BattleSource.On)
      {
        (data, var failed) = BattleSource.For(entries[index], Math.Max(0, LodOf(src.name)), maskOnly: true);
        if (failed)
        {
          // a part of the unit without paint data (a weapon, say) has no body parts to hide
          var none = index != u.BodyIndex && !BattleSource.Has(entries[index]);
          BattleHide.Without(src, u.Set, none ? "no paint data of its own, nothing to hide" : "no part mask for it", !none);
          Soon(x => x.Set?.Key == u.Set.Key);
          continue;
        }
        if (data == null)
        {
          u.NextCheck = Math.Min(u.NextCheck, Time.unscaledTime + 0.25f);
          continue;
        }
      }
      else
      {
        data = BattleKinds.DataFor(entries[index], r, u.Archetype);
      }
      if (mesh.Pointer != src.Pointer)
      {
        BattleHide.SetMesh(r, src);
      }
      if (!BattleHide.Build(r, src, u.Set, u.Model, u.Bones!, data, u.Archetype))
      {
        // its texture's bake not seen yet: in a second
        u.NextCheck = Time.unscaledTime + 1f;
        continue;
      }
      Settle(u);
      Soon(x => x.Set?.Key == u.Set?.Key);
    }
  }

  /// <summary>The units it holds for are looked at again at the next poll.</summary>
  static void Soon(Func<BattleUnit, bool> which)
  {
    foreach (var x in Units.Values)
    {
      if (x.HasPieces && which(x))
      {
        x.NextCheck = 0f;
      }
    }
  }

  /// <summary>Rem-Forge's helmet renderers on the unit off while a piece in the head's place is on (as in the Painter).
  /// Only when Rem-Forge is loaded.</summary>
  static void Mute(BattleUnit u)
  {
    _remForge ??= BepInEx.Unity.IL2CPP.IL2CPPChainloader.Instance.Plugins.Keys.Any(k => k.Contains("remforge", StringComparison.OrdinalIgnoreCase))
      || BepInEx.Unity.IL2CPP.IL2CPPChainloader.Instance.Plugins.Values.Any(p => (p.Metadata?.Name ?? "").Replace("-", "").Contains("remforge", StringComparison.OrdinalIgnoreCase));
    if (_remForge != true)
    {
      return;
    }
    foreach (var c in u.Model.GetComponentsInChildren(Il2CppType.Of<Renderer>(), false))
    {
      var r = c.Cast<Renderer>();
      if (r.enabled && !r.gameObject.name.StartsWith("Armoury_", StringComparison.Ordinal) && Hide.IsRemForge(r))
      {
        r.enabled = false;
        r.forceRenderingOff = true;
        u.Muted.Add(r);
      }
    }
  }

  /// <summary>Every frame after the animation (Driver.LateUpdate): pieces show while the unit's renderer does; shrunk
  /// bones stay shrunk.</summary>
  internal static void Late()
  {
    if (!_on || _withPieces == 0)
    {
      return;
    }
    var clock = System.Diagnostics.Stopwatch.StartNew();
    try
    {
      foreach (var u in Units.Values)
      {
        if (!u.HasPieces)
        {
          continue;
        }
        var vis = Shown(u.Body, u.BodyGo);
        if (!vis && u.Bodies.Count > 1)
        {
          foreach (var (r, go, index) in u.Bodies)
          {
            if (Shown(r, go))
            {
              (u.Body, u.BodyGo, u.BodyIndex, vis) = (r, go, index, true);
              break;
            }
          }
        }
        if (vis != u.Vis)
        {
          u.Vis = vis;
          foreach (var p in u.Pieces)
          {
            if (p.Alive)
            {
              p.R.enabled = vis && p.Ready;
            }
          }
        }
        if (vis && u.Over != IntPtr.Zero)
        {
          Cloak(u);
        }
        if (!u.On)
        {
          continue;
        }
        foreach (var (t, _) in u.Shrunk)
        {
          if (t != null && !t.WasCollected && t.localScale != Vector3.zero)
          {
            t.localScale = Vector3.zero;
          }
        }
      }
    }
    catch (Exception e)
    {
      Once("late " + e.Message, "Armoury: battle late: " + e);
    }
    _lateMs += clock.Elapsed.TotalMilliseconds;
  }

  /// <summary>The unit's own look back and our objects off it.</summary>
  static void Strip(BattleUnit u)
  {
    var entries = u.Ctrl != null && !u.Ctrl.WasCollected ? u.Ctrl._entries : null;
    for (var i = 0; entries != null && i < entries.Length; i++)
    {
      var r = entries[i]?.Target;
      if (r != null && !r.WasCollected && BattleHide.MeshOf(r) is { } mesh && BattleHide.SourceOf(mesh) is { } src)
      {
        BattleHide.SetMesh(r, src);
      }
    }
    if (u.CtrlPtr != IntPtr.Zero)
    {
      ByCtrl.Remove(u.CtrlPtr);
      u.CtrlPtr = IntPtr.Zero;
    }
    foreach (var p in u.Pieces)
    {
      if (p.Alive)
      {
        Object.Destroy(p.Go);
      }
    }
    if (u.HasPieces)
    {
      _withPieces = Math.Max(0, _withPieces - 1);
    }
    u.Pieces.Clear();
    if (u.On)
    {
      Unhide(u);
    }
    u.Shrunk.Clear();
    u.Set = null;
    u.Waiting.Clear();
    u.Body = null;
    u.BodyGo = null;
    u.BodyIndex = -1;
    u.Bodies.Clear();
    u.Over = IntPtr.Zero;
    u.Blocked = false;
    u.Vis = false;
    u.Lod = -1;
    u.Dressed = false;
  }

  static void Remove(BattleUnit u, string why)
  {
    Units.Remove(u.Ptr);
    Strip(u);
  }

  /// <summary>Every unit stock again (battle pieces off, or "battle reset").</summary>
  static void Drop()
  {
    foreach (var u in Units.Values.ToList())
    {
      try
      {
        Strip(u);
      }
      catch (Exception e)
      {
        Once("drop " + e.Message, "Armoury: battle: a unit not let go of cleanly: " + e.Message);
      }
    }
    Units.Clear();
    ByCtrl.Clear();
    Builds.Clear();
    foreach (var (_, k) in Paints)
    {
      k.Queued = false;
    }
    Paints.Clear();
    Absent.Clear();
    _withPieces = 0;
  }

  /// <summary>The battle pieces' textures are, or would go, over [Battle] MaxTextureMB: pieces go off at the next frame
  /// (not now: a bake loop may be running).</summary>
  internal static void Overload(string why)
  {
    if (_overload == "")
    {
      _overload = why;
    }
  }

  static void End(string why)
  {
    BattleBudget.Log($"at the end ({why})");
    Drop();
    BattleKinds.Clear();
    BattleHide.Clear();
    BattleSource.Clear();
    BattleLobby.Forget();
    BattleMix.Clear();
    PicksCache.Clear();
    _battle = IntPtr.Zero;
    _on = false;
    _why = why;
    _capped = 0;
    Plugin.Logger.LogInfo($"Armoury: battle pieces cleared ({why})");
    BattleBudget.Log("after the battle let go");
  }

  static void Once(string key, string text)
  {
    if (Told.Add(key))
    {
      Plugin.Logger.LogInfo(text);
    }
  }

  // --- Hooks: the game binding and releasing a unit's meshes (classes and ints only; RollCage in DoW4 Painter uses the
  // same ones). ---

  /// <summary>A unit got another level of detail's mesh: our copy on it (when made) and its pieces' level follow. Last, so
  /// other mods' meshes are on by then (Unbinding, first, takes ours off before they take theirs).</summary>
  [HarmonyPostfix, HarmonyPriority(Priority.Last), HarmonyPatch(typeof(ModelLODController), nameof(ModelLODController.Rebind))]
  static void Rebound(ModelLODController __instance, int index, Mesh mesh)
  {
    if (!_on || ByCtrl.Count == 0 || mesh == null)
    {
      return;
    }
    var clock = System.Diagnostics.Stopwatch.StartNew();
    try
    {
      if (!ByCtrl.TryGetValue(__instance.Pointer, out var u))
      {
        return;
      }
      _hooks++;
      var entries = __instance._entries;
      if (entries == null || index < 0 || index >= entries.Length || entries[index]?.Target is not { } r)
      {
        return;
      }
      if (!UnitTypes.IsChaos(u.Archetype) && BattleHide.MeshOf(r) is { } shown && UnitTypes.IsChaos(shown.name))
      {
        // another body on it: set up again as its own unit type at the next upkeep (not in the game's own call)
        u.Retry = true;
        u.Recipe = null;
        u.NextCheck = 0f;
        return;
      }
      var l = LodOf(mesh.name);
      if (l >= 0 && r.Pointer == (u.Body?.Pointer ?? IntPtr.Zero))
      {
        SetLod(u, l);
        Paint(u);
      }
      Settle(u);
    }
    catch (Exception e)
    {
      Once("rebind " + e.Message, "Armoury: battle rebind: " + e.Message);
    }
    _hookMs += clock.Elapsed.TotalMilliseconds;
  }

  /// <summary>The game's mesh back before the controller lets go of a level (the game knows its meshes, not our copies).
  /// First, so DoW4 Painter's roll cage swap sees its own copy.</summary>
  [HarmonyPrefix, HarmonyPriority(Priority.First), HarmonyPatch(typeof(ModelLODController), nameof(ModelLODController.Unbind))]
  static void Unbinding(ModelLODController __instance, int index)
  {
    if (ByCtrl.Count == 0)
    {
      return;
    }
    try
    {
      if (!ByCtrl.TryGetValue(__instance.Pointer, out var u))
      {
        return;
      }
      var entries = __instance._entries;
      if (entries != null && index >= 0 && index < entries.Length && entries[index]?.Target is { } r
        && BattleHide.MeshOf(r) is { } mesh && BattleHide.SourceOf(mesh) is { } src)
      {
        BattleHide.SetMesh(r, src);
      }
      if (index < u.Swapped.Length)
      {
        u.Swapped[index] = null;
      }
    }
    catch (Exception e)
    {
      Once("unbind " + e.Message, "Armoury: battle unbind: " + e.Message);
    }
  }

  /// <summary>A model taken out of the pool for a unit: the next poll comes soon (its scheme is set after this).</summary>
  [HarmonyPostfix, HarmonyPatch(typeof(ModelInstance), nameof(ModelInstance.OnRetrieveInstance))]
  static void Retrieved()
  {
    if (_on)
    {
      _nextPoll = Math.Min(_nextPoll, Time.unscaledTime + 0.05f);
    }
  }

  /// <summary>A unit's model going back to the pool: our objects off it now.</summary>
  [HarmonyPrefix, HarmonyPriority(Priority.First), HarmonyPatch(typeof(ModelInstance), nameof(ModelInstance.Unbind))]
  static void Unbound(ModelInstance __instance)
  {
    if (Units.Count == 0)
    {
      return;
    }
    try
    {
      if (Units.TryGetValue(__instance.Pointer, out var u))
      {
        Remove(u, "unbound");
      }
    }
    catch (Exception e)
    {
      Once("unitunbind " + e.Message, "Armoury: battle unit unbind: " + e.Message);
    }
  }

  /// <summary>Battle bakes seen (their model data and library by the texture they bake: a renderer's part mask and source
  /// material); our kinds' position maps bound when their bake draws (as BakeSpace does for the Painter's pieces).</summary>
  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterModelBaker), nameof(ArmyPainterModelBaker.RenderCallback))]
  static void BakeDrawing(ArmyPainterModelBaker __instance, UnityEngine.Rendering.CommandBuffer cmd)
  {
    if (!Cfg.InBattle)
    {
      return;
    }
    try
    {
      var md = __instance._modelData;
      if (md == null)
      {
        return;
      }
      if (BattleKinds.PosMaps.Count > 0 && BattleKinds.PosMaps.TryGetValue(md.Pointer, out var pos) && cmd != null && pos != null && !pos.WasCollected)
      {
        cmd.SetGlobalTexture(PositionId, pos);
        return;
      }
      // PaintData = Load: nothing is taken from the game's bakes (BattleSource loads its own)
      if (!BattleSource.On && __instance._library is { } lib)
      {
        BattleKinds.Saw(__instance, md, lib, cmd);
      }
    }
    catch (Exception e)
    {
      Once("bake " + e.Message, "Armoury: battle bake hook: " + e.Message);
    }
  }

  static readonly int PositionId = Shader.PropertyToID("_PositionTexture");

  // --- Dev bridge "battle ..." ---

  internal static string Bridge(string[] a)
  {
    var sub = a.Length > 1 ? a[1] : "status";
    switch (sub)
    {
      case "status":
        return Status();
      case "units":
      {
        var n = a.Length > 2 && int.TryParse(a[2], out var nn) ? nn : 30;
        return string.Join("\n", Units.Values.OrderByDescending(u => u.HasPieces).ThenBy(u => u.Archetype).Take(n).Select(u =>
          $"{u.Entity} {u.Archetype} scheme {u.Scheme} '{u.Inst.Descriptor?.Identifier}' key {u.Inst.Descriptor?.InstanceKey}: {(u.HasPieces ? $"{u.Pieces.Count} piece(s), LOD {u.Lod}, {(u.Vis ? "shown" : "hidden")}, ready {u.Pieces.Count(p => p.Ready)}, {(u.On ? "hiding" : "stock parts on")}{(u.Left > 0f ? ", left the list" : "")}, swapped {u.Swapped.Count(x => x != null)}/{u.Swapped.Length}" : "stock")}; {u.Why}"));
      }
      case "mix":
        return BattleMix.Describe();
      case "probe":
        return Probe(a.Length > 2 ? a[2] : "");
      case "cloak":
        return Cloaked();
#if DEVTOOLS
      case "puppet":
        // battle puppet [text] [n]: a unit's animation graph; battle puppet rebind|reset|reload [text]: tries on it
        return BattlePuppet.Command(a);
      case "keep":
        AnimatorKeep.On = a.Length < 3 || a[2] != "off";
        return $"animator values {(AnimatorKeep.On ? "put back" : "left emptied")}";
      case "anim":
        return BattlePuppet.Anim(a);
      case "film":
        return BattlePuppet.Film(a);
#endif
      case "recipes":
        return BattleRecipes.Describe();
      case "kinds":
        return BattleKinds.Describe();
      case "hide":
        return BattleHide.Describe();
      case "why":
        // battle why [text]: how the body and its pieces are lit and drawn, and every shader value that differs
        return Why(a.Length > 2 ? a[2] : "");
      case "try":
        return Try(a.Length > 2 ? a[2] : "");
      case "save":
        return BattleKinds.Save(Units.Values.Where(u => u.HasPieces && u.Body != null).GroupBy(u => u.Archetype + "-body" + u.Lod).Select(g => (g.Key, (Material?)g.First().Body!.sharedMaterial)));
      case "look":
        // battle look [text]: the pieces' maps level by level, and the bodies they sit on
        return BattleKinds.Look(Units.Values.Where(u => u.HasPieces && u.Body != null && u.Archetype.Contains(a.Length > 2 ? a[2] : "", StringComparison.Ordinal))
          .GroupBy(u => u.Archetype + " LOD " + u.Lod).Select(g => (g.Key + " body", g.First().Body!.sharedMaterial)));
      case "on":
      case "off":
        Cfg.BattlePieces.Value = sub == "on";
        if (sub == "on" && KingArt.BattleLib.Battle.Instance is { } b)
        {
          _battle = IntPtr.Zero;
        }
        return Status();
      case "reset":
        // every unit looked at again (kinds and copies kept)
        Drop();
        PicksCache.Clear();
        BattleRecipes.Reload();
        return "units let go of; they come back at the next poll";
      case "expose":
        // battle expose [expose|deopt|off]: how missing bones are brought out (units set up from now on)
        if (a.Length > 2 && a[2] is "expose" or "deopt" or "off")
        {
          ExposeMode = a[2];
        }
        return $"expose {ExposeMode}; {_exposed} model(s), {_exposeMs:F0} ms; {_exposeNote}";
      case "bones":
        // battle bones [text]: where each unit's piece bones are in its model's space, and its animator (a bone that
        // never moves, the same on every unit, is stuck in the resting pose)
        return string.Join("\n", Units.Values.Where(u => u.HasPieces && u.Bones != null && u.Archetype.Contains(a.Length > 2 ? a[2] : "", StringComparison.Ordinal)).Select(BonesNow));
      case "budget":
        return $"textures: {BattleBudget.Measure()}; cap {(Cfg.MaxTextureMB.Value > 0 ? Cfg.MaxTextureMB.Value + " MB" : "none")}; {BattleBudget.Process()}";
      case "perf":
        _tickMs = _lateMs = _hookMs = _maxFrameMs = 0;
        _frames = 0;
        _frameTime = 0f;
        _hooks = 0;
        return "perf counters reset";
      case "puton":
        // battle puton <id>: the piece onto the Painter's unit on show, as the panel's button does (saved in the picks)
        if (a.Length > 2)
        {
          Picks.PutOn(a[2]);
        }
        return $"picks on show: {string.Join(", ", Picks.OnShow.Keys)} {Picks.LastSwap}";
      case "takeoff":
        if (a.Length > 2)
        {
          Picks.TakeOff(a[2]);
        }
        return "picks on show: " + string.Join(", ", Picks.OnShow.Keys);
      default:
        return "battle [status|units [n]|probe [name]|recipes|kinds|hide|budget|on|off|reset|perf|expose [expose|deopt|off]|puton <id>|takeoff <id>]";
    }
  }

  static string Why(string filter)
  {
    var u = Units.Values.FirstOrDefault(x => x.HasPieces && x.Body != null && x.Archetype.Contains(filter, StringComparison.Ordinal));
    if (u == null)
    {
      return "no unit with pieces";
    }
    string R(string who, Renderer r, Mesh? m)
    {
      var smr = r.TryCast<SkinnedMeshRenderer>();
      return $"{who}: {r.name} layer {r.gameObject.layer} light layers {r.renderingLayerMask} probes {r.lightProbeUsage}/{r.reflectionProbeUsage} anchor {r.probeAnchor?.name} shadows {r.shadowCastingMode}/{r.receiveShadows} block {r.HasPropertyBlock()} static {r.staticShadowCaster} motion {r.motionVectorGenerationMode} "
        + $"root {smr?.rootBone?.name} quality {smr?.quality} bounds {r.bounds.center.ToString()} {r.bounds.size.ToString()} mesh {m?.name} attributes {(m == null ? "" : string.Join(" ", Enumerable.Range(0, 14).Where(i => m.HasVertexAttribute((UnityEngine.Rendering.VertexAttribute)i)).Select(i => ((UnityEngine.Rendering.VertexAttribute)i).ToString())))}";
    }
    var o = new List<string> { R("body", u.Body!, BattleHide.MeshOf(u.Body!)) };
    o.AddRange(u.Model.GetComponentsInChildren<Renderer>(true).Select(r => $"  on the model: {r.name} {r.GetIl2CppType().Name} on {r.enabled} active {r.gameObject.activeInHierarchy} off {r.forceRenderingOff} shadows {r.shadowCastingMode} mesh {BattleHide.MeshOf(r)?.name} {r.sharedMaterial?.name}"));
    var bm = u.Body!.sharedMaterial;
    var blk = new MaterialPropertyBlock();
    u.Body.GetPropertyBlock(blk);
    foreach (var p in u.Pieces.Where(p => p.Alive))
    {
      o.Add(R("piece", p.R, p.Mesh));
      var pm = p.R.sharedMaterial;
      var sh = pm.shader;
      for (var i = 0; i < sh.GetPropertyCount(); i++)
      {
        var id = sh.GetPropertyNameId(i);
        var n = sh.GetPropertyName(i);
        var kind = sh.GetPropertyType(i);
        string Of(Material x) => !x.HasProperty(id) ? "-" : kind == UnityEngine.Rendering.ShaderPropertyType.Texture ? x.GetTexture(id)?.name ?? "none"
          : kind is UnityEngine.Rendering.ShaderPropertyType.Color or UnityEngine.Rendering.ShaderPropertyType.Vector ? x.GetVector(id).ToString() : x.GetFloat(id).ToString("0.###");
        string a = Of(pm), b = Of(bm);
        if (a != b)
        {
          o.Add($"  {n}: piece {a}, body {b}");
        }
        if (kind is not UnityEngine.Rendering.ShaderPropertyType.Texture && blk.HasProperty(id))
        {
          o.Add($"  body's block sets {n}: {(kind is UnityEngine.Rendering.ShaderPropertyType.Color or UnityEngine.Rendering.ShaderPropertyType.Vector ? blk.GetVector(id).ToString() : blk.GetFloat(id).ToString("0.###"))}");
        }
      }
      o.Add($"  keywords piece [{string.Join(" ", pm.shaderKeywords)}] body [{string.Join(" ", bm.shaderKeywords)}] queue {pm.renderQueue}/{bm.renderQueue}");
    }
    return string.Join("\n", o);
  }

  static string Try(string what)
  {
    var n = 0;
    foreach (var u in Units.Values.Where(x => x.HasPieces && x.Body != null))
    {
      foreach (var p in u.Pieces.Where(p => p.Alive))
      {
        n++;
        switch (what)
        {
          case "body":
            var m = new Material(u.Body!.sharedMaterial);
            foreach (var id in MapIds)
            {
              m.SetTexture(id, p.K.Mats![0].GetTexture(id));
            }
            p.R.sharedMaterial = m;
            break;
          case "nonormal":
            p.R.sharedMaterial.SetTexture("_NormalMap", null);
            break;
          case "nomask":
            p.R.sharedMaterial.SetTexture("_MaskMap", null);
            break;
          case "normals":
            p.Mesh!.RecalculateNormals();
            break;
          case "tangents":
            p.Mesh!.RecalculateTangents();
            break;
          case "bodynocast":
            u.Body!.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            break;
          case "bodycast":
            u.Body!.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            break;
          case "bodyoff":
            u.Body!.forceRenderingOff = true;
            break;
          case "bodyon":
            u.Body!.forceRenderingOff = false;
            break;
          case "plainmask":
            var pt = new Texture2D(4, 4, TextureFormat.RGBA32, false, true);
            pt.SetPixels32((Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Color32>)Enumerable.Repeat(new Color32(0, 255, 0, 80), 16).ToArray());
            pt.Apply();
            p.R.sharedMaterial.SetTexture("_MaskMap", pt);
            break;
          case "bodymesh":
            // the piece drawn with the body's own mesh and material: is anything drawn by this renderer lit?
            break;
          case "flip":
            Vector3[] ns = p.Mesh!.normals;
            for (var i = 0; i < ns.Length; i++)
            {
              ns[i] = -ns[i];
            }
            p.Mesh.normals = ns;
            break;
          case "noshadow":
            p.R.receiveShadows = false;
            break;
          case "nocast":
            p.R.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            break;
          case "mirror":
            Mirror(u, p);
            break;
          case "block":
            var b = new MaterialPropertyBlock();
            u.Body!.GetPropertyBlock(b);
            OwnMaps(p, b);
            p.R.SetPropertyBlock(b);
            break;
        }
      }
    }
    return $"{what} on {n} piece(s)";
  }

  static string BonesNow(BattleUnit u)
  {
    var anim = u.Model.GetComponentsInChildren<Animator>(true).FirstOrDefault(x => x != null && x.avatar != null);
    var at = u.Recipe == null ? Array.Empty<string>() : Needed(u.Recipe).Select(n => !u.Bones!.TryGetValue(n, out var t) || t == null || t.WasCollected ? n + " -"
      : n + " " + V(u.Model.InverseTransformPoint(t.position)) + " under " + (t.parent != null ? t.parent.name : "-")).ToArray();
    return $"{u.Entity} {u.Inst.Descriptor?.Identifier}: {string.Join("; ", at)}; animator {(anim == null ? "none" : $"{anim.gameObject.name} on {anim.enabled} {anim.cullingMode} whole {anim.hasTransformHierarchy} ready {anim.isInitialized} bound {anim.hasBoundPlayables} speed {anim.speed:0.##}")}, LOD {u.Lod}, {(u.Vis ? "shown" : "hidden")}";
  }

  static string V(Vector3 v) => FormattableString.Invariant($"({v.x:0.000}, {v.y:0.000}, {v.z:0.000})");

  static string Status()
  {
    var frames = Math.Max(1, _frames);
    return $"battle {(_battle != IntPtr.Zero ? "on" : "none")}, pieces {(_on ? "on" : "off")} ({_why}); [Battle] Pieces {Cfg.BattlePieces.Value}, MaxUnits {Cfg.MaxUnits.Value}; "
      + $"poll: {_lastPoll}; capped {_capped}; queued copies {Builds.Count}, paints {Paints.Count}\n"
      + $"perf over {_frames} frames ({_frameTime:F1} s, {1000f * _frameTime / frames:F2} ms a frame, {frames / Math.Max(0.001f, _frameTime):F1} fps): "
      + $"ours {(_tickMs + _lateMs + _hookMs) / frames:F3} ms a frame (update {_tickMs / frames:F3}, late {_lateMs / frames:F3}, hooks {_hookMs / frames:F3} over {_hooks} calls), worst update {_maxFrameMs:F2} ms\n"
      + $"pieces drawn: {Units.Values.Sum(u => u.Pieces.Count(p => p.Alive && p.R.enabled))} of {Units.Values.Sum(u => u.Pieces.Count)} on {_withPieces} unit(s); "
      + $"bones brought out on {_exposed} model(s) ({ExposeMode}, {_exposeMs:F0} ms), {_rooted} root bone(s) put back: {_exposeNote}\n"
      + $"textures: {BattleBudget.Measure()} (cap {(Cfg.MaxTextureMB.Value > 0 ? Cfg.MaxTextureMB.Value + " MB" : "none")})\n"
      + BattleSource.Describe() + "\n" + BattleKinds.Describe() + "\n" + BattleHide.Describe() + "\nbakes seen: " + BattleKinds.DescribeSeen();
  }

  /// <summary>Dev: the model factory's units (name filter): descriptor, scheme, controller entries (renderer, mesh, texture
  /// seen), bone count.</summary>
  static string Probe(string filter)
  {
    var mf = ModelInstance.ModelFactory?.Value?.TryCast<ModelFactory>();
    var all = mf?._entityIdToModelInstance;
    if (all == null)
    {
      return "no model factory";
    }
    var o = new List<string> { $"{all.Count} models; LOD0 cap {mf!.LodZeroCapEnabled} ({mf.LodZeroUnitCount}), quality {mf._lodQualitySetting}" };
    var svc = IArmyPainterSchemeService.Instance?.TryCast<ArmyPainterSchemeService>();
    foreach (var kv in all)
    {
      var inst = kv.Value;
      var t = inst?.transform;
      if (inst == null || t == null || filter != "" && !t.name.Contains(filter, StringComparison.OrdinalIgnoreCase) && !(inst.Descriptor?.ArchetypeIdentifier ?? "").Contains(filter, StringComparison.OrdinalIgnoreCase))
      {
        continue;
      }
      var d = inst.Descriptor;
      var sid = inst.SchemeID;
      var scheme = svc != null && sid != null && svc.TryGetScheme(sid, out var data) && data != null ? $"{data.Identifier} '{data.Title}'" : "?";
      var ctrl = inst._modelLODController;
      var lc = ctrl?._controller?.TryCast<ModelLODController>();
      o.Add($"{kv.Key} {t.name} ({t.childCount} children, {(t.Find("head_JNT") != null || t.GetComponentsInChildren<Transform>(true).Length > 40 ? "whole" : "optimized")}): id '{d?.Identifier}' archetype '{d?.ArchetypeIdentifier}' key '{d?.InstanceKey}' prefab {d?.Reference?.AssetGUID}; slot {sid?.FactionScheme._index} {sid?.Archetype}; scheme {scheme}; LOD {ctrl?._currLOD} cap {ctrl?._maxLOD}");
      var entries = lc?._entries;
      for (var i = 0; entries != null && i < entries.Length; i++)
      {
        var e = entries[i];
        var r = e?.Target;
        var mesh = r != null ? BattleHide.MeshOf(r) : null;
        var seen = e != null && r != null && BattleKinds.DataFor(e, r, d?.ArchetypeIdentifier ?? "") is { } s ? $"{s.Name} (data {(s.Data != null && !s.Data.WasCollected ? "alive" : "gone")}, mask copy {s.MaskCopy != null})" : "not seen";
        seen += $"; own mat {e?._material?.name}, override {e?._override?.name}";
        o.Add($"  entry {i}: {r?.GetIl2CppType().Name} {r?.name} on {r?.enabled} mesh {mesh?.name} ({mesh?.vertexCount}) mat {r?.sharedMaterial?.name} texture {seen}");
      }
      if (o.Count > 60)
      {
        break;
      }
    }
    return string.Join("\n", o);
  }
}
