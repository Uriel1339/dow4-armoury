using System.Text.Json;
using System.Text.Json.Serialization;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace DoW4.Armoury;

/// <summary>A piece as the Painter put it on a unit type, so a battle can put it on the same way without measuring
/// again (BattleUnits). Rigid: the bone and the piece's place under it. Skinned: the unit's bone per joint and the
/// bindposes as placed, fitted and sized. Both: how the bake mesh sits in the unit's rest space (gradients), the paint
/// inputs and what the piece hides.</summary>
internal sealed class RecipePiece
{
  public string Pack = "";
  public bool Skin;
  /// <summary>Rigid: the bone the piece hangs under ("" = the model root: a unit without the mount's bone), and its place
  /// there (position, rotation x y z w, scale).</summary>
  public string Bone = "";
  public float[] Local = Array.Empty<float>();
  /// <summary>A helmet-top piece on a bare head: not drawn (Mounts.CrestCheck).</summary>
  public bool Bare;
  /// <summary>Skinned: per joint the unit's bone ("" = the model root: a joint the unit lacks), 16 floats a bindpose,
  /// and the root bone.</summary>
  public string[]? Bones;
  public float[]? Binds;
  public string Root = "";
  /// <summary>The bake mesh to the unit's rest-pose mesh space (BakeSpace "rest"): one matrix for a rigid piece, one per
  /// joint for a skinned one (blended by the vertex weights).</summary>
  public float[]? Rest;
  /// <summary>Paint inputs (Bake.Run): the library's material types, the body part per type, the remap and own number.</summary>
  public string[] Types = Array.Empty<string>();
  public int[] BodyOf = Array.Empty<int>();
  /// <summary>BodyOf on the unit's other role: a trooper's piece on its sergeant takes the sergeant's helmet paint (his red
  /// helmet is a body part of its own), and the other way round. Null: the same.</summary>
  public int[]? Other;
  public Dictionary<string, string>? Remap;
  public int N = -1;
  /// <summary>The unit's wear per material type (WearMatch.Spread); null: a recipe from before 0.5.4, or a piece that keeps its own.</summary>
  public Dictionary<string, string>? Wear;
  public HideRecipe? Hide;
  /// <summary>The unit's bones the piece shrinks (part.json "hide_bones").</summary>
  public string[]? Shrink;

  /// <summary>Nothing of it is drawn: a crest on a bare head, or a built-in toggle (it only hides parts of the unit). Never
  /// painted, needs no bone.</summary>
  internal bool Undrawn => Bare || GameParts.IsToggle(Pack);

  /// <summary>This piece with the other role's paint.</summary>
  internal RecipePiece Swapped()
  {
    if (Other == null)
    {
      return this;
    }
    var p = (RecipePiece)MemberwiseClone();
    (p.BodyOf, p.Other) = (Other, BodyOf);
    return p;
  }
}

/// <summary>The unit's own triangles a piece hides (Hide.Rule as the Painter made it).</summary>
internal sealed class HideRecipe
{
  public int[]? Parts;
  public Dictionary<int, int>? Mats;
  /// <summary>u0 u1 v0 v1 (LOD0's texture layout).</summary>
  public float[]? Uv;
  /// <summary>up x y z and the lowest height, in the model's axes.</summary>
  public float[]? Above;
  /// <summary>min x y z, max x y z in the model's space.</summary>
  public float[]? Within;
  /// <summary>The material types Above counts for; the parts' others are hidden at any height (Hide.Rule.Edge). Null
  /// all.</summary>
  public int[]? Edge;
  /// <summary>With Above or Within: the head joint in the model's space when they were measured (Mounted.HideHead, 16
  /// floats).</summary>
  public float[]? Head;
  public float Islands;
  public bool Mute;
  public string[]? Bones;
}

/// <summary>The pieces of one Painter key ("scheme|archetype[|variant]") as last shown there.</summary>
internal sealed class Recipe
{
  /// <summary>What a recipe holds changed (2: 0.4.7's hide rules, body parts and paint source): one with another number
  /// counts as older than the picks until the Painter shows that unit again.</summary>
  internal const int Now = 2;
  public int V;
  public string Key = "";
  /// <summary>The picks key whose list was on show (the variant's own, or the unit type's), and that list's text: a
  /// battle uses the recipe only while the picks still read the same (else it says so in the log).</summary>
  public string Source = "";
  public string Sig = "";
  public string Scheme = "";
  public string Archetype = "";
  public string Variant = "";
  /// <summary>The Painter model's descriptor (Identifier, InstanceKey, prefab asset GUID): a battle unit with the same
  /// one is this variant.</summary>
  public string Model = "";
  public string Instance = "";
  public string Prefab = "";
  public string When = "";
  /// <summary>Mixed helmets: the helmet of the mix that was on show (Mix.TextOf).</summary>
  public string? Helmet;
  public List<RecipePiece> Pieces = new();
}

