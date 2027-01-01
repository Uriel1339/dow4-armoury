using Assets.Code.Entities;
using UnityEngine;

namespace DoW4.Armoury;

/// <summary>
/// Which helmet of a mix (Mix) a trooper wears in a battle: the one his squad's living members have least of, so a squad of
/// five with five helmets shows them all, and the next squad starts one further on. He keeps it until the battle ends. A
/// weapon bought in the battle gives the squad new models: each takes the helmet of the one that stood where it stands (Dec
/// 30, Andreas's pictures: the game lists them in another order), a sergeant the sergeant's. A reinforcement gets what the
/// squad lost. A sergeant chooses from his own list (BattleRecipes.Find), and counts as one of the squad.
/// </summary>
internal static class BattleMix
{
  sealed record Spot(int Entity, bool Sergeant, Vector2 At, string Helmet);

  /// <summary>Entity -> the helmet it got.</summary>
  static readonly Dictionary<int, string> Got = new();
  /// <summary>Squad -> where its order starts.</summary>
  static readonly Dictionary<int, int> Start = new();
  /// <summary>Squad -> who stood where with which helmet, before the models that are new now.</summary>
  static readonly Dictionary<int, List<Spot>> Spots = new();
  static readonly HashSet<int> Sergeants = new();
  /// <summary>Scheme and unit type -> squads (or models without one) so far.</summary>
  static readonly Dictionary<string, int> Counter = new();
  static int _logged;

  internal static void Clear()
  {
    Got.Clear();
    Start.Clear();
    Spots.Clear();
    Sergeants.Clear();
    Counter.Clear();
    _logged = 0;
  }

  /// <summary>Who stands where with which helmet in each mixed squad, for the models that take their places later. Before new
  /// models are looked at; a squad with one of them in it already is left as it was.</summary>
  internal static void Remember()
  {
    foreach (var squad in Start.Keys)
    {
      if (Living(squad) is { } living && living.All(Got.ContainsKey))
      {
        Spots[squad] = living.Where(m => PlaceOf(m) != null).Select(m => new Spot(m, Sergeants.Contains(m), PlaceOf(m)!.Value, Got[m])).ToList();
      }
    }
  }

  internal static int Choose(int entity, string unit, bool sergeant, List<Pick> helmets)
  {
    if (sergeant)
    {
      Sergeants.Add(entity);
    }
    if (Got.TryGetValue(entity, out var had) && helmets.FindIndex(h => h.Pack == had) is var k && k >= 0)
    {
      return k;
    }
    var squad = SquadOf(entity);
    int first;
    if (squad is not { } s)
    {
      first = Next(unit);
    }
    else if (!Start.TryGetValue(s, out first))
    {
      Start[s] = first = Next(unit);
    }
    first %= helmets.Count;
    var best = first;
    var how = "";
    if (squad is { } sq && Living(sq) is { } living)
    {
      var counts = helmets.Select(h => living.Count(m => m != entity && Got.TryGetValue(m, out var p) && p == h.Pack)).ToArray();
      for (var i = 0; i < helmets.Count; i++)
      {
        var at = (first + i) % helmets.Count;
        if (counts[at] < counts[best])
        {
          best = at;
        }
      }
      if (Before(sq, entity, living) is { } spot)
      {
        Spots[sq].Remove(spot);
        if (helmets.FindIndex(h => h.Pack == spot.Helmet) is var was && was >= 0)
        {
          best = was;
          how = $", as model {spot.Entity} before it";
        }
      }
    }
    Got[entity] = helmets[best].Pack;
    if (_logged++ < 40)
    {
      Plugin.Logger.LogInfo($"Armoury: battle: mixed helmets: {unit} model {entity}, squad {squad?.ToString() ?? "not known"}: {helmets[best].Pack} ({best + 1} of {helmets.Count}{how})");
    }
    return best;
  }

