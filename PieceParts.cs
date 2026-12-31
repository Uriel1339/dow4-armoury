using UnityEngine;
using Object = UnityEngine.Object;
using V3 = System.Numerics.Vector3;

namespace DoW4.Armoury;

/// <summary>
/// The pieces as parts of the unit, for DoW4 Painter (read by reflection, the way the Armoury reads its SchemeExtras;
/// dev_docs/plans/2026-12-14_part-mod.md, "Step 2 design" and the Dec 16 follow-up). A part is the game's pair (body
/// part, material type). Each piece has a body part number of its own (PartNumbers), so its own pairs are (N, material
/// type); until the scheme paints one of them, the piece's bake takes the paint of the unit's part under it (NativeOf).
/// ApiVersion 1: TryPartAt, Parts, NameOf, and NativeOf (added Dec 16, found by name). ApiVersion 2 (Dec 16, for
/// Freehand: "limit free hand to the selected accessory from armoury mod"): Selected, Rebake. ApiVersion 3: Unpick,
/// NameOfPack, MeshVersion. ApiVersion 4 (Dec 22, for the Painter's parade copies and Squad looks' Preview squad: each
/// look's own pieces on its copy): Settled, Beside, Keep, Release. Nothing of an earlier version changed.
/// </summary>
public static class PieceParts
{
  public const int ApiVersion = 5;

  /// <summary>ApiVersion 4: the pieces of the scheme and unit on show are on and painted (true when the Armoury is off,
  /// the Painter is closed or no unit is on show). After a scheme change it is false until the Armoury has followed
  /// (twice a second) and its bake ran; a piece that can't go on doesn't hold it up.</summary>
  public static bool Settled()
  {
    if (!Plugin.Cfg.Enabled.Value || !SceneHooks.PainterOpen)
    {
      return true;
    }
    return Picks.Settled() && !(SceneHooks.BakeAsked && Bake.Auto && Mounts.List.Count > 0 && Mounts.FirstBaker != null);
  }

  /// <summary>ApiVersion 4: what the Armoury draws for the unit on show outside the model's own objects: the skinned
  /// pieces (SkinnedMeshRenderer, bones the model's own; Cadian arms, Guard faces) and the stand-ins that draw a skin
  /// part of which a piece hides (MeshRenderer, posed again each frame; the skin itself then casts shadows only). The
  /// rigid pieces are under the model's bones (objects "Armoury_..."): a copy of the model has them.</summary>
  public static Renderer[] Beside()
  {
    var skins = Mounts.List.Where(m => m.Alive && m.Pack.Skin != null && m.Renderer != null && !m.Renderer.WasCollected).Select(m => m.Renderer);
    return skins.Concat(Hide.StandIns()).ToArray();
  }

  /// <summary>ApiVersion 4: a copy of the unit on show draws this mesh (a piece's own, or a body the Armoury trimmed under
  /// a piece): true when it is the Armoury's, which then doesn't destroy it when its piece comes off. Each Keep wants a
  /// Release when the copy goes. False: not the Armoury's (the copy needn't do anything).</summary>
  public static bool Keep(Mesh mesh) => Lease.Keep(mesh);

  /// <summary>ApiVersion 4: the copy that kept this mesh is gone. Destroyed once nothing keeps it and the Armoury no longer
  /// uses it.</summary>
  public static void Release(Mesh mesh) => Lease.Release(mesh);

  /// <summary>ApiVersion 5 (Dec 27, for Freehand): while a battle bakes a piece, the asset ids of its unit's own LOD0 paint
  /// data (the Painter's baker ids), by the pointer of the bake's model data; empty for any other bake. Freehand keeps a
  /// piece's paint under the first of the unit's ids.</summary>
  public static string[] PaintUnits(IntPtr modelData) => BattleKinds.UnitIdsOf(modelData);

