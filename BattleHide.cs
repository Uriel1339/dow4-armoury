using KingArt.Dow.ArmyPainter;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoW4.Armoury;

/// <summary>A unit's hide rules in battle: its recipe's pieces' rules (Hide.Rule as the Painter made them), shared by every
/// unit with that recipe.</summary>
internal sealed class BattleHideSet
{
  public string Key = "";
  public List<HideRecipe> Rules = new();
  public bool Mute;
}

/// <summary>
/// The unit's own triangles a piece replaces, hidden in battle (Dec 23). Each level of detail is its own mesh with its
/// own texture layout, and the game hands a unit's renderer each one as it needs it (ModelLODController.Rebind). Per
/// game mesh and rule set one copy is made, once, the way the Painter hides (Hide.Rebuild and Hide.Collapse): the
/// renderer's posed copy gives the triangles and texture coordinates, the unit's part mask for that texture (the battle
/// bake's model data) says each triangle's body part and material type, and the copy's index buffer on the graphics
/// card has the hidden triangles folded to a point. Every unit of that type and recipe shares the copy; the game's mesh
/// goes back on the renderer before the game lets go of it. A rule limited to a patch of the texture (the Chaplain's
/// hood) holds on LOD0's layout only, so it applies to LOD0 meshes alone.
/// </summary>
internal static class BattleHide
{
  sealed class Made
  {
    public Mesh Src = null!;
    public Mesh? Copy;
    public string Note = "";
    /// <summary>It couldn't be made: the unit's own parts stay, and the pieces in their place stay off.</summary>
    public bool Failed;
  }

  /// <summary>Per game mesh (instance id) and rule set: the copy, or none when nothing of it is hidden.</summary>
  static readonly Dictionary<(int Src, string Set), Made> Copies = new();
  /// <summary>Our copies' instance ids to their game mesh.</summary>
  static readonly Dictionary<int, Mesh> ByCopy = new();
  /// <summary>Part masks read back, by asset id or model data name (BakeInputs.MaskKey): a unit type's mask doesn't change, so
  /// they stay between battles (main memory, at most 2 MB each); "battle reset" and pieces off let them go.</summary>
  static readonly Dictionary<string, Mask> Masks = new();
  static readonly HashSet<string> Told = new();
  internal static int Built, Failed;
  internal static double BuildMs;

  internal static bool IsCopy(Mesh m) => ByCopy.ContainsKey(m.GetInstanceID());

  internal static bool HasMask(string name) => Masks.ContainsKey(name);

  internal static (int Count, long Bytes) MaskMemory() => (Masks.Count, Masks.Values.Sum(m => m.Bytes));

  internal static int CopyCount => Copies.Values.Count(m => m.Copy != null);

  internal static Mesh? SourceOf(Mesh m) => ByCopy.TryGetValue(m.GetInstanceID(), out var s) && s != null && !s.WasCollected ? s : null;

  /// <summary>The copy for a game mesh and rule set: (true, copy or null) when known, (false, null) when it must be made.
  /// Failed: it can't be made.</summary>
  internal static (bool Known, Mesh? Copy, bool Failed) Lookup(Mesh src, BattleHideSet set)
  {
    if (Copies.TryGetValue((src.GetInstanceID(), set.Key), out var made))
    {
      return (true, made.Copy != null && !made.Copy.WasCollected ? made.Copy : null, made.Failed);
    }
    return (false, null, false);
  }

  /// <summary>No copy of this mesh: it needs none, or (failed) its part mask can't be had.</summary>
  internal static void Without(Mesh src, BattleHideSet set, string why, bool failed)
  {
    Copies[(src.GetInstanceID(), set.Key)] = new Made { Src = src, Failed = failed, Note = why };
    if (!failed)
    {
      return;
    }
    Failed++;
    if (Told.Add(src.name + set.Key + why))
    {
      Plugin.Logger.LogInfo($"Armoury: battle: {src.name}: the unit stays stock at this level ({why})");
    }
  }

  internal static void SetMesh(Renderer r, Mesh m)
  {
    if (r.TryCast<SkinnedMeshRenderer>() is { } smr)
    {
      smr.sharedMesh = m;
    }
    else if (r.GetComponent<MeshFilter>() is { } mf)
    {
      mf.sharedMesh = m;
    }
  }

  internal static Mesh? MeshOf(Renderer r)
  {
    if (r.TryCast<SkinnedMeshRenderer>() is { } smr)
    {
      return smr.sharedMesh;
    }
    return r.GetComponent<MeshFilter>() is { } mf ? mf.sharedMesh : null;
  }

