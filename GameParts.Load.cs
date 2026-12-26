using Il2CppInterop.Runtime;
using KingArt.Data;
using KingArt.Dow.ArmyPainter;
using KingArt.Dow.Pool;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using Object = UnityEngine.Object;

namespace DoW4.Armoury;

/// <summary>
/// Buzzsnap's model loaded by the Armoury itself (Dec 26, Andreas: "make it so you don't have to load buzzsnap first"):
/// when his group is opened, a piece is clicked or a saved pick needs one and no copy is kept yet. Through the game's own
/// asset loading, over a few frames: his unit's puppet prefab, then per skin its nearest mesh and its paint data. One
/// copy of him is made and gone again within a frame (never drawn, his scripts taken off before they wake), read as the
/// model on show would be, and everything loaded is let go of. The unit on show isn't touched.
/// </summary>
internal static partial class GameParts
{
  /// <summary>What ReadPieces reads from: the model on show, or the copy made here.</summary>
  sealed record Source(Transform Model, List<(SkinnedMeshRenderer R, ArmyPainterModelData Data)> Skins, string[] Types, string[]? Parts,
    Func<SkinnedMeshRenderer, Func<Vector2, (int Part, int Material)>?> Pairs);

  /// <summary>One skin of his prefab: its number in the prefab's list, its mesh and paint data on their way.</summary>
  sealed class Coming
  {
    public int Entry;
    public AssetReferenceGameObject MeshRef = null!;
    public AssetReferenceArmyPainter PaintRef = null!;
    public AsyncOperationHandle<GameObject> Mesh = null!;
    public AsyncOperationHandle<ArmyPainterModelData> Paint = null!;
  }

  const float LoadTime = 30f;
  const int LoadTries = 2;

  static AssetReferenceGameObject? _prefabRef;
  static AsyncOperationHandle<GameObject>? _prefab;
  static List<Coming>? _coming;
  static string[]? _partsOf;
  static bool _wanted;
  static float _loadFrom;
  static float _loadNext;
  static int _loadFails;

  /// <summary>His pieces are on their way (the panel's "loading").</summary>
  internal static bool PiecesLoading => _wanted;

  /// <summary>Loading them didn't work (a click on one tries again).</summary>
  internal static bool PiecesFailed => !_wanted && _loadFails >= LoadTries;

  internal static bool IsPiece(string id) => PieceOf(id) != null;

  /// <summary>His pieces are asked for: loaded unless all are here or it failed before (again: try all the same).</summary>
  internal static void WantPieces(bool again = false)
  {
    if (again && !_wanted)
    {
      _loadFails = 0;
    }
    if (_wanted || _loadFails >= LoadTries || !Panel.Knows(OrkGroup) || Pieces.All(p => Captured(p.Id) && !_old.Contains(p.Id)))
    {
      return;
    }
    _wanted = true;
    _loadFrom = Time.unscaledTime;
  }

  /// <summary>Kept copies of another game version: used, and read again when his model is loaded or shown.</summary>
  static readonly HashSet<string> _old = new();

  /// <summary>Every frame while his pieces are wanted.</summary>
  static void LoadTick()
  {
    if (!_wanted || Time.unscaledTime < _loadNext)
    {
      return;
    }
    try
    {
      // The material type names are the Ork library's: read while an Ork is on show (the pieces go on no other unit).
      var arch = Arch(Picks.Archetype());
      if (Time.unscaledTime - _loadFrom > LoadTime)
      {
        throw new InvalidOperationException($"not loaded after {LoadTime:F0} s");
      }
      if (!SceneHooks.PainterOpen || arch != "" && !arch.StartsWith("ork_", StringComparison.Ordinal))
      {
        // Left the Orks: let go; asked again when needed.
        LoadDone();
        return;
      }
      if (_prefab == null)
      {
        var (config, guid) = BuzzsnapUnit() ?? throw new InvalidOperationException("no unit data for " + Buzzsnap);
        _partsOf = Hide.Strings(config.BodyPartMapping) ?? throw new InvalidOperationException("no part list for " + Buzzsnap);
        // A reference of our own: the game's may be loaded already, and one reference loads once.
        _prefabRef = new AssetReferenceGameObject(guid);
        _prefab = _prefabRef.LoadAssetAsync();
        return;
      }
      if (!_prefab.IsDone)
      {
        return;
      }
      var prefab = Loaded(_prefab, "his model");
      if (_coming == null)
      {
        var entries = prefab.GetComponentInChildren<ModelLODController>(true)?._entries;
        _coming = new List<Coming>();
        for (var i = 0; entries != null && i < entries.Length; i++)
        {
          var e = entries[i];
          if (e?._renderer == null || e._renderer.TryCast<SkinnedMeshRenderer>() == null || e._prefabs is not { Length: > 0 } meshes || e._materials is not { Length: > 0 } paints
            || string.IsNullOrEmpty(meshes[0]?.AssetGUID) || string.IsNullOrEmpty(paints[0]?.AssetGUID))
          {
            continue;
          }
          var c = new Coming
          {
            Entry = i,
            MeshRef = new AssetReferenceGameObject(meshes[0].AssetGUID),
            PaintRef = new AssetReferenceArmyPainter(paints[0].AssetGUID) { _lod = paints[0]._lod, _byteSize = paints[0]._byteSize },
          };
          _coming.Add(c);
          c.Mesh = c.MeshRef.LoadAssetAsync();
          c.Paint = c.PaintRef.LoadAssetAsync();
        }
        if (_coming.Count == 0)
        {
          throw new InvalidOperationException("no skins in his model");
        }
        return;
      }
      var types = Mounts.TypeNames();
      if (_coming.Any(c => !c.Mesh.IsDone || !c.Paint.IsDone) || types.Length == 0)
      {
        return;
      }
      var note = ReadLoaded(prefab, types);
      Plugin.Logger.LogInfo($"Armoury: Buzzsnap's model loaded for his pieces ({(Time.unscaledTime - _loadFrom) * 1000f:F0} ms, the unit on show untouched); {(note == "" ? "read before" : note)}");
      _loadFails = 0;
      _old.Clear();
      LoadDone();
    }
    catch (Exception e)
    {
      _loadFails++;
      Plugin.Logger.LogWarning($"Armoury: Buzzsnap's pieces not loaded ({_loadFails} of {LoadTries}): {e.Message}");
      LoadDone();
      if (_loadFails < LoadTries)
      {
        _wanted = true;
        _loadFrom = _loadNext = Time.unscaledTime + 1f;
      }
    }
  }

