using System.Text.Json;
using UnityEngine;

namespace DoW4.Armoury;

/// <summary>
/// Dec 23 (Andreas: "the cuirasses, shoulders, etc. all stack instead of replacing each other when activating the next
/// one"): which pieces on show a new piece takes the place of. The rule table (also in the changelog
/// 2026-12-23_armoury-slots-search-gradients.md):
/// - Pieces that replace the same body part of the unit (part.json "replaces") are one at a time: head and helmet (all
///   helmet and head groups), torso (SM2 Chest), left pauldron, right pauldron (SM2, SW and ZC pauldrons; DoW4 Pauldrons
///   by side), the arms, and any other part two pieces both replace. "hood" doesn't count (a helmet hides the hood
///   anyway; "No hood" stays with one).
/// - part.json "slot" (optional): pieces with the same slot name are one at a time.
/// - A helmet with part.json "needs_head" keeps one head under it (the DoW4 Heads group and the other head groups): a
///   head picked while it is on goes under it, and it keeps the player's own head when it goes on.
/// - Every other piece layers (SM2 Attachments, seals, emblems, charms, SM2 Accessories, belts, tabards): pieces stack,
///   unless two fight for the same spot: two skinned pieces whose meshes' boxes overlap by half or more (intersection
///   over union, in the source model's space: two belt badges, two front tabards, two brow icons), or two pieces on the
///   same mount (not a clicked spot, not moved more than 2 cm from it) whose boxes around the mount point overlap by
///   half or more (two seals on the chest, two halos on the backpack top).
/// </summary>
internal static class Slots
{
  /// <summary>Box overlap (intersection over union) from which two layering pieces fight for one spot.</summary>
  const float Overlap = 0.5f;

  /// <summary>A piece moved this far (metres) from its mount point sits elsewhere.</summary>
  const float Moved = 0.02f;

  /// <summary>The head words of part.json "replaces" (as Picks.Covers has them): one place, "head".</summary>
  static readonly HashSet<string> HeadWords = new() { "head", "helmet", "sergeant_head", "sergeant_helmet", "head_sergeant", "pilot_helmet", "rider_helmet" };

  /// <summary>The part.json fields the rules read, per piece.</summary>
  internal sealed record Rule(string[] Places, string Slot, bool Skin, string? NeedsHead, bool Head, float HeadSize);

  static readonly Dictionary<string, Rule> Cache = new();

  /// <summary>The head an open helmet gets when none is on (part.json "needs_head": true); "needs_head": "&lt;id&gt;" names
  /// another. Dec 23 (Andreas: "the default helmet should probably be commander cassius instead of lieutenant dansk"):
  /// Cassius, was Dansk.</summary>
  internal const string DefaultHead = "head-cassius";

  internal static void Forget(string id) => Cache.Remove(id);