  /// <summary>
  /// Makes the copy of the renderer's mesh for the rule set (the renderer shows the game's mesh now). data: the unit's
  /// model data for the renderer's texture (its part mask). False when it can't be made yet (no mask seen yet).
  /// </summary>
  internal static bool Build(Renderer r, Mesh src, BattleHideSet set, Transform model, Dictionary<string, Transform> bones, BakeInputs? data, string archetype)
  {
    var key = (src.GetInstanceID(), set.Key);
    if (Copies.ContainsKey(key))
    {
      return true;
    }
    var clock = System.Diagnostics.Stopwatch.StartNew();
    var made = new Made { Src = src };
    try
    {
      var smr = r.TryCast<SkinnedMeshRenderer>();
      if (smr == null)
      {
        made.Note = "not a skin";
        Copies[key] = made;
        return true;
      }
      if (Hide.IsRemForge(src))
      {
        // Rem-Forge's own copy of the body: left as it is (its helmet is muted where a rule says so).
        made.Note = "Rem-Forge's copy, left alone";
        Copies[key] = made;
        return true;
      }
      var name = data?.MaskKey ?? "";
      if (name == "" || !Masks.TryGetValue(name, out var mask))
      {
        Texture? tex = data?.MaskCopy;
        if ((tex == null || tex.WasCollected) && data?.Data is { } md && !md.WasCollected)
        {
          tex = md._regionMaskTexture;
        }
        if (tex == null || tex.WasCollected)
        {
          return false;
        }
        mask = Mask.Read(tex);
        if (name != "")
        {
          Masks[name] = mask;
          if (data?.MaskCopy != null)
          {
            // read: its copy on the graphics card goes now (the read waited for the copy's draw)
            BattleKinds.MaskRead(name);
          }
        }
      }
      var maskMs = clock.Elapsed.TotalMilliseconds;
      var lod0 = !src.name.Contains("_LOD", StringComparison.Ordinal) || src.name.Contains("_LOD0", StringComparison.Ordinal);
      var rules = set.Rules.Where(x => x.Uv == null || lod0).ToArray();
      // Heights and boxes were measured on the Painter's pose: from the head joint they hold on a unit in any pose.
      var fromHead = new Matrix4x4?[rules.Length];
      if (rules.Any(x => x.Head is { Length: 16 }) && bones.TryGetValue("head_JNT", out var head) && head != null && !head.WasCollected)
      {
        var back = Mounts.JointIn(model, head).inverse;
        for (var k = 0; k < rules.Length; k++)
        {
          fromHead[k] = rules[k].Head is { Length: 16 } at ? BattleRecipes.Unflat(at)[0] * back : null;
        }
      }
      var islands = rules.Any(x => x.Islands > 0f) ? rules.Select(x => new Hide.Rule { Islands = x.Islands }).ToArray() : null;
      var posed = new Mesh();
      try
      {
        smr.BakeMesh(posed, true);
        var uv = posed.uv;
        if (uv == null || uv.Length != posed.vertexCount)
        {
          made.Note = "no texture coordinates";
          Copies[key] = made;
          return true;
        }
        Vector3[] pv = posed.vertices;
        var toWorld = Hide.SkinToWorld(smr);
        var riding = new bool[]?[rules.Length];
        for (var k = 0; k < rules.Length; k++)
        {
          if (rules[k].Bones is { Length: > 0 } names)
          {
            riding[k] = Riding(smr, names.Select(n => bones.TryGetValue(n, out var t) ? t : null).OfType<Transform>().ToArray(), pv);
          }
        }
        var subs = posed.subMeshCount;
        var tris = new int[subs][];
        var hid = new List<int>[subs];
        int removed = 0, total = 0;
        // which body parts the mesh's triangles are, for the log when next to nothing was hidden
        var parts = new Dictionary<int, int>();
        var live = Hide.Live(src);
        for (var sub = 0; sub < subs; sub++)
        {
          int[] tri = live != null ? Hide.Triangles(src, sub, live) : posed.GetTriangles(sub);
          tris[sub] = tri;
          hid[sub] = new List<int>();
          var by = islands != null ? new int[tri.Length / 3] : null;
          for (var i = 0; i + 2 < tri.Length; i += 3)
          {
            int a = tri[i], b = tri[i + 1], d = tri[i + 2];
            if (a == b && b == d)
            {
              continue;
            }
            var cuv = (uv[a] + uv[b] + uv[d]) / 3f;
            var (part, mat) = mask.At(cuv);
            total++;
            parts[part] = parts.GetValueOrDefault(part) + 1;
            Vector3? local = null;
            for (var k = 0; k < rules.Length; k++)
            {
              var rule = rules[k];
              if (rule.Bones is { Length: > 0 })
              {
                if (riding[k] is not { } on || !on[a] || !on[b] || !on[d])
                {
                  continue;
                }
              }
              else if (part < 0 || rule.Parts == null || Array.IndexOf(rule.Parts, part) < 0
                || (rule.Mats != null && rule.Mats.TryGetValue(part, out var only) && mat != only)
                || (rule.Uv is { Length: 4 } box && (cuv.x < box[0] || cuv.x > box[1] || cuv.y < box[2] || cuv.y > box[3])))
              {
                continue;
              }
              if (rule.Above is { Length: 4 } || rule.Within is { Length: 6 })
              {
                local ??= model.InverseTransformPoint(toWorld.MultiplyPoint3x4((pv[a] + pv[b] + pv[d]) / 3f));
                var at = fromHead[k] is { } fh ? fh.MultiplyPoint3x4(local.Value) : local.Value;
                if (rule.Above is { Length: 4 } ab && (rule.Edge == null || Array.IndexOf(rule.Edge, mat) >= 0)
                  && Vector3.Dot(at, new Vector3(ab[0], ab[1], ab[2])) < ab[3])
                {
                  continue;
                }
                if (rule.Within is { Length: 6 } w && !new Bounds { min = new Vector3(w[0], w[1], w[2]), max = new Vector3(w[3], w[4], w[5]) }.Contains(at))
                {
                  continue;
                }
              }
              hid[sub].Add(i / 3);
              if (by != null)
              {
                by[i / 3] = k + 1;
              }
              removed++;
              break;
            }
          }
          if (by != null && hid[sub].Count > 0)
          {
            // what a toggle's rule would leave floating (Hide.IslandRest)
            var more = Hide.IslandRest(tri, by, islands!, pv);
            hid[sub].AddRange(more);
            hid[sub].Sort();
            removed += more.Count;
          }
        }
        if (Told.Add($"count {archetype} {src.name} {set.Key}"))
        {
          // A helmet is a few percent of a unit's triangles or more: under 1 % the mask or its layout is likely wrong.
          var few = rules.Length > 0 && removed * 100 < total;
          var line = $"Armoury: battle: {archetype} {src.name}: {removed} of {total} triangles hidden"
            + (few ? $"; few, its own part may still show (triangles by body part: {string.Join(", ", parts.OrderByDescending(x => x.Value).Take(12).Select(x => $"{x.Key}: {x.Value}"))}; rules for parts {string.Join(",", rules.SelectMany(x => x.Parts ?? Array.Empty<int>()).Distinct())})" : "");
          if (few)
          {
            Plugin.Logger.LogWarning(line);
          }
          else
          {
            Plugin.Logger.LogInfo(line);
          }
        }
        if (removed == 0)
        {
          made.Note = "nothing to hide";
          Copies[key] = made;
          return true;
        }
        var loopMs = clock.Elapsed.TotalMilliseconds;
        var copy = Object.Instantiate(src);
        copy.name = src.name;
        try
        {
          Hide.Collapse(copy, tris, hid, src, live);
        }
        catch (Exception)
        {
          Object.Destroy(copy);
          throw;
        }
        made.Copy = copy;
        KeptAssets.Keep(copy);
        made.Note = $"{removed} triangles hidden in {clock.Elapsed.TotalMilliseconds:F0} ms (mask {maskMs:F0}, skin and rules {loopMs - maskMs:F0}, copy {clock.Elapsed.TotalMilliseconds - loopMs:F0})";
        ByCopy[copy.GetInstanceID()] = src;
        Built++;
      }
      finally
      {
        Object.Destroy(posed);
      }
    }
    catch (Exception e)
    {
      made.Note = "not hidden: " + e.Message;
      made.Failed = true;
      Failed++;
      if (Told.Add(src.name + e.Message))
      {
        Plugin.Logger.LogInfo($"Armoury: battle: {src.name}: the unit stays stock at this level ({e.Message})");
      }
    }
    Copies[key] = made;
    BuildMs += clock.Elapsed.TotalMilliseconds;
    return true;
  }