  /// <summary>ApiVersion 3 (Dec 16, for Freehand: a click outside the picked piece lets go of it): the panel's "Freehand:
  /// this piece only" goes off. The Painter's own part selection is the Painter's to clear.</summary>
  public static void Unpick()
  {
    if (Panel.PaintOnly != "")
    {
      Panel.PaintOnly = "";
      Panel.Refresh();
    }
  }

  /// <summary>ApiVersion 3: how often the piece of that pack on show was bent to the armour again (part.json "conform":
  /// its mesh's positions, normals and tangents change when it is placed or moved; triangles and UVs never do). A copy
  /// of the mesh made at another count is out of date. -1 when no piece of that pack is on show.</summary>
  public static int MeshVersion(string pack) => Mounts.List.LastOrDefault(p => p.Alive && p.Pack.Id == pack)?.MeshVersion ?? -1;

  /// <summary>ApiVersion 3: a piece's name for the player ("Purity Seal A"), from its pack id; the id when unknown.</summary>
  public static string NameOfPack(string pack)
  {
    try
    {
      return Picks.Meta(pack).Name;
    }
    catch (Exception)
    {
      return pack;
    }
  }

  /// <summary>The piece part under a screen point (Unity pixels from the bottom left) when a piece is nearer than the unit's
  /// body there: the piece's own pair, how far along the click's ray, and a name for the Painter's panel ("Wax seal A,
  /// wax"). Since Dec 19 also the unit's own pair (name "") where the body under the point is a skin the Armoury draws
  /// through a stand-in (a piece hides part of it), which the game's own pick can't see.</summary>
  public static bool TryPartAt(float x, float y, out int bodyPart, out int material, out float distance, out string name)
  {
    bodyPart = material = -1;
    distance = float.MaxValue;
    name = "";
    try
    {
      var cam = Attach.Cam;
      var model = Mounts.Model;
      if (cam == null || model == null || Mounts.List.Count == 0)
      {
        return false;
      }
      var ray = cam.ScreenPointToRay(new Vector3(x, y, 0));
      var body = Posed.RaycastDrawn(model, ray.origin, ray.direction);
      if (Nearest(ray) is not { } hit || body != null && body.Dist < hit.T)
      {
        // The unit's own part where the Armoury draws a skin in its place (Hide's stand-in): the game's pick misses it.
        if (body != null && Hide.PairUnder(model, body) is { } pair)
        {
          bodyPart = pair.Part;
          material = pair.Material;
          distance = body.Dist;
          return true;
        }
        return false;
      }
      bodyPart = Own(hit.M, hit.Type);
      material = hit.Type;
      distance = hit.T;
      name = $"{hit.M.Pack.Name}, {Nice(hit.M, hit.Type)}";
      return true;
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Armoury: piece part pick: " + e.Message);
      return false;
    }
  }

  /// <summary>Every piece part on the unit on show, as body part * 32 + material type.</summary>
  public static int[] Parts() => Mounts.List.Where(m => m.Alive)
    .SelectMany(m => m.TrianglesPerType.Select((n, k) => (n, k)).Where(t => t.n > 0).Select(t => Own(m, t.k) * 32 + t.k))
    .Distinct().ToArray();

  /// <summary>A piece part's name, or null when no piece on show has that pair.</summary>
  public static string? NameOf(int bodyPart, int material) =>
    Of(bodyPart, material) is { } m ? $"{m.Pack.Name}, {Nice(m, material)}" : null;

  /// <summary>The unit's body part (same material type) a piece part takes its paint from while the scheme doesn't paint
  /// the piece's own pair: the part under the piece, or another part with that material; -1 when the piece part is
  /// painted itself, keeps its own colour, or isn't a piece part.</summary>
  public static int NativeOf(int bodyPart, int material)
  {
    if (Of(bodyPart, material) is not { } m || material >= m.BodyOf.Length)
    {
      return -1;
    }
    var from = m.BodyOf[material];
    return from >= 0 && from != bodyPart ? from : -1;
  }

