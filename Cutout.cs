using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Object = UnityEngine.Object;

namespace DoW4.Armoury;

/// <summary>
/// Alpha-tested cards (Dec 22, the SM2 plumes, crests, feathers and fur: SM2 draws them as flat cards whose texture alpha
/// holds the strands). A pack with part.json "cutout" (the alpha under which a texel isn't drawn) keeps its albedo.png
/// alpha in its base colour map's alpha (Pack.PrepareMaterials) and its cards in a second submesh (Pack.SplitCards).
/// The game's unit shader (DoW/Models) ships without its alpha-test variant (Dec 22 in game: _ALPHATEST_ON, dissolve
/// and HDRP/Lit with alpha test all drew the cards whole), so the cards get a copy of one of the game's own alpha-tested
/// materials (Template: a material the Painter's scene has loaded, its keywords kept so its variant exists; the
/// DoW/Environment walkway grating, in game Dec 22) showing the piece's textures, baked ones included (Sync), and the
/// pack's alpha as its own _Alpha texture. A template without an alpha texture reads the alpha from the base colour
/// map, which the bake's render texture doesn't keep: RestoreAlpha writes it back after each bake. Dev bridge: "alphascan", "matdesc", "matset", "rtalpha", "cutout".
/// </summary>
internal static class Cutout
{
  /// <summary>"template": the cards drawn with a copy of the game's alpha-tested material; "off": with the piece's own
  /// material (opaque cards, for comparison).</summary>
  internal static string Mode = "template";

  /// <summary>The game materials the cards' material is copied from, first found first (names as loaded; the
  /// Painter's scene has them).</summary>
  internal static string[] Templates =
  {
    "atlas_industrial-walkway_06_mat_cutout_(PixelDepthOffsetSettings_Variant)",
    "atlas_industrial-walkway_04_mat_(PixelDepthOffsetSettings_Variant)",
    "atlas_industrial-walkway_03_mat_(PixelDepthOffsetSettings_Variant)",
  };

  /// <summary>When none of Templates is loaded: any loaded material of this shader with alpha test on and the same
  /// keywords as the walkways (Dec 22: DoW/Environment cuts the cards cleanly; the scaffolding's DoW/GPBuilding needs the
  /// alpha in the base colour map).</summary>
  const string TemplateShader = "DoW/Environment";

  static readonly string[] TemplateKeywords = { "_ALPHATEST_ON", "_DEPTHOFFSET_ON", "_USER_FEATURE_NONE", "_VERTEX_MOTION_NONE" };

  const string LastTemplate = "adm_shared_scaffolding_dissolve_mat";

  /// <summary>After each bake the piece's alpha is written into the bake's base colour render texture (the bake doesn't
  /// carry it).</summary>
  internal static bool Restore = true;

  internal static string Note = "";

  static Material? _template;

  const string DeadShader = "Hidden/InternalErrorShader";

  /// <summary>Whether the material still has its shader. The game unloads the Painter scene's shaders when a battle loads:
  /// the materials stay and draw purple (Dec 27 in game: Painter first, then a battle, purple crests and fur).</summary>
  static bool Alive(Material? m) => m != null && !m.WasCollected && m.shader is { } s && s != null && s.name != DeadShader && s.isSupported;

  /// <summary>The loaded game material the cards copy (null when none is loaded).</summary>
  internal static Material? Template()
  {
    if (Alive(_template))
    {
      return _template;
    }
    _template = null;
    var all = Resources.FindObjectsOfTypeAll(Il2CppType.Of<Material>());
    var mats = new List<Material>();
    foreach (var o in all)
    {
      if (o.TryCast<Material>() is { } mat && Alive(mat) && !mat.name.StartsWith("Armoury_"))
      {
        mats.Add(mat);
      }
    }
    Material? found = null;
    foreach (var name in Templates)
    {
      found ??= mats.FirstOrDefault(x => x.name == name);
    }
    found ??= mats.FirstOrDefault(x => x.shader.name == TemplateShader && TemplateKeywords.All(k => x.IsKeywordEnabled(k)) && x.HasProperty("_Alpha"));
    found ??= mats.FirstOrDefault(x => x.name == LastTemplate);
    if (found == null)
    {
      Note = "no template material loaded (" + string.Join(", ", Templates) + ", any " + TemplateShader + " with alpha test, " + LastTemplate + ")";
      return null;
    }
    Note = $"template {found.name} ({found.shader.name}) [{string.Join(" ", found.shaderKeywords)}]";
    return _template = found;
  }

