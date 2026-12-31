using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.BattleLib.Factions;
using KingArt.Dow.ArmyPainter;
using KingArt.Rendering.DecalBaker;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoW4.Armoury;

/// <summary>
/// What battle units of one kind share (Dec 23, battle support): a kind is one recipe piece on one scheme slot and unit
/// type. Its render meshes per level of detail (the pack's LOD0-5.glb, read when a unit first needs that level; the
/// textures are the same for all), and its look: the piece baked once with the scheme's modifier list for that slot
/// (ModelLODFactory.GetSchemeModifiers, the list the game bakes the unit with), as the Painter bakes it (Bake.Run). Every
/// unit of the kind draws the same meshes and material.
/// </summary>
internal sealed class BattleKind
{
  public string Key = "";
  public RecipePiece R = null!;
  public Pack Pack = null!;
  /// <summary>The Painter-side object the bake code works on (not in Mounts.List, never drawn: its renderer is off).</summary>
  public Mounted M = null!;
  public ModelSchemeID Slot = null!;
  public string SlotText = "";
  public Material[]? Mats;
  public bool Failed;
  /// <summary>Asked to be painted (BattleUnits.Work does it).</summary>
  public bool Queued;
  public string Note = "";
  public int Tries;
  public float NextTry;
  public double BakeMs;
  /// <summary>Bakes that threw (three at most), the frame its look is read back at (0: not) and how often that was
  /// empty.</summary>
  public int Errors, CheckAt, Blank;
  /// <summary>A bake threw half way: what it made goes before the next try (not at once: its draw may still be due).</summary>
  public bool Leftovers;
  /// <summary>The recipe's bindposes as a short text (meshes are shared per pack, bindposes and level).</summary>
  public string Binds = "";
  /// <summary>When it was baked (0: not), and its textures after Shrink.</summary>
  public float BakedAt;
  public List<RenderTexture>? Small;
  /// <summary>The asset ids of the unit's LOD0 paint data, one per mesh entry: Freehand keeps a piece's paint under them
  /// (PieceParts.PaintUnits).</summary>
  public string[] UnitIds = Array.Empty<string>();
}

/// <summary>What battle bakes of one model data name ("spm_intercessor_LOD3") hand on to our bakes and hide copies
/// (BattleKinds.Saw): one per name, updated by each bake of that name.</summary>
internal sealed class BakeInputs
{
  public string Name = "";
  /// <summary>What its part mask is kept under once read back (BattleHide).</summary>
  public string MaskKey = "";
  public ArmyPainterModelData? Data;
  public ArmyPainterResourceLibrary Lib = null!;
  /// <summary>A copy of the unit's source material, without the three textures our bakes always set (so it doesn't keep
  /// the unit's own textures loaded).</summary>
  public Material? Source;
  public Action<ArmyPainterModelData>? Apply;
  /// <summary>The name's part mask copy (BattleKinds.MaskRts: not owned here, never released by a bake).</summary>
  public Texture? MaskCopy;
  public float LastSeen;

  internal void Drop()
  {
    if (Source != null && !Source.WasCollected)
    {
      Object.Destroy(Source);
    }
    Source = null;
  }
}

internal static class BattleKinds
{
  internal static readonly Dictionary<string, BattleKind> All = new();
  /// <summary>Render meshes per pack, bindposes and level (shared by the kinds of every scheme).</summary>
  static readonly Dictionary<string, Mesh> Meshes = new();
  /// <summary>LOD files read on a worker thread, by path (null: missing or unreadable).</summary>
  static readonly Dictionary<string, Task<GlbMesh?>> Reading = new();
  static readonly Dictionary<string, GlbMesh?> Read = new();
  /// <summary>Battle bakers' model data and library by the render texture they bake (ArmyPainterModelBakerScope), from
  /// RenderCallback: the unit's own data for a renderer's texture (its part mask, its source material, its library).</summary>
  internal static readonly Dictionary<IntPtr, BakeInputs> Seen = new();
  /// <summary>The same by the textures the bake fills and by the model data's name ("spm_infiltrator_LOD3", also the name of
  /// the unit's battle material): Dec 23, a battle entry's render texture wasn't among the bakes seen.</summary>
  static readonly Dictionary<IntPtr, BakeInputs> SeenTex = new();
  static readonly Dictionary<string, BakeInputs> SeenName = new();

  /// <summary>
  /// From the bake hook (battle bakes, not the Painter's): what battle bakes of this model data name need, kept now
  /// (Dec 23: the battle's model data is gone soon after it baked): its library, a copy of its source material, the
  /// library reference and tile culling, and (for a unit type whose pieces hide parts) a copy of its part mask drawn by
  /// the bake's own command buffer. One entry per name, updated in place: no graphics memory per bake (Dec 23, 17:08:
  /// the PC hung during a battle's load with the build that made a mask copy per bake and released the one before it
  /// while the bake's command buffer could still draw into it). Nothing in a multiplayer battle that stays stock.
  /// </summary>
  internal static void Saw(ArmyPainterModelBaker baker, ArmyPainterModelData md, ArmyPainterResourceLibrary lib, UnityEngine.Rendering.CommandBuffer? cmd)
  {
    var name = md.name ?? "";
    if (name == "" || name.StartsWith("Armoury_", StringComparison.Ordinal) || SceneHooks.PainterOpen || StockNow())
    {
      return;
    }
    if (!SeenName.TryGetValue(name, out var b))
    {
      b = new BakeInputs { Name = name, MaskKey = name };
      SeenName[name] = b;
      Trim();
    }
    if (b.Data == null || b.Data.WasCollected || b.Data.Pointer != md.Pointer || b.Lib == null || b.Lib.WasCollected || b.Lib.Pointer != lib.Pointer)
    {
      b.Data = md;
      b.Lib = lib;
      var lr = md._library;
      var cul = md._culling;
      b.Apply = d =>
      {
        d._library = lr;
        d._culling = cul;
      };
    }
    if ((b.Source == null || b.Source.WasCollected) && md._material is { } src)
    {
      b.Source = new Material(src) { name = name + "_armoury_source" };
      KeptAssets.Keep(b.Source);
      foreach (var prop in TexProps)
      {
        if (b.Source.HasProperty(prop))
        {
          b.Source.SetTexture(prop, null);
        }
      }
    }
    if (b.MaskCopy == null || b.MaskCopy.WasCollected)
    {
      b.MaskCopy = MaskCopy(name, md, cmd);
    }
    b.LastSeen = Time.unscaledTime;
    Keys(baker, b);
  }