/// <summary>
/// Battle support (Dec 23): the pieces on show in the Painter are written down as recipes, per Painter key, in
/// BepInEx/config/DoW4.Armoury/battle-recipes.json. The Painter measures a piece's place on the unit's posed surface,
/// fits hero pads and sizes heads, all of it against the Painter's own scene; a battle reads the result and puts the
/// piece on each unit of that type with the same bones, so the placement is the Painter's to the millimetre and costs
/// a battle nothing. A unit type never shown in the Painter since this version has no recipe and stays stock (the log
/// says which: open it once in the Painter).
/// </summary>
internal static class BattleRecipes
{
  static string FilePath => Path.Combine(BepInEx.Paths.ConfigPath, "DoW4.Armoury", "battle-recipes.json");
  static readonly JsonSerializerOptions Json = new() { IncludeFields = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
  static Dictionary<string, Recipe>? _all;
  static DateTime _readAt;
  static bool _dirty;
  static float _saveAt, _next, _since;
  static string _key = "";
  /// <summary>The last recipe text written per key (without its time), so an unchanged one isn't written again.</summary>
  static readonly Dictionary<string, string> Text = new();
  internal static string Last = "none yet";

  internal static Dictionary<string, Recipe> All
  {
    get
    {
      if (_all != null)
      {
        return _all;
      }
      try
      {
        if (File.Exists(FilePath))
        {
          _all = JsonSerializer.Deserialize<Dictionary<string, Recipe>>(File.ReadAllText(FilePath), Json);
          Crests();
          _readAt = File.GetLastWriteTimeUtc(FilePath);
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Armoury: battle-recipes.json unreadable, starting empty: " + e.Message);
      }
      return _all ??= new Dictionary<string, Recipe>();
    }
  }

  /// <summary>Recipes from before Dec 31 left the crest off every SM2 and ZC helmet (Mounts.CrestCheck).</summary>
  static void Crests()
  {
    foreach (var r in _all?.Values ?? Enumerable.Empty<Recipe>())
    {
      if (r?.Pieces?.Any(p => p.Bare) == true && r.Pieces.Any(p => Mounts.IsHelmet(p.Pack)))
      {
        foreach (var p in r.Pieces)
        {
          p.Bare = false;
        }
      }
    }
  }

  /// <summary>Read again when the file changed on disk (another session wrote it) and nothing waits to be saved.</summary>
  internal static void Reload()
  {
    try
    {
      if (!_dirty && _all != null && File.Exists(FilePath) && File.GetLastWriteTimeUtc(FilePath) != _readAt)
      {
        _all = null;
        Text.Clear();
      }
    }
    catch (Exception)
    {
    }
  }

  static void Save()
  {
    try
    {
      Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
      File.WriteAllText(FilePath, JsonSerializer.Serialize(All, Json));
      _readAt = File.GetLastWriteTimeUtc(FilePath);
      _dirty = false;
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Armoury: battle recipes not saved: " + e.Message);
    }
  }

  /// <summary>Once a second in the Painter (Driver.Update): the pieces on show written down when they changed; saved two
  /// seconds after the last change.</summary>
  internal static void Tick()
  {
    var now = Time.unscaledTime;
    if (_dirty && now >= _saveAt)
    {
      Save();
    }
    if (now < _next || !SceneHooks.PainterOpen)
    {
      return;
    }
    _next = now + 1f;
    try
    {
      Record(now);
    }
    catch (Exception e)
    {
      Last = "error " + e.Message;
      if (Told.Add(e.Message))
      {
        Plugin.Logger.LogWarning("Armoury: battle recipe: " + e);
      }
    }
  }

  static readonly HashSet<string> Told = new();

  static void Record(float now)
  {
    var key = Picks.Key;
    var model = Mounts.Model;
    if (key == "" || model == null || !Picks.Settled())
    {
      return;
    }
    if (key != _key)
    {
      _key = key;
      _since = now;
    }
    var mounted = Mounts.List.Where(m => m.Alive && m.Model != null && m.Model.Pointer == model.Pointer && Picks.OnShow.ContainsKey(m.Pack.Id) && m.Pack.Id != Mix.Standard).ToList();
    // The bakes give the paint inputs (BodyOf): wait for them a few seconds.
    // (A toggle is never baked.)
    if (mounted.Any(m => m.Data == null && !GameParts.IsToggle(m.Pack.Id)) && now - _since < 6f)
    {
      return;
    }
    var bar = key.IndexOf('|');
    var scheme = bar > 0 ? key[..bar] : key;
    var rest = bar > 0 ? key[(bar + 1)..] : "";
    var units = Picks.Of(scheme);
    var parts = key.Split('|');
    var archetype = parts.Length > 1 ? parts[1] : "";
    var variant = parts.Length > 2 ? parts[2] : "";
    var source = units.ContainsKey(rest) ? key : scheme + "|" + archetype;
    var mix = Picks.MixCarrier();
    var list = mix != null ? Picks.WornAs(source) : units.TryGetValue(source[(scheme.Length + 1)..], out var l) ? l : null;
    // Nothing moved since the last look (the same pieces, places, bakes and picks): nothing to write down.
    var print = Print(key, mounted, list);
    if (print == _print)
    {
      return;
    }
    // One recipe per helmet of a mix; the ones of helmets no longer in it go.
    var kept = mix == null ? new HashSet<string>() : Mix.Helmets(mix).Select(h => key + "#" + h.Pack).ToHashSet();
    foreach (var k in All.Keys.Where(k => k.StartsWith(key + "#", StringComparison.Ordinal) && !kept.Contains(k)).ToList())
    {
      All.Remove(k);
      Text.Remove(k);
      _dirty = true;
    }
    if (mix != null)
    {
      All.Remove(key);
      Text.Remove(key);
      key += "#" + mix.Pack;
    }
    if ((list == null || list.Count == 0) && mounted.Count == 0)
    {
      _print = print;
      if (All.Remove(key))
      {
        Text.Remove(key);
        Mark(now, $"{key}: no pieces, recipe dropped");
      }
      return;
    }
    var binds = UnitBinds(model);
    var r = new Recipe
    {
      V = Recipe.Now, Key = key, Source = source, Sig = Sig(list), Scheme = scheme, Archetype = archetype, Variant = variant, Helmet = mix != null && mix.Pack != Mix.Standard ? Mix.TextOf(mix) : null,
    };
    var inst = Mounts.Scene?._animation?._model;
    if (inst != null && !inst.WasCollected)
    {
      var d = inst.Descriptor;
      r.Model = d?.Identifier ?? "";
      r.Instance = d?.InstanceKey ?? "";
      r.Prefab = d?.Reference?.AssetGUID ?? "";
    }
    foreach (var m in mounted)
    {
      if (Of(m, model, binds) is { } p)
      {
        r.Pieces.Add(p);
      }
    }
    var text = JsonSerializer.Serialize(r, Json);
    _print = print;
    if (Text.TryGetValue(key, out var was) && was == text)
    {
      return;
    }
    Text[key] = text;
    r.When = DateTime.Now.ToString("s");
    All[key] = r;
    Mark(now, $"{key}: {r.Pieces.Count} piece(s) written down for battles ({string.Join(", ", r.Pieces.Select(x => x.Pack))})");
  }

  static long _print;

  /// <summary>What a set of hide rules hides, as a short text.</summary>
  internal static string Print(List<HideRecipe> rules) =>
    Convert.ToHexString(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(rules, Json))));