  /// <summary>The cards' material for a newly made piece (Mount.Create): a copy of the template.</summary>
  internal static void Make(Mounted m)
  {
    if (Mode == "off" || m.Pack.Cutout <= 0f || m.RenderMesh.subMeshCount < 2 || Template() is not { } t)
    {
      return;
    }
    var mat = new Material(t) { name = "Armoury_" + m.Pack.Id + "_cards" };
    Fill(m, mat);
    m.Owned.Add(mat);
    m.CutMat = mat;
  }

  static float _nextSearch;

  /// <summary>Cards whose shader the game unloaded get a living one, in the same material, so everything that draws with
  /// it is right again: the template's, or the piece's own (whole cards) while no template is loaded. True when it
  /// changed the material.</summary>
  internal static bool Heal(Mounted m)
  {
    if (m.CutMat == null || m.CutMat.WasCollected || Alive(m.CutMat) || Time.unscaledTime < _nextSearch)
    {
      return false;
    }
    var from = Template();
    if (from == null)
    {
      _nextSearch = Time.unscaledTime + 5f;
      from = m.Renderer != null ? m.Renderer.sharedMaterial : null;
      if (!Alive(from))
      {
        return false;
      }
    }
    m.CutMat.shader = from!.shader;
    m.CutMat.CopyPropertiesFromMaterial(from);
    m.CutMat.shaderKeywords = from.shaderKeywords;
    m.CutMat.renderQueue = from.renderQueue;
    if (_template != null)
    {
      Fill(m, m.CutMat);
    }
    Healed++;
    return true;
  }

  /// <summary>How many times cards got a new shader this session (dev bridge "cutout").</summary>
  internal static int Healed;

  /// <summary>The cards' own values over the template's.</summary>
  static void Fill(Mounted m, Material mat)
  {
    void F(string n, float v)
    {
      if (mat.HasProperty(n))
      {
        mat.SetFloat(n, v);
      }
    }
    void T(string n, Texture? v)
    {
      if (mat.HasProperty(n))
      {
        mat.SetTexture(n, v);
      }
    }
    F("_AlphaCutoff", m.Pack.Cutout);
    F("_Alpha_Clip_Threshold", m.Pack.Cutout);
    foreach (var n in new[] { "_BaseColor", "_Color", "_Color_Tint" })
    {
      if (mat.HasProperty(n))
      {
        mat.SetColor(n, Color.white);
      }
    }
    if (mat.HasProperty("_Base_Map_Tiling"))
    {
      mat.SetVector("_Base_Map_Tiling", new Vector4(1f, 1f, 0f, 0f));
    }
    if (mat.HasProperty("_Base_Map_Offset"))
    {
      mat.SetVector("_Base_Map_Offset", Vector4.zero);
    }
    // the template's own surface maps out: the cards are flat, matte-ish, not metal, no depth offset, no glow
    T("_Alpha", m.Pack.AlphaTexture());
    T("_Height", Texture2D.blackTexture);
    F("_Height_Depth", 0f);
    T("_Metallic", Texture2D.blackTexture);
    T("_Ambient_Occlusion", Texture2D.whiteTexture);
    // Dec 23 (Andreas: hair "won't paint in places", the white-top hair on Visser, Bennic, the Wookiee): matte. A white
    // smoothness map meant 0.3 through the walkways' _Smoothness_Intensity, but the scaffolding template (the one loaded
    // in the Painter now) has no intensity: smoothness 1, so cards facing up mirrored the bright sky. In game with black:
    // the hair shows its own brown.
    T("_Smoothness", Texture2D.blackTexture);
    F("_Smoothness_Intensity", 0.3f);
    F("_Smoothness_Offset", 0f);
    T("_Emission", Texture2D.blackTexture);
    F("_Emission_Intensity", 0f);
    F("_Global_Influence", 0f);
    F("_Enable_Army_Colors", 0f);
  }