  /// <summary>A multiplayer battle (or the dev "pretend") that stays stock, as Plugin.BattleStock says but without
  /// touching the crash guard's file (the bake hook runs while the battle loads).</summary>
  static bool StockNow()
  {
    var multiplayer = false;
    try
    {
      multiplayer = KingArt.BattleLib.Battle.IsMultiplayerGame;
    }
    catch (Exception)
    {
    }
    return (multiplayer || DoW4.Shared.MultiplayerMenu.Pretend) && !(Plugin.Cfg.Multiplayer.Value && !Plugin.MpGuard.Safe);
  }

  /// <summary>Part mask copies by model data name: made once (at that name's first bake that wants one), never drawn into
  /// again, released on the main thread after the hide build read it back (MaskRead) or at "battle reset". A null value:
  /// refused or already read, so none is made again.</summary>
  static readonly Dictionary<string, Texture?> MaskRts = new();

  /// <summary>The name's part mask copy, drawn by the bake's own command buffer, when the unit type's pieces hide parts
  /// and its mask isn't read back yet; the one made before when there is one.</summary>
  static Texture? MaskCopy(string name, ArmyPainterModelData md, UnityEngine.Rendering.CommandBuffer? cmd)
  {
    if (MaskRts.TryGetValue(name, out var have))
    {
      return have != null && !have.WasCollected ? have : null;
    }
    if (cmd == null || BattleHide.HasMask(name) || md._regionMaskTexture is not { } mask || !BattleHide.WantsMask(name))
    {
      return null;
    }
    if (!BattleBudget.Allow((long)mask.width * mask.height * 4, "a part mask copy", out _))
    {
      MaskRts[name] = null;
      return null;
    }
    // A plain copy (Dec 29): a blit here takes the bake's render targets away and the unit loses its paint.
    var rt = new Texture2D(mask.width, mask.height, mask.graphicsFormat, UnityEngine.Experimental.Rendering.TextureCreationFlags.None) { name = name + "_armoury_mask", filterMode = FilterMode.Point };
    KeptAssets.Keep(rt);
    rt.Apply(false, true);
    cmd.CopyTexture(mask, 0, 0, rt, 0, 0);
    MaskRts[name] = rt;
    return rt;
  }

  /// <summary>Main thread, after the hide build read the name's mask back (the read waited for the copy's draw): its
  /// copy goes, and none is made again.</summary>
  internal static void MaskRead(string name)
  {
    if (MaskRts.TryGetValue(name, out var rt) && rt != null && !rt.WasCollected)
    {
      Object.Destroy(rt);
    }
    MaskRts[name] = null;
    if (SeenName.TryGetValue(name, out var b))
    {
      b.MaskCopy = null;
    }
  }

  /// <summary>The names kept stay under 128: the longest unseen go (their material copies with them).</summary>
  static void Trim()
  {
    if (SeenName.Count <= 128)
    {
      return;
    }
    foreach (var old in SeenName.Values.OrderBy(x => x.LastSeen).Take(SeenName.Count - 96).ToList())
    {
      SeenName.Remove(old.Name);
      old.Drop();
    }
    // the pointer maps only point at entries (managed); they start again
    Seen.Clear();
    SeenTex.Clear();
  }

  /// <summary>The textures our piece bakes hold (BattleBudget): their render targets, position maps and part maps.</summary>
  internal static IEnumerable<Texture> HeldTextures()
  {
    foreach (var k in All.Values)
    {
      var m = k.M;
      var texs = m.Rt?._textures;
      for (var i = 0; texs != null && i < texs.Length; i++)
      {
        if (texs[i] is { } t)
        {
          yield return t;
        }
      }
      if (m.PosRt != null)
      {
        yield return m.PosRt;
      }
      if (m.IdTex != null)
      {
        yield return m.IdTex;
      }
      foreach (var t in k.Small ?? new List<RenderTexture>())
      {
        yield return t;
      }
    }
    foreach (var old in Retired)
    {
      foreach (var t in old.Textures)
      {
        yield return t;
      }
    }
  }

  sealed class Old
  {
    public float At;
    public List<Texture> Textures = new();
    public Action Free = () => { };
  }

  static readonly List<Old> Retired = new();
  internal static int Shrunk;

  /// <summary>Textures already replaced still wait to be let go of: what is held is about to fall.</summary>
  internal static bool Freeing => Retired.Count > 0;

  /// <summary>Painted pieces' textures at most this wide once memory gets short.</summary>
  const int SmallSize = 1024;

