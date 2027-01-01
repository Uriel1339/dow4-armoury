using Assets.Code.ArmyPainter.Serialization;
using UnityEngine;

namespace DoW4.Armoury;

/// <summary>
/// Part numbers across a whole unit (Dec 31, CommissarMoth and Andreas: an Inquisitor helmet on the troopers and a
/// Marshal head on the sergeant took each other's colours, whatever the "On" buttons said). A colour goes to a part
/// number of the unit type, not to one model, but a piece only kept clear of the numbers on the model on show: the
/// sergeant's head got the number the troopers' helmet had. Now a piece keeps clear of every other piece on the unit's
/// models; the same piece has one number on all of them, so one colour goes for all its copies. Schemes made before are
/// sorted out when they are edited (Separate): a piece that shared a number gets its own, with the colours it showed.
/// </summary>
internal static partial class Picks
{
  /// <summary>Every pick of a list, each helmet of a mix and the heads under them included.</summary>
  static IEnumerable<Pick> Every(List<Pick> list) => list.SelectMany(p => p.Mix == null ? new[] { p } : p.Mix.Prepend(p)).Where(p => p.Pack != Mix.Standard);

  /// <summary>The picks of all models of a key's unit type in its scheme.</summary>
  static List<(string Key, Pick Pick)> OfUnit(string key)
  {
    var unit = UnitOf(key);
    return All.Where(kv => kv.Key == unit || kv.Key.StartsWith(unit + "|", StringComparison.Ordinal))
      .SelectMany(kv => Every(kv.Value).Select(p => (kv.Key, p))).ToList();
  }

  /// <summary>The numbers this piece has on the unit's models, and the ones other pieces have there.</summary>
  internal static (HashSet<int> Mine, HashSet<int> Others) Numbers(string packId)
  {
    var mine = new HashSet<int>();
    var others = new HashSet<int>();
    if (Key == "")
    {
      return (mine, others);
    }
    foreach (var p in OfUnit(Key).Select(x => x.Pick).Concat(OnShow.Values.SelectMany(p => Every(new List<Pick> { p }))))
    {
      if (p.N is { } n)
      {
        (p.Pack == packId ? mine : others).Add(n);
      }
    }
    return (mine, others);
  }

  /// <summary>Twice a second while a scheme is edited: two different pieces of the unit on show with one number get a number
  /// each, and the scheme's styles on the shared one go on both. True when something changed.</summary>
  internal static bool Separate()
  {
    var vm = PainterHooks.Painter;
    if (Key == "" || _editing == "" || SchemeOf(Key) != _editing || vm?.InEditMode != true || vm._workingScheme is not { } data)
    {
      return false;
    }
    var picks = OfUnit(Key);
    var shared = picks.Where(x => x.Pick.N != null).GroupBy(x => x.Pick.N!.Value).Where(g => g.Select(x => x.Pick.Pack).Distinct().Count() > 1).ToList();
    if (shared.Count == 0 || !data.TryGetArchetypeData(Archetype(), out var unit) || unit?.AdvancedTargets is not { } targets)
    {
      return false;
    }
    var used = picks.Where(x => x.Pick.N != null).Select(x => x.Pick.N!.Value).Concat(Mounts.List.Where(m => m.Alive && m.N >= 0).Select(m => m.N)).ToHashSet();
    var free = PartNumbers.Free().Where(p => !used.Contains(p)).ToList();
    var names = Mounts.TypeNames();
    var any = false;
    foreach (var group in shared)
    {
      var from = group.Key;
      foreach (var pack in group.GroupBy(x => x.Pick.Pack).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Skip(1).Select(g => g.Key))
      {
        if (free.Count == 0)
        {
          if (Told.Add(UnitOf(Key) + "|no number left"))
          {
            Plugin.Logger.LogInfo($"Armoury: {UnitOf(Key)} has more different pieces than free part numbers, {pack} keeps sharing {from}'s colours");
          }
          return any;
        }
        if (!Ready(pack))
        {
          // read on the side: the next round
          continue;
        }
        var to = free[0];
        free.RemoveAt(0);
        var types = Get(pack).TypesOf(names, null).ToHashSet();
        var styles = 0;
        for (var i = 0; i < targets.Count; i++)
        {
          if (targets[i]?.TargetList is not { } list)
          {
            continue;
          }
          for (var k = list.Count - 1; k >= 0; k--)
          {
            var p = list[k];
            if (p.x == from && types.Contains(p.y) && !list.Contains(new Vector2Int(to, p.y)))
            {
              list.Add(new Vector2Int(to, p.y));
              styles++;
            }
          }
        }
        foreach (var (_, pick) in picks.Where(x => x.Pick.Pack == pack && x.Pick.N == from))
        {
          pick.N = to;
        }
        foreach (var p in OnShow.Values.SelectMany(p => Every(new List<Pick> { p })).Where(p => p.Pack == pack && p.N == from))
        {
          p.N = to;
        }
        foreach (var m in Mounts.List.Where(m => m.Alive && m.Pack.Id == pack && m.N == from))
        {
          m.N = to;
        }
        BattleRecipes.Renumber(_editing, Archetype(), pack, from, to);
        any = true;
        Plugin.Logger.LogInfo($"Armoury: {pack} on {UnitOf(Key)} shared part number {from} with another piece, has {to} now ({styles} style(s) copied)");
      }
    }
    if (!any)
    {
      return false;
    }
    Save();
    BattleRecipes.Resign(_editing, Archetype(), key => All.TryGetValue(key, out var l) ? l : null);
    try
    {
      vm.AdvancedModule?.SlotsModule?.RefreshSlotsToArchetype();
      vm.SetPreviewDirty();
      Mounts.Scene?.SetBakerDirty();
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Armoury: refresh after new part numbers: " + e.Message);
    }
    return true;
  }
}