  /// <summary>A cheap fingerprint of what a recipe is made from (the key, each piece's object, place, bake and paint
  /// inputs, the pick list).</summary>
  static long Print(string key, List<Mounted> mounted, List<Pick>? list)
  {
    unchecked
    {
      long h = key.GetHashCode();
      foreach (var m in mounted)
      {
        var t = m.Go.transform;
        Vector3 lp = t.localPosition, ls = t.localScale;
        var lr = t.localRotation;
        h = h * 31 + m.Pack.Id.GetHashCode();
        h = h * 31 + m.Go.Pointer.ToInt64();
        h = h * 31 + (m.Data?.Pointer.ToInt64() ?? 0);
        h = h * 31 + (t.parent?.Pointer.ToInt64() ?? 0);
        foreach (var f in new[] { lp.x, lp.y, lp.z, lr.x, lr.y, lr.z, lr.w, ls.x, ls.y, ls.z })
        {
          h = h * 31 + BitConverter.SingleToInt32Bits(f);
        }
        foreach (var b in m.BodyOf ?? Array.Empty<int>())
        {
          h = h * 31 + b;
        }
        h = h * 31 + (m.RenderMesh?.Pointer.ToInt64() ?? 0);
        // the hide rule comes after the piece goes on
        h = h * 31 + (Hide.RuleOf(m.Pack.Id) is { } r ? (r.Parts?.Count ?? 0) * 7919 + r.Part * 31 + (r.Uv.HasValue ? 1 : 0) + (r.Bones?.Length ?? 0) * 3
          + (r.Edge?.Count ?? 0) * 101 + (r.Above is { } ab ? BitConverter.SingleToInt32Bits(ab.Min) : 0) : -1);
        h = h * 31 + (m.Bare ? 1 : 0);
      }
      h = h * 31 + (list == null ? 0 : Sig(list).GetHashCode());
      // Mixed helmets switched on or off: the same pieces, another recipe.
      h = h * 31 + (Picks.MixCarrier()?.Pack.GetHashCode() ?? 0);
      return h;
    }
  }

