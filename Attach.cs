using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Assets.Code.ArmyPainter.Input;
using HarmonyLib;
using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using V3 = System.Numerics.Vector3;

namespace DoW4.Armoury;

/// <summary>A point on the unit under a ray: the posed surface there and the bone that moves it.</summary>
internal sealed class Hit
{
  public Renderer Renderer = null!;
  public SkinnedMeshRenderer? Skin;
  public Vector3 Point;
  public Vector3 Normal;
  public float Dist;
  /// <summary>The hit triangle's corner nearest the point (a vertex of the skin), and where it is now; -1 on a rigid mesh.</summary>
  public int Vertex = -1;
  public Vector3 VertexAt;
  public Transform? Bone;
  /// <summary>How much the bone moves that vertex (its skin weight, 0-1; 1 on a rigid mesh).</summary>
  public float Weight;
  /// <summary>The hit's texture coordinates on the unit's mesh (where its part mask says which part it is; -1, -1 when
  /// the mesh has none) and the mesh's name (which model data's mask).</summary>
  public Vector2 Uv = new(-1, -1);
  public string MeshName = "";
}

/// <summary>
/// Click-to-attach (0.4.0; Andreas, Dec 15: "click-to-attach with the bone view" first in the agreed order). In the place
/// mode a click on the unit puts the picked piece there: the click's ray meets the posed meshes (Posed), the piece rides
/// the bone that moves that spot most (BoneMap) and its outward axis turns to the surface there (Spot). The pick keeps the
/// bone and the spot in the bone's axes, so it follows the animation and comes back after a reload, on a unit switch and
/// through scheme codes. The bone view (BoneView) shows the skeleton, the piece's usual places and what the cursor is
/// over, only while the mode is on.
/// </summary>
internal static class Attach
{
  internal static bool Placing { get; private set; }
  /// <summary>The bone view draws the skeleton's lines and joints (off: only the usual places and the cursor's spot).</summary>
  internal static bool Skeleton = true;
  /// <summary>What the last click did (the panel shows it).</summary>
  internal static string Status = "";
  internal static Hit? Hover;
  /// <summary>The picked piece's usual places (part.json "mounts") on this unit: their bone and spot in its axes.</summary>
  internal static readonly List<(string Mount, Transform Bone, Vector3 At)> Presets = new();
  static string _presetsFor = "";
  static int _model;
  static bool _leftWas, _pressed;
  static Vector2 _pressAt;
  static float _nextHover;
  /// <summary>The piece's origin this far out of the surface: a blended skin moves a little against the bone under it.</summary>
  const float Lift = 0.004f;
  /// <summary>A click this close to a usual place's mark (screen pixels) takes that place.</summary>
  const float MarkReach = 16f;

  /// <summary>Dev only (the bridge's snapview): a circle of this radius in screen pixels around each gold mark, the
  /// area a click snaps to it (Dec 16: Andreas compares 16 and 10 px side by side). 0: none.</summary>
  internal static float SnapShow;

  internal static Camera? Cam
  {
    get
    {
      var c = Mounts.Scene?._armyPainterCameraController?._camera?.Camera;
      return c != null && !c.WasCollected ? c : null;
    }
  }

  /// <summary>For the dev bridge: the mode's last mouse press and release, and how many of the Painter's part-pick
  /// clicks the mode took (PlaceInput).</summary>
  internal static string LastClick = "none";
  internal static int Blocked;

  internal static void SetPlacing(bool on)
  {
    if (on == Placing)
    {
      return;
    }
    Placing = on;
    Hover = null;
    _pressed = false;
    _presetsFor = "";
    Status = "";
    if (!on)
    {
      BoneView.Hide();
    }
    Panel.Refresh();
  }

  /// <summary>Every frame (Driver.Update): the mode's mouse, the cursor's spot (10 a second) and the bone map.</summary>
  internal static void Tick()
  {
    if (!Placing)
    {
      return;
    }
    var m = Panel.Picked;
    var model = Mounts.Model;
    if (m == null || model == null || !Panel.Shown || !SceneHooks.PainterOpen)
    {
      SetPlacing(false);
      return;
    }
    if (model.GetInstanceID() != _model)
    {
      _model = model.GetInstanceID();
      BoneMap.Clear();
      Posed.Clear();
      BoneView.Forget();
      _presetsFor = "";
    }
    if (_presetsFor != m.Pack.Id)
    {
      _presetsFor = m.Pack.Id;
      FindPresets(m.Pack);
    }
    // A few bones a frame (about 4 ms), so the map is ready by the first click without a stall.
    BoneMap.Step(model, 4.0);
    if (!Win.GameFocused())
    {
      _leftWas = false;
      _pressed = false;
      return;
    }
    var at = Win.Cursor();
    var left = Win.KeyHeld(0x01);
    if (left && !_leftWas)
    {
      _pressed = !OverUi(at);
      _pressAt = at;
      LastClick = FormattableString.Invariant($"{DateTime.Now:HH:mm:ss} press at dev {ToDev(at)}{(_pressed ? "" : " over the menus or the panel: not a place click")}");
    }
    else if (!left && _leftWas && _pressed)
    {
      _pressed = false;
      // A click, not a drag (the camera).
      var moved = (at - _pressAt).magnitude;
      if (moved <= 8f)
      {
        Status = PlaceAt(m, at);
        Panel.Refresh();
        LastClick += FormattableString.Invariant($"; release {moved:F0} px away: placed ({Status})");
      }
      else
      {
        LastClick += FormattableString.Invariant($"; release {moved:F0} px away: a drag, not placed");
      }
    }
    _leftWas = left;
    if (Time.unscaledTime >= _nextHover)
    {
      _nextHover = Time.unscaledTime + 0.1f;
      Hover = OverUi(at) ? null : HitAt(at, false);
    }
  }

  /// <summary>After the animation (Driver.LateUpdate): the bone view in this frame's pose.</summary>
  internal static void Late()
  {
    if (!Placing || Panel.Picked is not { } m || Mounts.Model is not { } model || Cam is not { } cam)
    {
      return;
    }
    BoneView.Draw(cam, model, m, Presets, Hover);
  }