  /// <summary>The gone model a new one stands in for: new and gone ones paired nearest first, sergeants with sergeants, both
  /// groups around their own middle when there are as many of each (the squad may have walked on since the last look).</summary>
  static Spot? Before(int squad, int entity, List<int> living)
  {
    if (!Spots.TryGetValue(squad, out var spots))
    {
      return null;
    }
    var gone = spots.Where(x => !living.Contains(x.Entity)).ToList();
    var fresh = living.Where(m => m == entity || !Got.ContainsKey(m)).Select(m => (Id: m, At: PlaceOf(m))).Where(x => x.At != null)
      .Select(x => (x.Id, At: x.At!.Value, Sergeant: IsSergeant(x.Id))).ToList();
    if (gone.Count == 0 || fresh.All(x => x.Id != entity))
    {
      return null;
    }
    var shift = Vector2.zero;
    if (gone.Count == fresh.Count)
    {
      foreach (var x in fresh)
      {
        shift += x.At;
      }
      foreach (var x in gone)
      {
        shift -= x.At;
      }
      shift /= gone.Count;
    }
    foreach (var (_, id, spot) in fresh.SelectMany(f => gone.Where(g => g.Sergeant == f.Sergeant).Select(g => (Far: (f.At - g.At - shift).sqrMagnitude, f.Id, Spot: g))).OrderBy(x => x.Far).ToList())
    {
      if (!gone.Contains(spot) || fresh.All(x => x.Id != id))
      {
        continue;
      }
      if (id == entity)
      {
        return spot;
      }
      gone.Remove(spot);
      fresh.RemoveAll(x => x.Id == id);
    }
    return null;
  }

  /// <summary>A model of the squad by its descriptor's name, also one not looked at yet.</summary>
  static bool IsSergeant(int entity) =>
    Sergeants.Contains(entity) || !Got.ContainsKey(entity) && BattleUnits.NameOf(entity) is { } name && Picks.IsSergeant(name) && Sergeants.Add(entity);

  /// <summary>Where a model stands on the battle's map; null while it has no place.</summary>
  static Vector2? PlaceOf(int entity)
  {
    try
    {
      if (VisualPuppetResolverService.Instance?.EntityService?._game?.BattleView?.SpatialSystemActor is { } sp && sp.HasSpatialModel(entity, out var id)
        && sp.GetSpatialModelActor(id) is { } actor)
      {
        var p = actor.Position;
        return new Vector2(p.X, p.Y);
      }
    }
    catch (Exception)
    {
    }
    return null;
  }

  static int Next(string unit)
  {
    Counter.TryGetValue(unit, out var c);
    Counter[unit] = c + 1;
    return c;
  }

  static KingArt.BattleLib.Actors.UnitSystemActor? Units => VisualPuppetResolverService.Instance?.EntityService?._game?.BattleView?.UnitSystemActor;

  /// <summary>Dev bridge "battle mix": each squad's members in the game's order, with their helmets.</summary>
  internal static string Describe() => Start.Count == 0 ? "no mixed squad" : string.Join("\n", Start.Keys.Select(s =>
    $"squad {s}: " + string.Join(", ", (Living(s) ?? new List<int>()).Select(m => $"{m} {(Got.TryGetValue(m, out var p) ? p : "-")}"))));

  static int? SquadOf(int model)
  {
    try
    {
      return Units is { } us && us.TryGetUnitEntityId(model, out var u) && u > 0 ? u : null;
    }
    catch (Exception)
    {
      return null;
    }
  }

  /// <summary>The squad's members as the game lists them now; null when it lists none (still spawning).</summary>
  static List<int>? Living(int squad)
  {
    try
    {
      if (Units is { } us && us.IsUnit(squad, out var id) && us.GetUnitActor(id)?.MemberIds is { Count: > 0 } ids)
      {
        var list = new List<int>();
        for (var i = 0; i < ids.Count; i++)
        {
          list.Add(ids[i]);
        }
        return list;
      }
    }
    catch (Exception)
    {
    }
    return null;
  }
}