  /// <summary>A copied scheme fights with its pieces at once: the original's recipes under the copy's name, in place of
  /// any it had. Recipes hold places and paint sources, no colours, so they fit any scheme with the same pieces.</summary>
  internal static int Copy(string from, string to)
  {
    Reload();
    var made = new List<Recipe>();
    foreach (var r in All.Values.Where(r => r.Scheme == from))
    {
      var copy = JsonSerializer.Deserialize<Recipe>(JsonSerializer.Serialize(r, Json), Json)!;
      copy.Scheme = to;
      copy.Key = to + copy.Key[from.Length..];
      copy.Source = to + copy.Source[from.Length..];
      made.Add(copy);
    }
    if (made.Count == 0)
    {
      return 0;
    }
    foreach (var key in All.Where(kv => kv.Value.Scheme == to).Select(kv => kv.Key).ToList())
    {
      All.Remove(key);
      Text.Remove(key);
    }
    foreach (var r in made)
    {
      All[r.Key] = r;
    }
    Save();
    return made.Count;
  }

  /// <summary>A piece got another part number on a unit type (Picks.Separate): its recipes paint by the new one.</summary>
  internal static void Renumber(string scheme, string archetype, string pack, int from, int to)
  {
    foreach (var p in All.Values.Where(r => r.Scheme == scheme && r.Archetype == archetype).SelectMany(r => r.Pieces).Where(p => p.Pack == pack && p.N == from))
    {
      p.N = to;
      p.BodyOf = p.BodyOf.Select(b => b == from ? to : b).ToArray();
      p.Other = p.Other?.Select(b => b == from ? to : b).ToArray();
      _dirty = true;
    }
  }

  /// <summary>After <see cref="Renumber"/>: the recipes still belong to those picks (only the numbers changed).</summary>
  internal static void Resign(string scheme, string archetype, Func<string, List<Pick>?> picksOf)
  {
    foreach (var r in All.Values.Where(r => r.Scheme == scheme && r.Archetype == archetype && r.Helmet == null))
    {
      if (picksOf(r.Source) is { } list && Mix.Of(list) == null && list.Select(p => p.Pack).OrderBy(x => x).SequenceEqual(r.Pieces.Select(p => p.Pack).OrderBy(x => x)))
      {
        r.Sig = Sig(list);
      }
    }
    Text.Clear();
    _saveAt = Time.unscaledTime + 1f;
  }

  internal static bool Has(string scheme) => All.Values.Any(r => r.Scheme == scheme);

  static void Mark(float now, string what)
  {
    _dirty = true;
    _saveAt = now + 2f;
    Last = what;
    if (Told.Add(what))
    {
      Plugin.Logger.LogInfo("Armoury: battle recipe " + what);
    }
  }

  /// <summary>A pick list's text (the battle checks the recipe still matches it).</summary>
  internal static string Sig(List<Pick>? list) => list == null ? "" : JsonSerializer.Serialize(list.OrderBy(p => p.Pack, StringComparer.Ordinal).ToList());

  /// <summary>That helmet of a mix was measured on this unit type.</summary>
  internal static bool Knows(string scheme, string archetype, string helmet) =>
    All.Values.Any(r => r.V == Recipe.Now && r.Helmet == helmet && r.Scheme == scheme && r.Archetype == archetype);

  /// <summary>These very picks were measured on this unit type.</summary>
  internal static bool KnowsList(string scheme, string archetype, string sig) =>
    All.Values.Any(r => r.V == Recipe.Now && r.Sig == sig && r.Scheme == scheme && r.Archetype == archetype);