  static void FindPresets(Pack pack)
  {
    Presets.Clear();
    foreach (var mount in pack.Mounts.Where(Mounts.Known))
    {
      try
      {
        if (Mounts.SpotOf(pack, mount) is { } s)
        {
          Presets.Add((mount, s.Bone, s.At));
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo($"Armoury: no mark for {pack.Id} on {mount}: {e.Message}");
      }
    }
  }

  /// <summary>Over the Painter's menus (the game's own test, which its part picking uses) or the Armoury panel.</summary>
  static bool OverUi(Vector2 at)
  {
    if (Panel.Contains(at))
    {
      return true;
    }
    try
    {
      return Mounts.Scene?.ArmyPainterInputSystem?._partPickingInputMode?.OverUI(at) ?? false;
    }
    catch (Exception)
    {
      return false;
    }
  }

  /// <summary>The unit under a screen point (Unity pixels, from the bottom left), with the bone that moves it when
  /// withBone (or when that skin's bones are measured already: the cursor's spot doesn't wait for them).</summary>
  internal static Hit? HitAt(Vector2 screen, bool withBone)
  {
    var cam = Cam;
    var model = Mounts.Model;
    if (cam == null || model == null)
    {
      return null;
    }
    var ray = cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0));
    var h = Posed.Raycast(model, ray.origin, ray.direction);
    if (h == null)
    {
      return null;
    }
    if (h.Skin == null)
    {
      // A rigid mesh under a bone (a weapon or another mod's piece): it rides the nearest bone of the skeleton above it,
      // whose name the pick can keep (the mesh's own object may be made again under another name).
      h.Bone = BoneView.BoneAbove(model, h.Renderer.transform);
      h.Weight = h.Bone != null ? 1f : 0f;
    }
    else if (withBone || BoneMap.Done(h.Skin))
    {
      (h.Bone, h.Weight) = BoneMap.Of(h.Skin, h.Vertex);
    }
    return h;
  }

  /// <summary>A click in the place mode: on a usual place's mark, that place; else the spot under it.</summary>
  internal static string PlaceAt(Mounted m, Vector2 screen)
  {
    var cam = Cam ?? throw new InvalidOperationException("no Painter camera");
    foreach (var (mount, bone, at) in Presets)
    {
      if (bone == null || bone.WasCollected)
      {
        continue;
      }
      var s = cam.WorldToScreenPoint(bone.position + bone.rotation * at);
      if (s.z > 0 && (new Vector2(s.x, s.y) - screen).magnitude <= MarkReach)
      {
        Picks.Rebuild(m, mount, m.PaintAs);
        return $"{m.Pack.Name} on its usual place: {Panel.MountLabel(mount)}.";
      }
    }
    var watch = Stopwatch.StartNew();
    var h = HitAt(screen, true);
    if (h == null)
    {
      return "Nothing of the unit there: click on the model.";
    }
    if (h.Bone == null)
    {
      return "No bone moves that spot: try another.";
    }
    var model = Mounts.Model!;
    var (spot, rot) = Spot(m.Pack, h, model);
    Picks.PlaceAt(m, h.Bone, spot, rot);
    m.AnchorSkin = h.Skin;
    m.AnchorVertex = h.Vertex;
    m.AnchorDist = h.Vertex >= 0 ? (m.Go.transform.position - h.VertexAt).magnitude : 0f;
    Plugin.Logger.LogInfo(FormattableString.Invariant($"Armoury: {m.Pack.Id} clicked onto {h.Bone.name} (weight {h.Weight:0.00}) on {h.Renderer.name} at {h.Point}, normal {h.Normal}, {watch.Elapsed.TotalMilliseconds:0} ms"));
    return $"{m.Pack.Name} on the {BoneLabel(h.Bone.name)}. Click again to move it, or use Move / Turn / Size.";
  }

  /// <summary>
  /// The spot and turn for a piece at a hit, in the bone's axes: its origin a few millimetres out of the surface, its
  /// outward axis along the surface normal, its up axis toward the unit's up (for a piece that stands on top, like the
  /// crest: the unit's facing; on a surface that faces that way, the other one).
  /// </summary>
  internal static (Vector3 At, Quaternion Rot) Spot(Pack pack, Hit h, Transform model)
  {
    var n = h.Normal.normalized;
    Mounts.SitOf(pack, out var onTop);
    var axes = Mounts.UnitAxes(model);
    var up = axes * Vector3.up;
    var forward = axes * Vector3.forward;
    var toward = onTop ? forward : up;
    if (Math.Abs(Vector3.Dot(toward, n)) > 0.97f)
    {
      toward = onTop ? up : forward;
    }
    var surface = Quaternion.LookRotation(n, toward);
    var inv = Quaternion.Inverse(h.Bone!.rotation);
    return (inv * (h.Point + n * Lift - h.Bone.position), inv * surface);
  }

  /// <summary>"L_kneecap_JNT" -> "left kneecap", "R_custom_shoulderTwist_JNT" -> "right custom shoulder twist".</summary>
  internal static string BoneLabel(string bone)
  {
    var s = Regex.Replace(bone, "_(JNT|jnt|Jnt|bone|Bone)$", "");
    if (s.StartsWith("L_") || s.StartsWith("l_"))
    {
      s = "left " + s[2..];
    }
    else if (s.StartsWith("R_") || s.StartsWith("r_"))
    {
      s = "right " + s[2..];
    }
    return Regex.Replace(s.Replace('_', ' '), "([a-z])([A-Z])", "$1 $2").ToLowerInvariant().Trim();
  }

  // --- Dev bridge ---

  /// <summary>Screen pixels of the dev scripts (2560 x 1440 from the top left) to Unity's (from the bottom left).</summary>
  internal static Vector2 FromDev(float x, float y) => new(x * Screen.width / 2560f, Screen.height - y * Screen.height / 1440f);

  internal static string ToDev(Vector3 s) => FormattableString.Invariant($"{s.x * 2560f / Screen.width:0} {(Screen.height - s.y) * 1440f / Screen.height:0}");

  /// <summary>Where a bone (or a usual place's mark) is on screen, in the dev scripts' pixels.</summary>
  internal static string Aim(string name)
  {
    var cam = Cam ?? throw new InvalidOperationException("no Painter camera");
    var model = Mounts.Model ?? throw new InvalidOperationException("no model");
    foreach (var (mount, bone, at) in Presets)
    {
      if (mount == name)
      {
        return ToDev(cam.WorldToScreenPoint(bone.position + bone.rotation * at));
      }
    }
    var b = Mounts.Find(model, name) ?? throw new InvalidOperationException("no bone " + name);
    return ToDev(cam.WorldToScreenPoint(b.position));
  }

  internal static string Describe(Hit? h) => h == null ? "no hit" : FormattableString.Invariant(
    $"{h.Renderer.name}: point ({h.Point.x:0.000}, {h.Point.y:0.000}, {h.Point.z:0.000}) normal ({h.Normal.x:0.00}, {h.Normal.y:0.00}, {h.Normal.z:0.00}) dist {h.Dist:0.000}, vertex {h.Vertex}, bone {h.Bone?.name ?? "-"} weight {h.Weight:0.00}");

  /// <summary>Each clicked piece against the skin vertex under its click: riding the right bone keeps the distance
  /// whatever the pose (the animation, another pose).</summary>
  internal static string Check()
  {
    var model = Mounts.Model ?? throw new InvalidOperationException("no model");
    var meshes = Posed.Read(model);
    var o = new List<string>();
    foreach (var m in Mounts.List)
    {
      var line = $"{m.Pack.Id} ({m.MountName}) on {m.Bone.name}: at {Fmt(m.Go.transform.position)}";
      if (m.AnchorSkin != null && m.AnchorVertex >= 0 && meshes.FirstOrDefault(x => x.R.Pointer == m.AnchorSkin.Pointer) is { } skin && m.AnchorVertex < skin.V.Length)
      {
        var v = skin.V[m.AnchorVertex];
        var now = (m.Go.transform.position - new Vector3(v.X, v.Y, v.Z)).magnitude;
        line += FormattableString.Invariant($"; from the clicked vertex {now * 100:0.00} cm (at the click {m.AnchorDist * 100:0.00} cm, drift {(now - m.AnchorDist) * 1000:0.0} mm)");
      }
      var near = float.MaxValue;
      var p = m.Go.transform.position;
      var pv = new V3(p.x, p.y, p.z);
      foreach (var x in meshes)
      {
        foreach (var v in x.V)
        {
          near = Math.Min(near, V3.DistanceSquared(v, pv));
        }
      }
      line += FormattableString.Invariant($"; nearest skin vertex {Math.Sqrt(near) * 100:0.00} cm");
      o.Add(line);
    }
    return o.Count == 0 ? "nothing mounted" : string.Join("\n", o);
  }

  static string Fmt(Vector3 v) => FormattableString.Invariant($"({v.x:0.000}, {v.y:0.000}, {v.z:0.000})");
}

