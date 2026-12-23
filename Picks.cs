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

  internal bool Custom => Mount == Mounts.Custom && !string.IsNullOrEmpty(Bone);
}

/// <summary>
/// The pieces per scheme and unit type ("&lt;scheme id&gt;|&lt;archetype&gt;"), kept in
/// BepInEx/config/DoW4.Armoury/picks.json. When the Painter shows another unit or scheme, the pieces on show are
/// taken off and that pair's picks are put on.
/// Dec 19 (Andreas: a helmet set on the Intercessor showed on 1/6 and 4/6 only; "the expected behavior is that you can
/// set it for each variant manually"): each variant of a unit keeps its own pieces under
/// "&lt;scheme id&gt;|&lt;archetype&gt;|&lt;variant&gt;". A variant without its own uses the unit type's (picks saved before).
/// </summary>
internal static class Picks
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
          All[Key] = OnShow.Values.Concat(Pending).Concat(Kept).ToList();
        }
      }
      // Picks on named mounts are written as before 0.4.0 (no empty clicked-spot fields).
      File.WriteAllText(FilePath, JsonSerializer.Serialize(All, new JsonSerializerOptions { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull }));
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
      .ToDictionary(kv => kv.Key[(scheme.Length + 1)..], kv => kv.Value);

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

  /// <summary>The parts folder's pieces (folders with a part.json), by id.</summary>
  internal static string[] Available()
  {
    var archetype = Archetype();
    var own = !Directory.Exists(Pack.Root) ? Array.Empty<string>() : Directory.GetDirectories(Pack.Root)
      .Where(d => File.Exists(Path.Combine(d, "part.json")))
      .Select(Path.GetFileName)
      .OfType<string>()
      .Where(id => !GameParts.Owns(id) && !Panel.Hidden.Contains(id) && Allowed(id, archetype) && (OnShow.ContainsKey(id) || Fits(id)));
    // Dec 20: the hero pauldrons read from the game's own models (GameParts) go with them.
    return own.Concat(GameParts.Listed(archetype)).OrderBy(x => x).ToArray();
  }

  /// <summary>Per piece, from its part.json: its default mount, the others, what it replaces, and whether it is skinned.</summary>
  static readonly Dictionary<string, (string Mount, string[] Mounts, string Replaces, bool Skin)> FitCache = new();

  static (string Mount, string[] Mounts, string Replaces, bool Skin) FitRules(string id)
  {
    if (!FitCache.TryGetValue(id, out var f))
    {
      using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Pack.Root, id, "part.json")));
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
  /// the bone of one of its mounts (Mounts.Reaches). The panel offers only pieces that fit (and those on show), so a
  /// group with none of them is gone: on the Sentinel only its Cockpit. Saved picks are not touched (Follow still puts
  /// them on where they can go). No model on show, or no part.json read: yes.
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
    var all = !Directory.Exists(Pack.Root) ? Array.Empty<string>() : Directory.GetDirectories(Pack.Root)
      .Where(d => File.Exists(Path.Combine(d, "part.json"))).Select(Path.GetFileName).OfType<string>().OrderBy(x => x).ToArray();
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
    if (model == null || archetype == "")
    {
      return true;
    }
    var variant = Variant();
    var key = SchemeId() + "|" + archetype + (variant != "" ? "|" + variant : "");
    return key == Key && model.Pointer == _model && Pending.All(p => Told.Contains(Key + "|" + p.Pack));
  }

  /// <summary>The unit type on show (its archetype id, "spm_intercessor"), "" when none.</summary>
  internal static string Archetype() => Mounts.Scene?._archetype?.Identifier ?? "";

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
  }

  static (string[] Units, string[] NotUnits) Rules(string id)
  {
    if (!RuleCache.TryGetValue(id, out var r))
    {
      using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Pack.Root, id, "part.json")));
      var root = doc.RootElement;
      string[] List(string key) => root.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Array
        ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString() ?? "").Where(x => x != "").ToArray()
        : Array.Empty<string>();
      RuleCache[id] = r = (List("units"), List("not_units"));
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
      using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(Pack.Root, id, "part.json")));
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
      var folder = Path.Combine(Pack.Root, id);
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
      p = Pack.Load(Path.Combine(Pack.Root, id));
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

  /// <summary>Twice a second in the Painter: another unit or scheme puts its own pieces on. True when they changed.</summary>
  internal static bool Follow()
  {
    var model = Mounts.Model;
    var archetype = Mounts.Scene?._archetype?.Identifier ?? "";
    if (model == null || archetype == "")
    {
      return false;
    }
    var variant = Variant();
    var key = SchemeId() + "|" + archetype + (variant != "" ? "|" + variant : "");
    if (key == Key && model.Pointer == _model)
    {
      return false;
    }
    Key = key;
    _model = model.Pointer;
    foreach (var m in Mounts.List.ToArray())
    {
      Mounts.Remove(m);
    }
    OnShow.Clear();
    Pending.Clear();
    Kept.Clear();
    if (All.TryGetValue(key, out var list) || All.TryGetValue(UnitOf(key), out list))
    {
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
    var pack = Get(pick.Pack);
    if (pick.Custom)
    {
      Mounts.AddAt(pack, pick.Bone!, V(pick.At), Quaternion.Euler(V(pick.Rot)), pick.PaintAs);
    }
    else
    {
      // A "custom" pick without its bone (shouldn't happen) goes on the piece's default mount.
      Mounts.Add(pack, pick.Mount != "" && Mounts.Known(pick.Mount) ? pick.Mount : pack.Mount, pick.PaintAs);
    }
    var m = Mounts.List.Last();
    m.Offset = V(pick.Offset);
    m.Turn = V(pick.Turn);
    m.Scale = pick.Scale <= 0 ? 1f : pick.Scale;
    m.Mirror = pick.Mirror == true;
    Mounts.Place(m);
    // Its own part number: the pick's while it is free on this unit, else a new one, kept in the pick (saved by the
    // caller's Save, or at the next change: a number given on load is the same next time while the unit has it free).
    m.N = PartNumbers.Assign(pick.N, m);
    if (m.N >= 0 && pick.N != m.N)
    {
      pick.N = m.N;
      _numbered = true;
    }
    OnShow[pick.Pack] = pick;
    Paint(m);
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
      Plugin.Logger.LogInfo("Armoury: first paint waits: " + e.Message);
    }
  }

  internal static Mounted? Find(string packId) => Mounts.List.LastOrDefault(m => m.Pack.Id == packId);

  /// <summary>Takes a piece off (and out of the pair's picks).</summary>
  internal static void TakeOff(string packId)
  {
    if (Find(packId) is { } m)
    {
      Mounts.Remove(m);
    }
    OnShow.Remove(packId);
    Save();
  }

  /// <summary>Puts a piece on at its default mount.</summary>
  internal static Mounted PutOn(string packId)
  {
    // Dec 19 (Andreas: "you can turn on more than one helmet at a time... full helmets should not stack"; heads too):
    // a piece that replaces the head takes off any other on show. Hoods and the crest replace nothing and stay.
    if (Covers(packId))
    {
      foreach (var other in OnShow.Keys.Where(k => k != packId && Covers(k)).ToList())
      {
        TakeOff(other);
      }
      // 0.4.3: a kept pick of a held-back helmet (Panel.Hidden) gives way too, or both would come back on one head.
      Kept.RemoveAll(k => k.Pack != packId && Covers(k.Pack));
    }
    // One hero pauldron a shoulder (Dec 20).
    foreach (var other in OnShow.Keys.Where(k => k != packId && GameParts.SameSlot(k, packId)).ToList())
    {
      TakeOff(other);
    }
    var size = SizeOn(packId, Archetype());
    // Dec 22: on the first of its mounts that fits the unit when its default doesn't (FitMount).
    var mount = FitMount(packId) is { Length: > 0 } fit && Mounts.Known(fit) ? fit : Get(packId).Mount;
    var m = Put(new Pick { Pack = packId, Mount = mount, Scale = size });
    Save();
    return m;
  }

  static readonly Dictionary<string, (bool Covers, Dictionary<string, float> SizeOn)> HeadCache = new();

  static (bool Covers, Dictionary<string, float> SizeOn) HeadRules(string id)
  {
    if (GameParts.Owns(id))
    {
      // built in (GameParts): no part.json, covers no head
      return (false, new Dictionary<string, float>());
    }
    if (!HeadCache.TryGetValue(id, out var r))
    {
      var covers = false;
      var size = new Dictionary<string, float>();
      try
      {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Pack.Root, id, "part.json")));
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
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo($"Armoury: {id}: part.json: {e.Message}");
      }
      HeadCache[id] = r = (covers, size);
    }
    return r;
  }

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