  /// <summary>ApiVersion 2: the pack id of the piece picked for painting, or null. A piece is picked for painting while
  /// the Armoury panel's "Freehand: this piece only" is on for it, or while everything the Painter has selected is that
  /// piece's own parts (a click on the piece with the Painter's part picking). Freehand then keeps every stroke on that
  /// piece's own mesh and paint, never on the armour under it.</summary>
  public static string? Selected()
  {
    try
    {
      if (Panel.PaintOnly is { Length: > 0 } only && Mounts.List.Any(m => m.Alive && m.Pack.Id == only))
      {
        return only;
      }
      var sel = Mounts.Scene?._selectedBodyParts;
      if (sel == null || sel.Count == 0)
      {
        return null;
      }
      Mounted? piece = null;
      for (var i = 0; i < sel.Count; i++)
      {
        var m = Of(sel[i].x, sel[i].y);
        if (m == null || (piece != null && piece != m))
        {
          return null;
        }
        piece = m;
      }
      return piece?.Pack.Id;
    }
    catch (Exception)
    {
      return null;
    }
  }

  /// <summary>ApiVersion 2: bakes one piece on show again now, with the scheme's layers (after a Freehand stroke on it).
  /// False when no piece of that pack is on show or the Painter has no baker yet.</summary>
  public static bool Rebake(string pack)
  {
    try
    {
      var m = Mounts.List.LastOrDefault(p => p.Alive && p.Pack.Id == pack);
      if (m == null || Mounts.FirstBaker == null)
      {
        return false;
      }
      Bake.Run(m, "b");
      return true;
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Armoury: piece bake for Freehand: " + e.Message);
      return false;
    }
  }

  /// <summary>Discard Changes (Andreas, Dec 16: "Discard Changes must discard ANY unsaved change, Armoury pieces
  /// included"), found by name: the scheme's pieces on every unit type as they are now (placed, moved, turned, sized,
  /// coloured, own part numbers), as a text for <see cref="EditRestore"/>; "" when the scheme has none. DoW4 Painter's
  /// EditGuard takes it when an edit of the scheme opens, drops it on Save and hands it back when the edit ends without
  /// one (or at start-up, after a game that closed mid-edit).</summary>
  public static string EditSnapshot(string scheme)
  {
    try
    {
      return Picks.Snapshot(scheme);
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Armoury: pieces of scheme " + scheme + " not kept for Discard Changes: " + e.Message);
      return "";
    }
  }

  /// <summary>Puts a scheme's pieces back as <see cref="EditSnapshot"/> found them ("": none): pieces added since are taken
  /// off, removed ones put on again, moves, turns, sizes and colours undone, on every unit type; the unit on show gets them
  /// at once. The scheme's text for codes follows. False when the text isn't a snapshot (nothing changed then).</summary>
  public static bool EditRestore(string scheme, string snapshot)
  {
    try
    {
      return Picks.Restore(scheme, snapshot);
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Armoury: pieces of scheme " + scheme + " not put back after Discard Changes: " + e.Message);
      return false;
    }
  }

  /// <summary>A piece's own pair's body part for a material type: its number, or (no number free) what it bakes.</summary>
  static int Own(Mounted m, int material) =>
    m.N >= 0 ? m.N : material >= 0 && material < m.BodyOf.Length && m.BodyOf[material] >= 0 ? m.BodyOf[material] : 0;

  /// <summary>The piece on show that owns a part (HoverShade).</summary>
  internal static Mounted? PieceOf(int bodyPart, int material) => Of(bodyPart, material);

  /// <summary>A piece's own pair (body part, material type) with the most triangles, for the hover shade's bridge test.</summary>
  internal static Vector2Int? PairOf(Mounted m)
  {
    var best = -1;
    for (var t = 0; t < m.TrianglesPerType.Length; t++)
    {
      if (m.TrianglesPerType[t] > 0 && (best < 0 || m.TrianglesPerType[t] > m.TrianglesPerType[best]))
      {
        best = t;
      }
    }
    return best >= 0 ? new Vector2Int(Own(m, best), best) : null;
  }