  internal static Rule Of(string id)
  {
    if (Cache.TryGetValue(id, out var r))
    {
      return r;
    }
    if (GameParts.Owns(id))
    {
      // DoW4 Pauldrons: one a side (GameParts.SameSlot); the toggles hide parts of one unit and take no place. Buzzsnap's head
      // and arm take the head's and the left arm's; his banner and skulls layer.
      var side = GameParts.SameSlot(id, "hero-pauldron-chaplain-l") ? "shoulder_left"
        : GameParts.SameSlot(id, "hero-pauldron-chaplain-r") ? "shoulder_right" : GameParts.PlaceTaken(id);
      r = new Rule(side != "" ? new[] { side } : Array.Empty<string>(), "", true, null, GameParts.CoversHead(id), 1f);
    }
    else
    {
      try
      {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(PackFolders.Of(id), "part.json")));
        var root = doc.RootElement;
        string Str(string key) => root.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        var places = Str("replaces").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
          .Select(w => HeadWords.Contains(w) ? "head" : w == "chest" ? "torso" : w).Where(w => w != "hood").Distinct().ToArray();
        string? needs = null;
        if (root.TryGetProperty("needs_head", out var nh))
        {
          needs = nh.ValueKind == JsonValueKind.True ? DefaultHead : nh.ValueKind == JsonValueKind.String && nh.GetString() is { Length: > 0 } h ? h : null;
        }
        var group = Str("group");
        var head = places.Contains("head") && (group.EndsWith("heads", StringComparison.OrdinalIgnoreCase) || id.StartsWith("head-", StringComparison.Ordinal));
        var size = root.TryGetProperty("head_size", out var hs) && hs.ValueKind == JsonValueKind.Number ? Math.Clamp(hs.GetSingle(), 0.5f, 1.5f) : 1f;
        r = new Rule(places, Str("slot"), root.TryGetProperty("skin", out var sk) && sk.ValueKind == JsonValueKind.Object, needs, head, size);
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo($"Armoury: {id}: part.json for its slot: {e.Message}");
        r = new Rule(Array.Empty<string>(), "", false, null, false, 1f);
      }
    }
    Cache[id] = r;
    return r;
  }

  /// <summary>A head piece (a head group's, replacing the head).</summary>
  internal static bool IsHead(string id) => Of(id).Head;

  /// <summary>The head an open helmet keeps under it (part.json "needs_head"), null for any other piece.</summary>
  internal static string? NeedsHead(string id) => Of(id).NeedsHead;

  /// <summary>
  /// The pieces on show that a new piece on this mount takes off, each with why. Heads under an open helmet stay when a
  /// head or an open helmet comes; Picks takes the head that came with a helmet off with it.
  /// </summary>
  internal static List<(string Id, string Why)> Rivals(string id, string mount) =>
    Rivals(id, mount, Picks.OnShow.Select(kv => (kv.Key, kv.Value)));

  /// <summary>The same for another list of pieces (Dec 24: a bulk pick onto the unit's other variants, Picks.Spread).</summary>
  internal static List<(string Id, string Why)> Rivals(string id, string mount, IEnumerable<(string Id, Pick Pick)> on)
  {
    var o = new List<(string, string)>();
    var me = Of(id);
    var list = on.ToList();
    var openHelmetOn = list.Any(x => x.Id != id && NeedsHead(x.Id) != null);
    foreach (var (other, pick) in list)
    {
      if (other == id || GameParts.IsToggle(other))
      {
        continue;
      }
      var them = Of(other);
      var shared = me.Places.Intersect(them.Places).ToArray();
      if (shared.Length > 0)
      {
        if (shared.All(p => p == "head"))
        {
          // a head goes under the open helmet on show; an open helmet keeps the head on show (Picks.PutOn hands a head
          // that came with the last helmet to the new one)
          if (me.Head && them.NeedsHead != null || me.NeedsHead != null && them.Head)
          {
            continue;
          }
          // a second head under the open helmet: the new one takes its place, the helmet stays
          if (me.Head && them.Head && openHelmetOn)
          {
            o.Add((other, "one head under the helmet"));
            continue;
          }
        }
        o.Add((other, "same place: " + string.Join(", ", shared.Select(Place))));
        continue;
      }
      if (me.Slot != "" && me.Slot == them.Slot)
      {
        o.Add((other, "same slot: " + me.Slot));
        continue;
      }
      if (me.Places.Length > 0 || them.Places.Length > 0 || me.Slot != "" || them.Slot != "")
      {
        continue;
      }
      // layering pieces: only when they fight for one spot
      if (me.Skin && them.Skin)
      {
        if (Iou(id, other) is var s && s >= Overlap)
        {
          o.Add((other, FormattableString.Invariant($"same spot ({s:0.00} overlap)")));
        }
      }
      else if (!me.Skin && !them.Skin && mount != "" && mount != Mounts.Custom && pick.Mount == mount && !pick.Custom
        && new Vector3(pick.Offset.ElementAtOrDefault(0), pick.Offset.ElementAtOrDefault(1), pick.Offset.ElementAtOrDefault(2)).magnitude < Moved)
      {
        if (Iou(id, other) is var s && s >= Overlap)
        {
          o.Add((other, FormattableString.Invariant($"same mount point {mount} ({s:0.00} overlap)")));
        }
      }
    }
    return o;
  }

  /// <summary>A place's name for the panel's note.</summary>
  static string Place(string p) => p switch
  {
    "head" => "head",
    "torso" => "chest",
    "shoulder_left" => "left shoulder",
    "shoulder_right" => "right shoulder",
    _ => p.Replace('_', ' '),
  };

  /// <summary>Intersection over union of the two pieces' mesh boxes (their own spaces: the source model's for skinned
  /// pieces, round the mount point for the others); 0 when a piece can't be read.</summary>
  static float Iou(string a, string b)
  {
    try
    {
      var x = Picks.Get(a).Bounds;
      var y = Picks.Get(b).Bounds;
      var lo = Vector3.Max(x.min, y.min);
      var hi = Vector3.Min(x.max, y.max);
      if (hi.x <= lo.x || hi.y <= lo.y || hi.z <= lo.z)
      {
        return 0f;
      }
      static float Vol(Vector3 s) => Math.Max(s.x, 1e-3f) * Math.Max(s.y, 1e-3f) * Math.Max(s.z, 1e-3f);
      var i = Vol(hi - lo);
      return i / (Vol(x.size) + Vol(y.size) - i);
    }
    catch
    {
      return 0f;
    }
  }

  /// <summary>Dev bridge "slot &lt;id&gt; [mount]": a piece's rule and what it would take off now.</summary>
  internal static string Describe(string id, string mount)
  {
    var r = Of(id);
    var rivals = Rivals(id, mount);
    return $"{id}: places [{string.Join(", ", r.Places)}], slot '{r.Slot}', {(r.Skin ? "skinned" : "on a mount")}, head {r.Head}, needs head {r.NeedsHead ?? "-"} (size {r.HeadSize:0.##}); "
      + $"would take off [{string.Join("; ", rivals.Select(x => $"{x.Id} ({x.Why})"))}]";
  }
}
