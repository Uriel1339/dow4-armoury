using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.Dow.ArmyPainter;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DoW4.Armoury;

/// <summary>
/// Pieces that take the place of something on the unit hide the game's own triangles there while they are on: each
/// drawn skin of the unit gets a copy of its mesh without the triangles a rule covers, and gets its own mesh back when
/// no rule is left. A triangle is judged by the unit's part mask (APid: body part and material type) at its texture
/// coordinates' centre, and for a footprint rule by where its centre sits in the pose on show.
/// - A whole part (part.json "replaces": "helmet", the Mk II): every triangle of that body part.
/// - A footprint (part.json "hides", Dec 16, Andreas: the chest wings "doesn't really shape to the power armor ... and the
///   old stuff is still there too so you can't actually replace it"): triangles of a body part and/or material type
///   (either may be any) inside the piece's own bounds, widened by a margin and reaching some way behind its back.
/// Rem-Forge (Dec 16 rule, Andreas: "lets assume we do everything ourselves and are compatible with rem-forge"): it
/// puts its own trimmed copy of the body on the skin and draws its helmet; the Armoury's helmet wins on the unit it is
/// picked for, so Rem-Forge's helmet renderers there are switched off while ours is on and switched back after (not for
/// the Chaplain's hood toggle, Dec 20: hood off and Mark VII on is a clean Mark VII). Nothing of Rem-Forge's is changed
/// on disk or patched.
/// The game's meshes can't be read on the CPU. Since Dec 20 (Andreas: with a piece on, a click on the unit "just
/// applies some color on it"; critical) their copy is trimmed on the graphics card, as Rem-Forge trims its own: the skin
/// keeps drawing (a real SkinnedMeshRenderer), so the game's own part picking and highlight see it as before. The
/// stand-in (a posed copy drawn beside a shadow-only skin) is only the fallback when that fails.
/// </summary>
internal static class Hide
{
  sealed class Swap
  {
    public SkinnedMeshRenderer R = null!;
    public Mesh Before = null!;
    public Mesh After = null!;
    /// <summary>Per submesh, the triangles collapsed in After (graphics card copy); null for a readable copy.</summary>
    public List<int>[]? Hid;
  }

  /// <summary>Rem-Forge's own copy of a body (its Mark VII is on) trimmed where it is (Dec 20): Rem-Forge keeps its mesh
  /// on the skin, so its helmet stays valid. The index buffer as it was, put back when the rule goes.</summary>
  sealed class Trim
  {
    public SkinnedMeshRenderer R = null!;
    public Mesh Mesh = null!;
    public ushort[]? Short;
    public int[]? Long;
    /// <summary>A readable mesh: its submeshes' indices as they were (put back on the CPU).</summary>
    public int[][]? Cpu;
  }

  static readonly List<Trim> Trims = new();

  internal sealed class Rule
  {
    public int Part = -1;
    /// <summary>Whole-part rules of several parts (Dec 19: the head and the sergeant's head, the Phobos Captain's hip
    /// helmet, the Eliminator's hood): every part listed is hidden; null = Part alone.</summary>
    public HashSet<int>? Parts;
    /// <summary>Of those parts, the ones hidden only where they have this material type (part.json "head:cloth_1",
    /// Dec 19: the Chaplain's hood is cloth inside his head part).</summary>
    public Dictionary<int, int>? PartMat;
    /// <summary>Only triangles whose texture coordinates' centre lies in this box (u0, u1, v0, v1; part.json
    /// "replaces_uv", Dec 19: the Chaplain's hood is cloth and wax and more inside two parts, but one patch of the
    /// texture). Null any.</summary>
    public Vector4? Uv;
    /// <summary>Only triangles whose centre is above this height (along the world's up as the model's axes had it then) (Dec 19, Andreas: helmets on the
    /// Terminator and the Chief Librarian left a see-through gap under them: their head part also holds the neck and
    /// the collar's lining). Null any.</summary>
    public (Vector3 Up, float Min)? Above;
    /// <summary>Only triangles whose centre lies in this box of the model's own space (Dec 20, Andreas: the Company
    /// Master's head part also holds his cowl; a helmet hid all of it above its lower edge and left holes). Null any.</summary>
    public Bounds? Within;
    /// <summary>The material types Above counts for (Dec 26, the Company Master's bare chest and neck seal); the rest of
    /// the parts is hidden whatever its height. Null all.</summary>
    public HashSet<int>? Edge;
    /// <summary>Above 0: a mesh island (triangles joined by their vertices, one patch of the texture) with at least this
    /// share hidden by the rule is hidden whole (Dec 21, Andreas: the Chaplain's "wing off ... works except for a few
    /// floating leftovers": the wing's islands kept a few triangles the part mask gives to the seat or the bolters).</summary>
    public float Islands;
    /// <summary>Bone rules (Dec 20, hero pauldrons; part.json "replaces_bones"): every triangle that follows these bones
    /// (and those under them) alone, whatever its part. Null: a part rule.</summary>
    public Transform[]? Bones;
    /// <summary>Bone rules (Dec 26, Buzzsnap's head and arm): the share of the bones, less Except's, from which all three
    /// corners make a triangle count; and body parts hidden whole with them.</summary>
    public float Least = Full;
    public Transform[] Except = Array.Empty<Transform>();
    public HashSet<int>? Also;
    /// <summary>Per hidden part: the world centres of its hidden triangles (the piece sits on the first placing part
    /// that has any on the variant on show).</summary>
    public Dictionary<int, List<Vector3>> At = new();
    public int Material = -1;
    /// <summary>Footprint rules: the piece whose bounds count, and those bounds in its own space.</summary>
    public Transform? Piece;
    public Bounds Box;
    /// <summary>The piece's place when the rule was made.</summary>
    public Matrix4x4 Where;
    public bool MuteRemForge;
    public Vector3 Sum;
    public int Count;
    public string Text = "";
  }

  static readonly List<Swap> Swaps = new();

  /// <summary>An unreadable skin's stand-in: its posed copy without the hidden triangles (the skin casts shadows only).</summary>
  sealed class Copy
  {
    public SkinnedMeshRenderer R = null!;
    /// <summary>The skin's mesh when the stand-in was made (Rem-Forge swapping it in later must make it again).</summary>
    public Mesh? On;
    public ShadowCastingMode Was;
    public GameObject Go = null!;
    public MeshRenderer Mr = null!;
    public Mesh Mesh = null!;
    public Mesh Temp = null!;
  }

  static readonly List<Copy> Copies = new();
  static MaterialPropertyBlock? _block;

  /// <summary>Dec 22 (PieceParts.Beside): the stand-ins drawing skins in their place (beside the model, not under it).</summary>
  internal static Renderer[] StandIns() =>
    Copies.Where(c => c.Go != null && !c.Go.WasCollected && c.Mr != null && !c.Mr.WasCollected).Select(c => (Renderer)c.Mr).ToArray();

  /// <summary>Dec 22 (Lease): a trimmed body copy the Armoury still uses (on a skin, or lent to Rem-Forge).</summary>
  internal static bool Holds(Mesh mesh)
  {
    var id = mesh.GetInstanceID();
    return Swaps.Any(s => s.After != null && !s.After.WasCollected && s.After.GetInstanceID() == id)
      || Lent.Any(s => s.After != null && !s.After.WasCollected && s.After.GetInstanceID() == id);
  }

  /// <summary>Per trimmed skin (instance id): its vertex count and the triangles it still draws, all submeshes in a row
  /// (Mesh.triangles order). Dec 21 (Andreas: lenses and the sides of most helmets can't be picked, only the Bladeguard
  /// and Warsuit pilot helmets can): the trim is on the graphics card, so the posed copy Posed reads still has the hidden
  /// triangles; a helmet cut from the same unit lay exactly on them and lost the pick to them.</summary>
  static readonly Dictionary<int, (int Vertices, int[] Tri)> Kept = new();

  /// <summary>The triangles a trimmed skin still draws (Posed's rays skip the hidden ones), or null when nothing of it is
  /// hidden or its mesh changed since.</summary>
  internal static int[]? KeptOf(Renderer r, int vertices) =>
    Kept.TryGetValue(r.GetInstanceID(), out var k) && k.Vertices == vertices ? k.Tri : null;

  /// <summary>The stand-ins' names: Posed reads them in place of their skins (not "Armoury_", which it skips).</summary>
  // Keep stable: DoW4 Painter Freehand finds the stand-ins by this prefix and treats their shadow-only skins as drawn.
  internal const string CopyPrefix = "ArmouryHid_";

  /// <summary>The skin a stand-in draws for (Posed: hits on it count as hits on the skin, same vertex order); null for
  /// any other renderer.</summary>
  internal static SkinnedMeshRenderer? SkinOf(Renderer r)
  {
    foreach (var c in Copies)
    {
      if (c.Mr == r)
      {
        return c.R != null && !c.R.WasCollected ? c.R : null;
      }
    }
    return null;
  }

  /// <summary>The unit's own pair (body part, material type) under a hit on a skin a stand-in draws for, from the part
  /// mask at the hit's texture coordinates; null on any other renderer or when unknown. Dec 19 (Andreas: "the part
  /// highlight of ANYTHING doesn't work anymore ... if you remove it, then parts glow yellow again"): the game picks
  /// parts from its own render of the body, where a skin that only casts shadows is missing, so DoW4 Painter asks here.</summary>
  internal static (int Part, int Material)? PairUnder(Transform model, Hit h)
  {
    if (h.Uv.x < 0 || !Copies.Any(c => c.R != null && !c.R.WasCollected && c.R == h.Renderer))
    {
      return null;
    }
    var mask = MaskFor(Masks(model), h.MeshName);
    if (mask == null)
    {
      return null;
    }
    var p = mask.At(h.Uv);
    return p.Part >= 0 && p.Material >= 0 ? p : null;
  }

  /// <summary>The stand-ins drawn for the model's skins.</summary>
  internal static IEnumerable<Renderer> StandIns(Transform model)
  {
    foreach (var c in Copies)
    {
      if (c.Mr != null && !c.Mr.WasCollected && c.R != null && !c.R.WasCollected && c.R.transform.IsChildOf(model))
      {
        yield return c.Mr;
      }
    }
  }

  /// <summary>Every frame after the animation (Driver.LateUpdate): each stand-in takes its skin's pose, place, materials
  /// and property block, and shows only while the skin does.</summary>
  internal static void Late()
  {
    foreach (var c in Copies)
    {
      Pose(c);
    }
    KeepMuted();
  }

  static float _muteCheck;