  static RecipePiece? Of(Mounted m, Transform model, Dictionary<IntPtr, Matrix4x4> binds)
  {
    var p = new RecipePiece
    {
      Pack = m.Pack.Id, Skin = m.Pack.Skin != null, Bare = m.Bare, Types = m.TypeNames, BodyOf = m.BodyOf, Other = PartNumbers.OtherRole(m),
      Remap = m.BakeRemap is { Count: > 0 } remap ? new Dictionary<string, string>(remap) : null, N = m.N, Wear = m.Wear,
    };
    if (m.Pack.Skin == null)
    {
      var t = m.Go.transform;
      var bone = t.parent;
      if (bone == null)
      {
        return null;
      }
      p.Bone = bone.Pointer == model.Pointer ? "" : bone.name;
      Vector3 lp = t.localPosition, ls = t.localScale;
      var lr = t.localRotation;
      p.Local = new[] { lp.x, lp.y, lp.z, lr.x, lr.y, lr.z, lr.w, ls.x, ls.y, ls.z };
      p.Rest = Flat(new[] { (ToRest(bone, binds) ?? model.worldToLocalMatrix) * t.localToWorldMatrix });
    }
    else
    {
      var smr = m.Renderer.Cast<SkinnedMeshRenderer>();
      var bones = smr.bones;
      var bp = m.RenderMesh.bindposes;
      if (bones == null || bp == null || bones.Length != bp.Length)
      {
        return null;
      }
      var names = new string[bones.Length];
      var bind = new Matrix4x4[bones.Length];
      var rest = new Matrix4x4[bones.Length];
      for (var j = 0; j < bones.Length; j++)
      {
        var b = bones[j];
        names[j] = b == null || b.Pointer == model.Pointer ? "" : b.name;
        bind[j] = bp[j];
        var to = b != null ? ToRest(b, binds) : null;
        rest[j] = (to ?? model.worldToLocalMatrix) * (b ?? model).localToWorldMatrix * bp[j];
      }
      p.Bones = names;
      p.Binds = Flat(bind);
      p.Rest = Flat(rest);
      var root = smr.rootBone;
      p.Root = root == null || root.Pointer == model.Pointer ? "" : root.name;
    }
    if (Hide.RuleOf(m.Pack.Id) is { } h)
    {
      var parts = h.Parts ?? (h.Part >= 0 ? new HashSet<int> { h.Part } : null);
      p.Hide = new HideRecipe
      {
        Parts = parts?.OrderBy(x => x).ToArray(),
        Mats = h.PartMat != null && h.PartMat.Count > 0 ? new Dictionary<int, int>(h.PartMat) : null,
        Uv = h.Uv is { } uv ? new[] { uv.x, uv.y, uv.z, uv.w } : null,
        Above = h.Above is { } ab ? new[] { ab.Up.x, ab.Up.y, ab.Up.z, ab.Min } : null,
        Within = h.Within is { } w ? new[] { w.min.x, w.min.y, w.min.z, w.max.x, w.max.y, w.max.z } : null,
        Edge = h.Edge?.OrderBy(x => x).ToArray(),
        Head = (h.Above != null || h.Within != null) && m.HideHead is { } head ? Flat(new[] { head }) : null,
        Islands = h.Islands,
        Mute = h.MuteRemForge,
        Bones = h.Bones?.Where(b => b != null && !b.WasCollected).Select(b => b.name).ToArray(),
      };
    }
    if (m.Shrunk.Count > 0)
    {
      p.Shrink = m.Shrunk.Where(x => x.Bone != null && !x.Bone.WasCollected).Select(x => x.Bone.name).ToArray();
    }
    return p;
  }