  /// <summary>The piece on show with that own pair.</summary>
  static Mounted? Of(int bodyPart, int material) => Mounts.List.FirstOrDefault(p =>
    p.Alive && material >= 0 && material < p.TrianglesPerType.Length && p.TrianglesPerType[material] > 0 && Own(p, material) == bodyPart);

  static string Nice(Mounted m, int k) => k < 0 || k >= m.TypeNames.Length ? "material " + k
    : m.Pack.ZoneNames.TryGetValue(m.TypeNames[k], out var own) ? own : m.TypeNames[k].Replace('_', ' ');

  static Mesh? _posed;

  /// <summary>A skinned piece's vertices as posed now, in its own transform's space (BakeMesh), or null.</summary>
  static Vector3[]? PosedOf(Mounted m)
  {
    if (m.Renderer == null || m.Renderer.TryCast<SkinnedMeshRenderer>() is not { } smr || smr.sharedMesh == null)
    {
      return null;
    }
    var posed = KeptAssets.Scratch(ref _posed, "Armoury_hitcopy");
    smr.BakeMesh(posed, true);
    return posed.vertices;
  }

  /// <summary>The nearest piece along a ray: which piece, how far, and the material type at the hit (the piece's material
  /// map at the hit's UV, with the player's colour choices).</summary>
  static (Mounted M, float T, int Type)? Nearest(Ray ray)
  {
    var o = new V3(ray.origin.x, ray.origin.y, ray.origin.z);
    var d = V3.Normalize(new V3(ray.direction.x, ray.direction.y, ray.direction.z));
    (Mounted M, float T, int Type)? best = null;
    foreach (var m in Mounts.List)
    {
      if (!m.Alive || !m.Go.activeInHierarchy)
      {
        continue;
      }
      var mesh = m.Pack.Lod0;
      var w = m.Go.transform.localToWorldMatrix;
      var v = new V3[mesh.Vertices];
      var bent = m.Bent is { } bb && bb.Length == v.Length ? bb : null;
      // Dec 19 (Andreas: helmets, heads and hoods can't be clicked for the Painter's tools): a skinned piece is drawn
      // where the unit's bones put it, not at its rest shape; its posed copy (same vertex order) is what to hit.
      if (m.Pack.Skin != null && PosedOf(m) is { } posed && posed.Length == v.Length)
      {
        bent = posed;
      }
      for (var i = 0; i < v.Length; i++)
      {
        float px = bent?[i].x ?? mesh.Pos[i * 3], py = bent?[i].y ?? mesh.Pos[i * 3 + 1], pz = bent?[i].z ?? mesh.Pos[i * 3 + 2];
        v[i] = new V3(w.m00 * px + w.m01 * py + w.m02 * pz + w.m03, w.m10 * px + w.m11 * py + w.m12 * pz + w.m13, w.m20 * px + w.m21 * py + w.m22 * pz + w.m23);
      }
      var tri = mesh.Tri;
      for (var i = 0; i + 2 < tri.Length; i += 3)
      {
        int a = tri[i], b = tri[i + 1], c = tri[i + 2];
        if (!Ray(o, d, v[a], v[b], v[c], out var t, out var u, out var s) || (best != null && t >= best.Value.T))
        {
          continue;
        }
        var cu = mesh.Uv[a * 2] * (1 - u - s) + mesh.Uv[b * 2] * u + mesh.Uv[c * 2] * s;
        var cv = mesh.Uv[a * 2 + 1] * (1 - u - s) + mesh.Uv[b * 2 + 1] * u + mesh.Uv[c * 2 + 1] * s;
        var size = m.Pack.Size;
        var at = Math.Clamp((int)(cv * size), 0, size - 1) * size + Math.Clamp((int)(cu * size), 0, size - 1);
        var mat = m.Pack.MaterialOf(at);
        // A zone that follows another one is still found as itself, so it can be painted (with a number of the piece's own).
        if (mat != "" && (m.N >= 0 ? m.Remap : m.BakeRemap) is { } remap && remap.TryGetValue(mat, out var to))
        {
          mat = to;
        }
        var k = Array.IndexOf(m.TypeNames, mat);
        best = (m, t, k >= 0 ? k : Array.IndexOf(m.TypeNames, "misc"));
      }
    }
    return best;
  }