  /// <summary>The skin's vertices that follow any of the bones fully (Hide.Follows: the bone moved and the skin baked).</summary>
  static bool[]? Riding(SkinnedMeshRenderer r, Transform[] bones, Vector3[] before)
  {
    bool[]? all = null;
    foreach (var bone in bones)
    {
      var w = Hide.Follows(r, bone, before);
      if (w == null)
      {
        continue;
      }
      all ??= new bool[before.Length];
      for (var i = 0; i < w.Length && i < all.Length; i++)
      {
        all[i] |= w[i] >= Hide.Full;
      }
    }
    return all;
  }

  /// <summary>Does a battle model data ("spm_infiltrator_LOD3") belong to a unit type whose recipes hide parts? (Its part
  /// mask is then copied when it bakes.) Not kept: a recipe written later in the session counts at the next bake (Dec 23:
  /// a "no" kept from the main menu's bake left a battle without hide copies).</summary>
  internal static bool WantsMask(string name) =>
    BattleRecipes.All.Values.Any(x => x.Archetype != "" && name.StartsWith(x.Archetype + "_", StringComparison.Ordinal) && x.Pieces.Any(p => p.Hide != null));

  /// <summary>Copies of game meshes the game released go too (every few seconds).</summary>
  internal static void Clean()
  {
    foreach (var (key, made) in Copies.ToList())
    {
      if (made.Src == null || made.Src.WasCollected)
      {
        if (made.Copy != null && !made.Copy.WasCollected)
        {
          ByCopy.Remove(made.Copy.GetInstanceID());
          Object.Destroy(made.Copy);
        }
        Copies.Remove(key);
      }
    }
  }