/// <summary>
/// The unit's drawn meshes in the pose on show, in the world, and rays against them. Skins are copied with
/// SkinnedMeshRenderer.BakeMesh (the game's meshes can't be read; the surface search and Freehand do the same); the math
/// runs on .NET vectors (Unity's Vector3 calls go through the IL2CPP bridge, too slow for every triangle).
/// </summary>
internal static class Posed
{
  internal sealed class Mesh3
  {
    public Renderer R = null!;
    public SkinnedMeshRenderer? Skin;
    public V3[] V = Array.Empty<V3>();
    public V3[] N = Array.Empty<V3>();
    public int[] Tri = Array.Empty<int>();
    /// <summary>Texture coordinates per vertex (empty when the mesh has none); the source mesh's name.</summary>
    public Vector2[] Uv = Array.Empty<Vector2>();
    public string MeshName = "";
    public V3 Min, Max;
  }

  static readonly Dictionary<int, Mesh> Temp = new();
  /// <summary>Triangles per source mesh: they don't change with the pose.</summary>
  static readonly Dictionary<int, int[]> Tris = new();
  /// <summary>Texture coordinates per source mesh (the pose doesn't change them either).</summary>
  static readonly Dictionary<int, Vector2[]> Uvs = new();

  internal static void Clear()
  {
    foreach (var m in Temp.Values)
    {
      if (m != null && !m.WasCollected)
      {
        Object.Destroy(m);
      }
    }
    Temp.Clear();
    Tris.Clear();
    Uvs.Clear();
  }

  /// <summary>Drawn on screen: not hidden, not a shadow caster only (Rem-Forge hides a body that way), not one of ours.</summary>
  internal static bool Drawn(Renderer r) =>
    r.enabled && r.gameObject.activeInHierarchy && !r.forceRenderingOff && r.shadowCastingMode != ShadowCastingMode.ShadowsOnly && !r.name.StartsWith("Armoury_");

  static float Ratio(float a, float b) => Math.Abs(b) < 1e-6f ? 1f : a / b;

