using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Object = UnityEngine.Object;

namespace DoW4.Armoury;

/// <summary>
/// The Painter's grey hover on a piece (BACKLOG: "grey hover selector on pieces"). The game greys the hovered part in the
/// unit's own bake (its highlight layer); a piece can't take that layer (its maps are the unit's: on a piece's layout they
/// drew patches of the unit's texture, see Bake.WithSelection). So the hovered piece part (DoW4 Painter puts the piece's own
/// pair into the scene's hovered part, StudioArmoury.Hover) gets a see-through grey copy of just its triangles drawn over
/// it: same mesh, same bones, one material type's triangles (the bake mesh's submesh), HDRP/Unlit transparent.
/// Dev bridge "hovershade on|off|info|test <piece id>|test off".
/// </summary>
internal static class HoverShade
{
  internal static bool On = true;
  /// <summary>Bridge test only ("hovershade test <piece>"): this pair counts as hovered (no mouse needed).</summary>
  internal static Vector2Int? Force;
  static GameObject? _go;
  static Mounted? _m;
  static int _type = -1, _version = -1;
  static Material? _mat;
  static Mesh? _mesh;
  static string _note = "";

  internal static string Info => $"hover shade {(On ? "on" : "off")}; {(_go != null && !_go.WasCollected && _go.activeSelf ? $"showing on {_m?.Pack.Id} type {_type}" : "not showing")}; {_note}";

  static Material? Mat()
  {
    if (_mat != null && !_mat.WasCollected)
    {
      return _mat;
    }
    var sh = Shader.Find("HDRP/Unlit");
    if (sh == null)
    {
      foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<Shader>()))
      {
        if (o.TryCast<Shader>() is { } s && s.name == "HDRP/Unlit")
        {
          sh = s;
          break;
        }
      }
    }
    if (sh == null)
    {
      _note = "no HDRP/Unlit shader";
      return null;
    }
    var m = new Material(sh) { name = "Armoury hover shade" };
    KeptAssets.Keep(m);
    m.SetFloat("_SurfaceType", 1f);
    m.SetFloat("_BlendMode", 0f);
    m.SetColor("_UnlitColor", new Color(0.62f, 0.62f, 0.62f, 0.38f));
    m.SetFloat("_ZWrite", 0f);
    m.SetFloat("_TransparentZWrite", 0f);
    m.SetFloat("_ZTestTransparent", (float)CompareFunction.LessEqual);
    try
    {
      HDMaterial.ValidateMaterial(m);
    }
    catch (Exception e)
    {
      _note = "ValidateMaterial: " + e.Message;
    }
    return _mat = m;
  }

  internal static void Hide()
  {
    if (_go != null && !_go.WasCollected && _go.activeSelf)
    {
      _go.SetActive(false);
    }
  }

  /// <summary>Every frame with the Armoury on.</summary>
  internal static void Tick()
  {
    if (!On || Mounts.List.Count == 0)
    {
      Hide();
      return;
    }
    Vector2Int hp;
    try
    {
      if (Mounts.Scene is not { } sc)
      {
        Hide();
        return;
      }
      hp = Force ?? sc._hoveredBodyPart;
    }
    catch (Exception)
    {
      Hide();
      return;
    }
    var m = PieceParts.PieceOf(hp.x, hp.y);
    if (m == null || !m.Alive || !m.Go.activeInHierarchy || m.Renderer == null || m.Renderer.WasCollected || !m.Renderer.enabled)
    {
      Hide();
      return;
    }
    if (m != _m || hp.y != _type || m.MeshVersion != _version || _go == null || _go.WasCollected)
    {
      Build(m, hp.y);
    }
    if (_go != null && !_go.WasCollected && !_go.activeSelf)
    {
      _go.SetActive(true);
    }
  }

  static void Build(Mounted m, int type)
  {
    if (_go != null && !_go.WasCollected)
    {
      Object.Destroy(_go);
    }
    if (_mesh != null && !_mesh.WasCollected)
    {
      Object.Destroy(_mesh);
    }
    _go = null;
    _m = m;
    _type = type;
    _version = m.MeshVersion;
    var mat = Mat();
    if (mat == null || m.BakeMesh == null || type < 0 || type >= m.BakeMesh.subMeshCount)
    {
      return;
    }
    // The render mesh as it is now (bent to the armour, skin weights and all), with only that type's triangles.
    var mesh = Object.Instantiate(m.RenderMesh);
    mesh.name = "Armoury hover " + m.Pack.Id;
    mesh.subMeshCount = 1;
    mesh.SetTriangles((Il2CppStructArray<int>)m.BakeMesh.GetTriangles(type), 0);
    _mesh = mesh;
    var go = new GameObject("Armoury_HoverShade");
    go.transform.SetParent(m.Go.transform, false);
    Renderer r;
    if (m.Renderer.TryCast<SkinnedMeshRenderer>() is { } smr)
    {
      var o = go.AddComponent<SkinnedMeshRenderer>();
      o.sharedMesh = mesh;
      o.bones = smr.bones;
      o.rootBone = smr.rootBone;
      o.updateWhenOffscreen = true;
      r = o;
    }
    else
    {
      go.AddComponent<MeshFilter>().sharedMesh = mesh;
      r = go.AddComponent<MeshRenderer>();
    }
    r.sharedMaterial = mat;
    r.shadowCastingMode = ShadowCastingMode.Off;
    r.receiveShadows = false;
    go.layer = m.Go.layer;
    _go = go;
    _note = $"built for {m.Pack.Id} type {type} ({mesh.triangles.Length / 3} triangles)";
  }
}
