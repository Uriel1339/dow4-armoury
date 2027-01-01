using System.Text.Json;
using System.Text.Json.Serialization;

namespace DoW4.Armoury;

/// <summary>A helmet mix the player saved under a name.</summary>
internal sealed class HelmetList
{
  public string Name { get; set; } = "";
  /// <summary>The unit type it was saved on: there the helmets keep the places the player gave them.</summary>
  public string Unit { get; set; } = "";
  /// <summary>The mix's helmets in order, each head right after the open helmet it is under (as Pick.Mix), without part
  /// numbers.</summary>
  public List<Pick> Helmets { get; set; } = new();

  [JsonIgnore]
  internal int Count => Helmets.Count(p => p.Under == null);
}

/// <summary>
/// Saved helmet lists (Dec 30, Ragnar120616: "add helmets to a selection for a unit to randomly choose from ... if i make a
/// scheme for dark angels then i can add the DA specific helmets to a list that the respective units randomly choose
/// from"): a unit's mix (Mix) kept under a name in BepInEx/config/DoW4.Armoury/helmet-lists.json, to put on another unit,
/// on every squad of a scheme, or into another scheme. A list only says which helmets: colours belong to each scheme.
/// </summary>
internal static class HelmetLists
{
  static string FilePath => Path.Combine(BepInEx.Paths.ConfigPath, "DoW4.Armoury", "helmet-lists.json");
  static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
  static List<HelmetList>? _all;
  internal const int NameLength = 32;

  internal static List<HelmetList> All
  {
    get
    {
      if (_all != null)
      {
        return _all;
      }
      _all = new List<HelmetList>();
      try
      {
        if (File.Exists(FilePath))
        {
          _all = (JsonSerializer.Deserialize<List<HelmetList>>(File.ReadAllText(FilePath)) ?? _all).Where(l => l is { Name: not "", Helmets.Count: > 0 }).ToList();
        }
      }
      catch (Exception e)
      {
        // kept beside the new file: a list the player made is not thrown away for a stray character
        Plugin.Logger.LogWarning("Armoury: helmet-lists.json not read, set aside as helmet-lists.json.unread: " + e.Message);
        try
        {
          File.Copy(FilePath, FilePath + ".unread", true);
        }
        catch (Exception)
        {
        }
      }
      return _all;
    }
  }

  static void Save()
  {
    Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
    File.WriteAllText(FilePath, JsonSerializer.Serialize(All, Json));
  }

  /// <summary>A name no list has yet.</summary>
  internal static string FreeName(string from)
  {
    var name = from.Trim();
    name = name == "" ? "Helmets" : name.Length > NameLength - 3 ? name[..(NameLength - 3)].Trim() : name;
    var n = name;
    for (var i = 2; All.Any(l => l.Name.Equals(n, StringComparison.OrdinalIgnoreCase)); i++)
    {
      n = $"{name} {i}";
    }
    return n;
  }

  /// <summary>The mix under that name; a list with the name already is replaced.</summary>
  internal static void Add(string name, Pick carrier, string unit)
  {
    name = name.Trim();
    if (name == "")
    {
      return;
    }
    var list = new HelmetList { Name = name, Unit = unit, Helmets = carrier.Mix!.Select(p => p.Plain()).ToList() };
    foreach (var p in list.Helmets)
    {
      p.N = null;
    }
    var at = All.FindIndex(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    if (at >= 0)
    {
      All[at] = list;
    }
    else
    {
      All.Add(list);
    }
    Save();
    Plugin.Logger.LogInfo($"Armoury: helmet list \"{name}\" saved: {string.Join(", ", list.Helmets.Where(p => p.Under == null).Select(p => p.Pack))}");
  }

  internal static void Delete(HelmetList list)
  {
    All.Remove(list);
    Save();
  }

  /// <summary>Dev bridge "lists".</summary>
  internal static string Describe() =>
    All.Count == 0 ? "no helmet lists" : string.Join("\n", All.Select(l => $"{l.Name} ({l.Unit}): {string.Join(", ", l.Helmets.Select(p => (p.Under == null ? "" : "head ") + p.Pack))}"));
}