  static readonly (string Ours, string[] Theirs)[] Maps =
  {
    ("_BaseColorMap", new[] { "_BaseColorMap", "_BaseMap", "_MainTex", "_Albedo" }),
    ("_MaskMap", new[] { "_MaskMap" }),
    ("_NormalMap", new[] { "_NormalMap", "_BumpMap", "_Normal" }),
  };

  /// <summary>The cards' material shows what the piece's material shows (its own textures or the bake's), and the
  /// renderer draws the cards with it. Call after anything sets the piece's material or its textures.</summary>
  internal static void Sync(Mounted m)
  {
    var main = m.Renderer.sharedMaterial;
    if (m.CutMat == null || m.CutMat.WasCollected || main == null)
    {
      return;
    }
    if (Heal(m))
    {
      // the new template may read the alpha from the base colour map
      RestoreAlpha(m, main);
    }
    foreach (var (ours, theirs) in Maps)
    {
      var tex = main.HasProperty(ours) ? main.GetTexture(ours) : null;
      foreach (var n in theirs)
      {
        if (m.CutMat.HasProperty(n))
        {
          m.CutMat.SetTexture(n, tex);
          break;
        }
      }
    }
    var mats = m.Renderer.sharedMaterials;
    if (mats.Length != 2 || mats[0] == null || mats[0].Pointer != main.Pointer || mats[1] == null || mats[1].Pointer != m.CutMat.Pointer)
    {
      m.Renderer.sharedMaterials = new Il2CppReferenceArray<Material>(new[] { main, m.CutMat });
    }
  }

  /// <summary>The piece's alpha back in the bake's base colour render texture (a GPU read, the alpha set, written back).
  /// "" when there was nothing to do.</summary>
  internal static string RestoreAlpha(Mounted m, Material shown)
  {
    if (!Restore || m.Pack.Cutout <= 0f || m.Pack.CutoutAlpha is not { Length: > 0 } alpha
      || m.CutMat != null && !m.CutMat.WasCollected && m.CutMat.HasProperty("_Alpha") && m.CutMat.GetTexture("_Alpha") != null)
    {
      // nothing to do, or the cards' material reads the alpha from its own texture (Make)
      return "";
    }
    var tex = shown.HasProperty("_BaseColorMap") ? shown.GetTexture("_BaseColorMap") : null;
    var rt = tex?.TryCast<RenderTexture>();
    if (rt == null || !rt.IsCreated())
    {
      return ", alpha: no render texture";
    }
    var t = System.Diagnostics.Stopwatch.StartNew();
    int w = rt.width, h = rt.height, size = m.Pack.Size;
    var prev = RenderTexture.active;
    var copy = new Texture2D(w, h, TextureFormat.RGBA32, false, !rt.sRGB) { name = "Armoury_alpha_" + m.Pack.Id };
    try
    {
      RenderTexture.active = rt;
      copy.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
      var px = copy.GetRawTextureData().AsSpan().ToArray();
      for (var y = 0; y < h; y++)
      {
        var sy = y * size / h;
        for (var x = 0; x < w; x++)
        {
          px[(y * w + x) * 4 + 3] = alpha[sy * size + x * size / w];
        }
      }
      copy.LoadRawTextureData((Il2CppStructArray<byte>)px);
      copy.Apply(false, false);
      Graphics.Blit(copy, rt);
    }
    finally
    {
      RenderTexture.active = prev;
      Object.Destroy(copy);
    }
    return $", alpha written back ({t.Elapsed.TotalMilliseconds:F1} ms)";
  }