  /// <summary>Rem-Forge's helmet stays off while a rule mutes it (Dec 21: Rem-Forge switched it on again, or made a new
  /// one, after the rule ran; it drew over our helmet and took the Painter's clicks). Checked twice a second.</summary>
  static void KeepMuted()
  {
    if (Time.unscaledTime < _muteCheck || !Rules.Values.Any(x => x.MuteRemForge) || Mounts.Model is not { } model)
    {
      return;
    }
    _muteCheck = Time.unscaledTime + 0.5f;
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<Renderer>(), false))
    {
      var r = c.Cast<Renderer>();
      if ((r.enabled || !r.forceRenderingOff) && !r.gameObject.name.StartsWith("Armoury_") && IsRemForge(r))
      {
        r.enabled = false;
        r.forceRenderingOff = true;
        if (!Muted.Contains(r))
        {
          Muted.Add(r);
        }
      }
    }
  }

  static void Pose(Copy c)
  {
    if (c.R == null || c.R.WasCollected || c.Go == null || c.Go.WasCollected)
    {
      return;
    }
    var show = c.R.enabled && c.R.gameObject.activeInHierarchy && !c.R.forceRenderingOff;
    if (c.Go.activeSelf != show)
    {
      c.Go.SetActive(show);
    }
    if (!show)
    {
      return;
    }
    c.R.BakeMesh(c.Temp, true);
    c.Mesh.vertices = c.Temp.vertices;
    c.Mesh.normals = c.Temp.normals;
    c.Mesh.tangents = c.Temp.tangents;
    c.Mesh.bounds = c.Temp.bounds;
    var w = SkinToWorld(c.R);
    c.Go.transform.SetPositionAndRotation(c.R.transform.position, c.R.transform.rotation);
    c.Go.transform.localScale = w.lossyScale;
    c.Mr.sharedMaterials = c.R.sharedMaterials;
    _block ??= new MaterialPropertyBlock();
    c.R.GetPropertyBlock(_block);
    c.Mr.SetPropertyBlock(_block);
  }
  static readonly List<Renderer> Muted = new();
  static readonly Dictionary<string, Rule> Rules = new();
  static int _model;
  static int _masksFor;
  static float _nextCheck;
  static int _rehid;
  static Dictionary<string, Mask> _masks = new();
  internal static string Last = "";

  /// <summary>Something is hidden or asked to be (a rule is set).</summary>
  internal static bool Active => Rules.Count > 0;

  internal static int ModelId => _model;

  /// <summary>
  /// Dec 25 (a player: the stock helmet stayed on the Assault Intercessors from model 2 up): body parts the game's own
  /// archetype leaves unnamed ("_none") that its meshes still use. The Assault Intercessor sergeants (sub-models 2, 3, 5
  /// and 6) wear their helmet on part 31 (930 triangles at head height, the Intercessor's and Outrider's
  /// "sergeant_head"), so a head piece hid one stray triangle of part 1 and left the helmet on.
  /// </summary>
  static readonly Dictionary<string, Dictionary<int, string>> Unnamed = new()
  {
    ["spm_asintercessor"] = new() { [31] = "sergeant_head" },
  };

  /// <summary>The unit's body part names (BodyPartMapping) with the names the game left out (Unnamed) filled in.</summary>
  internal static string[]? PartNames()
  {
    var arche = Mounts.Scene?._archetype;
    if (Strings(arche?.BodyPartMapping) is not { } names)
    {
      return null;
    }
    if (Unnamed.TryGetValue(arche!.Identifier ?? "", out var fill))
    {
      foreach (var (i, name) in fill)
      {
        if (i < names.Length && (names[i] == "" || names[i] == "_none"))
        {
          names[i] = name;
        }
      }
    }
    return names;
  }

  /// <summary>A part list as plain strings.</summary>
  internal static string[]? Strings(Il2CppStringArray? map)
  {
    if (map == null)
    {
      return null;
    }
    var names = new string[map.Length];
    for (var i = 0; i < map.Length; i++)
    {
      names[i] = map[i] ?? "";
    }
    return names;
  }

  /// <summary>The body part number of a name (BodyPartMapping, "helmet" matches "Helmet" or "helmet_1"), or a number.</summary>
  internal static int PartOf(string name)
  {
    if (int.TryParse(name, out var n))
    {
      return n;
    }
    var names = PartNames();
    for (var i = 0; names != null && i < names.Length; i++)
    {
      if ((names[i] ?? "").Contains(name, StringComparison.OrdinalIgnoreCase))
      {
        return i;
      }
    }
    return -1;
  }

  /// <summary>Body part numbers of a list ("head,sergeant_head,hood", commas or bars), in its order: each name matched
  /// whole (case ignored; "helmet" is the Phobos Captain's hip helmet, not "sergeant_helmet"), a number as is. A list
  /// of one name with no whole match falls back to PartOf (packs made before Dec 19).</summary>
  internal static List<int> PartsOf(string list)
  {
    var o = new List<int>();
    var names = PartNames();
    // "head:cloth_1": the part's name before the colon (MatsOf reads the material).
    var words = list.Split(new[] { ',', '|' }, StringSplitOptions.RemoveEmptyEntries).Select(w => w.Split(':')[0].Trim()).Where(w => w != "").ToArray();
    foreach (var w in words)
    {
      if (int.TryParse(w, out var n))
      {
        o.Add(n);
        continue;
      }
      for (var i = 0; names != null && i < names.Length; i++)
      {
        if (string.Equals(names[i] ?? "", w, StringComparison.OrdinalIgnoreCase) && !o.Contains(i))
        {
          o.Add(i);
        }
      }
    }
    if (o.Count == 0 && words.Length == 1 && PartOf(words[0]) is var p && p >= 0)
    {
      o.Add(p);
    }
    return o;
  }

  /// <summary>The parts of a list given with a material ("head:cloth_1"): part number to material type number. Null
  /// when none is.</summary>
  internal static Dictionary<int, int>? MatsOf(string list)
  {
    Dictionary<int, int>? o = null;
    foreach (var w in list.Split(new[] { ',', '|' }, StringSplitOptions.RemoveEmptyEntries))
    {
      var bits = w.Split(':');
      if (bits.Length != 2)
      {
        continue;
      }
      var mat = MaterialOf(bits[1].Trim());
      foreach (var part in PartsOf(bits[0]))
      {
        if (mat >= 0)
        {
          (o ??= new())[part] = mat;
        }
      }
    }
    return o;
  }

  /// <summary>A material type's number by name ("metal_4"), or a number; -1 unknown.</summary>
  internal static int MaterialOf(string name)
  {
    if (int.TryParse(name, out var n))
    {
      return n;
    }
    return Array.FindIndex(Mounts.TypeNames(), t => t.Equals(name, StringComparison.OrdinalIgnoreCase));
  }

  /// <summary>Hides a whole body part for a key (a piece's pack id, or "bridge"); returns what was hidden.</summary>
  internal static string Apply(Transform model, int part, string key = "bridge")
  {
    Rules[key] = new Rule { Part = part, MuteRemForge = true, Text = $"part {part}" };
    return Rebuild(model);
  }

  /// <summary>Hides several whole body parts for a key (a piece that replaces the head: the heads of every variant,
  /// plus the hip helmet or hood it would clash with). mute: Rem-Forge's helmet goes off while the rule holds (not for
  /// a piece that only takes something away, the Chaplain's hood toggle).</summary>
  internal static string Apply(Transform model, IEnumerable<int> parts, string key, Dictionary<int, int>? mats = null, Vector4? uv = null, (Vector3 Up, float Min)? above = null, Bounds? within = null, bool mute = true, float islands = 0f, HashSet<int>? edge = null)
  {
    var set = parts.ToHashSet();
    Rules[key] = new Rule { Parts = set, PartMat = mats, Uv = uv, Above = above, Within = within, Edge = edge, MuteRemForge = mute, Islands = islands,
      Text = $"parts {string.Join("+", set.Select(p => mats != null && mats.TryGetValue(p, out var m) ? $"{p}:{m}" : p.ToString()))}" };
    return Rebuild(model);
  }

  /// <summary>Hides what follows these bones alone for a key (a hero pauldron: the unit's own pad, emblem and seals).
  /// Rem-Forge's helmet stays on.</summary>
  internal static string ApplyBones(Transform model, Transform[] bones, string key)
  {
    if (bones.Length == 0)
    {
      Rules.Remove(key);
      return "no such bones on this unit";
    }
    Rules[key] = new Rule { Bones = bones, Text = "bones " + string.Join("+", bones.Select(b => b.name)) };
    return Rebuild(model);
  }

  /// <summary>The same from a smaller share of the bones up, less what follows the except bones, and with whole body parts
  /// (Dec 26, Buzzsnap's pieces: another Ork's head fades into his body at the neck, his arm at the elbow).</summary>
  internal static string ApplyBones(Transform model, Transform[] bones, string key, float least, Transform[] except, List<int> also)
  {
    if (bones.Length == 0 && also.Count == 0)
    {
      Rules.Remove(key);
      return "nothing";
    }
    Rules[key] = new Rule { Bones = bones, Least = least, Except = except, Also = also.ToHashSet(),
      Text = string.Join("+", bones.Select(b => "bone " + b.name).Concat(also.Select(p => "part " + p))) };
    return Rebuild(model);
  }

  /// <summary>The body part and material type at texture coordinates of a skin of the unit (-1 uncovered); null without
  /// its part mask.</summary>
  internal static Func<Vector2, (int Part, int Material)>? PairsOf(Transform model, SkinnedMeshRenderer r) =>
    MaskFor(Masks(model), MeshKey(r.sharedMesh.name), r) is { } mask ? mask.At : null;

  /// <summary>The same from a part map itself (a model that isn't on show, GameParts.Load.cs).</summary>
  internal static Func<Vector2, (int Part, int Material)> PairsIn(Texture mask) => Mask.Read(mask).At;

  /// <summary>A full weight: the vertex moves the whole metre with the bone (float error aside).</summary>
  internal const float Full = 0.985f;

  /// <summary>Per skin and bone: which vertices follow the bone alone (Rebuild runs again on every rule change).</summary>
  static readonly Dictionary<(IntPtr Skin, IntPtr Bone), bool[]> Riders = new();

  /// <summary>How far each vertex of the skin follows the bone and the bones under it (its weight there, 0 to 1): the bone
  /// moved up 1 m in the world, the skin baked again, each vertex's move in the world taken; the bone back in the same
  /// frame. before: the skin as baked now (BakeMesh), same vertex order. Null when the skin can't be baked.</summary>
  internal static float[]? Follows(SkinnedMeshRenderer r, Transform bone, Vector3[] before)
  {
    var lp = bone.localPosition;
    var temp = new Mesh();
    try
    {
      bone.position += Vector3.up;
      r.BakeMesh(temp, true);
      Vector3[] after = temp.vertices;
      if (after.Length != before.Length)
      {
        return null;
      }
      var toWorld = SkinToWorld(r);
      var w = new float[after.Length];
      for (var i = 0; i < w.Length; i++)
      {
        w[i] = toWorld.MultiplyVector(after[i] - before[i]).magnitude;
      }
      return w;
    }
    catch (Exception)
    {
      return null;
    }
    finally
    {
      bone.localPosition = lp;
      Object.Destroy(temp);
    }
  }

  static readonly Dictionary<(IntPtr Skin, IntPtr Bone), float[]> Sharing = new();

  /// <summary>The skin's vertices whose share of a rule's bones, less its except bones, is at least its Least (the shares
  /// are cached per skin and bone).</summary>
  static bool[]? Sharers(SkinnedMeshRenderer r, Rule rule, Vector3[] before)
  {
    float[]? Of(Transform bone)
    {
      if (bone == null || bone.WasCollected)
      {
        return null;
      }
      var key = (r.Pointer, bone.Pointer);
      if (!Sharing.TryGetValue(key, out var w) || w.Length != before.Length)
      {
        w = Follows(r, bone, before);
        if (w != null)
        {
          Sharing[key] = w;
        }
      }
      return w;
    }
    var sum = new float[before.Length];
    foreach (var (bone, sign) in rule.Bones!.Select(b => (b, 1f)).Concat(rule.Except.Select(b => (b, -1f))))
    {
      if (Of(bone) is not { } w)
      {
        continue;
      }
      for (var i = 0; i < sum.Length; i++)
      {
        sum[i] += w[i] * sign;
      }
    }
    return sum.Select(x => x >= rule.Least).ToArray();
  }

  /// <summary>The skin's vertices that follow any of the bones fully (cached per skin and bone).</summary>
  static bool[]? Riding(SkinnedMeshRenderer r, Transform[] bones, Vector3[] before)
  {
    bool[]? all = null;
    foreach (var bone in bones)
    {
      if (bone == null || bone.WasCollected)
      {
        continue;
      }
      var key = (r.Pointer, bone.Pointer);
      if (!Riders.TryGetValue(key, out var on) || on.Length != before.Length)
      {
        var w = Follows(r, bone, before);
        if (w == null)
        {
          continue;
        }
        on = w.Select(x => x >= Full).ToArray();
        Riders[key] = on;
      }
      all ??= new bool[before.Length];
      for (var i = 0; i < on.Length; i++)
      {
        all[i] |= on[i];
      }
    }
    return all;
  }

  /// <summary>Dec 20 (Mounts.Fit, hero pauldrons): the unit's own painted metal that rides the bone alone, not the joints
  /// under it (the Company Master's shoulder charm), in the bone's axes (the same in every pose). Its vertices, also where
  /// a piece hides them (hiding drops triangles, not vertices).</summary>
  internal static List<Vector3> ShellOf(Transform model, Transform bone)
  {
    var list = new List<Vector3>();
    var masks = Masks(model);
    var metal = Mounts.TypeNames().Select((t, k) => (t, k)).Where(x => x.t.StartsWith("painted_metal", StringComparison.Ordinal))
      .Select(x => x.k).ToHashSet();
    if (metal.Count == 0)
    {
      return list;
    }
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
    {
      var r = c.Cast<SkinnedMeshRenderer>();
      if (!(Posed.Drawn(r) || Copies.Any(x => x.R == r)) || r.sharedMesh == null || MaskFor(masks, MeshKey(r.sharedMesh.name), r) is not { } mask)
      {
        continue;
      }
      var posed = new Mesh();
      try
      {
        r.BakeMesh(posed, true);
        Vector3[] pv = posed.vertices;
        Vector2[] uv = posed.uv;
        if (uv == null || uv.Length != pv.Length || Follows(r, bone, pv) is not { } on)
        {
          continue;
        }
        var kids = new List<float[]>();
        for (var k = 0; k < bone.childCount; k++)
        {
          if (Follows(r, bone.GetChild(k), pv) is { } kw)
          {
            kids.Add(kw);
          }
        }
        var to = bone.worldToLocalMatrix * SkinToWorld(r);
        for (var i = 0; i < pv.Length; i++)
        {
          if (on[i] >= Full && !kids.Any(kw => kw[i] >= 0.5f) && metal.Contains(mask.At(uv[i]).Material))
          {
            list.Add(to.MultiplyPoint3x4(pv[i]));
          }
        }
      }
      finally
      {
        Object.Destroy(posed);
      }
    }
    return list;
  }

  /// <summary>Centre (world, in the pose it was measured in) of the triangles a key's rule hid; the model's position
  /// when none.</summary>
  internal static Vector3 CentreOf(string key, Transform model) =>
    Rules.TryGetValue(key, out var r) && r.Count > 0 ? r.Sum / r.Count : model.position;

  /// <summary>Of the parts given, the one the key's rule hid the most triangles of on the model on show (Dec 19: the
  /// Intercessor sergeant keeps a few "head" triangles beside its sergeant_head): those triangles' centre, and their
  /// extent in the given axes (metres, 5th to 95th percentile: stray triangles don't count; zero when none).</summary>
  /// <summary>The part a key's rule hid most of, of those listed (in order on a tie); -1 when it hid none of them or is a
  /// bone rule.</summary>
  internal static int MostHidden(string key, IEnumerable<int> order) =>
    Rules.TryGetValue(key, out var r) ? order.Where(p => r.At.ContainsKey(p)).OrderByDescending(p => r.At[p].Count).FirstOrDefault(-1) : -1;

  internal static (int Part, Vector3 Centre, Vector3 Size) PlaceOf(string key, IEnumerable<int> order, Quaternion axes, Transform model)
  {
    if (!Rules.TryGetValue(key, out var r))
    {
      return (-1, model.position, Vector3.zero);
    }
    var best = order.Where(p => r.At.ContainsKey(p)).OrderByDescending(p => r.At[p].Count).FirstOrDefault(-1);
    if (best < 0)
    {
      return (-1, CentreOf(key, model), Vector3.zero);
    }
    var pts = r.At[best];
    var c = Vector3.zero;
    foreach (var v in pts)
    {
      c += v;
    }
    c /= pts.Count;
    var inv = Quaternion.Inverse(axes);
    var local = pts.Select(v => inv * (v - c)).ToArray();
    float Span(Func<Vector3, float> f)
    {
      var k = local.Select(f).OrderBy(x => x).ToArray();
      return k[Math.Min(k.Length - 1, (int)(k.Length * 0.95f))] - k[(int)(k.Length * 0.05f)];
    }
    return (best, c, new Vector3(Span(v => v.x), Span(v => v.y), Span(v => v.z)));
  }

  static readonly Dictionary<int, bool> Bare = new();

  /// <summary>The unit on show shows skin on its head (the Lion, the Phobos Captain, the Chief Librarian; Dec 19,
  /// Andreas: the crest "needs to be turned off on characters without a helmet"): a material type named skin among the
  /// drawn triangles of the given parts. Once per model.</summary>
  internal static bool BareHead(Transform model, IEnumerable<int> parts)
  {
    var id = model.GetInstanceID();
    if (Bare.TryGetValue(id, out var known))
    {
      return known;
    }
    var set = parts.ToHashSet();
    var types = Mounts.TypeNames();
    if (set.Count == 0 || types.Length == 0)
    {
      return false;
    }
    var skin = types.Select((t, k) => (t, k)).Where(x => x.t.Contains("skin", StringComparison.OrdinalIgnoreCase)).Select(x => x.k).ToHashSet();
    var masks = Masks(model);
    var found = false;
    var read = 0;
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
    {
      var r = c.Cast<SkinnedMeshRenderer>();
      if (found || !(Posed.Drawn(r) || Copies.Any(x => x.R == r)) || r.sharedMesh == null
        || MaskFor(masks, r.sharedMesh.name.Replace(" Instance", ""), r) is not { } mask)
      {
        continue;
      }
      read++;
      var posed = new Mesh();
      r.BakeMesh(posed, true);
      var uv = posed.uv;
      var tri = Swaps.FirstOrDefault(s => s.R == r)?.Before is { } before && before.isReadable ? before.triangles : posed.triangles;
      for (var i = 0; uv != null && i + 2 < tri.Length && !found; i += 3)
      {
        var (part, mat) = mask.At((uv[tri[i]] + uv[tri[i + 1]] + uv[tri[i + 2]]) / 3f);
        found = set.Contains(part) && skin.Contains(mat);
      }
      Object.Destroy(posed);
    }
    if (read > 0 && types.Length > 0)
    {
      Bare[id] = found;
    }
    return found;
  }

  /// <summary>A piece's footprint rule from its pack's "hides", in the piece's place now (after every Place).</summary>
  internal static string Footprint(Mounted m)
  {
    var spec = m.Pack.Hides;
    if (spec == null || !m.Alive || m.Model == null || m.Model.WasCollected)
    {
      return "";
    }
    var part = spec.Part == "" ? -1 : PartOf(spec.Part);
    var mat = spec.Material == "" ? -1 : MaterialOf(spec.Material);
    if ((spec.Part != "" && part < 0) || (spec.Material != "" && mat < 0))
    {
      Rules.Remove(m.Pack.Id);
      return $"hides: no {(part < 0 && spec.Part != "" ? "body part " + spec.Part : "material " + spec.Material)} on this unit";
    }
    var b = m.Pack.Bounds;
    var min = b.min - new Vector3(spec.Margin, spec.Margin, spec.Behind);
    var max = b.max + new Vector3(spec.Margin, spec.Margin, spec.Margin);
    var box = new Bounds((min + max) / 2, max - min);
    if (Rules.TryGetValue(m.Pack.Id, out var old) && old.Piece == m.Go.transform && old.Part == part && old.Material == mat
      && old.Box == box && _model == m.Model.GetInstanceID() && Swaps.All(s => s.R != null && !s.R.WasCollected && s.R.sharedMesh == s.After)
      && Same(old, m.Go.transform))
    {
      return Last;
    }
    Rules[m.Pack.Id] = new Rule
    {
      Part = part, Material = mat, Piece = m.Go.transform, Box = box,
      Text = $"{m.Pack.Id}: part {(part < 0 ? "any" : part)}, material {(mat < 0 ? "any" : mat)} under it",
      Where = m.Go.transform.localToWorldMatrix,
    };
    return Rebuild(m.Model);
  }

  /// <summary>The piece hasn't moved since its rule was made.</summary>
  static bool Same(Rule r, Transform t) => r.Where == t.localToWorldMatrix;

  /// <summary>Every frame (Mounts.Tick): a skin the game gave another mesh since (a rebind) gets the hiding again.</summary>
  internal static void Check(Transform model)
  {
    if (Rules.Count == 0 || model.GetInstanceID() != _model)
    {
      return;
    }
    var now = Time.unscaledTime;
    if (_holdUntil > 0f)
    {
      // The unit's own meshes are back for Rem-Forge (Yield): hidden again once its copy is on, or after the wait.
      if (now < _holdUntil && !Held.Any(r => r != null && !r.WasCollected && r.sharedMesh != null && IsRemForge(r.sharedMesh)))
      {
        return;
      }
      _holdUntil = 0f;
      Held.Clear();
      _nextCheck = now + 2f;
      Plugin.Logger.LogInfo("Armoury: hidden again after Rem-Forge's turn: " + Rebuild(model));
      return;
    }
    if (now >= _nextWish && Swaps.Count > 0)
    {
      _nextWish = now + 0.5f;
      if (Yield(model, now))
      {
        return;
      }
    }
    if (now < _nextCheck
      || (Swaps.All(s => s.R == null || s.R.WasCollected || s.R.sharedMesh == s.After)
        && Trims.All(t => t.R == null || t.R.WasCollected || t.R.sharedMesh == t.Mesh)
        && Copies.All(c => c.R == null || c.R.WasCollected || (c.R.shadowCastingMode == ShadowCastingMode.ShadowsOnly && c.R.sharedMesh == c.On))))
    {
      return;
    }
    // At most every 2 s (a game that rebinds every frame would otherwise get a mesh copy every frame).
    _nextCheck = Time.unscaledTime + 2f;
    var note = Rebuild(model);
    if (_rehid++ < 20)
    {
      Plugin.Logger.LogInfo("Armoury: a hidden skin got another mesh (the game's rebind, or Rem-Forge's Mark VII on or off): hidden again: " + note);
    }
  }

  static float _holdUntil;
  static float _nextWish;
  /// <summary>Skins given back to Rem-Forge for its turn (Yield), and the ones it had a turn on already (once each,
  /// until its copy has been on them).</summary>
  static readonly List<SkinnedMeshRenderer> Held = new();
  static readonly HashSet<int> Yielded = new();

  /// <summary>
  /// Rem-Forge's Mark VII and a piece that hides part of the same skin (Dec 20, Andreas: "Chaplain no hood and mark VII
  /// on just has the skull without hood"): Rem-Forge trims a copy of the skin's own mesh and checks the triangles it got
  /// against its roster, so it can't go on over the Armoury's trimmed copy. When Rem-Forge has just tried and failed on
  /// a skin that carries our copy (its retry list, read without touching it), the skin gets its own mesh back for up to
  /// 4.5 s (Rem-Forge tries again every 3 s); once Rem-Forge's copy is on, the Armoury hides in that copy instead (Trim).
  /// Once per skin until Rem-Forge's copy has been on it. True when it gave the meshes back.
  /// </summary>
  static bool Yield(Transform model, float now)
  {
    var want = Swaps.Where(s => s.R != null && !s.R.WasCollected && s.R.sharedMesh == s.After && !Yielded.Contains(s.R.GetInstanceID())
      && RemForgeWish.Waiting(s.R, now)).Select(s => s.R).ToList();
    if (want.Count == 0)
    {
      return false;
    }
    Restore();
    Held.AddRange(want);
    foreach (var r in want)
    {
      Yielded.Add(r.GetInstanceID());
    }
    _holdUntil = now + 4.5f;
    Plugin.Logger.LogInfo($"Armoury: Rem-Forge's Mark VII wants {string.Join(", ", want.Select(r => r.gameObject.name))}: its own mesh back for a moment, hidden again in Rem-Forge's copy");
    return true;
  }

  /// <summary>Reads Rem-Forge's state by reflection (its update loop's retry and mounted lists), never writes it. Any
  /// other Rem-Forge version or none: never waiting.</summary>
  static class RemForgeWish
  {
    static bool _looked;
    static System.Reflection.PropertyInfo? _current;
    static System.Reflection.FieldInfo? _retry, _attached;

    static void Look()
    {
      if (_looked)
      {
        return;
      }
      _looked = true;
      try
      {
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var plugin = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("RemForge.Testing.HelmetPlugin", false)).FirstOrDefault(t => t != null);
        var session = plugin?.Assembly.GetType("RemForge.Testing.SwapSession", false);
        _current = plugin?.GetProperty("Current", any | System.Reflection.BindingFlags.Static);
        _retry = session?.GetField("retry", any | System.Reflection.BindingFlags.Instance);
        _attached = session?.GetField("attached", any | System.Reflection.BindingFlags.Instance);
        if (plugin != null && (_current == null || _retry == null))
        {
          Plugin.Logger.LogInfo("Armoury: Rem-Forge found, but not its retry list (another version): its Mark VII goes on over a hidden part only when put on first");
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Armoury: Rem-Forge's state not readable: " + e.Message);
      }
    }

    /// <summary>Rem-Forge tried to put its helmet on this skin within the last second or so and failed (it tries again
    /// every 3 s while it wants to), and has none on it.</summary>
    internal static bool Waiting(SkinnedMeshRenderer r, float now)
    {
      Look();
      if (_current == null || _retry == null)
      {
        return false;
      }
      try
      {
        var session = _current.GetValue(null);
        if (session == null)
        {
          return false;
        }
        var id = r.GetInstanceID();
        if (_attached?.GetValue(session) is System.Collections.IDictionary on && on.Contains(id))
        {
          return false;
        }
        if (_retry.GetValue(session) is not System.Collections.IDictionary retry || !retry.Contains(id))
        {
          return false;
        }
        // (owner, mesh hash, retry time): a wish it still has, not one left from long ago.
        return retry[id] is not ValueTuple<IntPtr, uint, float> v || v.Item3 > now - 1f;
      }
      catch (Exception)
      {
        return false;
      }
    }
  }

  internal static bool Has(string key) => Rules.ContainsKey(key);

  /// <summary>Battle support (BattleRecipes): a key's rule as the Painter made it, for the battle copy of the unit; null
  /// when the key has none.</summary>
  internal static Rule? RuleOf(string key) => Rules.TryGetValue(key, out var r) ? r : null;

  /// <summary>A key's rule goes; the rest stay hidden.</summary>
  internal static void Clear(string key, Transform? model)
  {
    if (!Rules.Remove(key))
    {
      return;
    }
    if (model != null && !model.WasCollected && Rules.Count > 0)
    {
      Rebuild(model);
    }
    else
    {
      Reset();
    }
  }

  /// <summary>Every rule goes; every hidden triangle back, Rem-Forge's renderers on again.</summary>
  internal static void Reset()
  {
    Rules.Clear();
    Riders.Clear();
    Sharing.Clear();
    Restore();
    _model = 0;
    _holdUntil = 0f;
    Held.Clear();
    Yielded.Clear();
  }

  /// <summary>The meshes again from the rules (each skin from its own mesh).</summary>
  static string Rebuild(Transform model)
  {
    Restore();
    if (_holdUntil > 0f)
    {
      // Rem-Forge's turn cut short by a new rule: it may have another one.
      foreach (var r in Held)
      {
        if (r != null && !r.WasCollected)
        {
          Yielded.Remove(r.GetInstanceID());
        }
      }
      _holdUntil = 0f;
      Held.Clear();
    }
    _model = model.GetInstanceID();
    if (Rules.Count == 0)
    {
      return Last = "nothing hidden";
    }
    var notes = new List<string>();
    var masks = Masks(model);
    foreach (var r in Rules.Values)
    {
      r.Sum = Vector3.zero;
      r.Count = 0;
      r.At.Clear();
    }
    var rules = Rules.Values.ToArray();
    var toPiece = rules.Select(r => r.Piece != null && !r.Piece.WasCollected ? r.Piece.worldToLocalMatrix : Matrix4x4.identity).ToArray();
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
    {
      var r = c.Cast<SkinnedMeshRenderer>();
      if (!Posed.Drawn(r) || r.sharedMesh == null)
      {
        continue;
      }
      var mesh = r.sharedMesh;
      var name = MeshKey(mesh.name);
      if (MaskFor(masks, name, r) is not { } mask)
      {
        notes.Add($"{name}: no part mask (masks: {string.Join(", ", masks.Keys)})");
        continue;
      }
      // The game's meshes can't be read (Dec 16, Assault Intercessor: main_LOD0 unreadable): the skin's posed copy
      // (BakeMesh) gives the triangles and texture coordinates, in the same vertex order.
      var posed = new Mesh();
      r.BakeMesh(posed, true);
      var uv = posed.uv;
      if (uv == null || uv.Length != posed.vertexCount)
      {
        Object.Destroy(posed);
        notes.Add($"{name}: no texture coordinates");
        continue;
      }
      Vector3[] pv = posed.vertices;
      var toWorld = SkinToWorld(r);
      var riding = rules.Select(x => x.Bones == null ? null : x.Least < Full ? Sharers(r, x, pv) : Riding(r, x.Bones, pv)).ToArray();
      var subs = posed.subMeshCount;
      var keeps = new int[subs][];
      var tris = new int[subs][];
      // Per submesh, the hidden triangles' numbers (the graphics card trim collapses those in the index buffer).
      var hid = new List<int>[subs];
      var removed = 0;
      var hits = new List<int>(rules.Length);
      var live = Live(mesh);
      for (var sub = 0; sub < subs; sub++)
      {
        int[] tri = live != null ? Triangles(mesh, sub, live) : posed.GetTriangles(sub);
        tris[sub] = tri;
        hid[sub] = new List<int>();
        var keep = new List<int>(tri.Length);
        var by = new int[tri.Length / 3];
        for (var i = 0; i + 2 < tri.Length; i += 3)
        {
          int a = tri[i], b = tri[i + 1], d = tri[i + 2];
          if (a == b && b == d)
          {
            // Collapsed already (Rem-Forge's copy: its head): nothing to judge.
            keep.Add(a);
            keep.Add(b);
            keep.Add(d);
            continue;
          }
          var cuv = (uv[a] + uv[b] + uv[d]) / 3f;
          var (part, mat) = mask.At(cuv);
          var hit = -1;
          Vector3 w = default;
          var placed = false;
          // Every rule the triangle falls under counts it (Dec 21: the ZC pad put on while the SM2 pad hid the same left
          // pad found nothing of its own, sat at the unit's feet and took foot_left's paint); the first one hides it.
          hits.Clear();
          for (var k = 0; k < rules.Length; k++)
          {
            var rule = rules[k];
            if (rule.Bones != null)
            {
              if ((riding[k] is not { } on || !on[a] || !on[b] || !on[d]) && !(part >= 0 && rule.Also != null && rule.Also.Contains(part)))
              {
                continue;
              }
            }
            else if (part < 0 || (rule.Parts != null ? !rule.Parts.Contains(part) : rule.Part >= 0 && part != rule.Part)
              || (rule.Material >= 0 && mat != rule.Material)
              || (rule.PartMat != null && rule.PartMat.TryGetValue(part, out var only) && mat != only)
              || (rule.Uv is { } box && (cuv.x < box.x || cuv.x > box.y || cuv.y < box.z || cuv.y > box.w)))
            {
              continue;
            }
            if (rule.Above is { } above && (rule.Edge == null || rule.Edge.Contains(mat)))
            {
              if (!placed)
              {
                w = toWorld.MultiplyPoint3x4((pv[a] + pv[b] + pv[d]) / 3f);
                placed = true;
              }
              if (Vector3.Dot(model.InverseTransformPoint(w), above.Up) < above.Min)
              {
                continue;
              }
            }
            if (rule.Within is { } within)
            {
              if (!placed)
              {
                w = toWorld.MultiplyPoint3x4((pv[a] + pv[b] + pv[d]) / 3f);
                placed = true;
              }
              if (!within.Contains(model.InverseTransformPoint(w)))
              {
                continue;
              }
            }
            if (rule.Piece != null)
            {
              if (!placed)
              {
                w = toWorld.MultiplyPoint3x4((pv[a] + pv[b] + pv[d]) / 3f);
                placed = true;
              }
              if (!rule.Box.Contains(toPiece[k].MultiplyPoint3x4(w)))
              {
                continue;
              }
            }
            hits.Add(k);
          }
          hit = hits.Count > 0 ? hits[0] : -1;
          if (hit >= 0)
          {
            removed++;
            hid[sub].Add(i / 3);
            by[i / 3] = hit + 1;
            if (!placed)
            {
              w = toWorld.MultiplyPoint3x4((pv[a] + pv[b] + pv[d]) / 3f);
            }
            foreach (var h in hits)
            {
              rules[h].Sum += w;
              rules[h].Count++;
              if (rules[h].Parts != null || rules[h].Also != null)
              {
                if (!rules[h].At.TryGetValue(part, out var pts))
                {
                  rules[h].At[part] = pts = new List<Vector3>();
                }
                pts.Add(w);
              }
            }
            continue;
          }
          keep.Add(a);
          keep.Add(b);
          keep.Add(d);
        }
        if (hid[sub].Count > 0 && rules.Any(x => x.Islands > 0f))
        {
          var more = IslandRest(tri, by, rules, pv);
          if (more.Count > 0)
          {
            removed += more.Count;
            hid[sub].AddRange(more);
            hid[sub].Sort();
            var gone = more.ToHashSet();
            keep.Clear();
            for (var i = 0; i + 2 < tri.Length; i += 3)
            {
              if (by[i / 3] == 0 && !gone.Contains(i / 3))
              {
                keep.Add(tri[i]);
                keep.Add(tri[i + 1]);
                keep.Add(tri[i + 2]);
              }
            }
          }
        }
        keeps[sub] = keep.ToArray();
      }
      if (removed == 0)
      {
        Object.Destroy(posed);
        notes.Add($"{name}: nothing to hide");
        continue;
      }
      var how = "";
      string? why = null;
      if (IsRemForge(mesh))
      {
        // Rem-Forge's copy of the body (its Mark VII is on): hidden in that copy, which stays on the skin.
        try
        {
          Trims.Add(TrimInPlace(r, mesh, tris, hid));
          how = " in Rem-Forge's copy";
        }
        catch (Exception e)
        {
          why = e.Message;
        }
      }
      else if (mesh.isReadable)
      {
        var copy = Object.Instantiate(mesh);
        // The copy keeps the mesh's name: the part masks and DoW4 Painter find a mesh's data by it.
        copy.name = mesh.name;
        for (var sub = 0; sub < subs; sub++)
        {
          copy.SetTriangles((Il2CppStructArray<int>)keeps[sub], sub, false);
        }
        r.sharedMesh = copy;
        Swaps.Add(new Swap { R = r, Before = mesh, After = copy });
      }
      else
      {
        Mesh? copy = null;
        try
        {
          copy = Object.Instantiate(mesh);
          copy.name = mesh.name;
          Collapse(copy, tris, hid, mesh, live);
          r.sharedMesh = copy;
          Swaps.Add(new Swap { R = r, Before = mesh, After = copy, Hid = hid.Select(h => h.ToList()).ToArray() });
          how = " (graphics card copy)";
        }
        catch (Exception e)
        {
          why = e.Message;
          if (copy != null && !copy.WasCollected)
          {
            Object.Destroy(copy);
          }
        }
      }
      if (why == null)
      {
        Object.Destroy(posed);
      }
      else
      {
        if (Told.Add(name + why))
        {
          Plugin.Logger.LogInfo($"Armoury: {name}: the graphics card trim didn't take ({why}); drawn by a stand-in, and the Painter's part picking on it goes through the Armoury");
        }
        how = $" (stand-in: {why})";
        // Drawn in its place: a copy of the posed skin without the hidden triangles, posed again every frame (Late);
        // the skin itself only casts shadows (as Rem-Forge does with the body it replaces).
        var drawn = Object.Instantiate(posed);
        drawn.name = mesh.name;
        for (var sub = 0; sub < subs; sub++)
        {
          drawn.SetTriangles((Il2CppStructArray<int>)keeps[sub], sub, false);
        }
        var go = new GameObject(CopyPrefix + r.gameObject.name) { layer = r.gameObject.layer };
        go.AddComponent<MeshFilter>().sharedMesh = drawn;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterials = r.sharedMaterials;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        // Dec 24: lit as the renderer it draws for (the Painter's units are on a rendering layer of their own)
        Mounts.LightLike(mr, r);
        var cp = new Copy { R = r, On = mesh, Was = r.shadowCastingMode, Go = go, Mr = mr, Mesh = drawn, Temp = posed };
        Copies.Add(cp);
        // Baked into every frame, on no renderer: kept through Unity's clean-up of unused assets (Dec 26).
        KeptAssets.Keep(posed);
        r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
        Pose(cp);
      }
      if (why == null)
      {
        Kept[r.GetInstanceID()] = (pv.Length, keeps.SelectMany(x => x).ToArray());
      }
      notes.Add($"{name}: {removed} triangles hidden{how}");
    }
    if (rules.Any(x => x.MuteRemForge))
    {
      // Rem-Forge's helmet on this unit: off while ours is on.
      foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<Renderer>(), false))
      {
        var r = c.Cast<Renderer>();
        var n = r.gameObject.name;
        if ((r.enabled && !r.forceRenderingOff) && !n.StartsWith("Armoury_") && IsRemForge(r))
        {
          // Dec 21: Rem-Forge turns its renderer on again after this (its Mark VII then drew over our helmet, 0.9 cm out,
          // and took the Painter's clicks); it doesn't touch forceRenderingOff.
          r.enabled = false;
          r.forceRenderingOff = true;
          Muted.Add(r);
          notes.Add($"Rem-Forge's {n} off");
        }
      }
    }
    // The posed meshes the surface search reads are of the swapped meshes now.
    Posed.Clear();
    _drawnSig = DrawnSignature(model);
    _ruleSig = _maskSig;
    Last = string.Join(", ", rules.Select(x => $"{x.Text} ({x.Count})")) + ": " + (notes.Count > 0 ? string.Join("; ", notes) : "no drawn skins");
    return Last;
  }

  /// <summary>
  /// What a rule with Islands leaves floating (Dec 21, the Chaplain's wing): the kept triangles of mesh islands (joined
  /// by vertex numbers, one patch of the texture) it hid at least that share of; then, joined by position (the pieces
  /// that touch), each piece it hid half of goes whole (the wing's edge strip the part mask gives to the front raven),
  /// and of a piece it cut into several, the small bits that came loose (at most 5% of it) go. Collapsed triangles
  /// don't count. by: per triangle, 1 + the rule that hid it, 0 kept.
  /// </summary>
  internal static List<int> IslandRest(int[] tri, int[] by, Rule[] rules, Vector3[] pv)
  {
    var n = tri.Length / 3;
    var more = new List<int>();
    bool Flat(int t) => tri[t * 3] == tri[t * 3 + 1] && tri[t * 3 + 1] == tri[t * 3 + 2];
    bool Ours(int t) => by[t] > 0 && rules[by[t] - 1].Islands > 0f;
    // 1. Islands by vertex number.
    var root = Join(tri, n, pv.Length, v => v, _ => true);
    var total = new Dictionary<int, int>();
    var hidden = new Dictionary<int, (int Count, float Share)>();
    for (var t = 0; t < n; t++)
    {
      if (Flat(t))
      {
        continue;
      }
      var r = root[t];
      total[r] = total.TryGetValue(r, out var k) ? k + 1 : 1;
      if (Ours(t))
      {
        var share = rules[by[t] - 1].Islands;
        hidden[r] = hidden.TryGetValue(r, out var h) ? (h.Count + 1, Math.Min(h.Share, share)) : (1, share);
      }
    }
    var whole = new HashSet<int>(hidden.Where(kv => kv.Value.Count < total[kv.Key] && kv.Value.Count >= kv.Value.Share * total[kv.Key]).Select(kv => kv.Key));
    var gone = new bool[n];
    for (var t = 0; t < n; t++)
    {
      if (by[t] == 0 && !Flat(t) && whole.Contains(root[t]))
      {
        gone[t] = true;
        more.Add(t);
      }
    }
    // 2. Pieces by position (vertices at the same place, a tenth of a millimetre).
    var weld = new int[pv.Length];
    var at = new Dictionary<(long, long, long), int>();
    for (var v = 0; v < pv.Length; v++)
    {
      var key = ((long)Math.Round(pv[v].x * 1e4), (long)Math.Round(pv[v].y * 1e4), (long)Math.Round(pv[v].z * 1e4));
      if (!at.TryGetValue(key, out var w))
      {
        at[key] = w = at.Count;
      }
      weld[v] = w;
    }
    var piece = Join(tri, n, at.Count, v => weld[v], t => !Flat(t));
    var size = new Dictionary<int, int>();
    var cut = new Dictionary<int, int>();
    for (var t = 0; t < n; t++)
    {
      if (Flat(t))
      {
        continue;
      }
      size[piece[t]] = size.TryGetValue(piece[t], out var k) ? k + 1 : 1;
      if (Ours(t) || gone[t])
      {
        cut[piece[t]] = cut.TryGetValue(piece[t], out var c) ? c + 1 : 1;
      }
    }
    var left = Join(tri, n, at.Count, v => weld[v], t => !Flat(t) && !Ours(t) && !gone[t]);
    var bits = new Dictionary<int, int>();
    for (var t = 0; t < n; t++)
    {
      if (!Flat(t) && !Ours(t) && !gone[t] && cut.ContainsKey(piece[t]))
      {
        bits[left[t]] = bits.TryGetValue(left[t], out var k) ? k + 1 : 1;
      }
    }
    // Per cut piece, its biggest remaining bit stays (unless the cut took half of it).
    var biggest = new Dictionary<int, int>();
    for (var t = 0; t < n; t++)
    {
      if (!Flat(t) && !Ours(t) && !gone[t] && cut.ContainsKey(piece[t])
        && (!biggest.TryGetValue(piece[t], out var b) || bits[left[t]] > bits[b]))
      {
        biggest[piece[t]] = left[t];
      }
    }
    for (var t = 0; t < n; t++)
    {
      if (Flat(t) || Ours(t) || gone[t] || !cut.TryGetValue(piece[t], out var c))
      {
        continue;
      }
      var all = size[piece[t]];
      if (c * 2 >= all || (left[t] != biggest[piece[t]] && bits[left[t]] * 20 <= all))
      {
        more.Add(t);
      }
    }
    return more;
  }

  /// <summary>Per triangle, its group: triangles joined through shared corners (corner -> id by key), only those that
  /// pass (the rest: -1).</summary>
  static int[] Join(int[] tri, int n, int ids, Func<int, int> key, Func<int, bool> pass)
  {
    var parent = new int[ids];
    for (var v = 0; v < ids; v++)
    {
      parent[v] = v;
    }
    int Find(int v)
    {
      while (parent[v] != v)
      {
        parent[v] = parent[parent[v]];
        v = parent[v];
      }
      return v;
    }
    for (var t = 0; t < n; t++)
    {
      if (!pass(t))
      {
        continue;
      }
      int a = Find(key(tri[t * 3])), b = Find(key(tri[t * 3 + 1]));
      parent[b] = a;
      parent[Find(key(tri[t * 3 + 2]))] = a;
    }
    var group = new int[n];
    for (var t = 0; t < n; t++)
    {
      group[t] = pass(t) ? Find(key(tri[t * 3])) : -1;
    }
    return group;
  }

  /// <summary>The skin's baked mesh (BakeMesh: its own space without its parents' scale) to the world, as Posed reads it.</summary>
  internal static Matrix4x4 SkinToWorld(SkinnedMeshRenderer r)
  {
    var t = r.transform;
    var ls = t.lossyScale;
    var lo = t.localScale;
    static float Ratio(float a, float b) => Math.Abs(b) < 1e-6f ? 1f : a / b;
    return Matrix4x4.TRS(t.position, t.rotation, new Vector3(Ratio(ls.x, lo.x), Ratio(ls.y, lo.y), Ratio(ls.z, lo.z)));
  }

  /// <summary>A stand-in draws this skin now (the skin itself casts shadows only).</summary>
  internal static bool Copied(SkinnedMeshRenderer r) => Copies.Any(c => c.R == r);

  static readonly HashSet<string> Told = new();

  /// <summary>Rem-Forge's copy of a body mesh ("RemForge_MkVII_" + the game mesh's name).</summary>
  internal static bool IsRemForge(Mesh mesh) =>
    mesh.name.StartsWith("RemForge", StringComparison.OrdinalIgnoreCase) || mesh.name.StartsWith("Rem-Forge", StringComparison.OrdinalIgnoreCase);

  /// <summary>A mesh's name as the Painter's model data names its source: without " Instance" and Rem-Forge's prefix.</summary>
  internal static string MeshKey(string name)
  {
    name = name.Replace(" Instance", "");
    const string rf = "RemForge_MkVII_";
    return name.StartsWith(rf, StringComparison.Ordinal) ? name[rf.Length..] : name;
  }

  /// <summary>
  /// The hidden triangles collapsed to their first corner in a mesh's index buffer on the graphics card (Dec 20, the way
  /// Rem-Forge trims its own copy): same index count and vertex buffer, so skinning and the submeshes stay as they are.
  /// The posed copy's triangles must match the buffer index for index (else it throws and nothing is written); the
  /// buffer is read back after the write. source: the mesh the copy was made from, whose buffer must be another one.
  /// Returns the buffer as it was (16 or 32 bit). live: the source's own triangle list (Live), written into the copy.
  /// </summary>
  internal static (ushort[]? Short, int[]? Long) Collapse(Mesh target, int[][] tris, List<int>[] hid, Mesh? source, int[]? live = null)
  {
    GraphicsBuffer? buf = null;
    GraphicsBuffer? from = null;
    try
    {
      buf = target.GetIndexBuffer() ?? throw new InvalidOperationException("no index buffer");
      if (source != null)
      {
        from = source.GetIndexBuffer();
        var a = from?.GetNativeBufferPtr() ?? IntPtr.Zero;
        var b = buf.GetNativeBufferPtr();
        if (a == IntPtr.Zero || b == IntPtr.Zero || a == b)
        {
          throw new InvalidOperationException("the copy has no index buffer of its own");
        }
      }
      var wide = target.indexFormat == IndexFormat.UInt32;
      if (buf.stride != (wide ? 4 : 2))
      {
        throw new InvalidDataException($"index stride {buf.stride} for {target.indexFormat}");
      }
      var n = buf.count;
      var idx = new int[n];
      ushort[]? oldShort = null;
      int[]? oldLong = null;
      Il2CppStructArray<ushort>? s16 = null;
      Il2CppStructArray<int>? s32 = null;
      if (wide)
      {
        s32 = new Il2CppStructArray<int>(n);
        buf.GetData(new Il2CppSystem.Array(s32.Pointer), 0, 0, n);
        for (var i = 0; i < n; i++)
        {
          idx[i] = s32[i];
        }
        oldLong = (int[])idx.Clone();
      }
      else
      {
        s16 = new Il2CppStructArray<ushort>(n);
        buf.GetData(new Il2CppSystem.Array(s16.Pointer), 0, 0, n);
        oldShort = new ushort[n];
        for (var i = 0; i < n; i++)
        {
          oldShort[i] = s16[i];
          idx[i] = s16[i];
        }
      }
      if (live != null)
      {
        if (live.Length != n)
        {
          throw new InvalidDataException($"the source has {live.Length} indices, the copy {n}");
        }
        live.CopyTo(idx, 0);
      }
      for (var sub = 0; sub < tris.Length; sub++)
      {
        var start = (int)target.GetIndexStart(sub);
        var count = (int)target.GetIndexCount(sub);
        var bv = (int)target.GetBaseVertex(sub);
        var tri = tris[sub];
        if (tri.Length != count || start < 0 || start + count > n)
        {
          throw new InvalidDataException($"submesh {sub}: {count} indices at {start} in {n}, the posed copy has {tri.Length}");
        }
        for (var i = 0; i + 2 < count; i += 3)
        {
          int a = idx[start + i] + bv, b = idx[start + i + 1] + bv, c = idx[start + i + 2] + bv;
          if (a == tri[i] && b == tri[i + 1] && c == tri[i + 2])
          {
            continue;
          }
          // Collapsed already on the graphics card to one of its corners (Dec 21: Rem-Forge's head in its copy, the
          // posed copy still has the triangle): the same triangle, hidden.
          if (a == b && b == c && (a == tri[i] || a == tri[i + 1] || a == tri[i + 2]))
          {
            continue;
          }
          throw new InvalidDataException($"submesh {sub}: the index buffer isn't in the posed copy's order (index {i})");
        }
        foreach (var t in hid[sub])
        {
          var o = start + t * 3;
          idx[o + 1] = idx[o];
          idx[o + 2] = idx[o];
        }
      }
      Write(buf, idx, s16, s32);
      return (oldShort, oldLong);
    }
    finally
    {
      buf?.Dispose();
      from?.Dispose();
    }
  }

  /// <summary>
  /// The triangle list a mesh is drawn with, off the graphics card, for a copy another mod made while the game runs
  /// (null for the game's own meshes, readable ones and Rem-Forge's). DoW4 Painter's see-through parts sort the
  /// triangles into submeshes of their own on the graphics card only: the posed copy and a clone still have the game's
  /// order, so with a helmet on, other parts than the chosen ones turned see-through (Dec 30 release test).
  /// </summary>
  internal static int[]? Live(Mesh mesh)
  {
    if (mesh.isReadable || mesh.GetInstanceID() > 0 || IsRemForge(mesh))
    {
      return null;
    }
    GraphicsBuffer? buf = null;
    try
    {
      buf = mesh.GetIndexBuffer();
      var wide = mesh.indexFormat == IndexFormat.UInt32;
      if (buf == null || buf.stride != (wide ? 4 : 2))
      {
        return null;
      }
      var n = buf.count;
      var idx = new int[n];
      if (wide)
      {
        var a = new Il2CppStructArray<int>(n);
        buf.GetData(new Il2CppSystem.Array(a.Pointer), 0, 0, n);
        for (var i = 0; i < n; i++)
        {
          idx[i] = a[i];
        }
      }
      else
      {
        var a = new Il2CppStructArray<ushort>(n);
        buf.GetData(new Il2CppSystem.Array(a.Pointer), 0, 0, n);
        for (var i = 0; i < n; i++)
        {
          idx[i] = a[i];
        }
      }
      return idx;
    }
    catch (Exception e)
    {
      if (Told.Add("live " + e.Message))
      {
        Plugin.Logger.LogInfo($"Armoury: {mesh.name}: its triangle list didn't come back ({e.Message})");
      }
      return null;
    }
    finally
    {
      buf?.Dispose();
    }
  }

  /// <summary>One submesh of Live's list, as Mesh.GetTriangles gives it.</summary>
  internal static int[] Triangles(Mesh mesh, int sub, int[] live)
  {
    var start = (int)mesh.GetIndexStart(sub);
    var tri = new int[Math.Max(0, Math.Min((int)mesh.GetIndexCount(sub), live.Length - start))];
    var bv = (int)mesh.GetBaseVertex(sub);
    for (var i = 0; i < tri.Length; i++)
    {
      tri[i] = live[start + i] + bv;
    }
    return tri;
  }

  /// <summary>Writes a whole index buffer from idx (through the array given, 16 or 32 bit) and reads it back.</summary>
  static void Write(GraphicsBuffer buf, int[] idx, Il2CppStructArray<ushort>? s16, Il2CppStructArray<int>? s32)
  {
    var n = idx.Length;
    if (s32 != null)
    {
      for (var i = 0; i < n; i++)
      {
        s32[i] = idx[i];
      }
      buf.SetData(new Il2CppSystem.Array(s32.Pointer), 0, 0, n);
      var back = new Il2CppStructArray<int>(n);
      buf.GetData(new Il2CppSystem.Array(back.Pointer), 0, 0, n);
      for (var i = 0; i < n; i++)
      {
        if (back[i] != idx[i])
        {
          throw new InvalidDataException("the index buffer didn't take the write");
        }
      }
      GC.KeepAlive(s32);
    }
    else if (s16 != null)
    {
      for (var i = 0; i < n; i++)
      {
        s16[i] = (ushort)idx[i];
      }
      buf.SetData(new Il2CppSystem.Array(s16.Pointer), 0, 0, n);
      var back = new Il2CppStructArray<ushort>(n);
      buf.GetData(new Il2CppSystem.Array(back.Pointer), 0, 0, n);
      for (var i = 0; i < n; i++)
      {
        if (back[i] != (ushort)idx[i])
        {
          throw new InvalidDataException("the index buffer didn't take the write");
        }
      }
      GC.KeepAlive(s16);
    }
  }

  /// <summary>Rem-Forge's copy on the skin trimmed where it is: on the CPU when it can be read, else on the graphics
  /// card; what it was is kept for PutBack.</summary>
  static Trim TrimInPlace(SkinnedMeshRenderer r, Mesh mesh, int[][] tris, List<int>[] hid)
  {
    var t = new Trim { R = r, Mesh = mesh };
    if (!mesh.isReadable)
    {
      (t.Short, t.Long) = Collapse(mesh, tris, hid, null);
      return t;
    }
    t.Cpu = new int[tris.Length][];
    for (var sub = 0; sub < tris.Length; sub++)
    {
      int[] own = mesh.GetIndices(sub, false);
      t.Cpu[sub] = own;
      var idx = (int[])own.Clone();
      foreach (var k in hid[sub])
      {
        var o = k * 3;
        if (o + 2 < idx.Length)
        {
          idx[o + 1] = idx[o];
          idx[o + 2] = idx[o];
        }
      }
      mesh.SetIndices((Il2CppStructArray<int>)idx, MeshTopology.Triangles, sub, false, (int)mesh.GetBaseVertex(sub));
    }
    return t;
  }

  /// <summary>Rem-Forge's copy gets its own triangles back (unless Rem-Forge dropped it meanwhile).</summary>
  static void PutBack(Trim t)
  {
    if (t.Mesh == null || t.Mesh.WasCollected)
    {
      return;
    }
    if (t.Cpu != null)
    {
      for (var sub = 0; sub < t.Cpu.Length && sub < t.Mesh.subMeshCount; sub++)
      {
        t.Mesh.SetIndices((Il2CppStructArray<int>)t.Cpu[sub], MeshTopology.Triangles, sub, false, (int)t.Mesh.GetBaseVertex(sub));
      }
      return;
    }
    GraphicsBuffer? buf = null;
    try
    {
      buf = t.Mesh.GetIndexBuffer();
      if (buf == null)
      {
        return;
      }
      if (t.Long != null && buf.count == t.Long.Length)
      {
        Write(buf, t.Long, null, new Il2CppStructArray<int>(t.Long.Length));
      }
      else if (t.Short != null && buf.count == t.Short.Length)
      {
        Write(buf, t.Short.Select(x => (int)x).ToArray(), new Il2CppStructArray<ushort>(t.Short.Length), null);
      }
    }
    finally
    {
      buf?.Dispose();
    }
  }

  /// <summary>Rem-Forge's own objects carry its name (its model data is "RemForge_", which DoW4 Painter's MaskClean
  /// skips); a renderer under one of them counts.</summary>
  internal static bool IsRemForge(Renderer r)
  {
    for (var t = r.transform; t != null; t = t.parent)
    {
      var n = t.gameObject.name;
      if (n.StartsWith("RemForge", StringComparison.OrdinalIgnoreCase) || n.StartsWith("Rem-Forge", StringComparison.OrdinalIgnoreCase))
      {
        return true;
      }
    }
    return false;
  }

  /// <summary>Every skin gets its own mesh back and Rem-Forge's renderers go on again (the rules stay).</summary>
  /// <summary>Our copies Rem-Forge made its own copy from (Mark VII put on over a hidden part, Dec 21): its Original,
  /// kept while that skin lives. Destroyed, Rem-Forge's swap goes invalid and it mounts again on its own copy, whose
  /// release ends that one too: a loop of "RemForge_MkVII_RemForge_MkVII_..." copies.</summary>
  static readonly List<Swap> Lent = new();

  /// <summary>
  /// Dec 21 (Andreas: "removing the sm2 pauldron didn't put the normal one back"): Rem-Forge keeps our trimmed copy as
  /// the skin's own mesh, puts it back on the skin when its Mark VII comes off, and makes its next copy from it, so the
  /// hidden part stayed hidden after the piece went. Each time the meshes are put back, our lent copies get their
  /// hidden triangles back from the game's mesh, and so does a Rem-Forge copy made from one (Rem-Forge collapses its
  /// head's triangles in place, so its copy keeps the game's layout). Triangles healed.
  /// </summary>
  static int HealLent()
  {
    var healed = 0;
    foreach (var l in Lent)
    {
      if (l.R == null || l.R.WasCollected || l.After == null || l.After.WasCollected || l.Before == null || l.Before.WasCollected)
      {
        continue;
      }
      try
      {
        healed += Heal(l.After, l.Before, l.Hid);
        var on = l.R.sharedMesh;
        if (on != null && on != l.After && on != l.Before && IsRemForge(on))
        {
          healed += Heal(on, l.Before, l.Hid);
        }
      }
      catch (Exception e)
      {
        if (Told.Add("heal" + e.Message))
        {
          Plugin.Logger.LogInfo("Armoury: a lent copy not made whole again: " + e.Message);
        }
      }
    }
    return healed;
  }

  /// <summary>The triangles hid lists (per submesh) taken from the game's mesh where target has them collapsed; a
  /// readable target without a list gets all of the game's triangles.</summary>
  static int Heal(Mesh target, Mesh before, List<int>[]? hid)
  {
    if (target.subMeshCount != before.subMeshCount)
    {
      return 0;
    }
    if (hid == null)
    {
      if (!target.isReadable || !before.isReadable)
      {
        return 0;
      }
      for (var sub = 0; sub < before.subMeshCount; sub++)
      {
        target.SetTriangles(before.GetTriangles(sub), sub, false);
      }
      return 1;
    }
    if (ReadIdx(before) is not { } from)
    {
      return 0;
    }
    var healed = 0;
    if (target.isReadable)
    {
      for (var sub = 0; sub < hid.Length && sub < target.subMeshCount; sub++)
      {
        int[] own = target.GetIndices(sub, false);
        if (own.Length != (int)before.GetIndexCount(sub) || target.GetBaseVertex(sub) != before.GetBaseVertex(sub))
        {
          continue;
        }
        var n = HealInto(own, 0, from, (int)before.GetIndexStart(sub), hid[sub]);
        if (n > 0)
        {
          target.SetIndices((Il2CppStructArray<int>)own, MeshTopology.Triangles, sub, false, (int)target.GetBaseVertex(sub));
          healed += n;
        }
      }
      return healed;
    }
    if (target.indexFormat != before.indexFormat || ReadIdx(target) is not { } idx || idx.Length != from.Length)
    {
      return 0;
    }
    for (var sub = 0; sub < hid.Length && sub < target.subMeshCount; sub++)
    {
      var start = (int)target.GetIndexStart(sub);
      if (start != (int)before.GetIndexStart(sub) || target.GetIndexCount(sub) != before.GetIndexCount(sub)
        || target.GetBaseVertex(sub) != before.GetBaseVertex(sub))
      {
        continue;
      }
      healed += HealInto(idx, start, from, start, hid[sub]);
    }
    if (healed > 0)
    {
      GraphicsBuffer? buf = null;
      try
      {
        buf = target.GetIndexBuffer();
        if (buf != null)
        {
          var wide = target.indexFormat == IndexFormat.UInt32;
          Write(buf, idx, wide ? null : new Il2CppStructArray<ushort>(idx.Length), wide ? new Il2CppStructArray<int>(idx.Length) : null);
        }
      }
      finally
      {
        buf?.Dispose();
      }
    }
    return healed;
  }

  static int HealInto(int[] idx, int at, int[] from, int fromAt, List<int> tris)
  {
    var n = 0;
    foreach (var t in tris)
    {
      int o = at + t * 3, f = fromAt + t * 3;
      if (o + 2 >= idx.Length || f + 2 >= from.Length)
      {
        continue;
      }
      if (idx[o] == idx[o + 1] && idx[o + 1] == idx[o + 2] && !(from[f] == from[f + 1] && from[f + 1] == from[f + 2]))
      {
        idx[o] = from[f];
        idx[o + 1] = from[f + 1];
        idx[o + 2] = from[f + 2];
        n++;
      }
    }
    return n;
  }

  /// <summary>A mesh's whole index buffer as the graphics card has it (no base vertices added), or null.</summary>
  static int[]? ReadIdx(Mesh m)
  {
    GraphicsBuffer? buf = null;
    try
    {
      buf = m.GetIndexBuffer();
      if (buf == null)
      {
        return null;
      }
      var n = buf.count;
      var idx = new int[n];
      if (m.indexFormat == IndexFormat.UInt32)
      {
        var s = new Il2CppStructArray<int>(n);
        buf.GetData(new Il2CppSystem.Array(s.Pointer), 0, 0, n);
        for (var i = 0; i < n; i++)
        {
          idx[i] = s[i];
        }
      }
      else
      {
        var s = new Il2CppStructArray<ushort>(n);
        buf.GetData(new Il2CppSystem.Array(s.Pointer), 0, 0, n);
        for (var i = 0; i < n; i++)
        {
          idx[i] = s[i];
        }
      }
      return idx;
    }
    catch (Exception)
    {
      return null;
    }
    finally
    {
      buf?.Dispose();
    }
  }

  static void Restore()
  {
    Kept.Clear();
    var any = Swaps.Count > 0 || Copies.Count > 0 || Trims.Count > 0;
    foreach (var t in Trims)
    {
      try
      {
        PutBack(t);
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Armoury: Rem-Forge's copy not put back whole: " + e.Message);
      }
    }
    Trims.Clear();
    foreach (var c in Copies)
    {
      if (c.R != null && !c.R.WasCollected)
      {
        c.R.shadowCastingMode = c.Was;
      }
      foreach (var o in new Object?[] { c.Go, c.Mesh, c.Temp })
      {
        if (o != null && !o.WasCollected)
        {
          Object.Destroy(o);
        }
      }
    }
    Copies.Clear();
    foreach (var s in Swaps)
    {
      if (s.R != null && !s.R.WasCollected && s.R.sharedMesh == s.After && s.Before != null && !s.Before.WasCollected)
      {
        s.R.sharedMesh = s.Before;
      }
      if (s.After != null && !s.After.WasCollected)
      {
        if (s.R != null && !s.R.WasCollected && s.R.sharedMesh != null && s.R.sharedMesh != s.After && IsRemForge(s.R.sharedMesh))
        {
          Lent.Add(s);
        }
        else if (!Lease.Held(s.After))
        {
          // (a trimmed body a DoW4 Painter parade copy still draws goes when the copy lets go of it: PieceParts.Keep)
          Object.Destroy(s.After);
        }
      }
    }
    Swaps.Clear();
    for (var i = Lent.Count - 1; i >= 0; i--)
    {
      if (Lent[i].R == null || Lent[i].R.WasCollected)
      {
        if (Lent[i].After != null && !Lent[i].After.WasCollected && !Lease.Held(Lent[i].After))
        {
          Object.Destroy(Lent[i].After);
        }
        Lent.RemoveAt(i);
      }
    }
    if (HealLent() is var healed and > 0)
    {
      Plugin.Logger.LogInfo($"Armoury: {healed} triangles back in the copies Rem-Forge took from ours");
    }
    foreach (var r in Muted)
    {
      if (r != null && !r.WasCollected)
      {
        r.forceRenderingOff = false;
        r.enabled = true;
      }
    }
    Muted.Clear();
    if (any)
    {
      Posed.Clear();
    }
  }

  /// <summary>For the dev bridge: the unit's renderers (name, kind, drawn or shadow only, mesh, readable) to find
  /// Rem-Forge's objects and see what is hidden.</summary>
  internal static string Renderers(Transform model)
  {
    var o = new List<string>();
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<Renderer>(), true))
    {
      var r = c.Cast<Renderer>();
      var smr = r.TryCast<SkinnedMeshRenderer>();
      var mesh = smr != null ? smr.sharedMesh : r.GetComponent(Il2CppType.Of<MeshFilter>())?.Cast<MeshFilter>()?.sharedMesh;
      o.Add($"{r.gameObject.name} ({(smr != null ? "skin" : r.GetIl2CppType().Name)}, parent {r.transform.parent?.name}): "
        + $"{(r.enabled ? "on" : "off")}{(r.gameObject.activeInHierarchy ? "" : " inactive")}, {r.shadowCastingMode}, "
        + $"mesh {mesh?.name ?? "-"} {(mesh != null ? $"{mesh.vertexCount} verts{(mesh.isReadable ? "" : " unreadable")}" : "")}");
    }
    return string.Join("\n", o) + $"\nhidden: {(Active ? Last : "nothing")}";
  }

  /// <summary>For the dev bridge: the unit's (body part, material type) pairs inside a piece's bounds (widened by
  /// margin, reaching behind its back by behind; metres), with triangle counts and how far in front of the piece's back
  /// they sit, to choose what a "hides" rule should cover.</summary>
  internal static string Near(Mounted m, float margin, float behind)
  {
    var model = m.Model;
    var b = m.Pack.Bounds;
    var box = new Bounds(b.center - new Vector3(0, 0, behind / 2), b.size + new Vector3(2 * margin, 2 * margin, behind + margin));
    var masks = Masks(model);
    var toPiece = m.Go.transform.worldToLocalMatrix;
    var found = new Dictionary<(int, int), (int N, float Lo, float Hi)>();
    var looked = 0;
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
    {
      var r = c.Cast<SkinnedMeshRenderer>();
      var drawnNow = Posed.Drawn(r) || Copies.Any(x => x.R == r);
      if (!drawnNow || r.sharedMesh == null || MaskFor(masks, r.sharedMesh.name.Replace(" Instance", ""), r) is not { } mask)
      {
        continue;
      }
      looked++;
      var posed = new Mesh();
      r.BakeMesh(posed, true);
      var uv = posed.uv;
      var tri = posed.triangles;
      var pv = posed.vertices;
      var toWorld = SkinToWorld(r);
      for (var i = 0; i + 2 < tri.Length; i += 3)
      {
        int a = tri[i], bb = tri[i + 1], d = tri[i + 2];
        var p = toPiece.MultiplyPoint3x4(toWorld.MultiplyPoint3x4((pv[a] + pv[bb] + pv[d]) / 3f));
        if (!box.Contains(p))
        {
          continue;
        }
        var key = mask.At((uv[a] + uv[bb] + uv[d]) / 3f);
        var f = found.TryGetValue(key, out var x) ? x : (N: 0, Lo: float.MaxValue, Hi: float.MinValue);
        found[key] = (f.N + 1, Math.Min(f.Lo, p.z), Math.Max(f.Hi, p.z));
      }
      Object.Destroy(posed);
    }
    var parts = Mounts.Scene?._archetype?.BodyPartMapping;
    var types = Mounts.TypeNames();
    string P(int k) => k < 0 ? "uncovered" : parts != null && k < parts.Length ? $"{k} {parts[k]}" : k.ToString();
    string T(int k) => k >= 0 && k < types.Length ? types[k] : k.ToString();
    return $"{m.Pack.Id} bounds {b.min}..{b.max}, margin {margin}, behind {behind}; {looked} skin(s) read, masks: {string.Join(", ", masks.Keys)}:\n" + string.Join("\n", found.OrderByDescending(kv => kv.Value.N)
      .Select(kv => FormattableString.Invariant($"part {P(kv.Key.Item1)}, material {T(kv.Key.Item2)}: {kv.Value.N} triangles, {kv.Value.Lo * 100:0.0} to {kv.Value.Hi * 100:0.0} cm in front of its back")));
  }

  /// <summary>The part mask for a mesh by its name; else the one mask that isn't an Armoury piece's (the Painter's
  /// model data can name its source mesh differently from the skin's mesh).</summary>
  /// <summary>
  /// Dec 25 (a player: the stock helmet stayed on the Assault Intercessors from model 2 up and on the units from the
  /// Eradicator on): a skin whose mesh name is no baker's source mesh (a squad model's own head mesh, a variant's body)
  /// found no part mask once the unit had two or more, and nothing of it was hidden. Then the baker whose baked texture
  /// the skin's material shows gives the mask.
  /// </summary>
  static Mask? MaskFor(Dictionary<string, Mask> masks, string name, Renderer r)
  {
    if (MaskFor(masks, name) is { } byName)
    {
      return byName;
    }
    if (_byTexture.Count == 0)
    {
      return null;
    }
    try
    {
      var mats = r.sharedMaterials;
      for (var i = 0; mats != null && i < mats.Length; i++)
      {
        var m = mats[i];
        if (m == null)
        {
          continue;
        }
        var ids = m.GetTexturePropertyNameIDs();
        for (var j = 0; ids != null && j < ids.Length; j++)
        {
          if (m.GetTexture(ids[j]) is { } t && _byTexture.TryGetValue(t.Pointer, out var found))
          {
            if (_toldTexture.Add(name))
            {
              Plugin.Logger.LogInfo($"Armoury: {name}: part mask by its baked texture (no baker paints a mesh of that name)");
            }
            return found;
          }
        }
      }
    }
    catch (Exception e)
    {
      if (_toldTexture.Add(name + "!"))
      {
        Plugin.Logger.LogWarning($"Armoury: {name}: part mask by texture failed: {e.Message}");
      }
    }
    return null;
  }

  /// <summary>Each baker's part mask by the texture it bakes into (its RenderTexture), for MaskFor's fallback.</summary>
  static readonly Dictionary<IntPtr, Mask> _byTexture = new();
  static readonly HashSet<string> _toldTexture = new();

  static Mask? MaskFor(Dictionary<string, Mask> masks, string name)
  {
    // Rem-Forge's copy of a body carries the game mesh's name after its prefix.
    if (masks.TryGetValue(name, out var mask) || masks.TryGetValue(MeshKey(name), out mask))
    {
      return mask;
    }
    var unit = masks.Where(kv => !kv.Key.StartsWith("Armoury_") && !kv.Key.StartsWith("RemForge", StringComparison.OrdinalIgnoreCase)).ToList();
    return unit.Count == 1 ? unit[0].Value : null;
  }

  /// <summary>Each baker's part mask, read whole once per model, by the name of the mesh it paints.</summary>
  static Dictionary<string, Mask> Masks(Transform model)
  {
    var sig = MaskSignature();
    if (_masksFor == model.GetInstanceID() && _masks.Count > 0 && sig == _maskSig)
    {
      return _masks;
    }
    _maskSig = sig;
    var o = new Dictionary<string, Mask>();
    _byTexture.Clear();
    var bakers = Mounts.Scene?._bakers;
    for (var i = 0; bakers != null && i < bakers.Count; i++)
    {
      if (bakers[i]?._modelData is { } md && !md.WasCollected && md.SourceMesh is { } sm && md._regionMaskTexture is { } tex)
      {
        var name = sm.name.Replace(" Instance", "");
        if (!o.TryGetValue(name, out var mask))
        {
          o[name] = mask = Mask.Read(tex);
        }
        if (bakers[i].RenderTexture is { } baked && baked.Pointer != IntPtr.Zero)
        {
          _byTexture[baked.Pointer] = mask;
        }
      }
    }
    _masks = o;
    _masksFor = model.GetInstanceID();
    return o;
  }

  static string _maskSig = "";

  /// <summary>The Painter's bakers' model data and part masks as they are now (Dec 19: on a unit change the pieces went
  /// on while the bakers still held the last unit's data, so the Lion's head was looked up in the Intercessor's mask,
  /// nothing was hidden and the helmet sat at his feet).</summary>
  static string MaskSignature()
  {
    var bakers = Mounts.Scene?._bakers;
    var o = new System.Text.StringBuilder();
    for (var i = 0; bakers != null && i < bakers.Count; i++)
    {
      var md = bakers[i]?._modelData;
      o.Append(md == null || md.WasCollected ? "-" : $"{md.Pointer}:{md.SourceMesh?.name}:{md._regionMaskTexture?.Pointer};");
    }
    return o.ToString();
  }

  /// <summary>The skins drawn when the rules were made last (Rebuild).</summary>
  static string _drawnSig = "";
  /// <summary>The model data they were made from (_maskSig moves on when a click or a placing reads the masks).</summary>
  static string _ruleSig = "";

  static string DrawnSignature(Transform model)
  {
    var o = new System.Text.StringBuilder();
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
    {
      var r = c.Cast<SkinnedMeshRenderer>();
      if (r.sharedMesh != null && Posed.Drawn(r))
      {
        o.Append(r.GetInstanceID()).Append(';');
      }
    }
    return o.ToString();
  }

  /// <summary>The Painter's model data or the drawn skins changed since the whole-part rules were made: worth making again
  /// (Mounts.Tick places the pieces again). Until 0.5.4 only when a rule had hidden nothing. Dec 30 (Nexus, a picture: the
  /// stock pad through the Deathwatch one after a change from Intercessor to Sergeant): the last model's part mask on the
  /// new model's skin hides some wrong triangles, which counted as done, and a skin drawn later was never looked at.</summary>
  internal static bool Stale(Transform model) =>
    _holdUntil <= 0f && model.GetInstanceID() == _model && Rules.Values.Any(r => r.Parts != null || r.Bones != null)
    && (MaskSignature() != _ruleSig || DrawnSignature(model) != _drawnSig);

  /// <summary>A part mask on the CPU: the body part and material type per texel (-1 uncovered).</summary>
  sealed class Mask
  {
    int _w, _h;
    sbyte[] _part = Array.Empty<sbyte>();
    sbyte[] _mat = Array.Empty<sbyte>();

    internal (int Part, int Material) At(Vector2 uv)
    {
      var x = Math.Clamp((int)((uv.x - Mathf.Floor(uv.x)) * _w), 0, _w - 1);
      var y = Math.Clamp((int)((uv.y - Mathf.Floor(uv.y)) * _h), 0, _h - 1);
      return (_part[y * _w + x], _mat[y * _w + x]);
    }

    internal static Mask Read(Texture tex)
    {
      int w = tex.width, h = tex.height;
      var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
      var before = RenderTexture.active;
      Texture2D? read = null;
      try
      {
        Graphics.Blit(tex, rt);
        RenderTexture.active = rt;
        read = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
        read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
        read.Apply(false);
        var px = read.GetPixels32();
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