  static T Loaded<T>(AsyncOperationHandle<T> h, string what) where T : Object =>
    h.Status == AsyncOperationStatus.Succeeded && h.Result is { } r && !r.WasCollected ? r : throw new InvalidOperationException(what + " didn't load");

  /// <summary>Everything loaded let go of; nothing wanted.</summary>
  static void LoadDone()
  {
    var refs = new List<AssetReference?>();
    if (_coming != null)
    {
      foreach (var c in _coming)
      {
        refs.Add(c.MeshRef);
        refs.Add(c.PaintRef);
      }
    }
    refs.Add(_prefabRef);
    foreach (var r in refs)
    {
      try
      {
        if (r != null && r.IsValid())
        {
          r.ReleaseAsset();
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Armoury: a part of Buzzsnap's model not let go of cleanly: " + e.Message);
      }
    }
    _coming = null;
    _prefab = null;
    _prefabRef = null;
    _partsOf = null;
    _wanted = false;
    Panel.Refresh();
  }

  /// <summary>His unit's Painter archetype and model: the entry the Painter shows as his archetype. Heroes are vehicles
  /// in the game's data (vehicle_ork_wurrboyuniq_base), so those come first, then the infantry.</summary>
  static (ArmyPainterArchetypeConfig Config, string Guid)? BuzzsnapUnit()
  {
    static (ArmyPainterArchetypeConfig, string)? Is(ArmyPainterArchetypeConfig? config, string? guid) =>
      config != null && Arch(config.Identifier ?? "") == Buzzsnap && !string.IsNullOrEmpty(guid) ? (config, guid) : null;

    foreach (var e in AbstractScriptableData<VehicleData>.AllEntries())
    {
      if (e != null && Is(e.ArmyPainterArchetypeConfig, e.PuppetPrefab?.AssetGUID) is { } v)
      {
        return v;
      }
    }
    foreach (var e in AbstractScriptableData<ModelData>.AllEntries())
    {
      if (e != null && Is(e.ArmyPainterArchetypeConfig, e.PuppetPrefab?.AssetGUID) is { } m)
      {
        return m;
      }
    }
    return null;
  }

  /// <summary>A copy of him made, read and gone again before the frame is drawn.</summary>
  static string ReadLoaded(GameObject prefab, string[] types)
  {
    var holder = new GameObject("ArmouryRead");
    try
    {
      // Inactive: nothing of his wakes before his scripts are off.
      holder.SetActive(false);
      var him = Object.Instantiate(prefab, holder.transform).Cast<GameObject>();
      him.SetActive(true);
      var entries = him.GetComponentInChildren<ModelLODController>(true)?._entries ?? throw new InvalidOperationException("no skins on his copy");
      var skins = new List<(SkinnedMeshRenderer R, ArmyPainterModelData Data)>();
      foreach (var c in _coming!)
      {
        var r = entries[c.Entry]._renderer.Cast<SkinnedMeshRenderer>();
        var mesh = Loaded(c.Mesh, "his mesh").GetComponentInChildren<SkinnedMeshRenderer>(true)?.sharedMesh ?? throw new InvalidOperationException("no mesh in his model's part");
        var paint = Loaded(c.Paint, "his paint data");
        if (paint._regionMaskTexture == null)
        {
          throw new InvalidOperationException("no part map in his paint data");
        }
        r.sharedMesh = mesh;
        r.forceRenderingOff = true;
        skins.Add((r, paint));
      }
      foreach (var s in him.GetComponentsInChildren(Il2CppType.Of<MonoBehaviour>(), true))
      {
        Object.DestroyImmediate(s);
      }
      holder.SetActive(true);
      // The game strips its models' bones (Mounts.Skeleton); the skins get theirs back with their meshes on.
      var animator = him.GetComponentInChildren<Animator>(true) ?? throw new InvalidOperationException("no animator on his copy");
      if (!animator.hasTransformHierarchy)
      {
        AnimatorUtility.DeoptimizeTransformHierarchy(animator.gameObject);
      }
      if (skins.FirstOrDefault(s => s.R.bones is not { Length: > 0 }).R is { } bare)
      {
        throw new InvalidOperationException($"no bones on his copy ({bare.name})");
      }
      var pairs = skins.ToDictionary(s => s.R.Pointer, s => Hide.PairsIn(s.Data._regionMaskTexture));
      return ReadPieces(new Source(him.transform, skins, types, _partsOf, r => pairs.TryGetValue(r.Pointer, out var p) ? p : null), false);
    }
    finally
    {
      holder.SetActive(false);
      Object.Destroy(holder);
    }
  }
}