  /// <summary>Dev bridge "alphascan [shader substring]": the body material's shader (its keywords, its alpha, cull and
  /// dissolve properties and their values) and the loaded materials that use alpha test, by shader.</summary>
  internal static string Scan(string filter)
  {
    var o = new List<string>();
    var model = Mounts.Model;
    var body = Mounts.BodyOf(model);
    if (body?.sharedMaterial is { } bm)
    {
      o.Add(Describe(bm, "alpha|cut|clip|cull|double|dissolve|surface|blend|zwrite|ztest|transp|stencil|queue"));
    }
    var byShader = new Dictionary<string, (int All, int Clip, List<string> Names)>();
    foreach (var obj in Resources.FindObjectsOfTypeAll(Il2CppType.Of<Material>()))
    {
      var mat = obj.TryCast<Material>();
      if (mat == null || mat.shader == null)
      {
        continue;
      }
      var sn = mat.shader.name;
      var kws = mat.shaderKeywords;
      var clip = kws.Any(k => k.Contains("ALPHATEST") || k.Contains("CUTOUT") || k.Contains("ALPHACLIP"))
        || mat.HasProperty("_AlphaCutoffEnable") && mat.GetFloat("_AlphaCutoffEnable") > 0.5f;
      var e = byShader.TryGetValue(sn, out var x) ? x : (All: 0, Clip: 0, Names: new List<string>());
      e.All++;
      if (clip)
      {
        e.Clip++;
        if (e.Names.Count < 6)
        {
          e.Names.Add($"{mat.name} [{string.Join(" ", kws)}]");
        }
      }
      byShader[sn] = e;
    }
    o.Add($"loaded materials by shader ({byShader.Count} shaders); with alpha test:");
    foreach (var kv in byShader.OrderByDescending(k => k.Value.Clip).ThenBy(k => k.Key))
    {
      if (kv.Value.Clip > 0 || (filter != "" && kv.Key.Contains(filter, StringComparison.OrdinalIgnoreCase))
        || kv.Key.Contains("Hair", StringComparison.OrdinalIgnoreCase) || kv.Key.Contains("Fur", StringComparison.OrdinalIgnoreCase)
        || kv.Key.Contains("Foliage", StringComparison.OrdinalIgnoreCase) || kv.Key.Contains("Cutout", StringComparison.OrdinalIgnoreCase))
      {
        o.Add($"  {kv.Key}: {kv.Value.All} materials, {kv.Value.Clip} alpha test: {string.Join("; ", kv.Value.Names)}");
      }
    }
    o.Add("all shaders: " + string.Join(", ", byShader.OrderByDescending(k => k.Value.All).Select(k => $"{k.Key} ({k.Value.All})")));
    return string.Join("\n", o);
  }