  internal static List<Mesh3> Read(Transform model, bool drawn = false)
  {
    var list = new List<Mesh3>();
    var renderers = new List<Renderer>();
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<Renderer>(), false))
    {
      renderers.Add(c.Cast<Renderer>());
    }
    // Hide's stand-ins for skins that cast shadows only: read in their place (hits count on the skin).
    renderers.AddRange(Hide.StandIns(model));
    foreach (var r in renderers)
    {
      if (!Drawn(r))
      {
        continue;
      }
      var smr = r.TryCast<SkinnedMeshRenderer>();
      Mesh? mesh;
      Func<Vector3, V3> point;
      Func<Vector3, V3> dir;
      if (smr != null)
      {
        if (smr.sharedMesh == null)
        {
          continue;
        }
        var id = r.GetInstanceID();
        if (!Temp.TryGetValue(id, out mesh) || mesh == null || mesh.WasCollected)
        {
          mesh = new Mesh();
          KeptAssets.Keep(mesh);
          Temp[id] = mesh;
        }
        smr.BakeMesh(mesh, true);
        var p = r.transform.position;
        var q = r.transform.rotation;
        var pos = new V3(p.x, p.y, p.z);
        var rot = new System.Numerics.Quaternion(q.x, q.y, q.z, q.w);
        // BakeMesh leaves out the scale of the skin's parents (Freehand, Dec 13: a Titan shrunk on its root).
        var ls = r.transform.lossyScale;
        var lo = r.transform.localScale;
        var sc = new V3(Ratio(ls.x, lo.x), Ratio(ls.y, lo.y), Ratio(ls.z, lo.z));
        point = v => V3.Transform(new V3(v.x, v.y, v.z) * sc, rot) + pos;
        dir = v => V3.Transform(new V3(v.x, v.y, v.z), rot);
      }
      else if (r.TryCast<MeshRenderer>() != null)
      {
        mesh = r.GetComponent(Il2CppType.Of<MeshFilter>())?.Cast<MeshFilter>()?.sharedMesh;
        if (mesh == null || !mesh.isReadable)
        {
          continue;
        }
        var w = r.localToWorldMatrix;
        point = v => new V3(w.m00 * v.x + w.m01 * v.y + w.m02 * v.z + w.m03, w.m10 * v.x + w.m11 * v.y + w.m12 * v.z + w.m13, w.m20 * v.x + w.m21 * v.y + w.m22 * v.z + w.m23);
        dir = v => new V3(w.m00 * v.x + w.m01 * v.y + w.m02 * v.z, w.m10 * v.x + w.m11 * v.y + w.m12 * v.z, w.m20 * v.x + w.m21 * v.y + w.m22 * v.z);
      }
      else
      {
        continue;
      }
      // The arrays stay referenced while their spans are read (a span points into IL2CPP's memory).
      var vertArray = mesh.vertices;
      var verts = vertArray.AsSpan();
      var norms = mesh.normals;
      var standIn = smr == null ? Hide.SkinOf(r) : null;
      var m3 = new Mesh3 { R = standIn ?? r, Skin = smr ?? standIn, V = new V3[verts.Length], N = new V3[verts.Length] };
      var min = new V3(float.MaxValue);
      var max = new V3(float.MinValue);
      for (var i = 0; i < verts.Length; i++)
      {
        var v = point(verts[i]);
        m3.V[i] = v;
        min = V3.Min(min, v);
        max = V3.Max(max, v);
      }
      if (norms != null && norms.Length == verts.Length)
      {
        var ns = norms.AsSpan();
        for (var i = 0; i < ns.Length; i++)
        {
          m3.N[i] = V3.Normalize(dir(ns[i]));
        }
      }
      GC.KeepAlive(vertArray);
      GC.KeepAlive(norms);
      m3.Min = min;
      m3.Max = max;
      var key = (smr != null ? smr.sharedMesh! : mesh).GetInstanceID();
      if (!Tris.TryGetValue(key, out var tri) || tri.Length == 0)
      {
        tri = mesh.triangles.AsSpan().ToArray();
        Tris[key] = tri;
      }
      // A skin Hide trimmed on the graphics card: only the triangles it still draws.
      m3.Tri = drawn && smr != null && Hide.KeptOf(r, verts.Length) is { } kept ? kept : tri;
      if (!Uvs.TryGetValue(key, out var uv))
      {
        var read = mesh.uv;
        uv = read != null && read.Length == verts.Length ? read.AsSpan().ToArray() : Array.Empty<Vector2>();
        GC.KeepAlive(read);
        Uvs[key] = uv;
      }
      m3.Uv = uv;
      m3.MeshName = (smr != null ? smr.sharedMesh!.name : mesh.name).Replace(" Instance", "");
      list.Add(m3);
    }
    return list;
  }

  /// <summary>The nearest point of the unit's drawn meshes along a ray (both faces count: some game meshes are open).</summary>
  internal static Hit? Raycast(Transform model, Vector3 origin, Vector3 direction) => Raycast(Read(model), origin, direction);

  /// <summary>As drawn: without the triangles Hide trims (the Painter's click pick, Dec 21). The other users (a piece's
  /// paint source under it, placing, conform) keep reading them: a pad that replaces the unit's pad takes that pad's
  /// paint.</summary>
  internal static Hit? RaycastDrawn(Transform model, Vector3 origin, Vector3 direction) => Raycast(Read(model, true), origin, direction);

  /// <summary>Raycast over meshes read once (many rays on one pose: Mounts.Conform).</summary>
  internal static Hit? Raycast(List<Mesh3> meshes, Vector3 origin, Vector3 direction)
  {
    var o = new V3(origin.x, origin.y, origin.z);
    var d = V3.Normalize(new V3(direction.x, direction.y, direction.z));
    Hit? best = null;
    var bestT = float.MaxValue;
    foreach (var m in meshes)
    {
      if (!RayBox(o, d, m.Min, m.Max, bestT))
      {
        continue;
      }
      var v = m.V;
      var tri = m.Tri;
      for (var i = 0; i + 2 < tri.Length; i += 3)
      {
        int a = tri[i], b = tri[i + 1], c = tri[i + 2];
        if (a >= v.Length || b >= v.Length || c >= v.Length || !RayTri(o, d, v[a], v[b], v[c], out var t, out var u, out var w) || t >= bestT)
        {
          continue;
        }
        bestT = t;
        var p = o + d * t;
        var face = V3.Cross(v[b] - v[a], v[c] - v[a]);
        var n = m.N.Length == v.Length ? m.N[a] * (1 - u - w) + m.N[b] * u + m.N[c] * w : face;
        if (n.LengthSquared() < 1e-12f)
        {
          n = face;
        }
        n = V3.Normalize(n);
        // Toward the camera: the side that was clicked.
        if (V3.Dot(n, d) > 0)
        {
          n = -n;
        }
        var corner = (1 - u - w) >= u && (1 - u - w) >= w ? a : u >= w ? b : c;
        best = new Hit
        {
          Renderer = m.R,
          Skin = m.Skin,
          Point = new Vector3(p.X, p.Y, p.Z),
          Normal = new Vector3(n.X, n.Y, n.Z),
          Dist = t,
          Vertex = m.Skin != null ? corner : -1,
          VertexAt = new Vector3(v[corner].X, v[corner].Y, v[corner].Z),
          Uv = m.Uv.Length == v.Length ? m.Uv[a] * (1 - u - w) + m.Uv[b] * u + m.Uv[c] * w : new Vector2(-1, -1),
          MeshName = m.MeshName,
        };
      }
    }
    return best;
  }

  /// <summary>Moller-Trumbore, both faces.</summary>
  static bool RayTri(V3 o, V3 d, V3 a, V3 b, V3 c, out float t, out float u, out float v)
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

  static bool RayBox(V3 o, V3 d, V3 min, V3 max, float maxT)
  {
    float t0 = 0, t1 = maxT;
    for (var k = 0; k < 3; k++)
    {
      var ok = k == 0 ? o.X : k == 1 ? o.Y : o.Z;
      var dk = k == 0 ? d.X : k == 1 ? d.Y : d.Z;
      var lo = k == 0 ? min.X : k == 1 ? min.Y : min.Z;
      var hi = k == 0 ? max.X : k == 1 ? max.Y : max.Z;
      if (Math.Abs(dk) < 1e-9f)
      {
        if (ok < lo || ok > hi)
        {
          return false;
        }
        continue;
      }
      var a = (lo - ok) / dk;
      var b = (hi - ok) / dk;
      t0 = Math.Max(t0, Math.Min(a, b));
      t1 = Math.Min(t1, Math.Max(a, b));
      if (t0 > t1)
      {
        return false;
      }
    }
    return true;
  }
}

