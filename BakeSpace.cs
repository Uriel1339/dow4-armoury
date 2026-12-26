using Il2CppInterop.Runtime;
using KingArt.Dow.ArmyPainter;
using KingArt.Rendering.DecalBaker;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DoW4.Armoury;

/// <summary>
/// Dec 23 (Andreas: "gradients and such don't work on these custom pieces for some reason"): the Painter's gradients
/// (and the game's) lie in the unit's own mesh space: the bake draws each texel's position from its bake mesh
/// (ArmyPainterResourceLibrary._positionTexture, a UVPositionTexture: the mesh's vertex positions rendered into its UV
/// layout, no transform) and colours it by where that position sits in the scheme's gradient (the archetype's
/// GradientBounds). The unit's bake mesh is its rest-pose mesh (the skins' mesh space, not as posed). A piece's bake
/// mesh had the pack's own vertex positions (a few centimetres round the mount point, or the source model's space for
/// skinned pieces), so the gradient saw every piece at one spot: one flat colour. Before each bake the piece's bake
/// mesh now takes the positions it would have on the unit at rest: each vertex as posed, taken back through the
/// unit's bone it rides (that bone's bindpose in the unit's skins), and its normals turned the same way.
/// </summary>
internal static class BakeSpace
{
  /// <summary>"rest" (default): the piece's bake mesh in the unit's rest-pose mesh space (the unit's bake mesh's);
  /// "model": as posed, in the model transform's space; "off": the pack's own positions, as before 0.4.3. The dev
  /// bridge "bakespace rest|model|off" switches, to compare.</summary>
  internal static string Mode = "rest";

  /// <summary>Dev bridge "bakespace shift x y z": metres added to every piece's bake positions (a test that the bake
  /// reads them: with the position map bound, a shift changes the colours; turn 4, without it, it didn't).</summary>
  internal static Vector3 Shift = Vector3.zero;

  static Mesh? _posed;

  /// <summary>Puts the piece's bake mesh where the piece is on the unit (Mode). Returns a note ("" when done).</summary>
  internal static string Apply(Mounted m)
  {
    if (!m.Alive || m.BakeMesh == null || m.BakeMesh.WasCollected || m.Model == null || m.Model.WasCollected)
    {
      return "";
    }
    Vector3[] v;
    Vector3[]? n;
    if (Mode == "off")
    {
      v = m.RenderMesh.vertices;
      n = m.RenderMesh.normals;
    }
    else if (m.Renderer.TryCast<SkinnedMeshRenderer>() is { } smr)
    {
      var posed = KeptAssets.Scratch(ref _posed, "Armoury_bakespace");
      smr.BakeMesh(posed, true);
      v = posed.vertices;
      n = posed.normals;
      var toWorld = Hide.SkinToWorld(smr);
      if (Mode == "rest" && RestOfSkin(m, smr, toWorld, v, n) is { } note)
      {
        return note;
      }
      if (Mode != "rest")
      {
        Move(v, n, m.Model.worldToLocalMatrix * toWorld);
      }
    }
    else
    {
      v = m.RenderMesh.vertices;
      n = m.RenderMesh.normals;
      var toWorld = m.Go.transform.localToWorldMatrix;
      var toUnit = Mode == "rest" && ToRest(m.Bone, Binds(m.Model)) is { } rest ? rest : m.Model.worldToLocalMatrix;
      Move(v, n, toUnit * toWorld);
    }
    if (v == null || v.Length != m.BakeMesh.vertexCount)
    {
      return $", bake space kept ({v?.Length ?? -1} vertices, bake mesh {m.BakeMesh.vertexCount})";
    }
    m.BakeMesh.vertices = v;
    if (n != null && n.Length == v.Length)
    {
      m.BakeMesh.normals = n;
    }
    if (Shift != Vector3.zero)
    {
      for (var i = 0; i < v.Length; i++)
      {
        v[i] += Shift;
      }
      m.BakeMesh.vertices = v;
    }
    m.BakeMesh.RecalculateBounds();
    return "";
  }