  /// <summary>The unit's bones with their bindposes (its own skins; as BakeSpace reads them).</summary>
  static Dictionary<IntPtr, Matrix4x4> UnitBinds(Transform model)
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
      var b = r.sharedMesh != null ? r.sharedMesh.bindposes : null;
      if (bones == null || b == null || b.Length != bones.Length)
      {
        continue;
      }
      for (var i = 0; i < bones.Length; i++)
      {
        if (bones[i] != null && !IsIdentity(b[i]) && !d.ContainsKey(bones[i].Pointer))
        {
          d[bones[i].Pointer] = b[i];
        }
      }
    }
    return d;
  }

  /// <summary>World space to the unit's rest-pose mesh space through this bone or its nearest parent with a bindpose.</summary>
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

  static bool IsIdentity(Matrix4x4 m) =>
    Mathf.Abs(m.m00 - 1f) < 1e-4f && Mathf.Abs(m.m11 - 1f) < 1e-4f && Mathf.Abs(m.m22 - 1f) < 1e-4f && Mathf.Abs(m.m33 - 1f) < 1e-4f
    && Mathf.Abs(m.m01) < 1e-4f && Mathf.Abs(m.m02) < 1e-4f && Mathf.Abs(m.m03) < 1e-4f && Mathf.Abs(m.m10) < 1e-4f
    && Mathf.Abs(m.m12) < 1e-4f && Mathf.Abs(m.m13) < 1e-4f && Mathf.Abs(m.m20) < 1e-4f && Mathf.Abs(m.m21) < 1e-4f
    && Mathf.Abs(m.m23) < 1e-4f && Mathf.Abs(m.m30) < 1e-4f && Mathf.Abs(m.m31) < 1e-4f && Mathf.Abs(m.m32) < 1e-4f;

  /// <summary>Matrices as 16 floats each, column by column (Unity's index order).</summary>
  internal static float[] Flat(Matrix4x4[] ms)
  {
    var o = new float[ms.Length * 16];
    for (var i = 0; i < ms.Length; i++)
    {
      var m = ms[i];
      var v = new[] { m.m00, m.m10, m.m20, m.m30, m.m01, m.m11, m.m21, m.m31, m.m02, m.m12, m.m22, m.m32, m.m03, m.m13, m.m23, m.m33 };
      Array.Copy(v, 0, o, i * 16, 16);
    }
    return o;
  }

  internal static Matrix4x4[] Unflat(float[]? f)
  {
    if (f == null)
    {
      return Array.Empty<Matrix4x4>();
    }
    var o = new Matrix4x4[f.Length / 16];
    for (var i = 0; i < o.Length; i++)
    {
      var k = i * 16;
      o[i] = new Matrix4x4
      {
        m00 = f[k], m10 = f[k + 1], m20 = f[k + 2], m30 = f[k + 3], m01 = f[k + 4], m11 = f[k + 5], m21 = f[k + 6], m31 = f[k + 7],
        m02 = f[k + 8], m12 = f[k + 9], m22 = f[k + 10], m32 = f[k + 11], m03 = f[k + 12], m13 = f[k + 13], m23 = f[k + 14], m33 = f[k + 15],
      };
    }
    return o;
  }

  /// <summary>
  /// The recipe for a battle unit: its scheme and unit type, the variant its model is (a recipe made on the same model
  /// descriptor names it; else the descriptor's own name when the picks have a list for it). A squad's models share the
  /// descriptor's name and differ by its instance key: a model the Painter hasn't shown takes the pieces of the ones it
  /// has, unless those differ from each other; then it wears what the unit type does. The picks list a battle
  /// unit uses is the variant's own when it has one, else the unit type's, as in the Painter. A recipe made from that
  /// list as it reads now wins (the same variant first); a recipe from an older version of the list is used for the
  /// pieces still picked (stale: the log says to open the Painter on it). Null: no pieces, or no recipe yet.
  /// With mixed helmets <paramref name="choose"/> says which of the mix this unit wears.
  /// </summary>
  internal static Recipe? Find(string scheme, string archetype, string model, string instance, string prefab, Func<string, Dictionary<string, List<Pick>>> picksOf, Func<List<Pick>, int> choose, out string why)
  {
    var units = picksOf(scheme);
    var candidates = All.Values.Where(r => r.Scheme == scheme && r.Archetype == archetype).ToList();
    var byModel = candidates.FirstOrDefault(r => r.Model != "" && r.Model == model && (r.Instance == "" || r.Instance == instance))
      // (the Intercessor sergeant with a stalker bolt rifle is the trooper's prefab: he still goes by the sergeants' list)
      ?? candidates.FirstOrDefault(r => r.Prefab != "" && r.Prefab == prefab && (model == "" || Picks.IsSergeant(r.Variant) == Picks.IsSergeant(model)));
    var unknown = false;
    if (byModel == null && candidates.FirstOrDefault(r => r.Model != "" && r.Model == model) is { } like)
    {
      if (SameForAll(units, archetype, model))
      {
        byModel = like;
      }
      else
      {
        unknown = true;
      }
    }
    var variant = byModel?.Variant ?? "";
    if (variant == "")
    {
      foreach (var name in new[] { model, instance })
      {
        if (name != "" && units.ContainsKey(archetype + "|" + name))
        {
          variant = name;
          break;
        }
      }
    }
    // A model the Painter hasn't shown, dressed from another one with Troopers, Sergeants or Whole unit: its picks are under
    // the Painter's name for it, the model's name plus "_None_6" or the like.
    if (variant == "" && model != "" && SameForAll(units, archetype, model)
      && units.Keys.Where(k => k.StartsWith(archetype + "|" + model + "_", StringComparison.Ordinal)).OrderBy(k => k.Length).ThenBy(k => k, StringComparer.Ordinal).FirstOrDefault() is { } spread)
    {
      variant = spread[(archetype.Length + 1)..];
      unknown = false;
    }
    // A model the Painter has no variant for (the Assault Intercessor sergeant's chainsword): what the unit's troopers, or its
    // sergeants, wear when they all wear the same.
    // Differently dressed ones: the one whose name is nearest (a weapon bought in battle puts another model there, Dec 27:
    // "all modifications reverted to vanilla").
    // Dec 31: also when the unit type has a list of its own. That one is from an early version, when picks were kept per unit
    // type; a sergeant's battle-only weapons brought its old helmet back (or an open helmet's head without the helmet).
    if (variant == "" && !unknown && model != "")
    {
      var role = units.Where(kv => kv.Key.StartsWith(archetype + "|", StringComparison.Ordinal)
        && Picks.IsSergeant(kv.Key) == Picks.IsSergeant(model)).ToList();
      if (role.Any(kv => kv.Value.Count > 0) || !units.ContainsKey(archetype))
      {
        role.RemoveAll(kv => kv.Value.Count == 0);
      }
      if (role.Count > 0)
      {
        variant = role.Select(kv => kv.Key[(archetype.Length + 1)..]).OrderByDescending(v => SamePrefix(v, model)).ThenBy(v => v, StringComparer.Ordinal).First();
        unknown = false;
      }
    }
    var own = variant != "" && units.ContainsKey(archetype + "|" + variant);
    var sourceKey = own ? archetype + "|" + variant : archetype;
    if (!units.TryGetValue(sourceKey, out var list) || list.Count == 0)
    {
      why = unknown ? $"a model of {archetype} the Painter hasn't shown yet ({instance}): open the Painter on each of its models once"
        : $"no pieces picked for {scheme}|{sourceKey}";
      return null;
    }
    var mixed = Mix.Of(list);
    if (mixed != null)
    {
      var helmets = Mix.Usable(mixed, archetype);
      if (helmets.Count > 0)
      {
        list = Mix.As(list.Select(p => p.Copy()).ToList(), helmets[choose(helmets)].Pack);
      }
      list = Mix.Plain(list);
      if (list.Count == 0)
      {
        why = "no pieces: this one keeps the standard helmet of the mix";
        return null;
      }
    }
    var source = scheme + "|" + sourceKey;
    var sig = Sig(list);
    var key = scheme + "|" + archetype + (variant != "" ? "|" + variant : "");
    // Dec 30 (the sergeant of a mixed squad wore a blue helmet): his own role's recipes first, and with none of them a
    // trooper's piece takes the sergeant's paint.
    var sergeant = Picks.IsSergeant(variant != "" ? variant : model);
    var same = candidates.Where(r => r.Source == source && r.Sig == sig && r.V == Recipe.Now).OrderByDescending(r => Picks.IsSergeant(r.Variant) == sergeant).ToList();
    var found = same.FirstOrDefault(r => r.Key == key) ?? same.FirstOrDefault(r => byModel != null && r.Key == byModel.Key && Picks.IsSergeant(r.Variant) == sergeant) ?? same.FirstOrDefault();
    if (found != null)
    {
      why = $"recipe {found.Key}";
      return ForRole(found, sergeant);
    }
    // The same pieces in the same places on another model of the unit: its bones are the same, so its recipe serves too.
    if (candidates.Where(r => r.Sig == sig && r.V == Recipe.Now && r.Pieces.Count > 0).OrderByDescending(r => Picks.IsSergeant(r.Variant) == sergeant)
      .ThenBy(r => r.Key, StringComparer.Ordinal).FirstOrDefault() is { } twin)
    {
      why = $"recipe {twin.Key}, for {sourceKey}";
      return ForRole(twin, sergeant);
    }
    var old = candidates.Where(r => r.Source == source).OrderByDescending(r => mixed == null ? 0 : r.Pieces.Count(p => list.Any(x => x.Pack == p.Pack)))
      .ThenByDescending(r => r.When, StringComparer.Ordinal).FirstOrDefault();
    if (Assemble(key, source, sig, list, candidates, scheme, archetype, variant, sergeant) is { } made
      && (made.Pieces.Count == list.Count || old == null || made.Pieces.Count > old.Pieces.Count(p => list.Any(x => x.Pack == p.Pack))))
    {
      why = $"recipe put together for {sourceKey} from the unit's other models ({made.Pieces.Count} of {list.Count} pieces)";
      return made;
    }
    if (old != null)
    {
      var picked = list.Select(p => p.Pack).ToHashSet();
      why = $"recipe {old.Key} is older than the picks (open the Painter on {archetype} once to bring it up to date)";
      return new Recipe
      {
        Key = old.Key, Source = old.Source, Sig = old.Sig, Scheme = old.Scheme, Archetype = old.Archetype, Variant = old.Variant,
        Model = old.Model, Instance = old.Instance, Prefab = old.Prefab, When = old.When, Pieces = old.Pieces.Where(p => picked.Contains(p.Pack)).ToList(),
      };
    }
    why = $"no recipe for {source} yet: open the Painter on {archetype} with this scheme once";
    return null;
  }

  /// <summary>A model whose set of pieces the Painter hasn't shown yet (a weapon variant dressed with Whole unit or
  /// Troopers): each piece as the unit's other models wear it (their bones are the same), first the ones with the very same
  /// pick (place, turn, size), then the newest. Null when none of them has any of the pieces.</summary>
  static Recipe? Assemble(string key, string source, string sig, List<Pick> list, List<Recipe> candidates, string scheme, string archetype, string variant, bool sergeant)
  {
    var pieces = new List<RecipePiece>();
    var when = "";
    foreach (var p in list)
    {
      if (pieces.Any(x => x.Pack == p.Pack))
      {
        continue;
      }
      var text = JsonSerializer.Serialize(p);
      var from = candidates.Where(r => r.V == Recipe.Now && r.Pieces.Any(x => x.Pack == p.Pack))
        .OrderByDescending(r => r.Sig.Contains(text, StringComparison.Ordinal))
        .ThenByDescending(r => Picks.IsSergeant(r.Variant) == sergeant)
        .ThenByDescending(r => r.When, StringComparer.Ordinal).FirstOrDefault();
      if (from == null)
      {
        continue;
      }
      pieces.AddRange(from.Pieces.Where(x => x.Pack == p.Pack).Select(x => Picks.IsSergeant(from.Variant) == sergeant ? x : x.Swapped()));
      when = string.CompareOrdinal(from.When, when) > 0 ? from.When : when;
    }
    return pieces.Count == 0 ? null : new Recipe
    {
      V = Recipe.Now, Key = key, Source = source, Sig = sig, Scheme = scheme, Archetype = archetype, Variant = variant, When = when, Pieces = pieces,
    };
  }

  /// <summary>The recipe as it is, or with the other role's paint when a sergeant wears a trooper's or a trooper a sergeant's.</summary>
  static Recipe ForRole(Recipe r, bool sergeant)
  {
    if (Picks.IsSergeant(r.Variant) == sergeant || r.Pieces.All(p => p.Other == null))
    {
      return r;
    }
    return new Recipe
    {
      V = r.V, Key = r.Key, Source = r.Source, Sig = r.Sig, Scheme = r.Scheme, Archetype = r.Archetype, Variant = r.Variant, Helmet = r.Helmet,
      Model = r.Model, Instance = r.Instance, Prefab = r.Prefab, When = r.When, Pieces = r.Pieces.Select(p => p.Swapped()).ToList(),
    };
  }

  static int SamePrefix(string a, string b)
  {
    var i = 0;
    while (i < a.Length && i < b.Length && a[i] == b[i])
    {
      i++;
    }
    return i;
  }

  /// <summary>Do the models of that name ("spm_intercessor_boltrifle": its variants add "_None_0" and so on) that have a
  /// list of their own all wear the same packs?</summary>
  static bool SameForAll(Dictionary<string, List<Pick>> units, string archetype, string model) =>
    units.Where(kv => kv.Key.StartsWith(archetype + "|" + model + "_", StringComparison.Ordinal))
      .Select(kv => string.Join(",", kv.Value.Select(p => p.Pack).OrderBy(x => x, StringComparer.Ordinal))).Distinct().Count() <= 1;

  internal static string Describe() =>
    $"{All.Count} recipe(s), last: {Last}\n" + string.Join("\n", All.Values.OrderBy(r => r.Key, StringComparer.Ordinal)
      .Select(r => $"  {r.Key} (from {r.Source}, model {r.Model} / {r.Instance}, {r.When}): {string.Join(", ", r.Pieces.Select(p => p.Pack + (p.Skin ? " (skin)" : " on " + p.Bone) + (p.Hide != null ? " hides" : "")))}"));
}