  /// <summary>Dev bridge "pickgrid [step]" (Dec 21, Andreas: lenses and the sides of most helmets can't be picked): over
  /// each piece's screen box, how many points the pick takes the piece, the body in front, or nothing; and the piece
  /// as the pick sees it against the way Posed reads skins.</summary>
  internal static string Grid(float step)
  {
    var cam = Attach.Cam ?? throw new InvalidOperationException("no Painter camera");
    var model = Mounts.Model ?? throw new InvalidOperationException("no model");
    var o = new List<string>();
    foreach (var m in Mounts.List.Where(p => p.Alive && p.Go.activeInHierarchy))
    {
      var smr = m.Renderer?.TryCast<SkinnedMeshRenderer>();
      var posed = m.Pack.Skin != null ? PosedOf(m) : null;
      var t = m.Go.transform;
      var line = FormattableString.Invariant($"{m.Pack.Id}: skinned {smr != null}, lod0 {m.Pack.Lod0.Vertices} v, render {m.RenderMesh?.vertexCount ?? -1} v, posed {posed?.Length ?? -1} v, scale {t.localScale.x:0.000}/{t.lossyScale.x:0.000}");
      if (posed != null && smr != null)
      {
        var w = t.localToWorldMatrix;
        var q = t.rotation;
        var rot = new System.Numerics.Quaternion(q.x, q.y, q.z, q.w);
        var pos = new V3(t.position.x, t.position.y, t.position.z);
        float worst = 0;
        foreach (var p in posed)
        {
          var a = new V3(w.m00 * p.x + w.m01 * p.y + w.m02 * p.z + w.m03, w.m10 * p.x + w.m11 * p.y + w.m12 * p.z + w.m13, w.m20 * p.x + w.m21 * p.y + w.m22 * p.z + w.m23);
          var b = V3.Transform(new V3(p.x, p.y, p.z), rot) + pos;
          worst = Math.Max(worst, V3.Distance(a, b));
        }
        var bb = m.Renderer!.bounds;
        line += FormattableString.Invariant($"; matrix vs rot+pos {worst * 100:0.00} cm; renderer bounds {bb.center} {bb.size}");
      }
      var box = m.Renderer!.bounds;
      float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
      for (var c = 0; c < 8; c++)
      {
        var corner = box.center + Vector3.Scale(box.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
        var s = cam.WorldToScreenPoint(corner);
        x0 = Math.Min(x0, s.x); y0 = Math.Min(y0, s.y); x1 = Math.Max(x1, s.x); y1 = Math.Max(y1, s.y);
      }
      int piece = 0, body = 0, none = 0, other = 0;
      var types = new Dictionary<string, int>();
      var fronts = new Dictionary<string, int>();
      var samples = new List<string>();
      for (var y = y0; y <= y1; y += step)
      {
        for (var x = x0; x <= x1; x += step)
        {
          var ray = cam.ScreenPointToRay(new Vector3(x, y, 0));
          var hit = Posed.RaycastDrawn(model, ray.origin, ray.direction);
          var near = Nearest(ray);
          if (near is { } n && (hit == null || hit.Dist >= n.T))
          {
            if (n.M == m)
            {
              piece++;
              var key = Nice(m, n.Type);
              types[key] = types.GetValueOrDefault(key) + 1;
            }
            else
            {
              other++;
            }
          }
          else if (near is { } n2 && n2.M == m)
          {
            body++;
            var key = $"{hit!.Renderer.name}/{hit.MeshName} uv({hit.Uv.x:0.00},{hit.Uv.y:0.00}) {(n2.T - hit.Dist) * 100:0.0}cm";
            var shortKey = $"{hit.Renderer.name}/{hit.MeshName}";
            fronts[shortKey] = fronts.GetValueOrDefault(shortKey) + 1;
            if (fronts[shortKey] <= 3)
            {
              samples.Add(key);
            }
          }
          else
          {
            none++;
          }
        }
      }
      line += FormattableString.Invariant($"\n  screen box ({x0:0},{y0:0})-({x1:0},{y1:0}): piece {piece}, body in front of the piece {body}, other piece {other}, no piece {none}; types {string.Join(", ", types.Select(k => k.Key + " " + k.Value))}; in front: {string.Join(", ", fronts.Select(k => k.Key + " " + k.Value))}; e.g. {string.Join("; ", samples)}");
      o.Add(line);
    }
    return o.Count == 0 ? "nothing mounted" : string.Join("\n", o);
  }

  static bool Ray(V3 o, V3 d, V3 a, V3 b, V3 c, out float t, out float u, out float v)
  {
    t = u = v = 0;
    var e1 = b - a;
    var e2 = c - a;
    var p = V3.Cross(d, e2);
    var det = V3.Dot(e1, p);
    if (Math.Abs(det) < 1e-12f)
    {
      return false;
    }
    var inv = 1f / det;
    var s = o - a;
    u = V3.Dot(s, p) * inv;
    if (u < 0 || u > 1)
    {
      return false;
    }
    var q = V3.Cross(s, e1);
    v = V3.Dot(d, q) * inv;
    if (v < 0 || u + v > 1)
    {
      return false;
    }
    t = V3.Dot(e2, q) * inv;
    return t > 0;
  }
}

/// <summary>
/// Dec 22 (PieceParts.Keep/Release): meshes of the Armoury's that DoW4 Painter's parade copies still draw. A copy of the
/// unit references the meshes on show (a piece's, a trimmed body); when the next scheme takes the pieces off, the
/// Armoury would destroy them and the copy would lose its pieces (or its body). Kept meshes stay until the last copy
/// lets go; then they go unless the Armoury still uses them (it destroys those itself later).
/// </summary>
internal static class Lease
{
  static readonly Dictionary<int, (Mesh Mesh, int Count)> Kept = new();