  /// <summary>Dec 23 round 3: turn 4 showed the piece reading positions that aren't its own (its bake mesh shifted by
  /// +5 m or -3 m: same colour; the style itself reaches it: a gradient that whitens the whole unit whitens the pieces).
  /// The layer shader (ArmyPainterBrushLayer) reads each texel's position from the global "_PositionTexture"; the game
  /// draws that map (UVPositionTexture.Bind: position pass, then dilation) for the unit's bake only
  /// (ArmyPainterResourceLibrary.SetupGlobalVariables, a temporary render texture of the unit's bake command buffer).
  /// A piece's bake never had one of its own. Turn 5: the library's Setup run in a buffer of our own is gone before the
  /// bake draws (temporary texture). Turn 6: the piece's own map, drawn here and bound with Shader.SetGlobalTexture
  /// around Bake(), still didn't reach it: the bake draws its layers later (RenderCallback, in the frame's render), with
  /// the global bound elsewhere by then. Now: the piece's map (Mounted.PosRt) is drawn from its bake mesh (in the unit's
  /// rest space, Apply) before each bake with the game's position pass, and bound on the bake's own command buffer when
  /// it draws, at RenderCallback (SceneHooks; matched by the piece's model data). Turn 7: gradients follow the piece
  /// (bound at RenderCallback alone, or before each brush layer alone: same result; RenderCallback kept). Scheme
  /// decals now land on pieces too (the Ultramarines chest emblem on an SM2 cuirass).
  /// "on" (default) or "off" (as before 0.4.4). Dev bridge "posmap on|off".</summary>
  internal static string PosMap = "on";

  static readonly int PositionId = Shader.PropertyToID("_PositionTexture");
  static readonly HashSet<string> PosToldFailed = new();
  /// <summary>Binds made at a piece's RenderCallback (dev bridge "posprobe").</summary>
  static int _callbackBinds;

  /// <summary>Draws the piece's position map (the game's position pass over its bake mesh, no dilation) for its next
  /// bake. Returns a note for the bake line ("" when drawn or off).</summary>
  internal static string Begin(Mounted m, ArmyPainterResourceLibrary? lib)
  {
    if (PosMap == "off")
    {
      return "";
    }
    var pos = lib != null && !lib.WasCollected ? lib._positionTexture : null;
    var mat = pos?._material;
    if (pos == null || mat == null || m.BakeMesh == null || m.BakeMesh.WasCollected)
    {
      return ", no position map (no position pass)";
    }
    try
    {
      var size = m.Pack.Size;
      if (m.PosRt == null || m.PosRt.WasCollected || m.PosRt.width != size || m.PosRt.graphicsFormat != pos._format)
      {
        if (m.PosRt != null && !m.PosRt.WasCollected)
        {
          m.Owned.Remove(m.PosRt);
          Object.Destroy(m.PosRt);
        }
        m.PosRt = new RenderTexture(size, size, 0, pos._format)
        {
          name = "Armoury_" + m.Pack.Id + "_positions",
          filterMode = FilterMode.Point,
          wrapMode = TextureWrapMode.Clamp,
        };
        m.PosRt.Create();
        m.Owned.Add(m.PosRt);
      }
      // As DoW4 Painter's Freehand draws a model's position map (LodMap.cs PosMap.Render): the pass places each
      // triangle at its UVs and writes its positions. Turn 6: the box of each piece's map matched its bake mesh bounds.
      var cmd = new CommandBuffer { name = "Armoury position map" };
      cmd.SetRenderTarget(m.PosRt);
      cmd.ClearRenderTarget(false, true, new Color(0, 0, 0, 0));
      cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
      for (var s = 0; s < m.BakeMesh.subMeshCount; s++)
      {
        cmd.DrawMesh(m.BakeMesh, Matrix4x4.identity, mat, s, pos._positionPass);
      }
      Graphics.ExecuteCommandBuffer(cmd);
      cmd.Release();
      return "";
    }
    catch (Exception e)
    {
      if (PosToldFailed.Add(e.Message))
      {
        Plugin.Logger.LogWarning($"Armoury: position map for {m.Pack.Id}: {e.Message}");
      }
      return ", no position map (" + e.Message + ")";
    }
  }

  /// <summary>RenderCallback prefix (SceneHooks): a piece's bake is drawing; its position map goes on its command buffer.</summary>
  internal static void OnRenderCallback(ArmyPainterModelBaker? baker, CommandBuffer? cmd)
  {
    if (PosMap == "on" && cmd != null && MapOf(baker) is { } rt)
    {
      cmd.SetGlobalTexture(PositionId, rt);
      _callbackBinds++;
    }
  }

