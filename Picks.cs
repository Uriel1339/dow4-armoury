using System.Text.Json;
using System.Text.Json.Serialization;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels.ArmyPainter;
using HarmonyLib;
using UnityEngine;

namespace DoW4.Armoury;

/// <summary>A piece the player put on a unit: where, moved, turned, sized, and how its unpainted materials are coloured.</summary>
internal sealed class Pick
{
  public string Pack { get; set; } = "";
  public string Mount { get; set; } = "";
  public float[] Offset { get; set; } = { 0, 0, 0 };
  public float[] Turn { get; set; } = { 0, 0, 0 };
  public float Scale { get; set; } = 1f;
  public string PaintAs { get; set; } = "";
  /// <summary>A clicked spot (Mount "custom", 0.4.0): the bone it rides...</summary>
  public string? Bone { get; set; }
  /// <summary>...where on the bone (metres in the bone's axes)...</summary>
  public float[]? At { get; set; }
  /// <summary>...and the surface's turn there (Euler degrees in the bone's axes; +Z out of the surface). Offset and
  /// Turn move the piece from there in the surface's axes.</summary>
  public float[]? Rot { get; set; }
  /// <summary>The piece's own body part number on this unit type (step 2, PartNumbers): styles put on the piece target
  /// (N, material type), so they stay on it after a reload and with scheme codes. Null until it got one.</summary>
  public int? N { get; set; }
  /// <summary>Mirrored left to right (Dec 19); null when not.</summary>
  public bool? Mirror { get; set; }
  /// <summary>Dec 23: a head the Armoury put under this open helmet (its part.json "needs_head"); it comes off with the
  /// helmet. Null for a piece the player picked (scheme codes carry a head as the player's own).</summary>
  public string? Under { get; set; }

  /// <summary>A shoulder pad's Offset and Turn count from the unit's rest pose (Mounted.Rest, Dec 30). Null on a pad moved
  /// before that: it stays where the player put it.</summary>
  [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] // BattleRecipes.Sig: stored battle copies keep their signature
  public bool? Rest { get; set; }

  /// <summary>Mixed helmets (Dec 30): every helmet of the squad's mix, this one included; null on any other pick (Mix).</summary>
  [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
  public List<Pick>? Mix { get; set; }

  internal bool Custom => Mount == Mounts.Custom && !string.IsNullOrEmpty(Bone);

  /// <summary>A copy of its own (arrays and mix too), for another variant's list (Picks.Spread).</summary>
  internal Pick Copy()
  {
    var c = Plain();
    c.Mix = Mix?.Select(p => p.Plain()).ToList();
    return c;
  }

  /// <summary>A copy without the mix: this one helmet.</summary>
  internal Pick Plain() => new()
  {
    Pack = Pack, Mount = Mount, Offset = (float[])Offset.Clone(), Turn = (float[])Turn.Clone(), Scale = Scale, PaintAs = PaintAs,
    Bone = Bone, At = (float[]?)At?.Clone(), Rot = (float[]?)Rot?.Clone(), N = N, Mirror = Mirror, Under = Under, Rest = Rest,
  };
}

/// <summary>
/// The pieces per scheme and unit type ("&lt;scheme id&gt;|&lt;archetype&gt;"), kept in
/// BepInEx/config/DoW4.Armoury/picks.json. When the Painter shows another unit or scheme, the pieces on show are
/// taken off and that pair's picks are put on.
/// Dec 19 (Andreas: a helmet set on the Intercessor showed on 1/6 and 4/6 only; "the expected behavior is that you can
/// set it for each variant manually"): each variant of a unit keeps its own pieces under
/// "&lt;scheme id&gt;|&lt;archetype&gt;|&lt;variant&gt;". A variant without its own uses the unit type's (picks saved before).
/// </summary>
internal static partial class Picks
{
  static string FilePath => Path.Combine(BepInEx.Paths.ConfigPath, "DoW4.Armoury", "picks.json");
  static Dictionary<string, List<Pick>>? _all;
  internal static readonly Dictionary<string, Pack> Packs = new();

  /// <summary>The pair on show and its model (the pieces are put on again when either changes).</summary>
  internal static string Key = "";
  static IntPtr _model;
  /// <summary>The pick of each piece on show, by pack id.</summary>
  internal static readonly Dictionary<string, Pick> OnShow = new();
  /// <summary>Picks that couldn't go on yet (Dec 14: the Intercessor's leg bones showed up 15-30 s after the Painter
  /// opened), tried again each half second while the unit is on show (a bone lookup: cheap); saved with the others.</summary>
  static readonly List<Pick> Pending = new();
  /// <summary>0.4.3: picks of hidden packs (Panel.Hidden) on the unit on show: not put on, saved with the others.</summary>
  static readonly List<Pick> Kept = new();
  static readonly HashSet<string> Told = new();

  static Dictionary<string, List<Pick>> All
  {
    get
    {
      if (_all != null)
      {
        return _all;
      }
      try
      {
        _all = File.Exists(FilePath) ? JsonSerializer.Deserialize<Dictionary<string, List<Pick>>>(File.ReadAllText(FilePath)) : null;
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Armoury: picks.json unreadable, starting empty: " + e.Message);
      }
      _all ??= new Dictionary<string, List<Pick>>();
      Renamed(_all);
      Refit(_all);
      Prune(_all);
      return _all;
    }
  }

  /// <summary>Pack ids that became built-in pieces (Dec 20: the local "no-hood-chaplain" pack is the hood toggle now,
  /// Andreas: "make it more efficient by baking it into the armoury straight up").</summary>
  static readonly Dictionary<string, string> Renames = new() { ["no-hood-chaplain"] = GameParts.HoodId };

  /// <summary>Old pack ids in picks (picks.json, or a scheme code's text) take their new ids.</summary>
  static void Renamed(Dictionary<string, List<Pick>> all)
  {
    foreach (var list in all.Values)
    {
      foreach (var p in list ?? new List<Pick>())
      {
        if (p != null && Renames.TryGetValue(p.Pack, out var to))
        {
          p.Pack = to;
          p.Mount = "helmet";
        }
      }
    }
  }