  /// <summary>Dev bridge "matdesc &lt;name&gt; [pattern]": a loaded material by name.</summary>
  internal static string MatDesc(string[] a)
  {
    foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<Material>()))
    {
      if (o.TryCast<Material>() is { } mat && mat.name == a[1])
      {
        return Describe(mat, a.Length > 2 ? a[2] : "*");
      }
    }
    return "no material " + a[1];
  }

  /// <summary>A material: shader, queue, keywords on, the shader's keywords, and its properties whose names match the
  /// pattern (every property when "*").</summary>
  internal static string Describe(Material mat, string pattern)
  {
    var sh = mat.shader;
    var o = new List<string>
    {
      $"{mat.name}: shader {sh?.name}, queue {mat.renderQueue}, passes {mat.passCount} [{string.Join(" ", Enumerable.Range(0, mat.passCount).Select(i => mat.GetPassName(i)))}]",
      $"  keywords on: {string.Join(" ", mat.shaderKeywords)}",
    };
    if (sh == null)
    {
      return string.Join("\n", o);
    }
    try
    {
      o.Add("  shader keywords: " + string.Join(" ", sh.keywordSpace.keywordNames));
    }
    catch (Exception e)
    {
      o.Add("  shader keywords: " + e.Message);
    }
    var rx = new System.Text.RegularExpressions.Regex(pattern == "*" ? "." : pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    var props = new List<string>();
    for (var i = 0; i < sh.GetPropertyCount(); i++)
    {
      var n = sh.GetPropertyName(i);
      if (!rx.IsMatch(n))
      {
        continue;
      }
      var t = sh.GetPropertyType(i);
      var v = t switch
      {
        ShaderPropertyType.Float or ShaderPropertyType.Range => mat.GetFloat(n).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
        ShaderPropertyType.Color => mat.GetColor(n).ToString(),
        ShaderPropertyType.Vector => mat.GetVector(n).ToString(),
        ShaderPropertyType.Texture => mat.GetTexture(n)?.name ?? "-",
        _ => "?",
      };
      props.Add($"{n}={v}");
    }
    o.Add("  properties: " + string.Join(", ", props));
    return string.Join("\n", o);
  }

  /// <summary>Dev bridge "matset &lt;piece&gt; ...": float name v | int name v | kw NAME on|off | tex name base|mask|alpha|none |
  /// queue n | validate | props [pattern] | shader name (a copy of the material on another shader) | copy &lt;material&gt;
  /// (the cards' template) | cards [pattern].</summary>
  internal static string MatSet(string[] a)
  {
    var m = Picks.Find(a[1]) ?? throw new InvalidOperationException("no piece " + a[1] + " on show");
    var mat = m.Renderer.sharedMaterial ?? throw new InvalidOperationException("no material");
    var what = a.Length > 2 ? a[2] : "props";
    switch (what)
    {
      case "float":
        mat.SetFloat(a[3], float.Parse(a[4], System.Globalization.CultureInfo.InvariantCulture));
        return $"{a[3]} = {mat.GetFloat(a[3])}";
      case "int":
        mat.SetInt(a[3], int.Parse(a[4]));
        return $"{a[3]} = {mat.GetInt(a[3])}";
      case "kw":
        if (a[4] == "on")
        {
          mat.EnableKeyword(a[3]);
        }
        else
        {
          mat.DisableKeyword(a[3]);
        }
        return "keywords on: " + string.Join(" ", mat.shaderKeywords);
      case "tex":
        Texture? tex = a[4] switch
        {
          "base" => m.Pack.BaseTextures().BaseColor,
          "mask" => m.Pack.BaseTextures().Mask,
          "alpha" => m.Pack.AlphaTexture(),
          _ => null,
        };
        mat.SetTexture(a[3], tex);
        return $"{a[3]} = {tex?.name ?? "-"}";
      case "queue":
        mat.renderQueue = int.Parse(a[3]);
        return "queue " + mat.renderQueue;
      case "validate":
        HDMaterial.ValidateMaterial(mat);
        return Describe(mat, "alpha|cull|double");
      case "copy":
      {
        // copy <material name>: the cards drawn with a copy of that loaded game material from now on (this session)
        Templates = new[] { string.Join(" ", a.Skip(3)) };
        _template = null;
        if (m.CutMat != null)
        {
          m.Owned.Remove(m.CutMat);
          Object.Destroy(m.CutMat);
          m.CutMat = null;
        }
        Make(m);
        Sync(m);
        return Note + (m.CutMat != null ? "\n" + Describe(m.CutMat, "*") : "\nno cards material");
      }
      case "cards":
        // cards [pattern]: the cards' material
        return m.CutMat == null ? "no cards material; " + Note : Describe(m.CutMat, a.Length > 3 ? a[3] : "*");
      case "cardfloat":
      case "cardtex":
      case "cardkw":
      {
        // Dec 23 (hair white-top probe): cardfloat name v | cardtex name black|white|grey|none | cardkw NAME on|off, on
        // the cards' material
        var cm = m.CutMat ?? throw new InvalidOperationException("no cards material; " + Note);
        if (what == "cardfloat")
        {
          cm.SetFloat(a[3], float.Parse(a[4], System.Globalization.CultureInfo.InvariantCulture));
          return $"cards {a[3]} = {cm.GetFloat(a[3])}";
        }
        if (what == "cardkw")
        {
          if (a[4] == "on")
          {
            cm.EnableKeyword(a[3]);
          }
          else
          {
            cm.DisableKeyword(a[3]);
          }
          return "cards keywords on: " + string.Join(" ", cm.shaderKeywords);
        }
        Texture? ct = a[4] switch
        {
          "black" => Texture2D.blackTexture,
          "white" => Texture2D.whiteTexture,
          "grey" => Texture2D.grayTexture,
          _ => null,
        };
        cm.SetTexture(a[3], ct);
        return $"cards {a[3]} = {ct?.name ?? "-"}";
      }
      case "shader":
      {
        var name = string.Join(" ", a.Skip(3));
        var sh = Shader.Find(name);
        if (sh == null)
        {
          foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<Shader>()))
          {
            if (o.TryCast<Shader>() is { } s && s.name == name)
            {
              sh = s;
              break;
            }
          }
        }
        if (sh == null)
        {
          return "no shader " + name;
        }
        var copy = new Material(sh) { name = mat.name + "_" + sh.name.Replace('/', '_') };
        foreach (var n in new[] { "_BaseColorMap", "_MaskMap", "_NormalMap" })
        {
          if (copy.HasProperty(n) && mat.HasProperty(n))
          {
            copy.SetTexture(n, mat.GetTexture(n));
          }
        }
        m.Owned.Add(copy);
        m.Renderer.sharedMaterial = copy;
        return Describe(copy, "alpha|cull|double|base|mask|normal");
      }
      default:
        return Describe(mat, a.Length > 3 ? a[3] : what == "props" ? "*" : what);
    }
  }

  /// <summary>Dev bridge "rtalpha &lt;piece&gt;": the alpha of the base colour map the piece's material shows now, over the
  /// texels the pack's albedo.png makes see-through (alpha under the cutoff) and over the rest.</summary>
  internal static string RtAlpha(string id)
  {
    var m = Picks.Find(id) ?? throw new InvalidOperationException("no piece " + id + " on show");
    var mat = m.Renderer.sharedMaterial;
    var tex = mat.GetTexture("_BaseColorMap") ?? throw new InvalidOperationException("no base colour map");
    var w = tex.width;
    var h = tex.height;
    var rt = tex.TryCast<RenderTexture>();
    var tmp = rt == null ? RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32) : null;
    var prev = RenderTexture.active;
    var copy = new Texture2D(w, h, TextureFormat.RGBA32, false);
    byte[] px;
    try
    {
      if (tmp != null)
      {
        Graphics.Blit(tex, tmp);
      }
      RenderTexture.active = rt ?? tmp;
      copy.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
      px = copy.GetRawTextureData().AsSpan().ToArray();
    }
    finally
    {
      RenderTexture.active = prev;
      if (tmp != null)
      {
        RenderTexture.ReleaseTemporary(tmp);
      }
      Object.Destroy(copy);
    }
    var want = m.Pack.CutoutAlpha;
    var size = m.Pack.Size;
    var cut = (byte)(Math.Max(m.Pack.Cutout, 0.01f) * 255);
    long nIn = 0, nOut = 0, sumIn = 0, sumOut = 0, lowIn = 0, lowOut = 0;
    for (var y = 0; y < h; y++)
    {
      for (var x = 0; x < w; x++)
      {
        var av = px[(y * w + x) * 4 + 3];
        var hole = want.Length > 0 && want[(y * size / h) * size + x * size / w] < cut;
        if (hole)
        {
          nIn++;
          sumIn += av;
          lowIn += av < cut ? 1 : 0;
        }
        else
        {
          nOut++;
          sumOut += av;
          lowOut += av < cut ? 1 : 0;
        }
      }
    }
    return $"{id}: {tex.name} {w}x{h} {(rt != null ? $"render texture {rt.graphicsFormat} sRGB {rt.sRGB}" : tex.GetIl2CppType().Name)}; "
      + $"texels meant see-through: {nIn}, mean alpha {(nIn > 0 ? sumIn / nIn : 0)}, {lowIn} under the cutoff; others: {nOut}, mean alpha {(nOut > 0 ? sumOut / nOut : 0)}, {lowOut} under the cutoff";
  }
}
