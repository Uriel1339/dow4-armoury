using KingArt.Dow.ArmyPainter;
using KingArt.Dow.Pool;
using UnityEngine;
using ScopeTask = Il2CppSystem.Threading.Tasks.Task<KingArt.Dow.ArmyPainter.ArmyPainterModelBakerScope>;

namespace DoW4.Armoury;

/// <summary>Where battle pieces get a unit's paint data from ([Battle] PaintData).</summary>
public enum PaintDataFrom
{
  /// <summary>Loaded by the Armoury itself, by the asset id the unit's level of detail entry names (BattleSource).</summary>
  Load,
  /// <summary>Kept from the game's own battle bakes as they draw (BattleKinds.Saw; the way until Dec 25).</summary>
  Seen,
}

/// <summary>
/// The Armoury's own copy of a unit type's paint data in battle (Dec 26): part mask, source material and pattern library,
/// loaded through the game's own loader (ArmyPainterModelBakerScope.Load) by the asset id the unit's entry lists for the
/// level of detail in question. So nothing is copied or kept while a battle loads and the game bakes its units, and
/// the mask is always the one the mesh's texture layout belongs to. One load at a time, on the main thread's own time
/// (asked every frame, never waited for), at most four held, each let go of ten seconds after its last use and at the
/// battle's end. A load that fails is tried three times; then the units that need it stay stock.
/// </summary>
internal static class BattleSource
{
  sealed class Held
  {
    public string Guid = "";
    public BakeInputs? Inputs;
    public ArmyPainterModelBakerScope? Scope;
    public float LastUsed, NextTry, Started;
    public int Tries;
    public bool Failed;
  }

  const int Most = 4;
  /// <summary>Kept this long after its last use: a bake asked for draws on a later frame.</summary>
  const float Settle = 1f;
  const float Idle = 10f;
  const float TooLong = 20f;

  static readonly Dictionary<string, Held> All = new();
  static Held? _loading;
  static ScopeTask? _task;
  /// <summary>Loads nobody waits for any more (the battle ended, or they took too long): disposed when they come in.</summary>
  static readonly List<ScopeTask> Orphans = new();
  internal static int Loads, Released, Failures;

  internal static bool On => Plugin.Cfg.PaintData.Value == PaintDataFrom.Load;

  /// <summary>
  /// The paint data for an entry's level of detail: (data, false) when it is here, (null, false) while it loads (ask
  /// again), (null, true) when it can't be had. maskOnly: a part mask read back before is enough, nothing is loaded.
  /// </summary>
  internal static (BakeInputs? Data, bool Failed) For(ModelLODMeshEntry? e, int lod, bool maskOnly = false)
  {
    var r = Reference(e, lod);
    var guid = r?.AssetGUID ?? "";
    if (r == null || guid == "")
    {
      return (null, true);
    }
    var key = "asset:" + guid;
    if (maskOnly && BattleHide.HasMask(key))
    {
      return (new BakeInputs { MaskKey = key }, false);
    }
    if (!All.TryGetValue(guid, out var h))
    {
      All[guid] = h = new Held { Guid = guid };
    }
    var now = Time.unscaledTime;
    if (h.Inputs != null)
    {
      if (h.Scope != null && !h.Scope.WasCollected && h.Inputs.Data != null && !h.Inputs.Data.WasCollected)
      {
        h.LastUsed = now;
        return (h.Inputs, false);
      }
      LetGo(h);
    }
    if (h.Failed)
    {
      return (null, true);
    }
    if (_loading != null || now < h.NextTry || !Room(now))
    {
      return (null, false);
    }
    try
    {
      h.Started = now;
      _task = ArmyPainterModelBakerScope.Load(new AssetReferenceArmyPainter(guid) { _lod = r._lod, _byteSize = r._byteSize })
        ?? throw new InvalidOperationException("no load task");
      _loading = h;
    }
    catch (Exception ex)
    {
      _task = null;
      Fail(h, ex.Message);
    }
    return (null, h.Failed);
  }

  /// <summary>The entry's asset reference for a level: the one of the highest level that isn't past it; where several say
  /// the same (or none says any), the one at the level's own place in the list.</summary>
  static AssetReferenceArmyPainter? Reference(ModelLODMeshEntry? e, int lod)
  {
    var refs = e?._materials;
    if (refs == null || refs.Length == 0)
    {
      return null;
    }
    AssetReferenceArmyPainter? best = null;
    int bestLod = int.MinValue, bestOff = int.MaxValue;
    for (var i = 0; i < refs.Length; i++)
    {
      if (refs[i] is not { } r || string.IsNullOrEmpty(r.AssetGUID))
      {
        continue;
      }
      // past the level: only when there is nothing else, the lowest of them
      var rank = r._lod > lod ? -1000 - r._lod : r._lod;
      var off = Math.Abs(i - lod);
      if (rank > bestLod || (rank == bestLod && off < bestOff))
      {
        (best, bestLod, bestOff) = (r, rank, off);
      }
    }
    return best;
  }