  /// <summary>The position map of the piece this baker bakes (by its model data: the baker that renders isn't always the
  /// one that was made, DoW4 Painter StudioBake, Dec 20), or null.</summary>
  static RenderTexture? MapOf(ArmyPainterModelBaker? baker)
  {
    if (baker == null || Mounts.List.Count == 0)
    {
      return null;
    }
    var md = baker._modelData;
    if (md == null)
    {
      return null;
    }
    var p = md.Pointer;
    foreach (var m in Mounts.List)
    {
      if (m.Data != null && m.Data.Pointer == p)
      {
        return m.PosRt != null && !m.PosRt.WasCollected ? m.PosRt : null;
      }
    }
    return null;
  }

  /// <summary>Dev bridge "posprobe": the binds made so far; per piece on show, its bake mesh, its position map (texels
  /// and their box, which should match the bake mesh's bounds); what "_PositionTexture" holds now.</summary>
  internal static string Probe()
  {
    var o = new List<string> { $"position map {PosMap}; binds at RenderCallback {_callbackBinds}" };
    foreach (var m in Mounts.List.Where(x => x.Alive && x.Data != null))
    {
      var map = m.PosRt != null && !m.PosRt.WasCollected ? $"{m.PosRt.width}x{m.PosRt.height} {m.PosRt.graphicsFormat} {Box(m.PosRt)}" : "none";
      o.Add($"piece {m.Pack.Id}: bake mesh {B(m.BakeMesh.bounds)}; position map {map}");
    }
    var g = Shader.GetGlobalTexture(PositionId);
    o.Add("_PositionTexture now: " + (g == null || g.WasCollected ? "none" : $"{g.name} {g.width}x{g.height}"));
    return string.Join("\n", o);
  }