/// <summary>
/// Which bone moves each vertex of a skin most, and how much (its skin weight there). The game's meshes can't be read,
/// so it is measured as Mounts.WeightsOf measures one bone (Dec 15): each bone of the skin moved 1 m up with its child
/// bones held where they were, the skin baked again, each vertex's move taken, the bones put back in the same frame. A
/// few bones each frame while the place mode is on; a click before a skin is done finishes it at once.
/// </summary>
internal static class BoneMap
{
  sealed class Skin
  {
    public SkinnedMeshRenderer R = null!;
    public Transform?[] Bones = Array.Empty<Transform?>();
    public int[] Best = Array.Empty<int>();
    public float[] Most = Array.Empty<float>();
    public float Top;
    public int Next;
    public double Ms;
    public bool Done => Next >= Bones.Length;
  }

  static readonly Dictionary<int, Skin> Skins = new();
  static Mesh? _temp;

  internal static void Clear() => Skins.Clear();

  static Skin? For(SkinnedMeshRenderer r)
  {
    var id = r.GetInstanceID();
    if (Skins.TryGetValue(id, out var s))
    {
      return s;
    }
    var bones = r.bones;
    var n = r.sharedMesh != null ? r.sharedMesh.vertexCount : 0;
    if (bones == null || bones.Length == 0 || n == 0)
    {
      return null;
    }
    s = new Skin { R = r, Bones = new Transform?[bones.Length], Best = new int[n], Most = new float[n] };
    for (var i = 0; i < bones.Length; i++)
    {
      s.Bones[i] = bones[i];
    }
    Array.Fill(s.Best, -1);
    Skins[id] = s;
    return s;
  }

  internal static bool Done(SkinnedMeshRenderer r) => Skins.TryGetValue(r.GetInstanceID(), out var s) && s.Done;

  /// <summary>Measures bones of the model's skins for about budgetMs.</summary>
  internal static void Step(Transform model, double budgetMs)
  {
    var watch = Stopwatch.StartNew();
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
    {
      var r = c.Cast<SkinnedMeshRenderer>();
      if (!Posed.Drawn(r) || r.sharedMesh == null)
      {
        continue;
      }
      var s = For(r);
      if (s == null || s.Done)
      {
        continue;
      }
      var left = budgetMs - watch.Elapsed.TotalMilliseconds;
      if (left <= 0)
      {
        return;
      }
      Measure(s, left);
    }
  }

  /// <summary>The bone that moves a vertex most and its weight; finishes the skin's measuring first.</summary>
  internal static (Transform? Bone, float Weight) Of(SkinnedMeshRenderer r, int vertex)
  {
    var s = For(r);
    if (s == null || vertex < 0 || vertex >= s.Best.Length)
    {
      return (null, 0f);
    }
    if (!s.Done)
    {
      Measure(s, double.MaxValue);
    }
    var b = s.Best[vertex];
    if (b < 0)
    {
      return (null, 0f);
    }
    var bone = s.Bones[b];
    return bone != null && !bone.WasCollected ? (bone, s.Top > 0 ? (float)Math.Sqrt(s.Most[vertex] / s.Top) : 0f) : (null, 0f);
  }

  static void Measure(Skin s, double budgetMs)
  {
    var watch = Stopwatch.StartNew();
    KeptAssets.Scratch(ref _temp, "Armoury_bonemap");
    s.R.BakeMesh(_temp, true);
    var before = _temp!.vertices.AsSpan().ToArray();
    if (before.Length != s.Most.Length)
    {
      // Another mesh on the skin (a LOD or a swap): start over with its size.
      s.Best = new int[before.Length];
      s.Most = new float[before.Length];
      Array.Fill(s.Best, -1);
      s.Next = 0;
      s.Top = 0;
    }
    // At least one bone per call: a big skin's bake alone can take longer than the frame's budget.
    var first = true;
    while (!s.Done && (first || watch.Elapsed.TotalMilliseconds < budgetMs))
    {
      first = false;
      var bi = s.Next++;
      var bone = s.Bones[bi];
      if (bone == null || bone.WasCollected)
      {
        continue;
      }
      var after = Moved(s.R, bone, _temp);
      if (after == null || after.Length != before.Length)
      {
        continue;
      }
      for (var i = 0; i < before.Length; i++)
      {
        float dx = after[i].x - before[i].x, dy = after[i].y - before[i].y, dz = after[i].z - before[i].z;
        var d = dx * dx + dy * dy + dz * dz;
        if (d > s.Most[i])
        {
          s.Most[i] = d;
          s.Best[i] = bi;
          if (d > s.Top)
          {
            s.Top = d;
          }
        }
      }
    }
    s.Ms += watch.Elapsed.TotalMilliseconds;
  }