  /// <summary>The asset id of the entry's finest paint data (the one the Painter shows), "" without one.</summary>
  internal static string FirstId(ModelLODMeshEntry? e) => Reference(e, 0)?.AssetGUID ?? "";

  /// <summary>Does the entry name any paint data?</summary>
  internal static bool Has(ModelLODMeshEntry? e) => Reference(e, 0) != null;

  /// <summary>Room for one more: the longest unused one goes when four are held and it is done with.</summary>
  static bool Room(float now)
  {
    var held = All.Values.Where(x => x.Scope != null).OrderBy(x => x.LastUsed).ToList();
    if (held.Count < Most)
    {
      return true;
    }
    if (now - held[0].LastUsed < Settle)
    {
      return false;
    }
    LetGo(held[0]);
    return true;
  }

  /// <summary>Every frame: the load asked for taken in, the ones nobody used for a while let go of.</summary>
  internal static void Tick()
  {
    for (var i = Orphans.Count - 1; i >= 0; i--)
    {
      if (Orphans[i].IsCompleted)
      {
        var t = Orphans[i];
        Orphans.RemoveAt(i);
        try
        {
          if (!t.IsFaulted && !t.IsCanceled)
          {
            t.Result?.Dispose();
          }
        }
        catch (Exception)
        {
        }
      }
    }
    var now = Time.unscaledTime;
    if (_loading is { } h && _task is { } task)
    {
      try
      {
        if (task.IsCompleted)
        {
          _loading = null;
          _task = null;
          if (task.IsFaulted || task.IsCanceled)
          {
            Fail(h, task.IsFaulted ? task.Exception?.Message ?? "faulted" : "cancelled");
          }
          else
          {
            Take(h, task.Result, now);
          }
        }
        else if (now - h.Started > TooLong)
        {
          Orphans.Add(task);
          _loading = null;
          _task = null;
          Fail(h, $"not loaded after {TooLong:F0} s");
        }
      }
      catch (Exception e)
      {
        _loading = null;
        _task = null;
        Fail(h, e.Message);
      }
    }
    if (All.Count > 0)
    {
      foreach (var x in All.Values)
      {
        if (x.Scope != null && now - x.LastUsed > Idle)
        {
          LetGo(x);
        }
      }
    }
  }

  static void Take(Held h, ArmyPainterModelBakerScope? scope, float now)
  {
    var md = scope?._modelData;
    var lib = scope?._library;
    if (scope == null || md == null || lib == null || md._regionMaskTexture == null || md._material == null)
    {
      try
      {
        scope?.Dispose();
      }
      catch (Exception)
      {
      }
      Fail(h, "incomplete (no model data, library, part mask or material)");
      return;
    }
    var lr = md._library;
    var cul = md._culling;
    h.Scope = scope;
    h.LastUsed = now;
    h.Inputs = new BakeInputs
    {
      Name = md.name ?? "", MaskKey = "asset:" + h.Guid, Data = md, Lib = lib, LastSeen = now,
      Apply = d =>
      {
        d._library = lr;
        d._culling = cul;
      },
    };
    Loads++;
    var mb = (BattleBudget.Bytes(md._regionMaskTexture) + BattleBudget.Bytes(md._effectMaskTexture) + BattleBudget.Bytes(md._meshDataTexture)) / 1048576;
    Plugin.Logger.LogInfo($"Armoury: battle paint data {h.Inputs.Name} loaded in {(now - h.Started) * 1000f:F0} ms (maps {mb} MB, part mask {md._regionMaskTexture.width}x{md._regionMaskTexture.height})");
  }

  static void Fail(Held h, string why)
  {
    h.Tries++;
    h.NextTry = Time.unscaledTime + 2f * h.Tries;
    h.Failed = h.Tries >= 3;
    Failures++;
    if (h.Failed)
    {
      Plugin.Logger.LogWarning($"Armoury: battle paint data {h.Guid} can't be loaded, its units stay stock: {why}");
    }
  }

  static void LetGo(Held h)
  {
    var scope = h.Scope;
    h.Scope = null;
    h.Inputs = null;
    if (scope == null)
    {
      return;
    }
    Released++;
    try
    {
      if (!scope.WasCollected)
      {
        scope.Dispose();
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Armoury: battle paint data not let go of cleanly: " + e.Message);
    }
  }

  /// <summary>The battle ended or pieces went off (after the kinds' bakes were released): everything goes, failures are
  /// forgotten.</summary>
  internal static void Clear()
  {
    foreach (var h in All.Values)
    {
      LetGo(h);
    }
    All.Clear();
    if (_task != null)
    {
      Orphans.Add(_task);
    }
    _task = null;
    _loading = null;
  }

  internal static string Describe() =>
    $"paint data ({Plugin.Cfg.PaintData.Value}): {All.Values.Count(x => x.Scope != null)} held ({string.Join(", ", All.Values.Where(x => x.Inputs != null).Select(x => x.Inputs!.Name))}), "
    + $"{(_loading != null ? "1 loading, " : "")}{Loads} loaded, {Released} let go, {Failures} failed tries";
}
