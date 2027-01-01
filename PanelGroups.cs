using System.Text.Json;

namespace DoW4.Armoury;

/// <summary>
/// Dec 23 (Andreas: "the dev of sm2 pauldrons and accessories right now is VERY long"): sub-groups for long groups, and
/// the search box's matching. A group (or sub-group) with more than SplitAt pieces for the unit on show opens into
/// sub-groups by the keys below (a short one too when all its packs name a sub-group): part.json "subgroup" ("Belts/Assault") when a pack has one, else from SM2 pack ids:
/// SM2 Pauldrons by side, then SM2 class (or chapter); SM2 Accessories by kind (belts, backpacks, halos, tabards...),
/// then class; SM2 Chest by class; SM2 Seals by where they sit. Any other long group goes in alphabetical runs.
/// </summary>
internal static class PanelGroups
{
  /// <summary>A list longer than this splits into sub-groups.</summary>
  internal const int SplitAt = 30;

  /// <summary>Alphabetical runs of a long list without keys.</summary>
  const int Run = 20;

  /// <summary>SM2's class names in its files, as the game calls the classes.</summary>
  static readonly Dictionary<string, string> Classes = new()
  {
    ["berserk"] = "Assault", ["raider"] = "Vanguard", ["tank"] = "Bulwark", ["support"] = "Heavy", ["supp"] = "Heavy",
    ["soldier"] = "Tactical", ["sniper"] = "Sniper", ["engineer"] = "Techmarine", ["tech"] = "Techmarine",
    ["techmarine"] = "Techmarine", ["techtebard02"] = "Techmarine",
  };

  /// <summary>Chapter words in SM2 pack ids (pieces of no class).</summary>
  static readonly HashSet<string> Chapters = new()
  {
    "darkangels", "raptors", "ravenguard", "salamander", "salamanra", "spacewolfs", "spacewolves", "spacewolf", "whitescars",
    "whitescares", "imperialfist", "impfist", "bloodangels", "bloodangel", "blood", "exorcist", "mortificators",
    "retributors", "lamenters", "inquisition", "inquis", "ultramarines", "ironhands", "absolute", "librarium",
  };

  static readonly Dictionary<string, string[]> Cache = new();

  /// <summary>The pieces whose own part.json says their sub-group.</summary>
  static readonly HashSet<string> Named = new();

  internal static void Forget(string id)
  {
    Cache.Remove(id);
    Named.Remove(id);
  }

  /// <summary>The piece's sub-group keys below its group, from the top ("Belts", "Assault"); empty when it has none.</summary>
  internal static string[] PathOf(string group, string id)
  {
    if (Cache.TryGetValue(id, out var p))
    {
      return p;
    }
    var own = Own(id);
    if (own != null)
    {
      Named.Add(id);
    }
    p = own ?? Derived(group, id);
    Cache[id] = p;
    return p;
  }