  /// <summary>The box of the non-empty texels of a position map (every texel read back, floats).</summary>
  static string Box(RenderTexture rt)
  {
    var tmp = RenderTexture.GetTemporary(rt.width, rt.height, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
    try
    {
      var cmd = new CommandBuffer { name = "Armoury position probe" };
      cmd.Blit(new RenderTargetIdentifier(rt), new RenderTargetIdentifier(tmp));
      Graphics.ExecuteCommandBuffer(cmd);
      cmd.Release();
      var prev = RenderTexture.active;
      RenderTexture.active = tmp;
      var t = new Texture2D(rt.width, rt.height, TextureFormat.RGBAFloat, false, true);
      t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
      t.Apply(false, false);
      RenderTexture.active = prev;
      var f = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(t.GetRawTextureData().AsSpan());
      var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
      var max = -min;
      var n = 0;
      var total = rt.width * rt.height;
      for (var i = 0; i < total; i++)
      {
        float x = f[i * 4], y = f[i * 4 + 1], z = f[i * 4 + 2];
        if ((x == 0 && y == 0 && z == 0) || float.IsNaN(x) || float.IsInfinity(x))
        {
          continue;
        }
        min = Vector3.Min(min, new Vector3(x, y, z));
        max = Vector3.Max(max, new Vector3(x, y, z));
        n++;
      }
      Object.Destroy(t);
      return n == 0 ? "(empty)" : $"{n} texels ({100f * n / total:0}%) {V(min)}..{V(max)}";
    }
    finally
    {
      RenderTexture.ReleaseTemporary(tmp);
    }
  }

  static void Move(Vector3[] v, Vector3[]? n, Matrix4x4 to)
  {
    var normals = n != null && n.Length == v.Length;
    for (var i = 0; i < v.Length; i++)
    {
      v[i] = to.MultiplyPoint3x4(v[i]);
      if (normals)
      {
        n![i] = to.MultiplyVector(n[i]).normalized;
      }
    }
  }

  /// <summary>A skinned piece as posed (vertices in its renderer's space) back to the unit's rest: each vertex through
  /// the unit bones it rides, by its weights. Null when done, else why not.</summary>
  static string? RestOfSkin(Mounted m, SkinnedMeshRenderer smr, Matrix4x4 toWorld, Vector3[] v, Vector3[]? n)
  {
    var bones = smr.bones;
    var bw = m.RenderMesh.boneWeights;
    if (bones == null || bw == null || bw.Length != v.Length)
    {
      return $", bake space kept (no weights: {bw?.Length ?? -1} for {v.Length} vertices)";
    }
    var binds = Binds(m.Model);
    var back = new Matrix4x4?[bones.Length];
    for (var j = 0; j < bones.Length; j++)
    {
      back[j] = ToRest(bones[j], binds) is { } r ? r * toWorld : null;
    }
    var fallback = m.Model.worldToLocalMatrix * toWorld;
    var normals = n != null && n.Length == v.Length;
    for (var i = 0; i < v.Length; i++)
    {
      var w = bw[i];
      var p = Vector3.zero;
      var q = Vector3.zero;
      var sum = 0f;
      for (var k = 0; k < 4; k++)
      {
        var (j, wt) = k switch
        {
          0 => (w.boneIndex0, w.weight0),
          1 => (w.boneIndex1, w.weight1),
          2 => (w.boneIndex2, w.weight2),
          _ => (w.boneIndex3, w.weight3),
        };
        if (wt <= 0f || j < 0 || j >= back.Length || back[j] is not { } b)
        {
          continue;
        }
        p += wt * b.MultiplyPoint3x4(v[i]);
        if (normals)
        {
          q += wt * b.MultiplyVector(n![i]);
        }
        sum += wt;
      }
      if (sum <= 1e-5f)
      {
        p = fallback.MultiplyPoint3x4(v[i]);
        q = normals ? fallback.MultiplyVector(n![i]) : Vector3.zero;
        sum = 1f;
      }
      v[i] = p / sum;
      if (normals)
      {
        n![i] = q.normalized;
      }
    }
    return null;
  }

  /// <summary>The unit's bones with their bindposes (from its own skins: a bone listed with an identity bindpose is no
  /// rest pose, Mounts.RestIn).</summary>
  static Dictionary<IntPtr, Matrix4x4> Binds(Transform model)
  {
    var d = new Dictionary<IntPtr, Matrix4x4>();
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), true))
    {
      var r = c.Cast<SkinnedMeshRenderer>();
      if (r.gameObject.name.StartsWith("Armoury_", StringComparison.Ordinal))
      {
        continue;
      }
      var bones = r.bones;
      var binds = r.sharedMesh != null ? r.sharedMesh.bindposes : null;
      if (bones == null || binds == null || binds.Length != bones.Length)
      {
        continue;
      }
      for (var i = 0; i < bones.Length; i++)
      {
        if (bones[i] != null && !Identity(binds[i]) && !d.ContainsKey(bones[i].Pointer))
        {
          d[bones[i].Pointer] = binds[i];
        }
      }
    }
    return d;
  }

  /// <summary>World space to the unit's rest-pose mesh space through this bone (or its nearest parent with a bindpose):
  /// the inverse of the skinning matrix (bone's localToWorld times its bindpose). Null when none of them has one.</summary>
  static Matrix4x4? ToRest(Transform? bone, Dictionary<IntPtr, Matrix4x4> binds)
  {
    for (var t = bone; t != null; t = t.parent)
    {
      if (binds.TryGetValue(t.Pointer, out var b))
      {
        return (t.localToWorldMatrix * b).inverse;
      }
    }
    return null;
  }

  static bool Identity(Matrix4x4 m)
  {
    for (var r = 0; r < 4; r++)
    {
      for (var c = 0; c < 4; c++)
      {
        if (Mathf.Abs(m[r, c] - (r == c ? 1f : 0f)) > 1e-4f)
        {
          return false;
        }
      }
    }
    return true;
  }

  /// <summary>Dev bridge "bakespace [rest|model|off]": the mode; the unit's bake meshes; per skin of the unit, how many
  /// of its rest vertices the first bake mesh holds (same space) and how far its posed vertices land from their rest
  /// ones when taken back through their main bone (the ToRest check); each piece's bake mesh.</summary>
  internal static string Describe()
  {
    var o = new List<string> { $"bake space {Mode}, shift {V(Shift)}, position map {PosMap}" };
    var model = Mounts.Model;
    var scene = Mounts.Scene;
    if (model == null || scene == null)
    {
      return o[0] + "; no model on show";
    }
    o.Add($"model {model.name}: at {V(model.position)}, turn {V(model.rotation.eulerAngles)}, scale {V(model.lossyScale)}");
    var bakers = scene._bakers;
    HashSet<(int, int, int)>? first = null;
    for (var i = 0; bakers != null && i < bakers.Count; i++)
    {
      var md = bakers[i]?._modelData;
      var mesh = md?._mesh;
      if (mesh == null)
      {
        continue;
      }
      o.Add($"baker {i} {md!.name}: mesh {mesh.name} {mesh.vertexCount} v, {mesh.subMeshCount} submeshes, bounds {B(mesh.bounds)}, readable {mesh.isReadable}");
      if (first == null && mesh.isReadable)
      {
        first = new HashSet<(int, int, int)>();
        Vector3[] all = mesh.vertices;
        foreach (var x in all)
        {
          first.Add(Mm(x));
        }
      }
    }
    var binds = Binds(model);
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
    {
      var r = c.Cast<SkinnedMeshRenderer>();
      var mesh = r.sharedMesh;
      if (mesh == null || r.gameObject.name.StartsWith("Armoury_", StringComparison.Ordinal) || !mesh.isReadable)
      {
        continue;
      }
      Vector3[] rest = mesh.vertices;
      var posed = new Mesh();
      r.BakeMesh(posed, true);
      Vector3[] vs = posed.vertices;
      Object.Destroy(posed);
      if (vs == null || vs.Length != rest.Length || rest.Length == 0)
      {
        continue;
      }
      var inBaker = first == null ? "-" : $"{rest.Count(x => first.Contains(Mm(x))) * 100 / rest.Length}%";
      // posed back to rest through the main bone, where one bone carries the vertex
      var toWorld = Hide.SkinToWorld(r);
      var bones = r.bones;
      var bw = mesh.boneWeights;
      double err = 0;
      var count = 0;
      for (var i = 0; bw != null && i < vs.Length && i < bw.Length; i += 7)
      {
        if (bw[i].weight0 < 0.99f || bw[i].boneIndex0 >= bones.Length || ToRest(bones[bw[i].boneIndex0], binds) is not { } back)
        {
          continue;
        }
        err += Vector3.Distance(back.MultiplyPoint3x4(toWorld.MultiplyPoint3x4(vs[i])), rest[i]);
        count++;
      }
      var local = model.worldToLocalMatrix * r.transform.localToWorldMatrix;
      o.Add($"skin {r.gameObject.name}: mesh {mesh.name} {mesh.vertexCount} v, rest bounds {B(mesh.bounds)}, in baker mesh {inBaker}, "
        + $"posed back to rest off by {(count > 0 ? err / count * 1000 : -1):F1} mm ({count} checked), at {V(local.GetColumn(3))} in the model");
    }
    var data = PainterHooks.Painter?.SelectedPreset?.SchemeData ?? PainterHooks.Painter?._workingScheme;
    var arch = scene._archetype?.Identifier ?? "";
    if (data != null && arch != "" && data.TryGetArchetypeData(arch, out var ad) && ad != null)
    {
      o.Add($"scheme {data.Title}: gradient bounds of {arch} {V(ad.GradientBounds)}");
    }
    // Dec 23 (pads against the helmet, measured offline): each piece's bake mesh vertices (after a bake in "rest": the
    // unit's rest-pose mesh space) as little-endian float32 x,y,z in BepInEx/cache/DoW4Armoury-bakespace/<id>.f32.
    var dump = Path.Combine(BepInEx.Paths.CachePath, "DoW4Armoury-bakespace");
    foreach (var m in Mounts.List.Where(x => x.Alive))
    {
      o.Add($"piece {m.Pack.Id}: bake mesh bounds {B(m.BakeMesh.bounds)}, render mesh bounds {B(m.RenderMesh.bounds)}");
      try
      {
        Directory.CreateDirectory(dump);
        Vector3[] vs = m.BakeMesh.vertices;
        var bytes = new byte[vs.Length * 12];
        for (var i = 0; i < vs.Length; i++)
        {
          BitConverter.TryWriteBytes(bytes.AsSpan(i * 12), vs[i].x);
          BitConverter.TryWriteBytes(bytes.AsSpan(i * 12 + 4), vs[i].y);
          BitConverter.TryWriteBytes(bytes.AsSpan(i * 12 + 8), vs[i].z);
        }
        File.WriteAllBytes(Path.Combine(dump, string.Concat(m.Pack.Id.Split(Path.GetInvalidFileNameChars())) + ".f32"), bytes);
      }
      catch (Exception e)
      {
        o.Add($"  dump: {e.Message}");
      }
    }
    return string.Join("\n", o);
  }

  static (int, int, int) Mm(Vector3 x) => ((int)Mathf.Round(x.x * 1000f), (int)Mathf.Round(x.y * 1000f), (int)Mathf.Round(x.z * 1000f));

  static string V(Vector3 v) => FormattableString.Invariant($"({v.x:F3}, {v.y:F3}, {v.z:F3})");

  static string B(Bounds b) => $"{V(b.min)}..{V(b.max)}";
}