  /// <summary>The skin with one bone moved 1 m up and its child bones held; everything put back before returning.</summary>
  static Vector3[]? Moved(SkinnedMeshRenderer r, Transform bone, Mesh temp)
  {
    var kids = new List<(Transform T, Vector3 P, Quaternion R, Vector3 LP, Quaternion LR)>();
    for (var i = 0; i < bone.childCount; i++)
    {
      var c = bone.GetChild(i);
      kids.Add((c, c.position, c.rotation, c.localPosition, c.localRotation));
    }
    var lp = bone.localPosition;
    try
    {
      bone.position += Vector3.up;
      foreach (var k in kids)
      {
        k.T.SetPositionAndRotation(k.P, k.R);
      }
      r.BakeMesh(temp, true);
      return temp.vertices.AsSpan().ToArray();
    }
    catch (Exception)
    {
      return null;
    }
    finally
    {
      bone.localPosition = lp;
      foreach (var k in kids)
      {
        k.T.localPosition = k.LP;
        k.T.localRotation = k.LR;
      }
    }
  }

  /// <summary>For the bone view: the share of the model's bones measured.</summary>
  internal static float Progress
  {
    get
    {
      int all = 0, done = 0;
      foreach (var s in Skins.Values)
      {
        all += s.Bones.Length;
        done += Math.Min(s.Next, s.Bones.Length);
      }
      return all == 0 ? 0f : done / (float)all;
    }
  }

  internal static string Describe() => Skins.Count == 0 ? "no skins measured" : string.Join("\n", Skins.Values.Select(s =>
    $"{(s.R != null && !s.R.WasCollected ? s.R.name : "?")}: {Math.Min(s.Next, s.Bones.Length)} of {s.Bones.Length} bones, {s.Best.Length} vertices, {s.Best.Count(b => b >= 0)} with a bone, {s.Ms:0} ms"));
}

/// <summary>
/// The bone view: screen marks over the Painter's model while the place mode is on (a canvas of our own under the
/// Armoury panel, nothing clickable): the skeleton's joints and lines (the bones the skins use), the picked piece and
/// its bone, its usual places in gold with their names, and the cursor's spot in cyan with the bone it would ride.
/// </summary>
internal static class BoneView
{
  static readonly Color Joint = new(0.78f, 0.86f, 1f, 0.85f);
  static readonly Color Bone = new(0.78f, 0.86f, 1f, 0.4f);
  static readonly Color Gold = new(0.95f, 0.76f, 0.3f, 1f);
  static readonly Color GoldLine = new(0.95f, 0.76f, 0.3f, 0.6f);
  static readonly Color Cyan = new(0.3f, 0.95f, 1f, 1f);
  static readonly Color CyanLine = new(0.3f, 0.95f, 1f, 0.5f);
  static readonly Color Shade = new(0f, 0f, 0f, 0.62f);
  static readonly Color Muted = new(0.85f, 0.85f, 0.85f, 1f);

  static GameObject? _root;
  static RectTransform? _lines, _rings, _dots, _backs, _texts;
  static readonly List<Image> Lines = new(), Rings = new(), Dots = new(), Backs = new();
  static readonly List<TextMeshProUGUI> Texts = new();
  static int _nLines, _nRings, _nDots, _nTexts;
  static readonly Dictionary<int, Sprite> RingSprites = new();
  static Transform[] _bones = Array.Empty<Transform>();
  static int[] _parent = Array.Empty<int>();
  static int _bonesFor;

  internal static void Forget()
  {
    _bones = Array.Empty<Transform>();
    _bonesFor = 0;
  }

  /// <summary>The nearest of a transform and its parents that the model's skins use as a bone.</summary>
  internal static Transform? BoneAbove(Transform model, Transform t)
  {
    Skeleton(model);
    var set = new HashSet<IntPtr>(_bones.Where(b => b != null).Select(b => b.Pointer));
    for (var p = t; p != null && p.Pointer != model.Pointer; p = p.parent)
    {
      if (set.Contains(p.Pointer))
      {
        return p;
      }
    }
    return null;
  }

  internal static void Hide()
  {
    if (_root != null && !_root.WasCollected && _root.activeSelf)
    {
      _root.SetActive(false);
    }
  }

  internal static string Describe() => _root == null || _root.WasCollected ? "bone view not built"
    : $"bone view {(_root.activeSelf ? "shown" : "hidden")}: {_nDots} marks, {_nLines} lines, {_nTexts} names; skeleton {_bones.Length} bones";

  static void Build()
  {
    _root = new GameObject("DoW4Armoury_BoneView");
    Object.DontDestroyOnLoad(_root);
    var canvas = Panel.Add<Canvas>(_root);
    canvas.renderMode = RenderMode.ScreenSpaceOverlay;
    // Under the Armoury panel (4980), over the Painter's 3D view.
    canvas.sortingOrder = 4970;
    // Drawn in this order: lines, marks, the names' shading, the names.
    _lines = Layer("Lines");
    _rings = Layer("Rings");
    _dots = Layer("Marks");
    _backs = Layer("Shades");
    _texts = Layer("Names");
    Lines.Clear();
    Rings.Clear();
    Dots.Clear();
    Backs.Clear();
    Texts.Clear();
  }