  internal static void Clear()
  {
    foreach (var made in Copies.Values)
    {
      if (made.Copy != null && !made.Copy.WasCollected)
      {
        Object.Destroy(made.Copy);
      }
    }
    Copies.Clear();
    ByCopy.Clear();
  }

  /// <summary>"battle reset" and pieces off: the part masks read back go too.</summary>
  internal static void ForgetMasks() => Masks.Clear();

  internal static string Describe() =>
    $"{Copies.Count} game mesh(es) looked at, {Built} copies made ({BuildMs:F0} ms), {Failed} failed\n"
    + string.Join("\n", Copies.Values.Where(m => m.Src != null && !m.Src.WasCollected).GroupBy(m => m.Src.name + ": " + m.Note).Select(g => "  " + g.Key + (g.Count() > 1 ? $" (x{g.Count()})" : "")).Take(40));

  /// <summary>A part mask on the CPU (as Hide's): body part and material type per texel, -1 uncovered.</summary>
  sealed class Mask
  {
    int _w, _h;
    sbyte[] _part = Array.Empty<sbyte>();
    sbyte[] _mat = Array.Empty<sbyte>();

    internal long Bytes => _part.Length + _mat.Length;

    internal (int Part, int Material) At(Vector2 uv)
    {
      var x = Math.Clamp((int)((uv.x - Mathf.Floor(uv.x)) * _w), 0, _w - 1);
      var y = Math.Clamp((int)((uv.y - Mathf.Floor(uv.y)) * _h), 0, _h - 1);
      return (_part[y * _w + x], _mat[y * _w + x]);
    }

    /// <summary>The mask read back at most 1024 texels a side (Dec 23: a 2048 or 4096 mask read texel by texel through
    /// the interop array took seconds; the battle's far models don't need more), point sampled (part numbers don't
    /// blend).</summary>
    internal static Mask Read(Texture tex)
    {
      var scale = Math.Min(1f, 1024f / Math.Max(tex.width, tex.height));
      int w = Math.Max(1, (int)(tex.width * scale)), h = Math.Max(1, (int)(tex.height * scale));
      var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
      var before = RenderTexture.active;
      var filter = tex.filterMode;
      Texture2D? read = null;
      try
      {
        tex.filterMode = FilterMode.Point;
        Graphics.Blit(tex, rt);
        tex.filterMode = filter;
        RenderTexture.active = rt;
        read = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
        read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
        read.Apply(false);
        Color32[] px = read.GetPixels32();
        var m = new Mask { _w = w, _h = h, _part = new sbyte[w * h], _mat = new sbyte[w * h] };
        for (var i = 0; i < px.Length; i++)
        {
          var c = px[i];
          var on = c.a >= 128;
          m._part[i] = on ? (sbyte)((c.r * 31 + 127) / 255) : (sbyte)-1;
          m._mat[i] = on ? (sbyte)((c.g * 31 + 127) / 255) : (sbyte)-1;
        }
        GC.KeepAlive(px);
        return m;
      }
      finally
      {
        tex.filterMode = filter;
        RenderTexture.active = before;
        RenderTexture.ReleaseTemporary(rt);
        if (read != null)
        {
          Object.Destroy(read);
        }
      }
    }
  }
}