  internal static bool Held(Object o) => o != null && !o.WasCollected && Kept.ContainsKey(o.GetInstanceID());

  static bool InUse(Mesh mesh)
  {
    var id = mesh.GetInstanceID();
    return Mounts.List.Any(m => m.Owned.Any(o => o != null && !o.WasCollected && o.GetInstanceID() == id)) || Hide.Holds(mesh);
  }

  internal static bool Keep(Mesh mesh)
  {
    if (mesh == null || mesh.WasCollected)
    {
      return false;
    }
    var id = mesh.GetInstanceID();
    if (Kept.TryGetValue(id, out var k))
    {
      Kept[id] = (k.Mesh, k.Count + 1);
      return true;
    }
    if (!InUse(mesh))
    {
      return false;
    }
    Kept[id] = (mesh, 1);
    return true;
  }

  internal static void Release(Mesh mesh)
  {
    if (mesh == null)
    {
      return;
    }
    var id = mesh.WasCollected ? 0 : mesh.GetInstanceID();
    if (id == 0 || !Kept.TryGetValue(id, out var k))
    {
      return;
    }
    if (k.Count > 1)
    {
      Kept[id] = (k.Mesh, k.Count - 1);
      return;
    }
    Kept.Remove(id);
    if (!InUse(mesh))
    {
      Object.Destroy(mesh);
    }
  }
}