  /// <summary>Dec 20: hero pauldrons are fitted to the unit's own pauldron now (Mounts.Fit). The hand moves made for
  /// the old place (the Company Master's right one on the Chaplain: 24 cm up, 8 cm forward, turned) would put them off
  /// again, so they go back to none, once (a marker file beside picks.json).</summary>
  static void Refit(Dictionary<string, List<Pick>> all)
  {
    try
    {
      var marker = Path.Combine(Path.GetDirectoryName(FilePath)!, "hero-pauldrons-fitted.txt");
      if (File.Exists(marker))
      {
        return;
      }
      var reset = 0;
      foreach (var p in all.Values.SelectMany(l => l ?? new List<Pick>()))
      {
        if (p != null && p.Pack.StartsWith("hero-pauldron-", StringComparison.Ordinal)
          && (p.Offset.Any(x => x != 0f) || p.Turn.Any(x => x != 0f) || Math.Abs(p.Scale - 1f) > 1e-4f))
        {
          p.Offset = new float[3];
          p.Turn = new float[3];
          p.Scale = 1f;
          reset++;
        }
      }
      Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
      if (reset > 0)
      {
        File.WriteAllText(FilePath, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull }));
      }
      File.WriteAllText(marker, $"Hero pauldrons fitted to the unit's own (Armoury, Dec 20): {reset} hand move(s) reset.\n");
      Plugin.Logger.LogInfo($"Armoury: hero pauldrons are fitted to the unit's own pauldron now: {reset} hand move(s) made for the old place reset");
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Armoury: hero pauldron moves not reset: " + e.Message);
    }
  }

  // A scheme id the game made for one of the player's schemes (22 letters and digits, mixed case), not a game scheme's
  // name ("bloodravens").
  static readonly System.Text.RegularExpressions.Regex PlayerScheme = new("^(?=.*[A-Z0-9])[A-Za-z0-9_-]{16,32}$");

  /// <summary>Picks of the player's schemes whose save file is gone (deleted in the game; Painter agent, Dec 16: a
  /// deleted test copy left its picks behind) go when the file is read, as the Painter drops their scheme texts. Game
  /// schemes have no save file and stay.</summary>
  static void Prune(Dictionary<string, List<Pick>> all)
  {
    try
    {
      if (!Share.SchemesFolder)
      {
        return;
      }
      var gone = all.Keys.Where(k => SchemeOf(k) is var s && PlayerScheme.IsMatch(s) && !Share.Own(s)).ToList();
      foreach (var k in gone)
      {
        all.Remove(k);
      }
      if (gone.Count > 0)
      {
        File.WriteAllText(FilePath, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull }));
        Plugin.Logger.LogInfo($"Armoury: dropped the picks of {gone.Count} unit(s) of deleted schemes ({string.Join(", ", gone)})");
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Armoury: picks of deleted schemes kept: " + e.Message);
    }
  }

  internal static void Save()
  {
    try
    {
      Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
      if (Key != "")
      {
        if (OnShow.Count == 0 && Pending.Count == 0 && Kept.Count == 0 && (UnitOf(Key) == Key || !All.ContainsKey(UnitOf(Key))))
        {
          All.Remove(Key);
        }
        else
        {
          // A variant's own list, empty too while its unit type has pieces (none on this variant, the others keep theirs).
          All[Key] = Worn();
          Mix.Sync(All[Key]);
        }
      }
      // Picks on named mounts are written as before 0.4.0 (no empty clicked-spot fields).
      File.WriteAllText(FilePath, JsonSerializer.Serialize(All.ToDictionary(kv => kv.Key, kv => Mix.Canon(kv.Value)), new JsonSerializerOptions { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull }));
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Armoury: picks not saved: " + e.Message);
    }
    if (Key != "")
    {
      Share.Publish(SchemeOf(Key));
    }
  }

  static string SchemeOf(string key) => key.Contains('|') ? key[..key.IndexOf('|')] : key;

  /// <summary>The schemes with picks.</summary>
  internal static IEnumerable<string> Schemes() => All.Keys.Select(SchemeOf).Distinct();

  internal static bool Has(string scheme) => All.Keys.Any(k => k.StartsWith(scheme + "|", StringComparison.Ordinal));

  /// <summary>A scheme's picks by unit type (the ones on show and waiting included, as last saved).</summary>
  internal static Dictionary<string, List<Pick>> Of(string scheme) =>
    All.Where(kv => kv.Key.StartsWith(scheme + "|", StringComparison.Ordinal) && (kv.Value.Count > 0 || UnitOf(kv.Key) != kv.Key))
      .ToDictionary(kv => kv.Key[(scheme.Length + 1)..], kv => Mix.Canon(kv.Value));

  /// <summary>A key's list as the model on show wears it now (BattleRecipes): one helmet of a mix.</summary>
  internal static List<Pick>? WornAs(string key) => All.TryGetValue(key, out var list) ? Mix.Plain(list) : null;

  /// <summary>
  /// A scheme's picks replaced by ones from DoW4 Painter (a redeemed code, a scheme copy). When the scheme is on show its
  /// pieces come off and the next Follow puts the new ones on.
  /// </summary>
  internal static void Replace(string scheme, Dictionary<string, List<Pick>> units)
  {
    if (Key.StartsWith(scheme + "|", StringComparison.Ordinal))
    {
      foreach (var m in Mounts.List.ToArray())
      {
        Mounts.Remove(m);
      }
      OnShow.Clear();
      Pending.Clear();
      Kept.Clear();
      Key = "";
    }
    foreach (var k in All.Keys.Where(k => k.StartsWith(scheme + "|", StringComparison.Ordinal)).ToList())
    {
      All.Remove(k);
    }
    Renamed(units);
    foreach (var (archetype, picks) in units)
    {
      All[scheme + "|" + archetype] = picks;
    }
    var key = Key;
    Key = "";
    Save();
    Key = key;
  }

  /// <summary>A scheme's picks by unit type as a text (the pieces on show and waiting as they are now), "" when none.</summary>
  internal static string Snapshot(string scheme)
  {
    if (Key.StartsWith(scheme + "|", StringComparison.Ordinal))
    {
      Save();
    }
    var units = Of(scheme);
    return units.Count == 0 ? "" : JsonSerializer.Serialize(units, new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull });
  }

  /// <summary>A scheme's picks put back from <see cref="Snapshot"/>'s text ("" = none), saved, and handed to the Painter's
  /// scheme text. False when the text isn't one (nothing changes).</summary>
  internal static bool Restore(string scheme, string snapshot)
  {
    var units = string.IsNullOrEmpty(snapshot) ? new Dictionary<string, List<Pick>>()
      : JsonSerializer.Deserialize<Dictionary<string, List<Pick>>>(snapshot);
    if (units == null || units.Any(kv => kv.Value == null || kv.Value.Any(p => p == null || string.IsNullOrEmpty(p.Pack))))
    {
      return false;
    }
    if (Export(scheme) == Export(units))
    {
      return true;
    }
    Replace(scheme, units.Where(kv => kv.Value.Count > 0 || kv.Key.Contains('|')).ToDictionary(kv => kv.Key, kv => kv.Value));
    Share.Publish(scheme);
    Plugin.Logger.LogInfo($"Armoury: pieces of scheme {scheme} put back as the edit found them ({units.Sum(kv => kv.Value.Count)} on {units.Count} unit type(s))");
    return true;
  }

  static string Export(string scheme) => Export(Of(scheme));

  static string Export(Dictionary<string, List<Pick>> units) =>
    JsonSerializer.Serialize(units.Where(kv => kv.Value.Count > 0).OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList());

  /// <summary>The parts folder's pieces (folders with a part.json), by id. Dec 25 (Andreas: "everything should be possible
  /// to be put on via faction restrictions as is current, ppl should be allowed to manually kitbash with size and
  /// position fixes"): every piece the unit type allows (part.json armies/units), whether or not its mount's bone is
  /// on the model (Fits no longer filters; Mounts.Add puts such a piece at the hip to move and size by hand).</summary>
  internal static string[] Available()
  {
    if (Others.InPainter())
    {
      return Array.Empty<string>();
    }
    var archetype = Archetype();
    var own = Listed()
      .Where(id => !GameParts.Owns(id) && !Panel.Hidden.Contains(id) && Allowed(id, archetype));
    // Dec 20: the hero pauldrons read from the game's own models (GameParts) go with them.
    return own.Concat(GameParts.Listed(archetype)).OrderBy(x => x).ToArray();
  }

  /// <summary>
  /// The parts folder's folders with a part.json (ids), read again only when something in the folder is added, removed
  /// or renamed (a watcher on it) or on Rescan. Dec 22: with 735 packs (the SM2 study's) the listing took 30-40 ms
  /// (735 File.Exists), and the panel listed again on every refresh: a group opened or closed cost one 115-120 ms
  /// frame. Without a watcher (none could start) it lists every time, as before.
  /// </summary>
  internal static string[] Listed()
  {
    if (!_watchTried)
    {
      _watchTried = true;
      Watch();
    }
    if (_listed == null || _listChanged || !_watched)
    {
      _listChanged = false;
      _listed = PackFolders.All()
        .Where(d => !Pack.Orphan(d))
        .Select(Path.GetFileName)
        .OfType<string>()
        .ToArray();
    }
    return _listed;
  }

  /// <summary>The next Listed reads the parts folder again (the bridge's load).</summary>
  internal static void Rescan() => _listChanged = true;

  static string[]? _listed;
  static volatile bool _listChanged = true;
  static bool _watchTried;
  static bool _watched;
  /// <summary>Kept, or the garbage collector ends them.</summary>
  static readonly List<FileSystemWatcher> Watchers = new();

  static void Watch()
  {
    try
    {
      foreach (var root in PackFolders.Roots)
      {
        if (!Directory.Exists(root))
        {
          return;
        }
        var w = new FileSystemWatcher(root)
        {
          IncludeSubdirectories = true,
          NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName,
        };
        // the watcher's thread only marks the list stale; the main thread reads the folder
        w.Created += (_, _) => _listChanged = true;
        w.Deleted += (_, _) => _listChanged = true;
        w.Renamed += (_, _) => _listChanged = true;
        w.Error += (_, _) => _listChanged = true;
        w.EnableRaisingEvents = true;
        Watchers.Add(w);
      }
      _watched = true;
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Armoury: parts folder not watched (listed on every refresh): " + e.Message);
    }
  }

  /// <summary>Per piece, from its part.json: its default mount, the others, what it replaces, and whether it is skinned.</summary>
  static readonly Dictionary<string, (string Mount, string[] Mounts, string Replaces, bool Skin)> FitCache = new();

  static (string Mount, string[] Mounts, string Replaces, bool Skin) FitRules(string id)
  {
    if (!FitCache.TryGetValue(id, out var f))
    {
      using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(PackFolders.Of(id), "part.json")));
      var root = doc.RootElement;
      var mount = root.TryGetProperty("mount", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() ?? "" : "";
      var mounts = root.TryGetProperty("mounts", out var ms) && ms.ValueKind == JsonValueKind.Array
        ? ms.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString() ?? "").Where(x => x != "").ToArray()
        : Array.Empty<string>();
      var replaces = root.TryGetProperty("replaces", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() ?? "" : "";
      var skin = root.TryGetProperty("skin", out var s) && s.ValueKind == JsonValueKind.Object;
      FitCache[id] = f = (mount, mounts, replaces, skin);
    }
    return f;
  }

  /// <summary>
  /// Dec 22 (Andreas: the Cockpit group shows only on the Warsuit and the Scout Sentinel, "I assume a similar logic for
  /// the sentinel customization options"): does the piece fit the model on show? A piece that replaces a body part
  /// needs one of those parts (or its crew's own, "pilot_helmet"); a skinned piece needs nothing more; any other needs
  /// the bone of one of its mounts (Mounts.Reaches). Dec 25: no longer a filter on the panel's list (Available); it
  /// picks the mount (FitMount) and the head under a helmet (EnsureHeads). No model on show, or no part.json read: yes.
  /// </summary>
  internal static bool Fits(string id) => GameParts.Owns(id) || FitMount(id) != null;

  /// <summary>The first of the piece's mounts it can go on, on the model on show (its default mount first); "" for a
  /// skinned piece or when it can't be told; null when it fits nowhere.</summary>
  internal static string? FitMount(string id)
  {
    var model = Mounts.Model;
    if (model == null)
    {
      return "";
    }
    (string Mount, string[] Mounts, string Replaces, bool Skin) f;
    try
    {
      f = FitRules(id);
    }
    catch
    {
      return "";
    }
    if (f.Replaces != "" && !Mounts.HasReplaced(f.Replaces))
    {
      return null;
    }
    if (f.Skin)
    {
      return "";
    }
    foreach (var mount in new[] { f.Mount }.Concat(f.Mounts).Where(x => x != "").Distinct())
    {
      if (Mounts.Reaches(model, mount))
      {
        return mount;
      }
    }
    return null;
  }

  /// <summary>Dev bridge "fits": the pieces the unit type allows that don't fit the model on show, and why.</summary>
  internal static string FitReport()
  {
    var archetype = Archetype();
    if (Mounts.Model == null || archetype == "")
    {
      return "no model on show";
    }
    var all = PackFolders.All().Select(Path.GetFileName).OfType<string>().OrderBy(x => x).ToArray();
    var allowed = all.Where(id => Allowed(id, archetype)).ToArray();
    var off = allowed.Where(id => !Fits(id)).Select(id =>
    {
      var f = FitRules(id);
      return f.Replaces != "" && !Mounts.HasReplaced(f.Replaces) ? $"{id} (no {f.Replaces.Split(',')[0]} part)" : $"{id} (no bone for {f.Mount})";
    }).ToArray();
    return $"on {archetype}: {allowed.Length} allowed, {allowed.Length - off.Length} fit; don't fit [{string.Join(", ", off)}]";
  }

  /// <summary>
  /// Dec 22, for DoW4 Painter's Preview squad (PieceParts.Settled): the pieces of the scheme and unit on show are on.
  /// Follow has taken the key on show, and every pick still waiting has failed at least once (a piece that can't go on
  /// here, or a missing pack, waits for good and doesn't hold the preview up). No model on show: yes.
  /// </summary>
  internal static bool Settled()
  {
    var model = Mounts.Model;
    var archetype = Archetype();
    if (model == null || archetype == "" || Others.InPainter())
    {
      return true;
    }
    var variant = Variant();
    var key = SchemeId() + "|" + archetype + (variant != "" ? "|" + variant : "");
    return key == Key && model.Pointer == _model && Pending.All(p => Told.Contains(Key + "|" + p.Pack));
  }

  /// <summary>The unit type on show (its archetype id, "spm_intercessor"; a "csm_" model's own type: UnitTypes), "" when
  /// none.</summary>
  internal static string Archetype()
  {
    var raw = Mounts.Scene?._archetype?.Identifier ?? "";
    if (raw == "")
    {
      return "";
    }
    var sub = PainterHooks.Painter?.SelectedSubModel ?? "";
    return UnitTypes.Of(raw, sub != "" ? sub : Mounts.Scene?._animation?._model is { WasCollected: false } inst ? inst.Descriptor?.Identifier : null);
  }

  /// <summary>Per piece, from its part.json: the unit types it goes on and the ones it never goes on.</summary>
  static readonly Dictionary<string, (string[] Units, string[] NotUnits)> RuleCache = new();

  /// <summary>
  /// May the piece go on this unit type? Dec 19 (Andreas: the Cadian arms glitch on the Terminator and the Dreadnought,
  /// a second Sentinel dashboard went on the Sentinel): part.json "not_units" (archetype ids it never goes on), else
  /// "units" (the only ones it goes on). An id there also covers the archetypes that start with it and "_" ("spm": every
  /// Space Marine unit). Neither given, or no unit on show: yes. ("armies" stays a label: every piece made so far says
  /// space_marines, and the seals and emblems go on other armies too.) The panel offers only these; saved picks on
  /// another unit type stay saved but don't go on.
  /// </summary>
  internal static bool Allowed(string id, string archetype)
  {
    if (GameParts.Owns(id))
    {
      return GameParts.Allowed(id, archetype);
    }
    if (archetype == "")
    {
      return true;
    }
    (string[] Units, string[] NotUnits) r;
    try
    {
      r = Rules(id);
    }
    catch
    {
      return true;
    }
    static bool Is(string a, string u) => a == u || a.StartsWith(u + "_", StringComparison.Ordinal);
    return !r.NotUnits.Any(u => Is(archetype, u)) && (r.Units.Length == 0 || r.Units.Any(u => Is(archetype, u)));
  }

  /// <summary>Drops a piece's cached part.json fields (the bridge's load reads them again).</summary>
  internal static void Forget(string id)
  {
    RuleCache.Remove(id);
    FitCache.Remove(id);
    MetaCache.Remove(id);
    HeadCache.Remove(id);
    Slots.Forget(id);
    PanelGroups.Forget(id);
  }

  static (string[] Units, string[] NotUnits) Rules(string id)
  {
    if (!RuleCache.TryGetValue(id, out var r))
    {
      using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(PackFolders.Of(id), "part.json")));
      var root = doc.RootElement;
      string[] List(string key) => root.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Array
        ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString() ?? "").Where(x => x != "").ToArray()
        : Array.Empty<string>();
      // Dec 23: "units_also" (other armies' unit types a piece goes on: the ZC Mandalorian helmets on Skitarii, droid
      // heads on Necrons) is set by hand and kept over rebuilds (packlib KEEP), while the builders write "units".
      RuleCache[id] = r = (List("units").Concat(List("units_also")).Distinct().ToArray(), List("not_units"));
    }
    return r;
  }

  static readonly Dictionary<string, (string Name, string Group)> MetaCache = new();

  /// <summary>A piece's name and group from its part.json only (Dec 18: the panel asked Get for every piece to sort
  /// them into groups, which loaded every mesh and picture on the first Painter open: a 20 s freeze).</summary>
  internal static (string Name, string Group) Meta(string id)
  {
    if (GameParts.Owns(id))
    {
      return GameParts.Meta(id);
    }
    if (Packs.TryGetValue(id, out var loaded))
    {
      return (loaded.Name, loaded.Group);
    }
    if (!MetaCache.TryGetValue(id, out var m))
    {
      using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(PackFolders.Of(id), "part.json")));
      var r = doc.RootElement;
      var name = r.TryGetProperty("name", out var n) ? n.GetString() ?? id : id;
      var group = r.TryGetProperty("group", out var g) ? g.GetString() ?? "" : "";
      MetaCache[id] = m = (name, group);
    }
    return m;
  }

  /// <summary>Pieces being read on a worker thread (Ready).</summary>
  static readonly Dictionary<string, Task<Pack>> Loading = new();

  /// <summary>A piece ready to go on: true when loaded; else it is read on a worker thread and this says false until it
  /// is (Dec 19: the Painter's first frame read and prepared every piece on show, 1.4 s with two). A piece only the
  /// main thread can read: true, and Get reads it. A failed read throws (the pick waits in Pending, read again later).</summary>
  internal static bool Ready(string id)
  {
    if (GameParts.Owns(id))
    {
      return GameParts.Ready(id);
    }
    if (Packs.ContainsKey(id))
    {
      return true;
    }
    if (!Loading.TryGetValue(id, out var task))
    {
      var folder = PackFolders.Of(id);
      Loading[id] = Task.Run(() => Pack.Load(folder, offMain: true));
      return false;
    }
    if (!task.IsCompleted)
    {
      return false;
    }
    Take(id, task);
    return true;
  }

  /// <summary>A finished worker read: the pack (Finish on the main thread), "" when only the main thread can read it, or
  /// its error.</summary>
  static void Take(string id, Task<Pack> task)
  {
    Loading.Remove(id);
    try
    {
      Packs[id] = task.GetAwaiter().GetResult().Finish();
    }
    catch (MainThreadOnly)
    {
    }
  }

  internal static Pack Get(string id)
  {
    if (GameParts.Owns(id))
    {
      return GameParts.Get(id);
    }
    if (!Packs.ContainsKey(id) && Loading.TryGetValue(id, out var task))
    {
      Take(id, task);
    }
    if (!Packs.TryGetValue(id, out var p))
    {
      p = Pack.Load(PackFolders.Of(id));
      Packs[id] = p;
    }
    return p;
  }

  /// <summary>The scheme on show: the Painter's selected scheme, else its working copy.</summary>
  internal static string SchemeId()
  {
    var vm = PainterHooks.Painter;
    return vm?.SelectedPreset?.SchemeData?.Identifier ?? vm?._workingScheme?.Identifier ?? "";
  }

  /// <summary>The variant on show (the Painter's sub model), "" when it has none.</summary>
  internal static string Variant()
  {
    var vm = PainterHooks.Painter;
    var sub = vm?.SelectedSubModel ?? "";
    return Share.VariantName.IsMatch(sub) ? sub : "";
  }

  /// <summary>The unit type's key of a variant's key (the picks a variant without its own uses).</summary>
  static string UnitOf(string key) => key.Count(c => c == '|') >= 2 ? key[..key.LastIndexOf('|')] : key;

  /// <summary>
  /// Dec 24 (SW.RC: a helmet for an Intercessor squad took nine picks, one per model): where putting a piece on, taking
  /// it off, moving, turning, sizing, mirroring, placing and colouring it go. The model on show always; with Troopers,
  /// Sergeants or Whole unit also the unit's other variants of that kind (the Painter's sub models; a sergeant's has
  /// "sgt" in its name, e.g. spm_intercessorsgt_boltrifle_None_6), each in its own picks list.
  /// Dec 29 (players: "only three of five Intercessors get the helmet"): Whole unit is the default, set again when another
  /// unit type comes on show (FirstReach).
  /// </summary>
  internal enum Scope { Model, Troopers, Sergeants, Unit }

  internal static Scope Reach = Scope.Unit;
  static string _reachUnit = "";
  /// <summary>The player clicked This model last: the next units start with it too (until the game closes).</summary>
  static bool _oneByOne;

  /// <summary>The panel's scope buttons.</summary>
  internal static void Choose(Scope scope)
  {
    Reach = scope;
    _oneByOne = scope == Scope.Model;
    ShowOneOf(scope);
  }

  /// <summary>Sergeants or Troopers with one of the others on show: a click would change that one too. So the Painter shows one of the
  /// chosen kind, with the same weapon when there is one.</summary>
  static void ShowOneOf(Scope scope)
  {
    if (scope is not (Scope.Sergeants or Scope.Troopers) || PainterHooks.Painter is not { } painter || painter.SelectedSubModel is not { Length: > 0 } now)
    {
      return;
    }
    var sergeant = scope == Scope.Sergeants;
    if (IsSergeant(now) == sergeant)
    {
      return;
    }
    static string Gun(string v) => v.Replace("sgt_", "_", StringComparison.OrdinalIgnoreCase).Split("_None", 2)[0];
    var those = Variants().Where(v => IsSergeant(v) == sergeant).ToList();
    if ((those.Find(v => Gun(v) == Gun(now)) ?? those.FirstOrDefault()) is { } other)
    {
      painter.SelectedSubModel = other;
      // The game's own counter under the model ("7/9") and its arrows go by a number of their own.
      var at = painter.AvailableSubModels?.IndexOf(other) ?? -1;
      if (at >= 0)
      {
        painter._subModelIndex = at;
        painter.RefreshSubModelText();
      }
    }
  }

  /// <summary>The scope a unit starts with: Whole unit; This model when the player works model by model or the unit's
  /// models already wear different pieces (one click would put them all alike).</summary>
  static Scope FirstReach()
  {
    if (_oneByOne)
    {
      return Scope.Model;
    }
    var unit = UnitOf(Key);
    string Worn(string key) => string.Join(",", Mix.Packs(Shown(key) ?? new List<Pick>()).Where(p => !Panel.Hidden.Contains(p)).OrderBy(p => p, StringComparer.Ordinal));
    var keys = Variants().Select(v => unit + "|" + v).Concat(All.Keys.Where(k => k.StartsWith(unit + "|", StringComparison.Ordinal))).Distinct();
    return keys.Select(Worn).Distinct().Count() > 1 ? Scope.Model : Scope.Unit;
  }

  static readonly System.Text.RegularExpressions.Regex SergeantName = new("sgt(_|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

  /// <summary>A sergeant's variant (its sub model's name).</summary>
  internal static bool IsSergeant(string variant) => SergeantName.IsMatch(variant);

  static string _variantsOf = "";
  static string[] _variants = Array.Empty<string>();
  static int _subCount = -1;

  /// <summary>The variants of the unit on show: the Painter's sub model options (AvailableSubModels, named as
  /// SelectedSubModel has them, e.g. spm_intercessor_boltrifle_None_0; its archetype map's ModelIdentifier lacks the
  /// "_None_0"), in its order; empty when it has none. Read again when the unit or its option count changes. Only those
  /// of the unit type on show (an archetype can list "csm_" models too: UnitTypes).</summary>
  internal static string[] Variants()
  {
    var archetype = Archetype();
    var o = new List<string>();
    try
    {
      var subs = PainterHooks.Painter?.AvailableSubModels;
      if (subs != null && archetype == _variantsOf && subs.Count == _subCount)
      {
        return _variants;
      }
      _subCount = subs?.Count ?? -1;
      var raw = Mounts.Scene?._archetype?.Identifier ?? "";
      for (var i = 0; subs != null && i < subs.Count; i++)
      {
        if (subs[i] is { } id && Share.VariantName.IsMatch(id) && !o.Contains(id) && UnitTypes.Of(raw, id) == archetype)
        {
          o.Add(id);
        }
      }
    }
    catch (Exception e)
    {
      if (Told.Add("variants|" + archetype))
      {
        Plugin.Logger.LogInfo($"Armoury: variants of {archetype} not read: {e.Message}");
      }
    }
    _variantsOf = archetype;
    _variants = o.ToArray();
    return _variants;
  }

  /// <summary>The other variants' keys the scope reaches (never the one on show).</summary>
  static List<string> Reached()
  {
    if (Reach == Scope.Model || Key.Count(c => c == '|') < 2)
    {
      return new List<string>();
    }
    var unit = UnitOf(Key);
    var here = Key[(unit.Length + 1)..];
    return Variants().Where(v => v != here && (Reach == Scope.Unit || IsSergeant(v) == (Reach == Scope.Sergeants)))
      .Select(v => unit + "|" + v).ToList();
  }

  /// <summary>How many other models the scope reaches now (the panel's note).</summary>
  internal static int ReachedCount() => Reached().Count;

  /// <summary>The picks a variant shows: its own, else its unit type's; null when none.</summary>
  static List<Pick>? Shown(string key) => All.TryGetValue(key, out var own) ? own : All.TryGetValue(UnitOf(key), out var unit) ? unit : null;

  /// <summary>A variant's own picks list to change, made from its unit type's (what it showed) when it had none.</summary>
  static List<Pick> OwnList(string key)
  {
    if (All.TryGetValue(key, out var list))
    {
      return list;
    }
    list = All.TryGetValue(UnitOf(key), out var unit) ? unit.Select(p => p.Copy()).ToList() : new List<Pick>();
    All[key] = list;
    return list;
  }

  /// <summary>A copy of the pick on every variant the scope reaches: in place of the same piece there, else in place of
  /// what it would take off there (Slots, as on the model on show), with the head that came with it (an open helmet).
  /// The caller saves.</summary>
  static void Spread(Pick pick)
  {
    var keys = Reached();
    if (keys.Count == 0)
    {
      return;
    }
    var worn = Worn();
    Mix.Sync(worn);
    if (Mix.Of(worn) is { } carrier && pick.Under == carrier.Pack)
    {
      // the head under the helmet on show is part of the mix
      pick = carrier;
    }
    var heads = worn.Where(p => p.Under == pick.Pack).ToList();
    foreach (var key in keys)
    {
      var list = OwnList(key);
      if ((pick.Mix != null || Covers(pick.Pack)) && Mix.Of(list) is { } old)
      {
        // another helmet of a mix may be on that model's list now: the whole mix gives way
        list.RemoveAll(p => p == old || p.Under == old.Pack);
      }
      var at = list.FindIndex(p => p.Pack == pick.Pack);
      if (at >= 0)
      {
        list[at] = pick.Copy();
        continue;
      }
      var gone = Slots.Rivals(pick.Pack, pick.Mount, list.Select(p => (p.Pack, p))).Select(r => r.Id).ToHashSet();
      list.RemoveAll(p => gone.Contains(p.Pack) || p.Under != null && gone.Contains(p.Under));
      if (Covers(pick.Pack))
      {
        list.RemoveAll(p => p.Pack != pick.Pack && Panel.Hidden.Contains(p.Pack) && Covers(p.Pack));
      }
      list.Add(pick.Copy());
      foreach (var head in heads)
      {
        if (!list.Any(p => Slots.IsHead(p.Pack)))
        {
          list.Add(head.Copy());
        }
      }
    }
    Plugin.Logger.LogInfo($"Armoury: {pick.Pack} also on {keys.Count} other model(s) of {UnitOf(Key)} ({Reach})");
  }

  /// <summary>A piece (and the head that came with it) off every variant the scope reaches. The caller saves.</summary>
  static void SpreadOff(string packId)
  {
    var keys = Reached();
    var n = 0;
    foreach (var key in keys)
    {
      if (Shown(key) is not { } shown || !shown.Any(p => p.Pack == packId || p.Under == packId))
      {
        continue;
      }
      var list = OwnList(key);
      list.RemoveAll(p => p.Pack == packId || p.Under == packId);
      if (list.Count == 0 && !All.ContainsKey(UnitOf(key)))
      {
        All.Remove(key);
      }
      n++;
    }
    if (n > 0)
    {
      Plugin.Logger.LogInfo($"Armoury: {packId} also off {n} other model(s) of {UnitOf(Key)} ({Reach})");
    }
  }

  /// <summary>The panel's "Copy to": the piece as it is on the model on show, onto the models the scope reaches.</summary>
  internal static int SpreadNow(string packId)
  {
    if (!OnShow.TryGetValue(packId, out var pick))
    {
      return 0;
    }
    var n = Reached().Count;
    Spread(pick);
    Save();
    return n;
  }

  static string _editing = "", _editPicks = "";
  static DateTime _editSince;

  /// <summary>
  /// Dec 30: a new copy of a game scheme keeps that scheme's id until its first save ("whitescars", then
  /// "whitescars_6kyr..."), so pieces put on before the save were stored for the game scheme and gone from the copy
  /// after it. At that save they move to the copy, and the game scheme wears again what it had when the edit began.
  /// </summary>
  static void FirstSave()
  {
    var id = SchemeId();
    if (id == "")
    {
      return;
    }
    if (_editing != "" && id != _editing && id.StartsWith(_editing + "_", StringComparison.OrdinalIgnoreCase) && !Has(id) && !Share.OlderThan(id, _editSince))
    {
      var from = _editing;
      var worn = Snapshot(from); // Key is still the old scheme's: the pieces on show are in it
      if (worn != "")
      {
        Restore(id, worn);
        Plugin.Logger.LogInfo($"Armoury: first save of a copy of {from}: its pieces are {id}'s now");
      }
      if (worn != _editPicks)
      {
        Restore(from, _editPicks);
      }
    }
    var editing = PainterHooks.Painter?.InEditMode == true ? id : "";
    if (editing != _editing)
    {
      _editing = editing;
      _editSince = DateTime.UtcNow;
      _editPicks = editing == "" ? "" : Snapshot(editing);
    }
  }

  /// <summary>Twice a second in the Painter: another unit or scheme puts its own pieces on. True when they changed.</summary>
  internal static bool Follow()
  {
    FirstSave();
    var model = Mounts.Model;
    var archetype = Archetype();
    if (model == null || archetype == "")
    {
      return false;
    }
    if (Others.InPainter())
    {
      // another mod's model stands there: the last unit's pieces come off (its picks stay saved)
      if (Key == "")
      {
        return false;
      }
      foreach (var m in Mounts.List.ToArray())
      {
        Mounts.Remove(m);
      }
      OnShow.Clear();
      Pending.Clear();
      Kept.Clear();
      Key = "";
      _model = IntPtr.Zero;
      return true;
    }
    var variant = Variant();
    var key = SchemeId() + "|" + archetype + (variant != "" ? "|" + variant : "");
    if (key == Key && model.Pointer == _model)
    {
      return false;
    }
    Key = key;
    _model = model.Pointer;
    if (UnitOf(key) != _reachUnit)
    {
      // another unit type (or scheme): the scope starts anew
      _reachUnit = UnitOf(key);
      Reach = FirstReach();
    }
    foreach (var m in Mounts.List.ToArray())
    {
      Mounts.Remove(m);
    }
    OnShow.Clear();
    Pending.Clear();
    Kept.Clear();
    if (All.TryGetValue(key, out var list) || All.TryGetValue(UnitOf(key), out list))
    {
      if (Mix.Of(list) is { } mixed)
      {
        list = Mix.As(list, Mix.Start(key, mixed, archetype, Array.IndexOf(Variants(), variant)));
        All[All.ContainsKey(key) ? key : UnitOf(key)] = list;
      }
      foreach (var pick in list.ToList())
      {
        if (Panel.Hidden.Contains(pick.Pack))
        {
          Kept.Add(pick);
          if (Told.Add("hidden|" + pick.Pack))
          {
            Plugin.Logger.LogInfo($"Armoury: {pick.Pack} is held back in this version (release.json hidden); kept in the picks, not put on");
          }
          continue;
        }
        if (!Allowed(pick.Pack, archetype))
        {
          if (Told.Add(key + "|not here|" + pick.Pack))
          {
            Plugin.Logger.LogInfo($"Armoury: {pick.Pack} doesn't go on {archetype} (its part.json units); kept in the picks, not put on");
          }
          continue;
        }
        try
        {
          if (!Ready(pick.Pack))
          {
            Pending.Add(pick);
            continue;
          }
          Put(pick);
        }
        catch
        {
          Pending.Add(pick);
        }
      }
    }
    // Dec 23: an open helmet saved before "needs_head" (or its head taken off in a code) gets its head now.
    EnsureHeads();
    return true;
  }

  /// <summary>Twice a second: picks that couldn't go on yet, again. True when one went on.</summary>
  internal static bool RetryPending()
  {
    if (Pending.Count == 0)
    {
      return false;
    }
    var any = false;
    foreach (var pick in Pending.ToList())
    {
      try
      {
        if (!Ready(pick.Pack))
        {
          continue;
        }
        Put(pick);
        Pending.Remove(pick);
        any = true;
        if (Slots.NeedsHead(pick.Pack) != null)
        {
          EnsureHeads();
        }
      }
      catch (Exception e)
      {
        if (Told.Add(Key + "|" + pick.Pack))
        {
          Plugin.Logger.LogInfo($"Armoury: {pick.Pack} waits to go on {Key}: {e.Message}");
        }
      }
    }
    return any;
  }

  /// <summary>A pick got its part number while going on (saved at the next Follow/RetryPending tick).</summary>
  static bool _numbered;

  /// <summary>Saves the picks when pieces got part numbers while going on.</summary>
  internal static void SaveNumbers()
  {
    if (_numbered)
    {
      _numbered = false;
      Save();
    }
  }

  /// <summary>Mounts a pick on the model on show and paints it.</summary>
  internal static Mounted Put(Pick pick)
  {
    Mounts.Making = null;
    Mounts.Step = "reading its files";
    try
    {
      var m = PutNow(pick);
      Mounts.Making = null;
      _retold.Remove(pick.Pack);
      return m;
    }
    catch (Exception e)
    {
      // Dec 26 (Nexus reports: helmets invisible, a toggle that stays "on"): nothing half done stays behind, and the log
      // says where it stopped (once per piece and cause: waiting picks are tried twice a second).
      Mounts.Undo();
      if (e is not NotReadyException && _retold.TryAdd(pick.Pack, e.Message))
      {
        Plugin.Logger.LogWarning($"Armoury: {pick.Pack} not put on ({Mounts.Step}; DoW4 Painter {(Share.Painter ? "on" : "not loaded")}): {e}");
      }
      throw;
    }
  }

  static readonly Dictionary<string, string> _retold = new();
  static int _putLogs;

  static Mounted PutNow(Pick pick)
  {
    var pack = Get(pick.Pack);
    var how = "";
    if (pick.Custom)
    {
      how = Mounts.AddAt(pack, pick.Bone!, V(pick.At), Quaternion.Euler(V(pick.Rot)), pick.PaintAs);
    }
    else
    {
      // A "custom" pick without its bone (shouldn't happen) goes on the piece's default mount.
      how = Mounts.Add(pack, pick.Mount != "" && Mounts.Known(pick.Mount) ? pick.Mount : pack.Mount, pick.PaintAs,
        pick.Rest == true || V(pick.Offset) == Vector3.zero && V(pick.Turn) == Vector3.zero);
    }
    var m = Mounts.List.Last();
    m.Offset = V(pick.Offset);
    m.Turn = V(pick.Turn);
    m.Scale = pick.Scale <= 0 ? 1f : pick.Scale;
    m.Mirror = pick.Mirror == true;
    Mounts.Place(m);
    how += Mounts.Cover(m);
    // Its own part number: the pick's while it is free on this unit, else a new one, kept in the pick (saved by the
    // caller's Save, or at the next change: a number given on load is the same next time while the unit has it free).
    Mounts.Step = "giving it a part number";
    m.N = PartNumbers.Assign(pick.N, m);
    if (m.N >= 0 && pick.N != m.N)
    {
      pick.N = m.N;
      _numbered = true;
    }
    OnShow[pick.Pack] = pick;
    Bake.Fresh();
    if (_putLogs < 8)
    {
      _putLogs++;
      Plugin.Logger.LogInfo($"Armoury: {pick.Pack} put on {Key}: {how}");
    }
    if (!GameParts.IsToggle(pick.Pack))
    {
      Paint(m);
    }
    return m;
  }

  /// <summary>The scheme's colours on the piece now (the Painter's baker may not be ready: the next scheme bake does it).</summary>
  internal static void Paint(Mounted m)
  {
    try
    {
      Bake.Run(m, "b");
    }
    catch (Exception e)
    {
      Bake.Failed(m, e);
    }
  }

  internal static Mounted? Find(string packId) => Mounts.List.LastOrDefault(m => m.Pack.Id == packId);

  /// <summary>Takes a piece off (and out of the pair's picks); with a bulk scope off the models it reaches too
  /// (spread false: a piece another one took the place of, which Spread handles there).</summary>
  internal static void TakeOff(string packId, bool spread = true)
  {
    if (spread && MixCarrier()?.Pack == packId)
    {
      RemoveHelmet(packId);
      return;
    }
    if (Find(packId) is { } m)
    {
      Mounts.Remove(m);
    }
    OnShow.Remove(packId);
    // Dec 23: the head the Armoury put under an open helmet goes with it (a head the player picked stays).
    foreach (var (head, _) in OnShow.Where(kv => kv.Value.Under == packId).ToList())
    {
      if (Find(head) is { } h)
      {
        Mounts.Remove(h);
      }
      OnShow.Remove(head);
    }
    Pending.RemoveAll(p => p.Under == packId);
    if (spread)
    {
      SpreadOff(packId);
    }
    Save();
  }

  /// <summary>How many models a click on "Back to standard gear" would change: the one on show and those the scope
  /// reaches, counted when they wear a piece.</summary>
  internal static (bool Here, int Others) Dressed() =>
    (OnShow.Count > 0 || Pending.Count > 0, Reached().Count(k => Shown(k)?.Any(p => !Panel.Hidden.Contains(p.Pack)) == true));

  /// <summary>
  /// Dec 28 (Dan and DblArchangel: "can we get the option to remove what we've added? once you switch a helmet u cannot go
  /// back"): every piece and built-in toggle off the model on show and the models the scope reaches: the game's own gear.
  /// Picks held back by this version (Kept) stay in the file. Ctrl+Z brings it all back (PieceUndo, or the Painter's
  /// shared history).
  /// </summary>
  internal static int Standard()
  {
    var (here, _) = Dressed();
    var n = here ? 1 : 0;
    foreach (var m in Mounts.List.ToArray())
    {
      Mounts.Remove(m);
    }
    OnShow.Clear();
    Pending.Clear();
    _mixFor = "";
    foreach (var key in Reached())
    {
      if (Shown(key) is not { } shown || shown.All(p => Panel.Hidden.Contains(p.Pack)))
      {
        continue;
      }
      var kept = shown.Where(p => Panel.Hidden.Contains(p.Pack)).Select(p => p.Copy()).ToList();
      if (kept.Count == 0 && !All.ContainsKey(UnitOf(key)))
      {
        All.Remove(key);
      }
      else
      {
        // an empty list of its own: the unit type's older picks don't come back on it
        All[key] = kept;
      }
      n++;
    }
    LastSwap = "";
    Save();
    Plugin.Logger.LogInfo($"Armoury: standard gear on {n} model(s) of {UnitOf(Key)} ({Reach})");
    return n;
  }

  /// <summary>What the last PutOn took off and why (the panel's note), "" none.</summary>
  internal static string LastSwap = "";

  /// <summary>A click on a piece: on at its default mount; a helmet joins the squad's mix while that is on.</summary>
  internal static void PutOn(string packId)
  {
    if (!MixOn || !Covers(packId) || MixCarrier() is { } open && Slots.NeedsHead(open.Pack) != null && Slots.IsHead(packId))
    {
      PutOnly(packId);
    }
    else if (MixCarrier() is { } carrier)
    {
      AddHelmet(packId, carrier);
    }
    else
    {
      // the mix's first helmet
      PutOnly(packId);
      StartMix();
    }
  }

  /// <summary>Puts a piece on at its default mount.</summary>
  static Mounted PutOnly(string packId)
  {
    // Dec 22: on the first of its mounts that fits the unit when its default doesn't (FitMount).
    var mount = FitMount(packId) is { Length: > 0 } fit && Mounts.Known(fit) ? fit : Get(packId).Mount;
    // Dec 19 (Andreas: "full helmets should not stack"), Dec 20 (one hero pauldron a shoulder), Dec 23 (Andreas: "the
    // cuirasses, shoulders, etc. all stack instead of replacing each other"): a piece takes the place of the pieces on
    // show it shares a place, a slot or a spot with (Slots).
    var rivals = Slots.Rivals(packId, mount);
    if (Slots.NeedsHead(packId) != null)
    {
      // a head the Armoury put under the last open helmet stays under this one
      foreach (var pick in OnShow.Values.Where(p => p.Under != null && Slots.IsHead(p.Pack) && rivals.All(r => r.Id != p.Pack)))
      {
        pick.Under = packId;
      }
    }
    var names = new List<string>();
    var gone = new List<Pick>();
    foreach (var (other, why) in rivals)
    {
      if (!OnShow.ContainsKey(other))
      {
        continue;
      }
      names.Add($"{Meta(other).Name} ({why})");
      gone.AddRange(OnShow.Values.Where(p => p.Pack == other || p.Under == other));
      TakeOff(other, false);
    }
    // 0.4.3: a kept pick of a held-back helmet (Panel.Hidden) gives way to a helmet put on, or both would come back on
    // one head.
    if (Covers(packId))
    {
      Kept.RemoveAll(k => k.Pack != packId && Covers(k.Pack));
    }
    LastSwap = names.Count > 0 ? "Took off " + string.Join(", ", names) + "." : "";
    if (LastSwap != "")
    {
      Plugin.Logger.LogInfo($"Armoury: {packId} on: {LastSwap}");
    }
    var size = SizeOn(packId, Archetype());
    var wanted = new Pick { Pack = packId, Mount = mount, Scale = size };
    Pending.RemoveAll(p => p.Pack == packId);
    Mounted m;
    try
    {
      m = Put(wanted);
    }
    catch (NotReadyException)
    {
      // Dec 26: the unit's paint data isn't there yet: it goes on by itself (RetryPending)
      Pending.Add(wanted);
      Save();
      throw;
    }
    catch
    {
      // what it took the place of comes back
      LastSwap = "";
      Pending.AddRange(gone.Where(p => Pending.All(x => x.Pack != p.Pack)));
      Save();
      throw;
    }
    Save();
    if (Slots.NeedsHead(packId) != null)
    {
      EnsureHeads();
    }
    if (Reach != Scope.Model && OnShow.TryGetValue(packId, out var put))
    {
      Spread(put);
      Save();
    }
    return m;
  }

  /// <summary>
  /// Dec 23 (Andreas: SM2's open helmets and the ZC masks show an empty space where SM2 wears them over a bare head):
  /// each open helmet on show (part.json "needs_head") gets a head under it when no head is on show or waiting: its
  /// "needs_head" head (default Slots.DefaultHead from the DoW4 Heads group), sized by its "head_size". A head the player
  /// picks takes its place (Slots).
  /// </summary>
  static void EnsureHeads()
  {
    var archetype = Archetype();
    foreach (var helmet in OnShow.Keys.Where(k => Slots.NeedsHead(k) != null).ToList())
    {
      if (OnShow.Keys.Any(k => k != helmet && Slots.IsHead(k)) || Pending.Any(p => Slots.IsHead(p.Pack)))
      {
        return;
      }
      if (HeadUnder(helmet) is not { } pick)
      {
        if (Told.Add("no head|" + helmet + "|" + archetype))
        {
          Plugin.Logger.LogInfo($"Armoury: {helmet} wants the head {Slots.NeedsHead(helmet)} under it, which isn't installed or doesn't go on {archetype}");
        }
        continue;
      }
      var head = pick.Pack;
      try
      {
        if (!Ready(head))
        {
          Pending.Add(pick);
        }
        else
        {
          pick.Mount = Get(head).Mount;
          Put(pick);
        }
      }
      catch
      {
        Pending.Add(pick);
      }
      Save();
      return;
    }
  }

  /// <summary>The head an open helmet gets on the unit on show; null: it needs none, or has none to go with.</summary>
  static Pick? HeadUnder(string helmet, string? on = null)
  {
    var archetype = on ?? Archetype();
    return Slots.NeedsHead(helmet) is { } head && Listed().Contains(head) && Allowed(head, archetype) && Fits(head)
      ? new Pick { Pack = head, Mount = "", Scale = Slots.Of(helmet).HeadSize * SizeOn(head, archetype), Under = helmet } : null;
  }

  static readonly Dictionary<string, (bool Covers, Dictionary<string, float> SizeOn, Dictionary<string, (float Size, Vector3 Move, Vector3 Turn, Vector3 NeckTurn)> FitOn)> HeadCache = new();

  static (bool Covers, Dictionary<string, float> SizeOn, Dictionary<string, (float Size, Vector3 Move, Vector3 Turn, Vector3 NeckTurn)> FitOn) HeadRules(string id)
  {
    if (GameParts.Owns(id))
    {
      // built in (GameParts): no part.json, covers no head but Buzzsnap's; its fits are in FitOn
      return (GameParts.CoversHead(id), new Dictionary<string, float>(), new Dictionary<string, (float, Vector3, Vector3, Vector3)>());
    }
    if (!HeadCache.TryGetValue(id, out var r))
    {
      var covers = false;
      var size = new Dictionary<string, float>();
      var fit = new Dictionary<string, (float, Vector3, Vector3, Vector3)>();
      try
      {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(PackFolders.Of(id), "part.json")));
        var root = doc.RootElement;
        var words = (root.TryGetProperty("replaces", out var rp) && rp.ValueKind == JsonValueKind.String ? rp.GetString() ?? "" : "")
          .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        covers = words.Any(w => w is "head" or "helmet" or "sergeant_head" or "sergeant_helmet" or "head_sergeant");
        if (root.TryGetProperty("size_on", out var so) && so.ValueKind == JsonValueKind.Object)
        {
          foreach (var kv in so.EnumerateObject())
          {
            if (kv.Value.ValueKind == JsonValueKind.Number)
            {
              size[kv.Name] = (float)kv.Value.GetDouble();
            }
          }
        }
        if (root.TryGetProperty("fit_on", out var fo) && fo.ValueKind == JsonValueKind.Object)
        {
          foreach (var kv in fo.EnumerateObject().Where(x => x.Value.ValueKind == JsonValueKind.Object))
          {
            var s = kv.Value.TryGetProperty("size", out var sv) && sv.ValueKind == JsonValueKind.Number ? (float)sv.GetDouble() : 1f;
            fit[kv.Name] = (Math.Clamp(s, 0.3f, 3f), Vec3(kv.Value, "move"), Vec3(kv.Value, "turn"), Vec3(kv.Value, "neck_turn"));
          }
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo($"Armoury: {id}: part.json: {e.Message}");
      }
      HeadCache[id] = r = (covers, size, fit);
    }
    return r;
  }

  /// <summary>
  /// Dec 23 (cross-faction heads: ZC's Mandalorian helmets on Skitarii, droid heads on Skitarii and Necrons): part.json
  /// "fit_on" (unit type id or prefix -> {"size", "move", "turn"}) for a skinned head made on a Space Marine. On those unit types
  /// it rides the unit's own head joint (not placed over the chest joint: an AdMech or Necron neck is shorter or longer
  /// than a Marine's), sized about that joint, turned ("turn": degrees x, y, z about that joint; Dec 23, the B1 head
  /// pitched forward on the Necron Warrior) and moved (metres, the model's axes) so it sits on the unit's neck. The
  /// skin's "unturned" joints (Dec 23, the droid heads' neck rods) are sized and moved with it but turned by
  /// "neck_turn" (zero when missing) instead of "turn", so the rod follows the unit's head joint down into its neck. The
  /// longest key that matches wins ("adm_skimarshal" before "adm"). Null where none matches.
  /// </summary>
  internal static (float Size, Vector3 Move, Vector3 Turn, Vector3 NeckTurn)? FitOn(string id, string archetype)
  {
    if (archetype == "")
    {
      return null;
    }
    if (GameParts.Owns(id))
    {
      return GameParts.FitOn(id, archetype);
    }
    var best = "";
    (float Size, Vector3 Move, Vector3 Turn, Vector3 NeckTurn)? found = null;
    foreach (var kv in HeadRules(id).FitOn)
    {
      if ((archetype == kv.Key || archetype.StartsWith(kv.Key + "_", StringComparison.Ordinal)) && kv.Key.Length > best.Length)
      {
        best = kv.Key;
        found = kv.Value;
      }
    }
    return found;
  }

  /// <summary>A part.json [x, y, z] array (zero when missing).</summary>
  static Vector3 Vec3(JsonElement e, string name)
  {
    if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array || v.GetArrayLength() != 3)
    {
      return Vector3.zero;
    }
    var a = v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number ? (float)x.GetDouble() : 0f).ToArray();
    return new Vector3(a[0], a[1], a[2]);
  }

  /// <summary>Dev bridge "fitturn x y z" (degrees): replaces every fit_on "turn" until "fitturn off", to try a tilt
  /// in game before it goes in part.json.</summary>
  internal static Vector3? FitTurnOverride;

  /// <summary>Dev bridge "fitneck x y z" (degrees): replaces every fit_on "neck_turn" until "fitneck off".</summary>
  internal static Vector3? FitNeckOverride;

  /// <summary>The piece replaces the unit's head or helmet (a full helmet or a head): one at a time.</summary>
  internal static bool Covers(string id) => HeadRules(id).Covers;

  /// <summary>part.json "size_on" (unit type id or prefix -> size; Dec 19: the Eliminator hood at 110% on Terminators,
  /// Andreas): the size a new pick starts at on that unit type; 1 otherwise.</summary>
  static float SizeOn(string id, string archetype)
  {
    foreach (var kv in HeadRules(id).SizeOn)
    {
      if ((archetype == kv.Key || archetype.StartsWith(kv.Key + "_", StringComparison.Ordinal)) && kv.Value > 0.1f)
      {
        return kv.Value;
      }
    }
    return 1f;
  }

  /// <summary>After the player moved, turned or sized a piece: placed again and saved.</summary>
  internal static void Changed(Mounted m)
  {
    Mounts.Place(m);
    // Moved: the unit's part under it may be another one (its paint follows at once).
    m.Native = -2;
    Paint(m);
    if (OnShow.TryGetValue(m.Pack.Id, out var pick))
    {
      pick.Mount = m.MountName;
      pick.Offset = new[] { m.Offset.x, m.Offset.y, m.Offset.z };
      pick.Turn = new[] { m.Turn.x, m.Turn.y, m.Turn.z };
      pick.Rest = m.Rest ? true : null;
      pick.Scale = m.Scale;
      pick.Mirror = m.Mirror ? true : null;
      pick.PaintAs = m.PaintAs;
      if (m.Custom)
      {
        var at = m.At;
        var rot = m.Frame.eulerAngles;
        pick.Bone = m.Bone.name;
        pick.At = new[] { at.x, at.y, at.z };
        pick.Rot = new[] { rot.x, rot.y, rot.z };
      }
      else
      {
        pick.Bone = null;
        pick.At = null;
        pick.Rot = null;
      }
      Spread(pick);
    }
    Save();
  }

  /// <summary>A piece onto a clicked spot (0.4.0): the bone, the spot in its axes and the surface's turn there. The move
  /// and turn made for the old place don't fit the new one; size and colours stay.</summary>
  internal static void PlaceAt(Mounted m, Transform bone, Vector3 at, Quaternion rot)
  {
    Mounts.SetSpot(m, bone, at, rot);
    m.Offset = Vector3.zero;
    m.Turn = Vector3.zero;
    Mounts.Cover(m);
    Changed(m);
  }

  /// <summary>Another mount or colour choice: the piece is built again with the same pick (a clicked spot keeps its
  /// bone and spot on a colour change).</summary>
  internal static Mounted Rebuild(Mounted m, string mount, string paintAs)
  {
    var pick = OnShow.TryGetValue(m.Pack.Id, out var p) ? p : new Pick { Pack = m.Pack.Id };
    if (mount != m.MountName)
    {
      // Another place: the move and turn made for the old one don't fit it.
      pick.Offset = new float[] { 0, 0, 0 };
      pick.Turn = new float[] { 0, 0, 0 };
      pick.Rest = null;
    }
    if (mount != Mounts.Custom)
    {
      pick.Bone = null;
      pick.At = null;
      pick.Rot = null;
    }
    pick.Mount = mount;
    pick.PaintAs = paintAs;
    Mounts.Remove(m);
    var again = Put(pick);
    Spread(pick);
    Save();
    return again;
  }

  static Vector3 V(float[]? a) => a is { Length: >= 3 } ? new Vector3(a[0], a[1], a[2]) : Vector3.zero;
}

/// <summary>The Painter's view model (the scheme on show), as the game prepares it.</summary>
[HarmonyPatch]
internal static class PainterHooks
{
  static ArmyPainterViewModel? _painter;

  internal static ArmyPainterViewModel? Painter => _painter != null && !_painter.WasCollected ? _painter : null;

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.Prepare))]
  static void Prepared(ArmyPainterViewModel __instance) => _painter = __instance;
}