  static RectTransform Layer(string name)
  {
    var r = Panel.Node(name, _root!.transform);
    r.anchorMin = Vector2.zero;
    r.anchorMax = Vector2.zero;
    r.pivot = Vector2.zero;
    r.anchoredPosition = Vector2.zero;
    r.sizeDelta = Vector2.zero;
    return r;
  }

  /// <summary>The bones the model's drawn skins use, each with the nearest of its parents among them.</summary>
  static void Skeleton(Transform model)
  {
    if (_bonesFor == model.GetInstanceID() && _bones.Length > 0)
    {
      return;
    }
    _bonesFor = model.GetInstanceID();
    var set = new Dictionary<IntPtr, int>();
    var list = new List<Transform>();
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
    {
      var r = c.Cast<SkinnedMeshRenderer>();
      if (!Posed.Drawn(r) || r.bones == null)
      {
        continue;
      }
      foreach (var b in r.bones)
      {
        if (b != null && !set.ContainsKey(b.Pointer))
        {
          set[b.Pointer] = list.Count;
          list.Add(b);
        }
      }
    }
    _bones = list.ToArray();
    _parent = new int[_bones.Length];
    for (var i = 0; i < _bones.Length; i++)
    {
      _parent[i] = -1;
      for (var p = _bones[i].parent; p != null && p.Pointer != model.Pointer; p = p.parent)
      {
        if (set.TryGetValue(p.Pointer, out var k))
        {
          _parent[i] = k;
          break;
        }
      }
    }
  }

  internal static void Draw(Camera cam, Transform model, Mounted m, IReadOnlyList<(string Mount, Transform Bone, Vector3 At)> presets, Hit? hover)
  {
    if (_root == null || _root.WasCollected)
    {
      Build();
    }
    if (!_root!.activeSelf)
    {
      _root.SetActive(true);
    }
    _nLines = _nRings = _nDots = _nTexts = 0;
    Skeleton(model);
    Vector2? At(Vector3 world)
    {
      var s = cam.WorldToScreenPoint(world);
      return s.z > 0.01f ? new Vector2(s.x, s.y) : null;
    }
    if (Attach.Skeleton)
    {
      var screen = new Vector2?[_bones.Length];
      for (var i = 0; i < _bones.Length; i++)
      {
        screen[i] = _bones[i] != null && !_bones[i].WasCollected ? At(_bones[i].position) : null;
      }
      for (var i = 0; i < _bones.Length; i++)
      {
        if (screen[i] is { } a && _parent[i] >= 0 && screen[_parent[i]] is { } b)
        {
          Line(a, b, 1.5f, Bone);
        }
      }
      foreach (var s in screen)
      {
        if (s is { } p)
        {
          Dot(p, 5f, Joint, false);
        }
      }
    }
    // The picked piece and the bone it rides.
    if (m.Alive && m.Bone != null && !m.Bone.WasCollected && At(m.Bone.position) is { } pb && At(m.Go.transform.position) is { } pp)
    {
      Line(pb, pp, 2f, GoldLine);
      Dot(pb, 9f, Gold, false);
      Dot(pp, 7f, Color.white, true);
    }
    foreach (var (mount, bone, spot) in presets)
    {
      if (bone != null && !bone.WasCollected && At(bone.position + bone.rotation * spot) is { } p)
      {
        if (Attach.SnapShow > 0)
        {
          Ring(p, Attach.SnapShow, Color.white);
        }
        Dot(p, 14f, Gold, true);
        Text(p + new Vector2(0, 18), Panel.MountLabel(mount), Gold);
      }
    }
    if (hover != null && At(hover.Point) is { } hp)
    {
      if (At(hover.Point + hover.Normal * 0.06f) is { } tip)
      {
        Line(hp, tip, 2f, Cyan);
      }
      Dot(hp, 9f, Cyan, false);
      if (hover.Bone != null && !hover.Bone.WasCollected)
      {
        if (At(hover.Bone.position) is { } hb)
        {
          Line(hb, hp, 1.5f, CyanLine);
          Dot(hb, 11f, Cyan, true);
        }
        Text(hp + new Vector2(0, -20), Attach.BoneLabel(hover.Bone.name), Cyan);
      }
      else
      {
        Text(hp + new Vector2(0, -20), $"reading the bones {BoneMap.Progress * 100:0}%", Muted);
      }
    }
    Trim(Lines, _nLines);
    Trim(Rings, _nRings);
    Trim(Dots, _nDots);
    Trim(Backs, _nTexts);
    Trim(Texts, _nTexts);
  }

  static void Trim<T>(List<T> pool, int used) where T : Component
  {
    for (var i = used; i < pool.Count; i++)
    {
      if (pool[i] != null && !pool[i].WasCollected && pool[i].gameObject.activeSelf)
      {
        pool[i].gameObject.SetActive(false);
      }
    }
  }

  static Image Next(List<Image> pool, RectTransform parent, int index)
  {
    if (index >= pool.Count || pool[index] == null || pool[index].WasCollected)
    {
      var r = Panel.Node("m", parent);
      r.anchorMin = Vector2.zero;
      r.anchorMax = Vector2.zero;
      var img = Panel.Add<Image>(r.gameObject);
      img.raycastTarget = false;
      if (index >= pool.Count)
      {
        pool.Add(img);
      }
      else
      {
        pool[index] = img;
      }
    }
    var i = pool[index];
    if (!i.gameObject.activeSelf)
    {
      i.gameObject.SetActive(true);
    }
    return i;
  }

  static void Line(Vector2 a, Vector2 b, float width, Color color)
  {
    var d = b - a;
    var len = d.magnitude;
    if (len < 0.5f)
    {
      return;
    }
    var img = Next(Lines, _lines!, _nLines++);
    var r = img.rectTransform;
    r.pivot = new Vector2(0f, 0.5f);
    r.anchoredPosition = a;
    r.sizeDelta = new Vector2(len, width);
    r.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
    img.color = color;
  }