  /// <summary>
  /// Memory getting short (Dec 27: past [Battle] MaxTextureMB every unit lost its pieces, about nine painted 2048 pads):
  /// each piece painted a while ago gets its three maps at 1024 and lets go of everything only its bake needed, about
  /// 112 MB down to 16. What it had goes three seconds later: nothing draws with it by then.
  /// </summary>
  internal static void Shrink()
  {
    var now = Time.unscaledTime;
    foreach (var k in All.Values)
    {
      var m = k.M;
      if (k.Small != null || k.Mats == null || k.CheckAt > 0 || k.BakedAt <= 0f || now - k.BakedAt < 2f || m.Rt == null || m.Look == null || m.Look.WasCollected)
      {
        continue;
      }
      var small = new List<RenderTexture>();
      try
      {
        var set = new List<(string Name, RenderTexture Tex)>();
        foreach (var prop in TexProps)
        {
          if (!m.Look.HasProperty(prop) || m.Look.GetTexture(prop)?.TryCast<RenderTexture>() is not { } big)
          {
            continue;
          }
          int w = Math.Min(SmallSize, big.width), h = Math.Min(SmallSize, big.height);
          var rt = new RenderTexture(w, h, 0, big.graphicsFormat)
          {
            name = $"Armoury_small_{k.Pack.Id}{prop}", useMipMap = true, autoGenerateMips = false, filterMode = big.filterMode, anisoLevel = big.anisoLevel, wrapMode = big.wrapMode,
          };
          rt.Create();
          small.Add(rt);
          Graphics.Blit(big, rt);
          rt.GenerateMips();
          set.Add((prop, rt));
        }
        if (set.Count == 0)
        {
          continue;
        }
        foreach (var (name, tex) in set)
        {
          m.Look.SetTexture(name, tex);
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning($"Armoury: battle: smaller textures for {k.Pack.Id}: {e.Message}");
        foreach (var t in small)
        {
          Object.Destroy(t);
        }
        k.BakedAt = 0f;
        continue;
      }
      Cutout.Sync(m);
      Object? pos = m.PosRt, id = m.IdTex, data = m.Data;
      var (bake, baker) = (m.Rt, m.Baker);
      var old = new Old { At = now + 3f };
      var texs = bake._textures;
      for (var i = 0; texs != null && i < texs.Length; i++)
      {
        if (texs[i] is { } t)
        {
          old.Textures.Add(t);
        }
      }
      old.Textures.AddRange(new Texture?[] { m.PosRt, m.IdTex }.Where(t => t != null).Select(t => t!));
      old.Free = () =>
      {
        bake.Dispose();
        baker?.Dispose();
        foreach (var o in new[] { pos, id, data })
        {
          if (o != null && !o.WasCollected)
          {
            Object.Destroy(o);
          }
        }
      };
      Retired.Add(old);
      if (m.Data != null)
      {
        PosMaps.Remove(m.Data.Pointer);
        m.Owned.Remove(m.Data);
      }
      if (m.PosRt != null)
      {
        m.Owned.Remove(m.PosRt);
      }
      if (m.IdTex != null)
      {
        m.Owned.Remove(m.IdTex);
      }
      m.Rt = null;
      m.Baker = null;
      m.Data = null;
      m.PosRt = null;
      m.IdTex = null!;
      m.Owned.AddRange(small);
      k.Small = small;
      // another array: units drawn with an effect's material take the new maps at their next look
      k.Mats = (Material[])k.Mats.Clone();
      Shrunk++;
    }
  }

  /// <summary>What Shrink replaced goes when its time has come (all: the battle is over).</summary>
  internal static void FreeOld(bool all = false)
  {
    foreach (var old in Retired.Where(x => all || Time.unscaledTime >= x.At).ToList())
    {
      Retired.Remove(old);
      try
      {
        old.Free();
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Armoury: battle: letting go of a bake: " + e.Message);
      }
    }
  }

  internal static IEnumerable<Texture> MaskCopies()
  {
    foreach (var rt in MaskRts.Values)
    {
      if (rt != null)
      {
        yield return rt;
      }
    }
  }

  internal static int MeshCount => Meshes.Count(x => x.Value != null);

  static void Keys(ArmyPainterModelBaker baker, BakeInputs b)
  {
    if (Seen.Count > 4096 || SeenTex.Count > 16384)
    {
      // every unit's bake has render textures of its own: over a long session the pointer maps start again
      Seen.Clear();
      SeenTex.Clear();
    }
    if (baker.TryCast<ArmyPainterModelBakerScope>() is { } scope && scope.RenderTexture is { } rt)
    {
      Seen[rt.Pointer] = b;
      var texs = rt._textures;
      for (var i = 0; texs != null && i < texs.Length; i++)
      {
        if (texs[i] is { } t)
        {
          SeenTex[t.Pointer] = b;
        }
      }
    }
  }

  /// <summary>A battle unit's bake inputs: by its entry's render texture, the textures of its own material, that
  /// material's name (the model data's name), else the unit type's model data ("spm_infiltrator_LOD3": a stealthed
  /// Infiltrator draws with another material). Null until its bake has been seen.</summary>
  internal static BakeInputs? DataFor(KingArt.Dow.Pool.ModelLODMeshEntry e, Renderer r, string archetype)
  {
    var rt = e._renderTexture;
    if (rt != null && Seen.TryGetValue(rt.Pointer, out var a))
    {
      return a;
    }
    var mat = e._material ?? r.sharedMaterial;
    if (mat != null)
    {
      foreach (var prop in TexProps)
      {
        if (mat.HasProperty(prop) && mat.GetTexture(prop) is { } t && SeenTex.TryGetValue(t.Pointer, out var b))
        {
          return b;
        }
      }
      if (SeenName.TryGetValue((mat.name ?? "").Replace(" (Instance)", ""), out var c))
      {
        return c;
      }
      var baseTex = mat.HasProperty("_BaseColorMap") ? mat.GetTexture("_BaseColorMap") : null;
      var texName = baseTex != null ? (baseTex.name ?? "").Replace("_BaseColorMap", "") : "";
      if (texName != "" && SeenName.TryGetValue(texName, out var d))
      {
        return d;
      }
    }
    if (archetype != "")
    {
      return SeenName.Where(x => x.Key.StartsWith(archetype + "_LOD", StringComparison.Ordinal)).OrderByDescending(x => x.Key, StringComparer.Ordinal).Select(x => x.Value).FirstOrDefault();
    }
    return null;
  }

  internal static string DescribeSeen() =>
    string.Join(", ", SeenName.Values.Take(16).Select(b => $"{b.Name} (data {(b.Data != null && !b.Data.WasCollected ? "alive" : "gone")}, library {(b.Lib != null && !b.Lib.WasCollected ? "alive" : "gone")}{(b.MaskCopy != null ? ", mask copied" : "")})"));

  static readonly string[] TexProps = { "_BaseColorMap", "_MaskMap", "_NormalMap" };

  /// <summary>Our kinds' position maps by their model data, bound when their bake draws.</summary>
  internal static readonly Dictionary<IntPtr, RenderTexture> PosMaps = new();
  static GameObject? _root;
  internal static int Bakes;
  internal static double BakeMs;

  /// <summary>Holds the kinds' never-drawn objects (made inactive).</summary>
  static Transform Root
  {
    get
    {
      if (_root == null || _root.WasCollected)
      {
        _root = new GameObject("Armoury_battle_kinds");
        _root.SetActive(false);
        Object.DontDestroyOnLoad(_root);
      }
      return _root.transform;
    }
  }

  internal static BattleKind? Get(RecipePiece r, ModelSchemeID slot, string slotText)
  {
    var key = slotText + "|" + KeyOf(r);
    if (All.TryGetValue(key, out var k))
    {
      return k;
    }
    if (!Picks.Ready(r.Pack))
    {
      return null;
    }
    var pack = Picks.Get(r.Pack);
    var go = new GameObject("Armoury_battle_" + r.Pack);
    go.transform.SetParent(Root, false);
    var mr = go.AddComponent<MeshRenderer>();
    mr.enabled = false;
    var m = new Mounted { Pack = pack, MountName = "battle", Go = go, Renderer = mr, N = r.N, Remap = r.Remap, Bone = go.transform, Model = go.transform };
    k = new BattleKind { Key = key, R = r, Pack = pack, M = m, Slot = slot, SlotText = slotText, Binds = Hash(r.Binds) };
    All[key] = k;
    return k;
  }

  /// <summary>A recipe piece's identity for sharing: its pack, paint inputs and placement (its place at rest to 2 mm: the
  /// models of a squad come out a hair apart, and each kind is a bake of its own).</summary>
  static string KeyOf(RecipePiece r) => $"{r.Pack}|{string.Join(",", r.BodyOf)}|{r.N}|{(r.Remap == null ? "" : string.Join(";", r.Remap.OrderBy(x => x.Key).Select(x => x.Key + "=" + x.Value)))}|{Hash(r.Rest, 500f)}|{Hash(r.Binds)}";

  /// <summary>Numbers as a short text; steps: rounded to that many a unit.</summary>
  static string Hash(float[]? f, float steps = 10000f)
  {
    if (f == null)
    {
      return "-";
    }
    unchecked
    {
      var h = 17L;
      foreach (var x in f)
      {
        h = h * 31 + (long)Math.Round(x * steps);
      }
      return h.ToString("x");
    }
  }

  /// <summary>The kind's mesh at a level (or the nearest loaded finer one while it is read); null until LOD0 exists. A
  /// level the pack doesn't ship hands the read on to the next finer one (packs ship LOD0, LOD3 and LOD5: Andreas Dec
  /// 23), so a unit at LOD4 starts LOD3's read instead of waiting on LOD0 until another unit needs LOD3.</summary>
  internal static Mesh? MeshFor(BattleKind k, int lod)
  {
    lod = Math.Clamp(lod, 0, 5);
    var load = true;
    for (var l = lod; l >= 0; l--)
    {
      if (MeshAt(k, l, load) is { } mesh)
      {
        return mesh;
      }
      load = load && Missing(k, l);
    }
    return null;
  }

  /// <summary>Is this level known not to be in the pack? (`is null`: a missing level is stored as a plain null, unlike a
  /// collected mesh.)</summary>
  static bool Missing(BattleKind k, int lod) =>
    lod > 0 && Meshes.TryGetValue($"{k.Pack.Id}|{lod}|{k.Binds}", out var m) && m is null;

  static Mesh? MeshAt(BattleKind k, int lod, bool load)
  {
    var key = $"{k.Pack.Id}|{lod}|{k.Binds}";
    if (Meshes.TryGetValue(key, out var have) && (have is null || !have.WasCollected && have != null))
    {
      return have;
    }
    // (one the engine destroyed is made again)
    GlbMesh? src;
    if (lod == 0)
    {
      src = k.Pack.Lod0;
    }
    else
    {
      var path = k.Pack.Folder != "" ? Path.Combine(k.Pack.Folder, $"LOD{lod}.glb") : "";
      if (!Read.TryGetValue(path, out src))
      {
        if (!load || path == "")
        {
          return null;
        }
        if (!Reading.TryGetValue(path, out var task))
        {
          Reading[path] = Task.Run(() => File.Exists(path) ? GlbMesh.Read(path) : null);
          return null;
        }
        if (!task.IsCompleted)
        {
          return null;
        }
        Reading.Remove(path);
        try
        {
          src = task.GetAwaiter().GetResult();
        }
        catch (Exception e)
        {
          Plugin.Logger.LogInfo($"Armoury: battle: {path}: {e.Message}");
          src = null;
        }
        Read[path] = src;
      }
      if (src == null)
      {
        // no such level: the next finer one stands in for good
        Meshes[key] = null!;
        return null;
      }
    }
    var mesh = Build(k, src, lod);
    KeptAssets.Keep(mesh);
    Meshes[key] = mesh;
    return mesh;
  }

  /// <summary>A render mesh from a level's file: one submesh, or the solid triangles and a cutout pack's cards; a skinned
  /// piece's weights (as Mounts.Skin makes them) and the recipe's bindposes.</summary>
  static Mesh Build(BattleKind k, GlbMesh g, int lod)
  {
    var pack = k.Pack;
    var n = g.Vertices;
    var v = new Vector3[n];
    var nr = new Vector3[n];
    var t = new Vector4[n];
    var u = new Vector2[n];
    var w = pack.FlipsW ? -1f : 1f;
    for (var i = 0; i < n; i++)
    {
      v[i] = new Vector3(g.Pos[i * 3], g.Pos[i * 3 + 1], g.Pos[i * 3 + 2]);
      nr[i] = i * 3 + 2 < g.Normal.Length ? new Vector3(g.Normal[i * 3], g.Normal[i * 3 + 1], g.Normal[i * 3 + 2]) : Vector3.up;
      t[i] = i * 4 + 3 < g.Tangent.Length ? new Vector4(g.Tangent[i * 4], g.Tangent[i * 4 + 1], g.Tangent[i * 4 + 2], g.Tangent[i * 4 + 3] * w) : new Vector4(1, 0, 0, 1);
      u[i] = i * 2 + 1 < g.Uv.Length ? new Vector2(g.Uv[i * 2], g.Uv[i * 2 + 1]) : Vector2.zero;
    }
    var mesh = new Mesh { name = $"Armoury_{pack.Id}_LOD{lod}" };
    if (n > 65000)
    {
      mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
    }
    mesh.vertices = v;
    mesh.normals = nr;
    mesh.tangents = t;
    mesh.uv = u;
    var (solid, cards) = Split(pack, g);
    if (cards.Length > 0)
    {
      mesh.subMeshCount = 2;
      mesh.SetTriangles((Il2CppStructArray<int>)solid, 0);
      mesh.SetTriangles((Il2CppStructArray<int>)cards, 1);
    }
    else
    {
      mesh.SetTriangles((Il2CppStructArray<int>)g.Tri, 0);
    }
    if (k.R.Skin && pack.Skin != null)
    {
      var count = pack.Skin.Joints.Length;
      var weights = new BoneWeight[n];
      for (var i = 0; i < n; i++)
      {
        var four = new (int J, float W)[4];
        for (var c = 0; c < 4; c++)
        {
          var j = i * 4 + c < g.Joints.Length ? g.Joints[i * 4 + c] : 0;
          four[c] = (j >= 0 && j < count ? j : 0, i * 4 + c < g.Weights.Length ? Math.Max(0f, g.Weights[i * 4 + c]) : c == 0 ? 1f : 0f);
        }
        Array.Sort(four, (a, b) => b.W.CompareTo(a.W));
        var sum = four.Sum(x => x.W);
        if (sum <= 1e-6f)
        {
          four[0] = (four[0].J, 1f);
          sum = 1f;
        }
        weights[i] = new BoneWeight
        {
          boneIndex0 = four[0].J, weight0 = four[0].W / sum, boneIndex1 = four[1].J, weight1 = four[1].W / sum,
          boneIndex2 = four[2].J, weight2 = four[2].W / sum, boneIndex3 = four[3].J, weight3 = four[3].W / sum,
        };
      }
      mesh.boneWeights = weights;
      mesh.bindposes = BattleRecipes.Unflat(k.R.Binds);
    }
    mesh.RecalculateBounds();
    return mesh;
  }

  /// <summary>A cutout pack's cards (albedo alpha under 255 at the triangle's centre; the same textures at every level).</summary>
  static (int[] Solid, int[] Cards) Split(Pack pack, GlbMesh g)
  {
    var t = g.Tri;
    if (pack.Cutout <= 0f || pack.CutoutAlpha.Length != pack.Size * pack.Size)
    {
      return (t, Array.Empty<int>());
    }
    var size = pack.Size;
    var solid = new List<int>(t.Length);
    var cards = new List<int>();
    for (var i = 0; i + 2 < t.Length; i += 3)
    {
      var cu = (g.Uv[t[i] * 2] + g.Uv[t[i + 1] * 2] + g.Uv[t[i + 2] * 2]) / 3f;
      var cv = (g.Uv[t[i] * 2 + 1] + g.Uv[t[i + 1] * 2 + 1] + g.Uv[t[i + 2] * 2 + 1]) / 3f;
      var x = Math.Clamp((int)(cu * size), 0, size - 1);
      var y = Math.Clamp((int)(cv * size), 0, size - 1);
      (pack.CutoutAlpha[y * size + x] < 255 ? cards : solid).AddRange(new[] { t[i], t[i + 1], t[i + 2] });
    }
    return (solid.ToArray(), cards.ToArray());
  }

  /// <summary>
  /// Bakes a kind's look the way Bake.Run does in the Painter: the piece's own model data (part map from the recipe's
  /// paint inputs, its wear and position maps, a bake mesh split by material type and moved to the unit's rest space),
  /// a baker of the game's kind over the scheme's modifier list for this slot, the result applied to a copy of the
  /// unit's battle material. src: the unit's renderer and its model data and library (Seen). True when done or failed
  /// for good; false to try again later.
  /// </summary>
  internal static bool Bake(BattleKind k, Renderer body, Material? own, BakeInputs src)
  {
    var m = k.M;
    var lib = src.Lib;
    if (lib == null || lib.WasCollected)
    {
      k.Note = $"the library of {src.Name} is gone";
      k.Failed = true;
      return true;
    }
    var srcMat = src.Data != null && !src.Data.WasCollected && src.Data._material != null ? src.Data._material : src.Source;
    if (srcMat == null || srcMat.WasCollected)
    {
      k.Note = $"no source material for {src.Name}";
      k.Failed = true;
      return true;
    }
    var clock = System.Diagnostics.Stopwatch.StartNew();
    if (k.Leftovers)
    {
      k.Leftovers = false;
      Scrap(k);
    }
    try
    {
      var map = lib._materialTypeMapping;
      var names = new string[map?.Length ?? 0];
      for (var i = 0; i < names.Length; i++)
      {
        names[i] = map![i];
      }
      if (names.Length == 0)
      {
        k.Note = "the unit's library has no material types";
        k.NextTry = Time.unscaledTime + 1f;
        return false;
      }
      // The recipe's body part per material type, by type name (the battle library should list them the same way).
      var body32 = Enumerable.Repeat(-1, 32).ToArray();
      for (var i = 0; i < names.Length && i < 32; i++)
      {
        var at = Array.IndexOf(k.R.Types, names[i]);
        if (at >= 0 && at < k.R.BodyOf.Length)
        {
          body32[i] = k.R.BodyOf[at];
        }
      }
      // A recipe from before the piece had a zone that follows another one, or never baked: it follows here too.
      foreach (var (zone, other) in k.Pack.Follows)
      {
        var at = Array.IndexOf(names, zone);
        if (m.Remap?.ContainsKey(zone) != true && (at < 0 || at >= 32 || body32[at] < 0))
        {
          m.Remap = new Dictionary<string, string>(m.Remap ?? new Dictionary<string, string>()) { [zone] = other };
        }
      }
      if (k.R.BodyOf.Length == 0)
      {
        // never baked in the Painter: every type the piece has as its own number
        foreach (var t in k.Pack.TypesOf(names, m.Remap))
        {
          body32[t] = k.R.N >= 0 ? k.R.N : 0;
        }
      }
      m.TypeNames = names;
      m.BodyOf = body32;
      (m.RenderMesh, m.BakeMesh, m.TrianglesPerType) = k.Pack.Meshes(names, m.Remap);
      m.Owned.Add(m.RenderMesh);
      m.Owned.Add(m.BakeMesh);
      ToRest(k, m.BakeMesh);
      var template = own ?? body.sharedMaterial;
      m.Look = template != null ? new Material(template) : new Material(Shader.Find("HDRP/Lit"));
      m.Look.name = "Armoury_battle_" + k.Pack.Id;
      m.Owned.Add(m.Look);
      var (baseColor, mask, normal) = k.Pack.BaseTextures();
      m.Look.SetTexture("_BaseColorMap", baseColor);
      m.Look.SetTexture("_MaskMap", mask);
      m.Look.SetTexture("_NormalMap", normal);
      m.Renderer.sharedMaterial = m.Look;
      Cutout.Make(m);
      Cutout.Sync(m);
      (m.FxTex, m.NuvTex) = k.Pack.SurfaceMaps();
      if (WearMatch.For(m, src.Data != null && !src.Data.WasCollected ? src.Data : null, k.R.Wear) is { } matched)
      {
        m.FxTex = matched;
        m.Owned.Add(matched);
      }
      var (id, lookup) = k.Pack.IdMap(names, body32, m.Remap);
      m.IdTex = id;
      m.Owned.Add(id);
      // render targets (three maps with mip levels), position map and part map: about 28 bytes a texel of the pack's size
      if (!BattleBudget.Allow((long)k.Pack.Size * k.Pack.Size * 28, "a piece bake", out var over))
      {
        // The others made smaller; this piece is painted once there is room (its units keep their own part until then).
        Shrink();
        Scrap(k);
        k.Note = "waiting: " + over;
        k.NextTry = Time.unscaledTime + 3.5f;
        return false;
      }
      var data = ScriptableObject.CreateInstance(Il2CppType.Of<ArmyPainterModelData>()).Cast<ArmyPainterModelData>();
      data.name = "Armoury_" + k.Pack.Id;
      data._regionMaskTexture = id;
      data._effectMaskTexture = m.FxTex;
      data._meshDataTexture = m.NuvTex;
      data._regionMaskLookup = (Il2CppStructArray<int>)lookup;
      data._mesh = m.BakeMesh;
      var source = new Material(srcMat) { name = "Armoury_" + k.Pack.Id + "_source" };
      foreach (var tex in new[] { "_BaseColorMap", "_NormalMap", "_MaskMap" })
      {
        source.SetTexture(tex, m.Look.GetTexture(tex));
      }
      m.Owned.Add(source);
      data._material = source;
      src.Apply?.Invoke(data);
      data._mipmaps = global::DoW4.Armoury.Bake.Mips;
      data._compression = false;
      m.Data = data;
      m.Owned.Add(data);
      m.Baker = new ArmyPainterModelBaker(data, lib);
      m.Rt = m.Baker.Allocate(m.Look);
      m.Baker._stack = Stack(k.Slot);
      BakeSpace.Begin(m, lib);
      if (m.PosRt != null)
      {
        PosMaps[data.Pointer] = m.PosRt;
      }
      m.Baker.Bake(m.Rt);
      m.Rt.Apply(m.Look);
      m.Renderer.sharedMaterial = m.Look;
      if (k.Pack.Cutout > 0f)
      {
        Cutout.RestoreAlpha(m, m.Look);
      }
      Cutout.Sync(m);
      if (global::DoW4.Armoury.Bake.Mips)
      {
        Mips(m.Look);
      }
      var mats = m.Renderer.sharedMaterials;
      k.Mats = new Material[mats.Length];
      for (var i = 0; i < mats.Length; i++)
      {
        k.Mats[i] = mats[i];
      }
      k.BakeMs = clock.Elapsed.TotalMilliseconds;
      k.BakedAt = Time.unscaledTime;
      Bakes++;
      BakeMs += k.BakeMs;
      k.Note = $"baked with {m.Baker._stack?.Count ?? 0} modifiers in {k.BakeMs:F1} ms";
      if (_checked < 3 || k.Blank > 0 || _blanks > 0)
      {
        _checked++;
        k.CheckAt = Time.frameCount + 20;
        Checks.Enqueue(k);
      }
      return true;
    }
    catch (Exception e)
    {
      k.Errors++;
      k.Note = "bake failed: " + e.Message;
      k.Failed = k.Errors >= 3;
      k.NextTry = Time.unscaledTime + k.Errors;
      k.Leftovers = true;
      k.Mats = null;
      if (k.Errors == 1 || k.Failed)
      {
        Plugin.Logger.LogWarning($"Armoury: battle bake of {k.Pack.Id} ({k.SlotText}) {(k.Failed ? "given up, its units keep their own part there" : "tried again")}: {e}");
      }
      return k.Failed;
    }
  }

  /// <summary>Bakes whose look is still to be read back (Verify).</summary>
  static readonly Queue<BattleKind> Checks = new();
  static int _checked, _blanks;

  /// <summary>
  /// Every frame of a battle with pieces: a bake draws in a later frame, so a kind's look is read back small 20 frames after
  /// it (as Bake.CheckLook does in the Painter; each read waits for the graphics card, so only the first three of a
  /// battle, and all of them once one came out empty). Empty: baked once more, then the kind is given up and its units keep
  /// their own part. The kind to look at again, or null.
  /// </summary>
  internal static BattleKind? Verify()
  {
    if (Checks.Count == 0 || Checks.Peek().CheckAt > Time.frameCount)
    {
      return null;
    }
    var k = Checks.Dequeue();
    k.CheckAt = 0;
    if (k.Mats == null || k.M.Look == null || k.M.Look.WasCollected)
    {
      return null;
    }
    var (colour, colourNote) = global::DoW4.Armoury.Bake.Sum(k.M.Look, "_BaseColorMap", true);
    var (mask, maskNote) = global::DoW4.Armoury.Bake.Sum(k.M.Look, "_MaskMap", false);
    var empty = colour == 0 && mask == 0;
    Plugin.Logger.LogInfo($"Armoury: battle: {k.Pack.Id} on {k.SlotText}: paint {(empty ? "EMPTY" : "arrived")} (colour {colourNote}; mask {maskNote})");
    if (!empty)
    {
      k.Blank = 0;
      return null;
    }
    _blanks++;
    k.Blank++;
    k.Failed = k.Blank >= 2;
    k.Note = k.Failed ? "its bake drew nothing twice" : "its bake drew nothing, baked again";
    Scrap(k);
    return k;
  }

  /// <summary>Cards whose shader the game unloaded after their bake are repaired (Cutout.Heal).</summary>
  internal static void HealCards()
  {
    foreach (var k in All.Values)
    {
      if (k.Mats == null || k.M?.CutMat == null || k.M.Look == null)
      {
        continue;
      }
      var n = Cutout.Healed;
      Cutout.Sync(k.M);
      if (n != Cutout.Healed && global::DoW4.Armoury.Bake.Mips)
      {
        Mips(k.M.Look);
      }
    }
  }

  /// <summary>What a bake made goes, so the kind can be baked again.</summary>
  static void Scrap(BattleKind k)
  {
    var m = k.M;
    k.Mats = null;
    k.Small = null;
    k.BakedAt = 0f;
    if (m.Data != null && !m.Data.WasCollected)
    {
      PosMaps.Remove(m.Data.Pointer);
    }
    global::DoW4.Armoury.Bake.Release(m);
    foreach (var o in m.Owned)
    {
      if (o != null && !o.WasCollected)
      {
        Object.Destroy(o);
      }
    }
    m.Owned.Clear();
    m.Look = null!;
    m.CutMat = null;
    m.IdTex = null!;
    m.PosRt = null;
  }

  static bool? _freehandPaints;

  /// <summary>DoW4 Painter Freehand draws a piece's own paint in battle bakes (0.10.1; an older one would look for the
  /// unit's paint): it then gets its marker layer.</summary>
  static bool FreehandPaints => _freehandPaints ??= AppDomain.CurrentDomain.GetAssemblies()
    .Any(a => a.GetName().Name == "DoW4Painter.Freehand" && a.GetType("DoW4Painter.Freehand.Pieces", false)?.GetField("PaintsInBattle", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static) != null);

  /// <summary>The asset ids of the unit whose piece bakes with this model data (PieceParts.PaintUnits).</summary>
  internal static string[] UnitIdsOf(IntPtr data) =>
    All.Values.FirstOrDefault(k => k.M?.Data != null && k.M.Data.Pointer == data)?.UnitIds ?? Array.Empty<string>();

  /// <summary>The scheme's modifier list for a slot, as our own list (DoW4 Painter Freehand's marker layer only for a
  /// Freehand that paints pieces in battle).</summary>
  static Il2CppSystem.Collections.Generic.List<IModelTextureModifier<ArmyPainterModelBaker>> Stack(ModelSchemeID slot)
  {
    var list = new Il2CppSystem.Collections.Generic.List<IModelTextureModifier<ArmyPainterModelBaker>>();
    var factory = KingArt.Dow.Pool.RuntimeModelLODController.ModelLODFactory?.Value;
    var mods = factory?.GetSchemeModifiers(slot);
    if (mods == null)
    {
      return list;
    }
    var all = new Il2CppSystem.Collections.Generic.List<IModelTextureModifier<ArmyPainterModelBaker>>(mods);
    for (var i = 0; i < all.Count; i++)
    {
      var e = all[i];
      var pattern = e?.Cast<Il2CppSystem.Object>()?.TryCast<ArmyPainterBrushLayer>()?.pattern;
      if (e != null && (pattern == null || !pattern.StartsWith("dow4fh|", StringComparison.Ordinal) || FreehandPaints))
      {
        list.Add(e);
      }
    }
    return list;
  }

  /// <summary>The bake mesh in the unit's rest space (as BakeSpace puts a Painter piece's), from the recipe's matrices:
  /// one for a rigid piece, one per joint blended by the weights for a skinned one.</summary>
  static void ToRest(BattleKind k, Mesh bake)
  {
    var rest = BattleRecipes.Unflat(k.R.Rest);
    if (rest.Length == 0)
    {
      return;
    }
    Vector3[] v = bake.vertices;
    Vector3[] n = bake.normals;
    var normals = n != null && n.Length == v.Length;
    var g = k.Pack.Lod0;
    for (var i = 0; i < v.Length; i++)
    {
      if (!k.R.Skin || rest.Length == 1)
      {
        var r = rest[0];
        v[i] = r.MultiplyPoint3x4(v[i]);
        if (normals)
        {
          n![i] = r.MultiplyVector(n[i]).normalized;
        }
        continue;
      }
      var p = Vector3.zero;
      var q = Vector3.zero;
      var sum = 0f;
      for (var c = 0; c < 4; c++)
      {
        var j = i * 4 + c < g.Joints.Length ? g.Joints[i * 4 + c] : 0;
        var wt = i * 4 + c < g.Weights.Length ? g.Weights[i * 4 + c] : c == 0 ? 1f : 0f;
        if (wt <= 0f || j < 0 || j >= rest.Length)
        {
          continue;
        }
        p += wt * rest[j].MultiplyPoint3x4(v[i]);
        if (normals)
        {
          q += wt * rest[j].MultiplyVector(n![i]);
        }
        sum += wt;
      }
      if (sum > 1e-5f)
      {
        v[i] = p / sum;
        if (normals)
        {
          n![i] = q.normalized;
        }
      }
    }
    bake.vertices = v;
    if (normals)
    {
      bake.normals = n;
    }
    bake.RecalculateBounds();
  }

  /// <summary>Dev "battle look": each painted kind's shader, switches and maps with their average per mip level (a level made
  /// before the paint was drawn stays dark), next to the units' own material.</summary>
  internal static string Look(IEnumerable<(string Name, Material? Mat)> bodies)
  {
    var o = new List<string>();
    foreach (var k in All.Values.Where(x => x.Mats != null && x.M.Look != null))
    {
      o.Add($"{k.Pack.Id} on {k.SlotText} baked {Time.unscaledTime - k.BakedAt:F0} s ago{(k.Small != null ? ", small" : "")}: " + LookOf(k.M.Look));
    }
    o.AddRange(bodies.Where(b => b.Mat != null).Select(b => $"{b.Name}: " + LookOf(b.Mat!)));
    return string.Join("\n", o);
  }

  /// <summary>Dev "battle save": the painted kinds' maps, and those of the bodies under them, as PNGs next to the settings.</summary>
  internal static string Save(IEnumerable<(string Name, Material? Mat)> bodies)
  {
    var o = new List<string>();
    foreach (var (who, mat) in All.Values.Where(x => x.Mats != null && x.M.Look != null).Select(x => (x.Pack.Id, (Material?)x.M.Look)).Concat(bodies))
    {
      foreach (var n in TexProps)
      {
        if (mat == null || mat.GetTexture(n) is not { } t)
        {
          continue;
        }
        var px = WearMatch.Read(t, t.width, t.height, n == "_BaseColorMap");
        var tex = new Texture2D(t.width, t.height, TextureFormat.RGBA32, false, true);
        tex.SetPixels32((Il2CppStructArray<Color32>)px);
        tex.Apply();
        var path = Path.Combine(BepInEx.Paths.ConfigPath, "DoW4.Armoury", $"battle-{who}{n}.png");
        File.WriteAllBytes(path, ImageConversion.EncodeToPNG(tex));
        Object.Destroy(tex);
        o.Add(path);
      }
    }
    return string.Join("\n", o);
  }

  static string LookOf(Material mat)
  {
    var o = $"{mat.name}, {mat.shader?.name}, [{string.Join(" ", mat.shaderKeywords)}]";
    foreach (var n in TexProps)
    {
      if (!mat.HasProperty(n) || mat.GetTexture(n) is not { } tex)
      {
        o += $"\n  {n}: none";
        continue;
      }
      o += $"\n  {n}: {tex.name} {tex.width}x{tex.height} {tex.graphicsFormat} mips {tex.mipmapCount}:";
      for (var level = 0; level < tex.mipmapCount; level += 2)
      {
        var ask = UnityEngine.Rendering.AsyncGPUReadback.Request(tex, level, TextureFormat.RGBA32);
        ask.WaitForCompletion();
        if (ask.hasError)
        {
          o += $" {level}: error";
          continue;
        }
        byte[] px = ask.GetData<byte>().ToArray();
        var sum = new long[4];
        for (var i = 0; i + 3 < px.Length; i += 4)
        {
          for (var c = 0; c < 4; c++)
          {
            sum[c] += px[i + c];
          }
        }
        var count = Math.Max(1, px.Length / 4);
        o += $" {level}: {string.Join("/", sum.Select(x => x / count))}";
      }
    }
    return o;
  }

  static void Mips(Material mat)
  {
    foreach (var n in new[] { "_BaseColorMap", "_MaskMap", "_NormalMap" })
    {
      var tex = mat.HasProperty(n) ? mat.GetTexture(n) : null;
      if (tex != null && !tex.WasCollected && tex.mipmapCount > 1 && tex.TryCast<RenderTexture>() is { } rt && rt.useMipMap && !rt.autoGenerateMips && rt.IsCreated())
      {
        rt.GenerateMips();
      }
    }
  }

  /// <summary>Everything the battle made goes (the battle ended, or battle pieces went off).</summary>
  internal static void Clear()
  {
    FreeOld(true);
    foreach (var k in All.Values)
    {
      Scrap(k);
      if (k.M.Alive)
      {
        Object.Destroy(k.M.Go);
      }
    }
    All.Clear();
    Checks.Clear();
    _checked = _blanks = 0;
    foreach (var mesh in Meshes.Values)
    {
      if (mesh != null && !mesh.WasCollected)
      {
        Object.Destroy(mesh);
      }
    }
    Meshes.Clear();
    Read.Clear();
    PosMaps.Clear();
    // Seen stays: the next battle's bakes may already be in it (they run while it loads); dead ones go.
    // (Seen stays as it is: the next battle's bakes run while it loads, before this battle's end is noticed.)
  }

  /// <summary>"battle reset" and battle pieces off: the bake inputs kept between battles go too (material copies, mask
  /// copies).</summary>
  internal static void Forget()
  {
    foreach (var b in SeenName.Values)
    {
      b.Drop();
    }
    SeenName.Clear();
    Seen.Clear();
    SeenTex.Clear();
    foreach (var rt in MaskRts.Values)
    {
      if (rt != null && !rt.WasCollected)
      {
        Object.Destroy(rt);
      }
    }
    MaskRts.Clear();
  }

  internal static string Describe() =>
    $"{All.Count} kind(s), {Meshes.Count(x => x.Value != null)} mesh(es), {SeenName.Count} battle bake(s) seen, {Bakes} piece bake(s) {BakeMs:F0} ms\n"
    + string.Join("\n", All.Values.Select(k => $"  {k.Pack.Id} on {k.SlotText}: {(k.Mats != null ? "painted" : k.Failed ? "failed" : "waiting")} {k.Note}"));
}