  /// <summary>part.json "subgroup" ("A/B"), null when the pack has none.</summary>
  static string[]? Own(string id)
  {
    if (GameParts.Owns(id))
    {
      return null;
    }
    try
    {
      using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(PackFolders.Of(id), "part.json")));
      return doc.RootElement.TryGetProperty("subgroup", out var s) && s.ValueKind == JsonValueKind.String && s.GetString() is { Length: > 0 } text
        ? text.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        : null;
    }
    catch
    {
      return null;
    }
  }

  static string[] Derived(string group, string id)
  {
    if (!id.StartsWith("sm2-", StringComparison.Ordinal))
    {
      return Array.Empty<string>();
    }
    var words = id.Split('-');
    var kind = ClassOf(words);
    return group switch
    {
      "SM2 Pauldrons" => new[] { id.StartsWith("sm2-pad-l-", StringComparison.Ordinal) ? "Left" : "Right", kind },
      "SM2 Accessories" => new[] { AccessoryOf(words.Skip(2).ToArray()), kind },
      "SM2 Seals" => new[] { SealOf(words) },
      _ => new[] { kind },
    };
  }

  /// <summary>The SM2 class a piece came with, else "Chapters" for a chapter's, else "Others" (events, shared).</summary>
  static string ClassOf(string[] words)
  {
    foreach (var w in words)
    {
      if (Classes.TryGetValue(w, out var c))
      {
        return c;
      }
    }
    return words.Any(Chapters.Contains) ? "Chapters" : "Others";
  }

  static string AccessoryOf(string[] w)
  {
    bool Has(params string[] any) => any.Any(w.Contains);
    return Has("halo") ? "Halos"
      : Has("backpack", "jetpack", "jumpack") ? "Backpacks"
      : Has("belt") ? "Belts"
      : Has("tabard", "tabards", "tebard", "techtebard02", "robe", "skirt", "coat") ? "Tabards and robes"
      : Has("hood", "scarf") ? "Hoods and scarves"
      : Has("shin", "boot", "knee", "leg") ? "Legs"
      : Has("shoulder", "shoulders", "sh", "plate") ? "Shoulders and plates"
      : Has("cuirasse", "crossbody", "vest") ? "Chest"
      : "Other";
  }

  static string SealOf(string[] w)
  {
    bool Has(params string[] any) => any.Any(w.Contains);
    return Has("backpack", "jetpack") ? "Backpack"
      : Has("cuirasse", "plate") ? "Chest"
      : Has("shoulder", "pauldron", "rightpauldron") ? "Shoulders"
      : Has("shin") ? "Legs"
      : "Other";
  }

  /// <summary>
  /// The sub-groups of a list at this level (1: below the group), in the panel's order, or null when it stays one list
  /// (short enough, or all its pieces have one key there). Keys missing: alphabetical runs ("A - Ch").
  /// </summary>
  internal static List<(string Key, string[] Ids)>? Split(string group, string[] list, int level, Func<string, string> name)
  {
    // A short list splits too when its packs name their sub-groups themselves ("Original 3D Models": left shoulder, right shoulder).
    if (list.Length <= SplitAt && !list.All(id => PathOf(group, id).Length >= level && Named.Contains(id)))
    {
      return null;
    }
    var keyed = list.GroupBy(id => PathOf(group, id).ElementAtOrDefault(level - 1) is { Length: > 0 } k ? k : "Other").ToList();
    if (keyed.Count > 1 || list.Length <= SplitAt)
    {
      return keyed.OrderBy(g => g.Key is "Others" or "Other" ? 2 : g.Key == "Chapters" ? 1 : 0).ThenBy(g => g.Key, StringComparer.Ordinal)
        .Select(g => (g.Key, g.ToArray())).ToList();
    }
    // no keys here (or one for all): alphabetical runs
    var sorted = list.Select(id => (Id: id, Name: name(id))).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    var runs = new List<(string, string[])>();
    for (var i = 0; i < sorted.Length; i += Run)
    {
      var part = sorted.Skip(i).Take(Run).ToArray();
      runs.Add(($"{Lead(part[0].Name)} - {Lead(part[^1].Name)}", part.Select(x => x.Id).ToArray()));
    }
    return runs;
  }

  /// <summary>A name's first two letters for a run's label.</summary>
  static string Lead(string name) => name.Length <= 2 ? name : char.ToUpperInvariant(name[0]) + name[1..2].ToLowerInvariant();

  /// <summary>The search box's test: every word of the query in the piece's name, group, sub-groups or id.</summary>
  internal static bool Matches(string[] words, string id, string name, string group) =>
    words.Length > 0 && (name + " " + group + " " + string.Join(" ", PathOf(group, id)) + " " + id).ToLowerInvariant() is var hay
    && words.All(hay.Contains);

  /// <summary>The query's words (lower case), none for an empty query.</summary>
  internal static string[] Words(string query) =>
    query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