  /// <summary>A circle outline (2 px) of a radius in screen pixels, centred on a point.</summary>
  static void Ring(Vector2 at, float radius, Color color)
  {
    var sprite = RingSprite(Mathf.RoundToInt(radius));
    var img = Next(Rings, _rings!, _nRings++);
    if (img.sprite == null || img.sprite.Pointer != sprite.Pointer)
    {
      img.sprite = sprite;
    }
    var r = img.rectTransform;
    r.pivot = new Vector2(0.5f, 0.5f);
    r.anchoredPosition = at;
    r.sizeDelta = new Vector2(sprite.rect.width, sprite.rect.height);
    r.localRotation = Quaternion.identity;
    img.color = color;
  }

  static Sprite RingSprite(int radius)
  {
    if (RingSprites.TryGetValue(radius, out var made) && made != null && !made.WasCollected)
    {
      return made;
    }
    var size = radius * 2 + 7;
    var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear };
    var c = (size - 1) / 2f;
    for (var y = 0; y < size; y++)
    {
      for (var x = 0; x < size; x++)
      {
        var d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
        // White on the circle (1 px each side), a dark edge outside it so it reads on light armour too.
        var a = Mathf.Clamp01(1.5f - Mathf.Abs(d - radius));
        var dark = Mathf.Clamp01(1.5f - Mathf.Abs(d - radius - 2f)) * 0.7f;
        tex.SetPixel(x, y, a >= dark ? new Color(1f, 1f, 1f, a) : new Color(0f, 0f, 0f, dark));
      }
    }
    tex.Apply();
    var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    sprite.hideFlags = HideFlags.HideAndDontSave;
    RingSprites[radius] = sprite;
    return sprite;
  }

  /// <summary>A square mark; diamond: turned 45 degrees, with a dark rim.</summary>
  static void Dot(Vector2 at, float size, Color color, bool diamond)
  {
    if (diamond)
    {
      Square(at, size + 4f, Shade, true);
    }
    Square(at, size, color, diamond);
  }

  static void Square(Vector2 at, float size, Color color, bool turned)
  {
    var img = Next(Dots, _dots!, _nDots++);
    var r = img.rectTransform;
    r.pivot = new Vector2(0.5f, 0.5f);
    r.anchoredPosition = at;
    r.sizeDelta = new Vector2(size, size);
    r.localRotation = turned ? Quaternion.Euler(0, 0, 45f) : Quaternion.identity;
    img.color = color;
  }

  static void Text(Vector2 at, string text, Color color)
  {
    var i = _nTexts++;
    if (i >= Texts.Count || Texts[i] == null || Texts[i].WasCollected)
    {
      var r = Panel.Node("name", _texts!);
      r.anchorMin = Vector2.zero;
      r.anchorMax = Vector2.zero;
      r.pivot = new Vector2(0.5f, 0.5f);
      var t = Panel.Add<TextMeshProUGUI>(r.gameObject);
      if (Panel.Font != null)
      {
        t.font = Panel.Font;
      }
      t.fontSize = 17;
      t.fontStyle = FontStyles.Bold;
      t.alignment = TextAlignmentOptions.Center;
      t.enableWordWrapping = false;
      t.raycastTarget = false;
      if (i >= Texts.Count)
      {
        Texts.Add(t);
      }
      else
      {
        Texts[i] = t;
      }
    }
    var label = Texts[i];
    if (!label.gameObject.activeSelf)
    {
      label.gameObject.SetActive(true);
    }
    if (label.text != text)
    {
      label.text = text;
    }
    label.color = color;
    var size = label.GetPreferredValues(text) + new Vector2(12, 4);
    label.rectTransform.sizeDelta = size;
    label.rectTransform.anchoredPosition = at;
    var back = Next(Backs, _backs!, i);
    var br = back.rectTransform;
    br.pivot = new Vector2(0.5f, 0.5f);
    br.anchoredPosition = at;
    br.sizeDelta = size;
    br.localRotation = Quaternion.identity;
    back.color = Shade;
  }
}

/// <summary>Win32 mouse and window (as DoW4 Painter's Freehand reads them; the game's input layers stay untouched).</summary>
internal static class Win
{
  [StructLayout(LayoutKind.Sequential)]
  struct RECT { public int Left, Top, Right, Bottom; }

  [StructLayout(LayoutKind.Sequential)]
  struct POINT { public int X, Y; }

  delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

  [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
  [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out RECT r);
  [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr hwnd, ref POINT p);
  [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);

  static IntPtr _game;

  static IntPtr Game()
  {
    if (_game != IntPtr.Zero)
    {
      return _game;
    }
    var pid = (uint)Environment.ProcessId;
    EnumWindows((h, _) =>
    {
      GetWindowThreadProcessId(h, out var p);
      var cls = new StringBuilder(64);
      GetClassName(h, cls, cls.Capacity);
      if (p == pid && IsWindowVisible(h) && cls.ToString() == "UnityWndClass")
      {
        _game = h;
        return false;
      }
      return true;
    }, IntPtr.Zero);
    return _game;
  }

  internal static bool GameFocused() => GetForegroundWindow() == Game();

  internal static bool KeyHeld(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

  /// <summary>The cursor in Unity screen pixels (from the bottom left).</summary>
  internal static Vector2 Cursor()
  {
    var g = Game();
    GetCursorPos(out var p);
    ScreenToClient(g, ref p);
    GetClientRect(g, out var r);
    return new Vector2(p.X, r.Bottom - r.Top - p.Y);
  }
}

/// <summary>While placing, a click on the unit is the Armoury's: the Painter doesn't select the part under it.</summary>
[HarmonyPatch]
internal static class PlaceInput
{
  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterPartSelectionInputMode), nameof(ArmyPainterPartSelectionInputMode.LeftMouseButton))]
  static bool PartPick(bool handled, ref bool __result)
  {
    if (!Attach.Placing)
    {
      return true;
    }
    __result = handled;
    Attach.Blocked++;
    return false;
  }
}
