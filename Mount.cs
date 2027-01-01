using Assets.Code.ArmyPainter;
using HarmonyLib;
using Il2CppInterop.Runtime;
using KingArt.Animations;
using KingArt.Dow.ArmyPainter;
using KingArt.Rendering.DecalBaker;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoW4.Armoury;

/// <summary>
/// Dec 26 (Nexus reports: helmets invisible without DoW4 Painter): a piece's meshes, maps and paint data are only held by
/// the mod, which Unity's clean-up of unused assets doesn't see (it looks from the scene and the game's own fields): a
/// scene change could destroy them under the piece. The flag keeps them until Mounts.Remove destroys them.
/// </summary>
internal sealed class KeptAssets : List<Object>
{
  internal new void Add(Object o)
  {
    Keep(o);
    base.Add(o);
  }

  internal static void Keep(Object? o)
  {
    if (o != null && !o.WasCollected)
    {
      o.hideFlags |= HideFlags.DontUnloadUnusedAsset;
    }
  }

  /// <summary>A mesh used again and again (BakeMesh copies): made when missing or destroyed ("??=" doesn't see a
  /// destroyed one: "ArgumentNullException: mesh" out of BakeSpace.Apply in the log, Dec 26).</summary>
  internal static Mesh Scratch(ref Mesh? mesh, string name)
  {
    if (mesh is null || mesh.WasCollected || mesh == null)
    {
      mesh = new Mesh { name = name };
      Keep(mesh);
    }
    return mesh;
  }
}

/// <summary>The Painter's paint data isn't there yet: the piece waits and goes on by itself.</summary>
internal sealed class NotReadyException : InvalidOperationException
{
  internal NotReadyException() : base("no Painter baker yet (material types unknown)")
  {
  }
}

/// <summary>A piece on a model: a plain MeshRenderer under one bone, so it follows the animation; a skinned piece
/// (part.json "skin") a SkinnedMeshRenderer on the unit's own bones.</summary>
internal sealed class Mounted
{
  public Pack Pack = null!;
  public string MountName = "";
  public GameObject Go = null!;
  public Renderer Renderer = null!;
  /// <summary>The unit's bones the piece shrank (part.json "hide_bones") and their size before.</summary>
  public readonly List<(Transform Bone, Vector3 Scale)> Shrunk = new();
  public Material Look = null!;
  /// <summary>A cutout pack's cards material (Cutout.Make; null for other packs), drawn on the render mesh's second
  /// submesh.</summary>
  public Material? CutMat;
  public Transform Bone = null!;
  public Transform Model = null!;
  /// <summary>The unit's axes as the bone carries them (bone space): the torso's facing in the pose on show.</summary>
  public Quaternion Frame = Quaternion.identity;
  /// <summary>A shoulder pad whose Frame comes from the unit's rest pose (Mounts.PadAtRest); false: from the pose it was
  /// measured in, as before Dec 30 (picks moved or turned by hand then).</summary>
  public bool Rest;
  /// <summary>Where the piece's origin sits, found on the surface, in the unit's own axes from the bone.</summary>
  public Vector3 Surface;
  public Vector3 Offset;
  public Vector3 Turn;
  /// <summary>A skinned piece's built-in turn on this unit (SkinSpec.Lean), under Turn.</summary>
  public Vector3 SkinLean;
  /// <summary>The turn from the piece's default mount to this one (Mounts.FaceOf), under Turn.</summary>
  public Quaternion Face = Quaternion.identity;
  public float Scale = 1f;
  /// <summary>A whole helmet sized to the head it replaces (Pack.Fits; 1 otherwise), under Scale.</summary>
  public float Fit = 1f;
  /// <summary>Mirrored left to right (Dec 19, Discord: the Warsuit pilot helmet's targeting module over the other eye).</summary>
  public bool Mirror;
  /// <summary>Not drawn: a helmet-top or helmet-side piece on a bare-headed unit with no helmet piece on (CrestCheck).</summary>
  public bool Bare;
  public Mesh RenderMesh = null!;
  /// <summary>A skinned piece's bindposes as Skin() placed them, before Size and Move (SkinSized), and its mesh's centre.</summary>
  public Matrix4x4[]? SkinBinds;
  public Vector3 SkinCentre;
  /// <summary>What it replaces stays drawn below this (Skin, Bottom); null for rigid pieces.</summary>
  public (Vector3 Up, float Min)? HideAbove;
  /// <summary>With HideAbove on the Company Master: only inside the piece's own reach (Hide.Rule.Within).</summary>
  public Bounds? HideWithin;
  /// <summary>With HideAbove on the Company Master's head: the material types HideAbove counts for; the head's others go
  /// whole (Hide.Rule.Edge).</summary>
  public HashSet<int>? HideEdge;
  /// <summary>The head joint in the model's space when HideAbove and HideWithin were measured: a battle measures them from
  /// its own unit's head, whatever its pose (BattleHide).</summary>
  public Matrix4x4? HideHead;
  public Mesh BakeMesh = null!;
  public int[] TrianglesPerType = Array.Empty<int>();
  public string[] TypeNames = Array.Empty<string>();
  /// <summary>The piece's own body part number (step 2, PartNumbers): one the unit has no material on, kept in its pick;
  /// -1 when none was free (the piece then bakes as body part 0).</summary>
  public int N = -1;
  /// <summary>The unit's body part under the piece (PartNumbers.NativeUnder); -2 not looked for yet, -1 none.</summary>
  public int Native = -2;
  public string NativeHow = "";
  /// <summary>The unit's wear each material was matched to (WearMatch), for the battle recipe.</summary>
  public Dictionary<string, string>? Wear;
  /// <summary>What its "hides" rule hid, and how "conform" bent it (dev bridge, info).</summary>
  public string HideNote = "", ConformNote = "";
  /// <summary>The mesh as bent to the armour (Conform; null: the pack's own), and a count that goes up each time it is
  /// bent again, for DoW4 Painter's Freehand (PieceParts.MeshVersion).</summary>
  public Vector3[]? Bent;
  public int MeshVersion;
  /// <summary>Per material type, the body part the piece's paint maps say now (PartNumbers.Choose; -1 unused type).</summary>
  public int[] BodyOf = Array.Empty<int>();
  /// <summary>The piece's paint maps: the part map (made again when BodyOf changes) and the wear and position maps.</summary>
  public Texture2D? IdTex, FxTex, NuvTex;
  /// <summary>How the materials the unit's scheme doesn't paint are coloured (Paints): "" (each its own colour), a painted
  /// type for all of them ("painted_metal_1".."4"), or one per material ("wax=painted_metal_1;parchment=painted_metal_3").</summary>
  public string PaintAs = "";
  public Dictionary<string, string>? Remap;
  /// <summary>The zones that take another one's paint right now (PartNumbers.Follow): material -> the type it bakes as.</summary>
  public Dictionary<string, string>? Following;
  /// <summary>What the bake goes by: the choices (Remap) and the zones that follow another one.</summary>
  public Dictionary<string, string>? BakeRemap => Following == null ? Remap
    : new Dictionary<string, string>((Remap ?? new Dictionary<string, string>()).Concat(Following));
  /// <summary>Cloth linked to a Basic slot (PartNumbers.LinkCloth): per material type, the unit's body part whose paint it
  /// takes while the piece's own pair isn't painted; null when none.</summary>
  public Dictionary<int, int>? Force;
  /// <summary>How the piece's cloth is coloured ("cloth 1: scheme Secondary (4/12)"), for the panel and the bridge.</summary>
  public Dictionary<string, string> ClothHow = new();
  public ArmyPainterModelData? Data;
  public ArmyPainterModelBaker? Baker;
  public ModelRenderTexture? Rt;
  /// <summary>The piece's position map for its bakes (BakeSpace.Begin; in Owned).</summary>
  public RenderTexture? PosRt;
  public readonly KeptAssets Owned = new();
  /// <summary>Dec 26 (Bake.CheckLook): the frame its baked look is read back at (0: nothing to check), and how often it
  /// came out empty.</summary>
  public int CheckAt;
  public int Blank;
  public bool Alive => Go != null && !Go.WasCollected;
  /// <summary>A clicked spot (0.4.0): Frame is then the surface's turn in the bone's axes and Surface the spot in it.</summary>
  public bool Custom => MountName == Mounts.Custom;
  /// <summary>The clicked spot in the bone's axes (metres), as picks keep it.</summary>
  public Vector3 At => Frame * Surface;
  /// <summary>For the dev bridge's "check" (this session only): the skin vertex under the click and how far the piece's
  /// origin sat from it then; riding the right bone keeps that distance whatever the pose.</summary>
  public SkinnedMeshRenderer? AnchorSkin;
  public int AnchorVertex = -1;
  public float AnchorDist;
}

/// <summary>
/// The Painter's scene (captured from its own Update), the model on show, and pieces mounted on it. A mount names a
/// bone and a direction in the unit's axes (Unity: +Z forward, +Y up, +X right): the piece's origin goes where the
/// posed body surface is furthest along that direction near the bone, so a back piece sits on the backpack.
/// </summary>
internal static class Mounts
{
  internal static ArmyPainterSceneManager? Scene;
  internal static readonly List<Mounted> List = new();

  /// <summary>A mount: its bone; the direction the origin is searched along (unit axes); the search's height band
  /// (Radius) and sideways reach (Reach), both in metres; a bone the search centre moves toward (Toward, by Along of
  /// the way: the thigh's bone sits at the hip socket); and the way a flat piece faces there (Face, a turn in degrees
  /// about up: flat pieces are modelled facing +Z, the modelling handoff of Dec 15). Weights: which of the body's
  /// vertices the search takes (Weigh).</summary>
  internal sealed record Spec(string Bone, Vector3 Dir, float Radius, float Reach, float Face, Weigh Weights, string Toward = "", float Along = 0f);

  /// <summary>Own: the vertices that follow the bone alone (the chest: not the arms and rifle in front of it, which are
  /// in the same skin). Kids: those that follow the bone or a bone under it (the knee pad follows
  /// L_kneecap_extension_JNT). None: every vertex near the bone (the back: the backpack's outer parts don't follow
  /// spline03_JNT, Dec 15, and the search there was right already).</summary>
  internal enum Weigh { None, Own, Kids }

  /// <summary>Dec 15: a reach of 0.35 m everywhere could let a knee piece find the other knee (the legs stand 0.41 m apart on
  /// the Intercessor) and the thigh search ran at the hip socket. Shoulder pad bones from the Intercessor's skin.</summary>
  static readonly Dictionary<string, Spec> Table = new()
  {
    ["back"] = new("spline03_JNT", new Vector3(0, 0, -1), 0.12f, 0.35f, 180f, Weigh.None),
    // Dec 16, back candles: on the back mount the Intercessor's upper backpack (0.7 m above that spot, and further out)
    // hid them whole. back-top searches up and back from the same bone: the backpack's top rear edge. A piece made for
    // the back sits there unturned (same Face).
    ["back-top"] = new("spline03_JNT", new Vector3(0, 0.6f, -0.8f), 0.2f, 0.2f, 180f, Weigh.None),
    ["chest"] = new("spline03_JNT", new Vector3(0, 0, 1), 0.10f, 0.25f, 0f, Weigh.Own),
    // Dec 16, whole helmets (the Mk II; Andreas: the Armoury does helmets and pads too, next to Rem-Forge): the piece's
    // origin goes to the centre of the game helmet's own triangles, which are hidden while it is on (Hide.cs).
    ["helmet"] = new("helmet_JNT", new Vector3(0, 1, 0), 0f, 0f, 0f, Weigh.None),
    ["helmet-top"] = new("helmet_JNT", new Vector3(0, 1, 0), 0.06f, 0.15f, 0f, Weigh.None),
    ["helmet-side"] = new("helmet_JNT", new Vector3(-1, 0, 0), 0.06f, 0.15f, -90f, Weigh.None),
    ["head-top"] = new("head_JNT", new Vector3(0, 1, 0), 0.06f, 0.15f, 0f, Weigh.None),
    ["head-side"] = new("head_JNT", new Vector3(-1, 0, 0), 0.06f, 0.15f, -90f, Weigh.None),
    ["belt"] = new("Hip_JNT", new Vector3(0, 0, 1), 0.08f, 0.20f, 0f, Weigh.None),
    ["thigh-l"] = new("L_leg_JNT", new Vector3(-0.7f, 0, 0.7f), 0.08f, 0.12f, -45f, Weigh.Kids, "L_knee_JNT", 0.45f),
    ["thigh-r"] = new("R_leg_JNT", new Vector3(0.7f, 0, 0.7f), 0.08f, 0.12f, 45f, Weigh.Kids, "R_knee_JNT", 0.45f),
    ["knee-l"] = new("L_kneecap_JNT", new Vector3(0, 0, 1), 0.06f, 0.10f, 0f, Weigh.Kids),
    ["knee-r"] = new("R_kneecap_JNT", new Vector3(0, 0, 1), 0.06f, 0.10f, 0f, Weigh.Kids),
    ["pauldron-l"] = new("L_shoulderpauldron_JNT", new Vector3(-1, 0, 0), 0.08f, 0.15f, -90f, Weigh.Kids),
    ["pauldron-r"] = new("R_shoulderpauldron_JNT", new Vector3(1, 0, 0), 0.08f, 0.15f, 90f, Weigh.Kids),
    // Dec 16, weapon charms: on top of the gun held in the right hand (the rifle's vertices follow att_R_hand), the search
    // 30% of the way to the muzzle effect point (eff_boltrifle, 1.02 m along the barrel on the Intercessor), 15 cm along
    // the barrel either way, 5 cm sideways. Units without that point search round the hand.
    // Dec 16 in game: from the middle of the gun's top the charm (clip there, hanging 17 cm down 3-7 cm out) stayed
    // inside the Intercessor's bolt rifle, which is bigger than the brief's. The search goes up and to the unit's right
    // now, so the clip sits on the gun's outer top edge and the chain hangs down its outer side (the band, 5 cm, runs
    // across the gun; the reach, 15 cm, along the barrel).
    // Dec 19 (Andreas: the Sentinel's control panel on the Warsuit, the Warsuit pilot in the Scout Sentinel): the
    // piece's origin at the pilot's root joint, in the unit's axes, no search (pieces are modelled from that joint).
    ["cockpit"] = new("pilot_root_JNT", new Vector3(0, 0, 1), 0f, 0f, 0f, Weigh.None),
    // Dec 19, skinned pieces (part.json "skin": Cadian arms, Guard faces): they ride the unit's bones by name.
    ["skin"] = new("Hip_JNT", new Vector3(0, 0, 1), 0f, 0f, 0f, Weigh.None),
    ["weapon-top"] = new("att_R_hand", new Vector3(0.6f, 0.8f, 0), 0.05f, 0.15f, 0f, Weigh.Own, "eff_boltrifle", 0.3f),
  };

  internal static Transform? Model
  {
    get
    {
      var s = Scene;
      if (s == null || s.WasCollected)
      {
        return null;
      }
      var t = s._animation?._model?.transform;
      return t != null && !t.WasCollected ? t : null;
    }
  }

  internal static ArmyPainterModelBakerScope? FirstBaker
  {
    get
    {
      var b = Scene?._bakers;
      for (var i = 0; b != null && i < b.Count; i++)
      {
        if (b[i] != null && !b[i].WasCollected && b[i]._modelData != null)
        {
          return b[i];
        }
      }
      return null;
    }
  }

  internal static string[] TypeNames()
  {
    var map = FirstBaker?._library?._materialTypeMapping;
    if (map == null)
    {
      return Array.Empty<string>();
    }
    var o = new string[map.Length];
    for (var i = 0; i < map.Length; i++)
    {
      o[i] = map[i];
    }
    return o;
  }

  internal static IEnumerable<string> MountNames => Table.Keys;

  /// <summary>The mount name of a clicked spot (0.4.0): the pick names the bone and the spot on it itself.</summary>
  internal const string Custom = "custom";

  internal static bool Known(string mountName) => Table.ContainsKey(mountName);

  /// <summary>Out from the surface: a mount's search direction, or for a clicked spot its surface normal (the spot's
  /// frame looks along it).</summary>
  internal static Vector3 DirOf(string mountName) => mountName == Custom ? Vector3.forward : Table.TryGetValue(mountName, out var s) ? s.Dir.normalized : Vector3.back;

  /// <summary>
  /// How a piece sits on a clicked surface (0.4.0). On its default mount a piece's own axes are the unit's (Place: no
  /// Face, no Turn), so its outward axis is that mount's search direction: +Z for a chest seal, -Z for the back banner,
  /// +Y for the helmet crest. Its up axis is the unit's up; for a piece that stands on top (the crest), the unit's
  /// facing. Returned: the turn from (out +Z, up +Y) to those axes of the piece.
  /// </summary>
  internal static Quaternion SitOf(Pack pack, out bool onTop)
  {
    var dir = FacesFront(pack) ? Vector3.forward : Table.TryGetValue(pack.Mount, out var s) ? s.Dir.normalized : Vector3.forward;
    onTop = Math.Abs(dir.y) > 0.7f;
    if (!onTop && Math.Abs(dir.y) > 1e-3f)
    {
      // A slanted search (back-top) still leaves the piece upright: its outward axis is the level part.
      dir = new Vector3(dir.x, 0, dir.z).normalized;
    }
    return Quaternion.LookRotation(dir, onTop ? Vector3.forward : Vector3.up);
  }

  /// <summary>Flat pieces made for several mounts are modelled facing +Z whatever their default mount (the modelling
  /// handoff); a piece made for one mount is modelled as it sits there (Dec 16: the pauldron plate, default pauldron-l,
  /// came out facing the unit's front instead of out from the shoulder). Such a piece's mounts face different ways;
  /// one whose mounts all face one way (back candles: back-top, back) is modelled as it sits there.</summary>
  static bool FacesFront(Pack pack) => pack.Mounts.Select(n => Table.TryGetValue(n, out var s) ? s.Face : 0f).Distinct().Count() > 1;

  /// <summary>The unit's axes in the world as its shoulders face (FrameOf with the model as the bone).</summary>
  internal static Quaternion UnitAxes(Transform model) => model.rotation * FrameOf(model, model, true, out _);

  /// <summary>How a piece modelled for its default mount is turned on another: a flat piece made facing the chest faces
  /// out on a thigh or shoulder; a piece on its own default mount isn't turned.</summary>
  static Quaternion FaceOf(Pack pack, string mountName)
  {
    var to = Table.TryGetValue(mountName, out var a) ? a.Face : 0f;
    var from = FacesFront(pack) ? 0f : Table.TryGetValue(pack.Mount, out var b) ? b.Face : to;
    return Quaternion.Euler(0, to - from, 0);
  }

  /// <summary>The piece's materials the unit's scheme has no colour for (its baker's region lookup is 0 there).</summary>
  internal static string[] Unpainted(Pack pack)
  {
    var lookup = FirstBaker?._modelData?._regionMaskLookup;
    var names = TypeNames();
    if (lookup == null || names.Length == 0)
    {
      return Array.Empty<string>();
    }
    return pack.Materials.Where(m =>
    {
      var k = Array.IndexOf(names, m);
      return k >= 0 && k < lookup.Length && lookup[k] == 0;
    }).ToArray();
  }

  /// <summary>The materials the player can give one of the scheme's colours: the ones the scheme doesn't paint, and the
  /// piece's own zones (Dec 29, a player: the scar on the White Scars helmet stayed grey whatever the scheme).</summary>
  internal static string[] Colourable(Pack pack)
  {
    var names = TypeNames();
    return Unpainted(pack).Concat(pack.OwnMaterials.Concat(pack.FollowZones()).Where(m => pack.Materials.Contains(m) && Array.IndexOf(names, m) >= 0)).Distinct().ToArray();
  }

  /// <summary>rest: a pad faces as in the unit's rest pose (PadAtRest); false for a pick moved by hand before that.</summary>
  internal static string Add(Pack pack, string mountName, string paintAs = "", bool rest = true)
  {
    var model = Model ?? throw new InvalidOperationException("no Painter model on show");
    Skeleton();
    if (mountName == "")
    {
      mountName = pack.Mount;
    }
    if (!Table.TryGetValue(mountName, out var spec))
    {
      throw new InvalidOperationException("unknown mount " + mountName + " (" + string.Join(", ", Table.Keys) + ")");
    }
    var bone = BoneOf(model, spec.Bone) ?? (pack.Skin != null ? model : null);
    // Dec 25 (Andreas: players kitbash by hand with size and position; the panel offers every piece the unit type
    // allows): a unit without the mount's bone (a helmet on a Drop Pod) gets the piece at its hip, or its root, with no
    // search, to move and size from there.
    var loose = bone == null;
    bone ??= Find(model, "Hip_JNT") ?? model;
    var names = TypeNames();
    if (names.Length == 0)
    {
      throw new NotReadyException();
    }
    var m = Create(pack, model, bone, mountName, paintAs, names);
    Step = "finding its place";
    if (pack.Skin != null)
    {
      return Skin(m) + Shrink(m);
    }
    m.Face = FaceOf(pack, mountName);
    var face = m.Face;
    // A mount without a search (cockpit): the piece's origin on the bone, in the model's own axes.
    var still = loose || spec.Radius <= 0f && spec.Reach <= 0f && pack.Replaces == "";
    var (frame, surface, how, on) = InDefaultPose(model, () => !loose && pack.Replaces != "" ? LocateWhole(pack, model, bone, rest)
      : still ? (Quaternion.Inverse(bone.rotation) * model.rotation, Vector3.zero, "the model's axes", "the bone (no search)")
      : Locate(pack, model, spec, bone, face));
    m.Frame = frame;
    m.Surface = surface;
    m.Rest = rest && !loose && pack.Replaces != "" && IsPad(bone);
    if (m.Rest)
    {
      m.Face *= PadRoll(pack, mountName);
    }
    if (pack.Replaces != "")
    {
      m.Fit = FitOf(pack, _fitSize);
    }
    Place(m);
    List.Add(m);
    var twist = Quaternion.Angle(model.rotation, bone.rotation * m.Frame);
    return $"mounted {pack.Id} on {bone.name} ({mountName}), {PoseNote}, {how}, surface from {on}, turned {twist:F1} deg from the unit's; origin {FormattableString.Invariant($"({m.Surface.x:F3}, {m.Surface.y:F3}, {m.Surface.z:F3})")} from the bone in its frame; "
      + $"{pack.Lod0.Tri.Length / 3} triangles, types used [{string.Join(", ", m.TrianglesPerType.Select((n, k) => (n, k)).Where(x => x.n > 0).Select(x => $"{names[x.k]}={x.n}"))}]" + Shrink(m);
  }

  /// <summary>A mount's bone on the model: by name (Find), else for the helmet mounts the head (Dec 19, Andreas: the
  /// Eliminator hood "doesn't work on the tactical warsuit pilot": the Warsuit's pilot has pilot_head_JNT and no helmet
  /// joint).</summary>
  internal static Transform? BoneOf(Transform model, string name) =>
    Find(model, name) ?? (name == "helmet_JNT" ? Find(model, "head_JNT") : null);

  /// <summary>
  /// Dec 22 (Picks.Fits): can a piece on this mount go on the model? Its bone (for the helmet mounts the head's) is on
  /// the model by name, or with a crew's prefix ("pilot_spline03_JNT", "rider_helmet_JNT", as Find takes it) when the
  /// unit draws that crew as body parts of its own: the Warsuit's pilot_helmet, the Outrider's head. The Scout
  /// Sentinel's pilot is part of its one body part (and the Warsuit pilot piece shrinks his bones), so its pilot_ bones
  /// don't count there and back, belt, knee, helmet pieces leave its list.
  /// </summary>
  internal static bool Reaches(Transform model, string mount)
  {
    if (!Table.TryGetValue(mount, out var spec))
    {
      return false;
    }
    return HasBone(model, spec.Bone) || spec.Bone == "helmet_JNT" && HasBone(model, "head_JNT");
  }

  static string _skeletonTold = "";

  /// <summary>
  /// Dec 26 (Nexus: helmets invisible, wings and cloak buttons dead without DoW4 Painter): the game strips the skeletons
  /// off its models ("optimize game objects"), so the model on show has no head or hip to put anything on. DoW4 Painter
  /// brings them back for its own Studio; alone, pieces ended up on the ground between the feet. The Armoury does it
  /// itself now, once a model (a no-op when DoW4 Painter was first).
  /// </summary>
  internal static void Skeleton()
  {
    if (Model is not { } model || Animator?.Component is not { } animator || animator.WasCollected || animator.hasTransformHierarchy
      || !(animator.transform == model || animator.transform.IsChildOf(model)))
    {
      return;
    }
    AnimatorUtility.DeoptimizeTransformHierarchy(animator.gameObject);
    // The names read from the stripped model are of no use any more.
    _namesOf = IntPtr.Zero;
    if (_skeletonTold == "")
    {
      _skeletonTold = model.name;
      Plugin.Logger.LogInfo($"Armoury: skeleton brought back on {model.name} (the game strips it; DoW4 Painter {(Share.Painter ? "on" : "not loaded")}), "
        + $"{animator.GetComponentsInChildren(Il2CppType.Of<Transform>(), true).Length} transforms, done: {animator.hasTransformHierarchy}");
    }
  }

  static IntPtr _namesOf;
  static string _namesArchetype = "";
  static readonly HashSet<string> BoneNames = new();

  static bool HasBone(Transform model, string name)
  {
    var archetype = Scene?._archetype?.Identifier ?? "";
    if (model.Pointer != _namesOf || archetype != _namesArchetype)
    {
      _namesOf = model.Pointer;
      _namesArchetype = archetype;
      BoneNames.Clear();
      foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<Transform>(), true))
      {
        BoneNames.Add(c.Cast<Transform>().name);
      }
    }
    if (BoneNames.Contains(name))
    {
      return true;
    }
    foreach (var n in BoneNames)
    {
      if (n.Length > name.Length + 1 && n.EndsWith(name, StringComparison.Ordinal) && n[n.Length - name.Length - 1] == '_'
        && CrewDrawn(n[..(n.Length - name.Length)]))
      {
        return true;
      }
    }
    return false;
  }

  /// <summary>The unit draws the crew of this bone prefix ("pilot_") as parts of its own: a body part named with it, or a
  /// head part (a rider who is the unit's own body, the Outrider).</summary>
  static bool CrewDrawn(string prefix)
  {
    var names = Scene?._archetype?.BodyPartMapping;
    for (var i = 0; names != null && i < names.Length; i++)
    {
      var n = names[i] ?? "";
      if (n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || n.Equals("head", StringComparison.OrdinalIgnoreCase))
      {
        return true;
      }
    }
    return false;
  }

  /// <summary>Dec 22 (Picks.Fits): the unit has one of the body parts a piece replaces, or its crew's own version.</summary>
  internal static bool HasReplaced(string replaces) =>
    Hide.PartsOf(replaces).Count > 0 || new[] { "pilot_", "rider_" }.Any(crew => Hide.PartsOf(Crewed(replaces, crew)).Count > 0);

  /// <summary>
  /// A skinned piece onto the unit (part.json "skin", Dec 19): its mesh on a SkinnedMeshRenderer whose bones are the
  /// unit's own of the joints' names. Each joint's bindpose is the source mesh's, sized per joint in its own axes, so a
  /// vertex keeps its place in its bone's axes on the new body (a Cadian's forearm along the Space Marine's, longer).
  /// A joint the unit lacks rides its fallback joint; with none its vertices shrink to nothing. The object sits beside
  /// the model, not under it, so the body's own skins (Hide, the bone map, clicks) never take it for the unit's.
  /// The body parts it replaces are hidden while it is on.
  /// </summary>
  static string Skin(Mounted m)
  {
    var pack = m.Pack;
    var spec = pack.Skin!;
    var model = m.Model;
    var bones = new Transform[spec.Joints.Length];
    var binds = new Matrix4x4[spec.Joints.Length];
    var missing = new List<string>();
    var rode = new List<string>();
    var crew = CrewOf(pack);
    Transform? Joint(string name) => crew != "" ? Find(model, crew + name) : Find(model, name);
    // place_on: the source's chest joint as the anchor. Not on a Warsuit pilot (pilot_ bones: seated, other axes; the
    // hood carries its own pilot bindpose) and not on the unit types the piece names in place_on_not.
    var arche = Picks.Archetype();
    var anchor = spec.PlaceOn != "" ? Joint(spec.PlaceOn) : null;
    // Dec 23: a head made on a Marine, on another army's unit type its part.json "fit_on" names, rides the unit's head
    // joint, sized and moved there (Picks.FitOn).
    var fitOn = Picks.FitOn(pack.Id, arche);
    if (anchor != null && (anchor.name.StartsWith("pilot_", StringComparison.Ordinal) || fitOn != null
      || spec.PlaceOnNot.Any(u => arche == u || arche.StartsWith(u + "_", StringComparison.Ordinal))))
    {
      anchor = null;
    }
    var anchorAt = anchor != null ? Array.IndexOf(spec.Joints, spec.PlaceOn) : -1;
    var anchorBind = anchor != null ? spec.Bind[anchorAt] : Matrix4x4.identity;
    var span = anchor != null && spec.Match ? SpanOf(spec, Joint, model, anchor) : 1f;
    var placed = 0;
    var used = UsedBones(model);
    // With match: each joint's rest pose over the anchor and the piece's place in the anchor's axes (for Fit).
    var rests = new Matrix4x4?[spec.Joints.Length];
    var places = new Matrix4x4?[spec.Joints.Length];
    for (var i = 0; i < spec.Joints.Length; i++)
    {
      var k = i;
      var seen = new HashSet<int> { i };
      var t = Joint(spec.Joints[k]);
      // A joint the unit has but its skins never use (Dec 19: the Intercessor's helmet_JNT, identity bindpose, not turned
      // with the head; the Eliminator hood pointed off from the vanilla helmet) rides the fallback the unit does use.
      if (t == null || !used.Contains(t.Pointer))
      {
        for (var kk = i; spec.Fallback.TryGetValue(spec.Joints[kk], out var next) && Array.IndexOf(spec.Joints, next) is var j && j >= 0 && seen.Add(j);)
        {
          kk = j;
          var u = Joint(spec.Joints[kk]);
          if (u != null && (t == null || used.Contains(u.Pointer)))
          {
            t = u;
            k = kk;
            break;
          }
        }
      }
      if (t == null)
      {
        missing.Add(spec.Joints[i]);
        bones[i] = model;
        binds[i] = Matrix4x4.Scale(Vector3.zero);
        continue;
      }
      // Without place_on a place_like joint has no place of its own: its share rides the other joint.
      if (anchor == null && spec.PlaceLike.TryGetValue(spec.Joints[k], out var only) && Array.IndexOf(spec.Joints, only) is var oi and >= 0
        && Joint(only) is { } ot)
      {
        t = ot;
        k = oi;
      }
      if (k != i)
      {
        rode.Add($"{spec.Joints[i]} on {t.name}");
      }
      bones[i] = t;
      binds[i] = Matrix4x4.Scale(spec.Scale[k]) * spec.Bind[k];
      if (anchor != null && RestIn(model, t, anchor) is { } rest)
      {
        binds[i] = rest.inverse * anchorBind;
        rests[i] = rest;
        if (spec.Match && k != anchorAt)
        {
          // Around the unit's own joint as around the source's (both in the anchor's axes), sized by the span. A
          // place_like joint takes the other joint's place (the same spot at rest).
          var like = k;
          var likeRest = rest;
          if (spec.PlaceLike.TryGetValue(spec.Joints[k], out var ln) && Array.IndexOf(spec.Joints, ln) is var li and >= 0
            && Joint(ln) is { } lt && RestIn(model, lt, anchor) is { } lr)
          {
            like = li;
            likeRest = lr;
          }
          Vector3 from = (anchorBind * spec.Bind[like].inverse).GetColumn(3);
          Vector3 to = likeRest.GetColumn(3);
          var place = Matrix4x4.Translate(to) * Matrix4x4.Scale(Vector3.one * span) * Matrix4x4.Translate(-from) * anchorBind;
          places[i] = place;
          binds[i] = rest.inverse * place;
        }
        placed++;
      }
    }
    var fitted = anchor != null && spec.Match && spec.Fit != "" ? Fit(m, Joint, anchor, binds, rests, places) : "";
    if (fitOn is { } fo && spec.Joints.Length > 0)
    {
      // Sized and turned about the source's first joint (the head joint it was made on) and moved, in the source
      // model's axes.
      Vector3 pivot = spec.Bind[0].inverse.GetColumn(3);
      var turn = Picks.FitTurnOverride ?? fo.Turn;
      Matrix4x4 By(Vector3 t) => Matrix4x4.Translate(pivot + fo.Move) * Matrix4x4.Rotate(Quaternion.Euler(t))
        * Matrix4x4.Scale(Vector3.one * fo.Size) * Matrix4x4.Translate(-pivot);
      var by = By(turn);
      // Dec 23: the skin's "unturned" joints (a droid's neck rod) take "neck_turn" instead, so they keep running down into
      // the unit's neck while the head is levelled. They turn on the skin's neck_pivot (where the rod meets the head),
      // which goes where the turned head takes it, so the rod stays on the head.
      var neck = Picks.FitNeckOverride ?? fo.NeckTurn;
      var hasNeck = spec.Unturned.Any(x => x);
      var np = spec.NeckPivot ?? pivot;
      var byNeck = Matrix4x4.Translate(by.MultiplyPoint3x4(np)) * Matrix4x4.Rotate(Quaternion.Euler(neck))
        * Matrix4x4.Scale(Vector3.one * fo.Size) * Matrix4x4.Translate(-np);
      for (var i = 0; i < binds.Length; i++)
      {
        binds[i] *= i < spec.Unturned.Length && spec.Unturned[i] ? byNeck : by;
      }
      fitted += FormattableString.Invariant($", fitted for {arche} at {fo.Size:0.00} moved ({fo.Move.x:0.000}, {fo.Move.y:0.000}, {fo.Move.z:0.000})")
        + (turn != Vector3.zero ? FormattableString.Invariant($" turned ({turn.x:0}, {turn.y:0}, {turn.z:0})") : "")
        + (hasNeck ? FormattableString.Invariant($" neck turned ({neck.x:0}, {neck.y:0}, {neck.z:0})") : "");
    }
    for (var i = 0; i < binds.Length && i < spec.Curl.Length; i++)
    {
      if (bones[i].Pointer != Joint(spec.Joints[i])?.Pointer)
      {
        binds[i] *= spec.Curl[i];
      }
    }
    var lod = pack.Lod0;
    var weights = new BoneWeight[lod.Vertices];
    var count = spec.Joints.Length;
    for (var v = 0; v < lod.Vertices; v++)
    {
      var four = new (int J, float W)[4];
      for (var c = 0; c < 4; c++)
      {
        var j = v * 4 + c < lod.Joints.Length ? lod.Joints[v * 4 + c] : 0;
        four[c] = (j >= 0 && j < count ? j : 0, v * 4 + c < lod.Weights.Length ? Math.Max(0f, lod.Weights[v * 4 + c]) : c == 0 ? 1f : 0f);
      }
      Array.Sort(four, (a, b) => b.W.CompareTo(a.W));
      var sum = four.Sum(x => x.W);
      if (sum <= 1e-6f)
      {
        four[0] = (four[0].J, 1f);
        sum = 1f;
      }
      weights[v] = new BoneWeight
      {
        boneIndex0 = four[0].J, weight0 = four[0].W / sum, boneIndex1 = four[1].J, weight1 = four[1].W / sum,
        boneIndex2 = four[2].J, weight2 = four[2].W / sum, boneIndex3 = four[3].J, weight3 = four[3].W / sum,
      };
    }
    m.RenderMesh.boneWeights = weights;
    m.SkinBinds = binds;
    var leanOff = spec.LeanOff;
    m.SkinLean = spec.Lean != Vector3.zero && (leanOff == "" || !(arche == leanOff || arche == "arch_" + leanOff
      || arche.StartsWith(leanOff + "_", StringComparison.Ordinal) || arche.StartsWith("arch_" + leanOff + "_", StringComparison.Ordinal)))
      ? spec.Lean : Vector3.zero;
    m.SkinCentre = m.RenderMesh.bounds.center;
    m.RenderMesh.bindposes = SkinSized(m);
    var smr = m.Renderer.Cast<SkinnedMeshRenderer>();
    smr.bones = bones;
    smr.rootBone = (crew != "" ? Find(model, crew + "Hip_JNT") : null) ?? BoneOf(model, "Hip_JNT") ?? model;
    smr.updateWhenOffscreen = true;
    smr.sharedMesh = m.RenderMesh;
    m.Go.transform.SetParent(model.parent, false);
    m.Go.transform.SetPositionAndRotation(model.position, model.rotation);
    var hidden = "";
    if (pack.Replaces != "")
    {
      var all = Crewed(pack.Replaces + (pack.ReplacesAlso != "" ? "," + pack.ReplacesAlso : ""), crew);
      // Only the unit types whose head parts run down into the body (Terminator armour, the Librarian's collar) keep
      // what sits below the piece (Dec 19, Andreas: elsewhere the kept rim showed under the new helmet as an overlap).
      if (HideAboveOn.Any(u => arche == u || arche.StartsWith(u + "_", StringComparison.Ordinal)))
      {
        var up = model.InverseTransformDirection(Vector3.up).normalized;
        var low = Bottom(m, model, up) - 0.01f;
        m.HideAbove = (up, low);
        m.HideHead = Find(model, "head_JNT") is { } hj ? JointIn(model, hj) : null;
        var within = HideWithinOn.Any(u => arche == u || arche.StartsWith(u + "_", StringComparison.Ordinal));
        if (within && InHeadsPlace(pack) && Find(model, "head_JNT") is { } headJoint)
        {
          // Dec 26 (Nexus: "the entirety of Company Master's face/gear is not removed"): the box kept what stuck out of
          // the piece: nose, chin, eyepiece, collar. His head part (1,597 triangles, read from his mesh) is the face,
          // the hair, the eyepiece rig and its cloth collar, all of which go; the cowl round them is his torso part. Its
          // bare chest and the neck seal stay below the piece (and below his chin), or one looks into the armour.
          var chin = Vector3.Dot(model.InverseTransformPoint(headJoint.position), up) - 0.13f;
          m.HideAbove = (up, Math.Min(low, chin));
          m.HideEdge = new[] { "skin", "rubber_1" }.Select(Hide.MaterialOf).Where(k => k >= 0).ToHashSet();
        }
        else if (within && Reach(m, model) is { } reach)
        {
          // Sideways and front to back the piece's own size plus 2 cm, upwards without end.
          reach.Expand(new Vector3(0.04f, 0f, 0.04f));
          reach.max += up * 2f;
          m.HideWithin = reach;
        }
      }
      hidden = ", hid " + Hide.Apply(model, Hide.PartsOf(all), pack.Id, Hide.MatsOf(all), pack.ReplacesUv, m.HideAbove, m.HideWithin, edge: m.HideEdge)
        + (m.HideAbove is { } ha ? $" (above {ha.Min:0.00} m)" : "");
    }
    else if (HidesBones(pack))
    {
      hidden = ", hid " + HideBonesOf(m);
    }
    List.Add(m);
    return $"skinned {pack.Id} onto {count - missing.Count} of {count} {(crew != "" ? crew + " " : "")}bones of {model.name}"
      + (anchor != null ? $", {placed} placed over {anchor.name}" + (spec.Match ? FormattableString.Invariant($", sized {span:0.00}") : "") + fitted : spec.PlaceOn != "" ? $", not placed over {spec.PlaceOn} here" : "") + (fitOn != null ? fitted : "")
      + (rode.Count > 0 ? $"; {string.Join(", ", rode)}" : "") + (missing.Count > 0 ? $"; missing (not drawn): {string.Join(", ", missing)}" : "") + hidden;
  }

  /// <summary>The unit's bones a piece's "replaces_bones" names (rider_ ones on a bike).</summary>
  internal static Transform[] BonesOf(Mounted m) => Named(m, m.Pack.ReplacesBones);

  static Transform[] Named(Mounted m, string[] names)
  {
    var crew = CrewOf(m.Pack);
    return names.Select(n => Find(m.Model, crew + n)).OfType<Transform>().ToArray();
  }

  /// <summary>The piece hides by bones ("replaces_bones"), or whole parts on this unit type (GameParts.PartsOn).</summary>
  static bool HidesBones(Pack pack) => pack.Replaces == "" && (pack.ReplacesBones.Length > 0 || GameParts.PartsOn(pack.Id, Picks.Archetype()) != "");

  static string HideBonesOf(Mounted m) => m.Pack.ReplacesShare >= Hide.Full
    ? Hide.ApplyBones(m.Model, BonesOf(m), m.Pack.Id)
    : Hide.ApplyBones(m.Model, BonesOf(m), m.Pack.Id, m.Pack.ReplacesShare, Named(m, m.Pack.ReplacesExcept), Hide.PartsOf(GameParts.PartsOn(m.Pack.Id, Picks.Archetype())));

  /// <summary>Skin "match" with "span": the unit's distance between the span's joints at rest against the source's
  /// (the shoulders: 0.64 m on a Chaplain, 0.73 m on a Terminator), within 0.7 to 1.6; 1 when unknown.</summary>
  static float SpanOf(SkinSpec spec, Func<string, Transform?> joint, Transform model, Transform anchor)
  {
    if (spec.Span.Length != 2 || spec.SpanM < 0.05f || joint(spec.Span[0]) is not { } a || joint(spec.Span[1]) is not { } b
      || RestIn(model, a, anchor) is not { } ra || RestIn(model, b, anchor) is not { } rb)
    {
      return 1f;
    }
    Vector3 pa = ra.GetColumn(3);
    Vector3 pb = rb.GetColumn(3);
    return Math.Clamp((pa - pb).magnitude / spec.SpanM, 0.7f, 1.6f);
  }

  /// <summary>
  /// Skin "fit" (Dec 20, hero pauldrons; Andreas: "shoulders misplaced for chaplain even with movement fixes, the charm
  /// still goes through the arm ... multiple units suffer from that like bladeguard, company captain"). Placed by the
  /// joints and the span alone a hero's pauldron sat up to 24 cm inside or outside the unit's own (the Company Master's
  /// on a Chaplain 24 cm too far in, so the arm came through it; offline check of the rigs, Dec 20). Now the piece's
  /// painted metal and the unit's own pauldron's painted metal are measured in the anchor's axes (sideways out from the
  /// other shoulder, up towards the head, front to back): their tops and outer sides meet with the piece 1 cm over,
  /// their middles front to back too, and the piece is sized by the front-to-back depths within 0.85 to 1.35 about its
  /// top outer edge. That cut the hero pauldron points inside the unit's arm at rest from 45-123 to 0-35 on the units
  /// Andreas named. Every placed joint takes the same move. Returns the note for the log.
  /// </summary>
  static readonly HashSet<string> FitTold = new();

  static string Fit(Mounted m, Func<string, Transform?> joint, Transform anchor, Matrix4x4[] binds, Matrix4x4?[] rests, Matrix4x4?[] places)
  {
    var spec = m.Pack.Skin!;
    var model = m.Model;
    var fi = Array.IndexOf(spec.Joints, spec.Fit);
    var other = spec.Span.FirstOrDefault(s => s != spec.Fit);
    if (fi < 0 || places[fi] is not { } place || rests[fi] is not { } rest || joint(spec.Fit) is not { } bone || other == null
      || joint(other) is not { } ob || RestIn(model, ob, anchor) is not { } orest || joint("head_JNT") is not { } head
      || RestIn(model, head, anchor) is not { } hrest)
    {
      return ", not fitted (joints missing)";
    }
    Vector3 lat = (Vector3)rest.GetColumn(3) - (Vector3)orest.GetColumn(3);
    lat.Normalize();
    Vector3 up = hrest.GetColumn(3);
    up = (up - Vector3.Project(up, lat)).normalized;
    var dep = Vector3.Cross(lat, up);
    // The unit's own pauldron (the bone's axes, the same in every pose) and the piece (its mesh), both in the anchor's.
    var own = Hide.ShellOf(model, bone).Select(p => rest.MultiplyPoint3x4(p)).ToList();
    var pack = m.Pack;
    var lod = pack.Lod0;
    var piece = new List<Vector3>();
    var n = pack.Size;
    for (var v = 0; v < lod.Vertices && pack.Mat.Length == n * n; v++)
    {
      // what hangs (rides the arm too) doesn't count
      if (v * 4 < lod.Weights.Length && lod.Weights[v * 4] < 0.99f)
      {
        continue;
      }
      var x = Math.Clamp((int)(lod.Uv[v * 2] * n), 0, n - 1);
      var y = Math.Clamp((int)(lod.Uv[v * 2 + 1] * n), 0, n - 1);
      var b = pack.Mat[y * n + x];
      if (b >= 1 && b <= pack.Materials.Length && pack.Materials[b - 1].StartsWith("painted_metal", StringComparison.Ordinal))
      {
        piece.Add(place.MultiplyPoint3x4(new Vector3(lod.Pos[v * 3], lod.Pos[v * 3 + 1], lod.Pos[v * 3 + 2])));
      }
    }
    if (own.Count < 30 || piece.Count < 30)
    {
      return $", not fitted (painted metal: {own.Count} of the unit's own pauldron, {piece.Count} of the piece)";
    }
    static float At(List<float> xs, float q)
    {
      xs.Sort();
      return xs[Math.Clamp((int)(xs.Count * q), 0, xs.Count - 1)];
    }
    (float Top, float Out, float Front, float Back) Box(List<Vector3> ps) => (
      At(ps.Select(p => Vector3.Dot(p, up)).ToList(), 0.98f), At(ps.Select(p => Vector3.Dot(p, lat)).ToList(), 0.98f),
      At(ps.Select(p => Vector3.Dot(p, dep)).ToList(), 0.98f), At(ps.Select(p => Vector3.Dot(p, dep)).ToList(), 0.02f));
    var h = Box(piece);
    var o = Box(own);
    var depth = h.Front - h.Back;
    var s = depth > 0.01f ? Math.Clamp((o.Front - o.Back) / depth, 0.85f, 1.35f) : 1f;
    var a = lat * h.Out + up * h.Top + dep * ((h.Front + h.Back) / 2f);
    var w = lat * (o.Out + 0.01f) + up * (o.Top + 0.01f) + dep * ((o.Front + o.Back) / 2f);
    var moved = (w - a).magnitude;
    if (moved > 0.4f)
    {
      return FormattableString.Invariant($", not fitted (its own pauldron is {moved:0.00} m off)");
    }
    var f = Matrix4x4.Translate(w) * Matrix4x4.Scale(Vector3.one * s) * Matrix4x4.Translate(-a);
    for (var i = 0; i < binds.Length; i++)
    {
      if (places[i] is { } pl && rests[i] is { } rs)
      {
        binds[i] = rs.inverse * f * pl;
      }
    }
    var fitted = FormattableString.Invariant($", fitted to its own pauldron (moved {moved * 100f:0} cm, sized {s:0.00})");
    if (FitTold.Add(m.Pack.Id + "|" + model.name + fitted))
    {
      Plugin.Logger.LogInfo($"Armoury: {m.Pack.Id} on {model.name}{fitted}");
    }
    return fitted;
  }

  /// <summary>Of those, the ones where it also hides only what lies inside its own reach: the Company Master, whose head
  /// part holds his cowl (Dec 20, Andreas: "invisible holes especially when not using terminator helmet or his regular
  /// head").</summary>
  static readonly string[] HideWithinOn = { "arch_spm_terminatorcpt", "spm_terminatorcpt" };

  /// <summary>The posed piece's bounds in the model's own space, or null without vertices.</summary>
  static Bounds? Reach(Mounted m, Transform model)
  {
    var posed = new Mesh();
    m.Renderer.Cast<SkinnedMeshRenderer>().BakeMesh(posed, true);
    var vs = posed.vertices;
    Object.Destroy(posed);
    if (vs == null || vs.Length == 0)
    {
      return null;
    }
    var t = m.Go.transform;
    var b = new Bounds(model.InverseTransformPoint(t.TransformPoint(vs[0])), Vector3.zero);
    foreach (var v in vs)
    {
      b.Encapsulate(model.InverseTransformPoint(t.TransformPoint(v)));
    }
    return b;
  }

  /// <summary>A joint's place and turn in the model's space (its scale left out: a piece can shrink it to nothing).</summary>
  internal static Matrix4x4 JointIn(Transform model, Transform joint) =>
    Matrix4x4.TRS(model.InverseTransformPoint(joint.position), Quaternion.Inverse(model.rotation) * joint.rotation, Vector3.one);

  /// <summary>Unit types where a skinned piece hides only what lies above its lower edge (Hide.Rule.Above).</summary>
  static readonly string[] HideAboveOn = { "arch_spm_terminator", "arch_spm_terminatorcpt", "arch_spm_librarian", "spm_terminator", "spm_terminatorcpt", "spm_librarian" };

  /// <summary>The model's bones some skin of it uses: listed with a bindpose that is not identity.</summary>
  static HashSet<IntPtr> UsedBones(Transform model)
  {
    var used = new HashSet<IntPtr>();
    foreach (var r in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
    {
      var bones = r.bones;
      var binds = r.sharedMesh != null ? r.sharedMesh.bindposes : null;
      if (bones == null || binds == null || binds.Length != bones.Length)
      {
        continue;
      }
      for (var i = 0; i < bones.Length; i++)
      {
        if (bones[i] != null && !Unset(binds[i]))
        {
          used.Add(bones[i].Pointer);
        }
      }
    }
    return used;
  }

  /// <summary>A skinned piece's lower edge as posed now, in the model's axes (2nd percentile of its vertices' heights): what
  /// it replaces stays drawn below it (Hide.Rule.Above).</summary>
  static float Bottom(Mounted m, Transform model, Vector3 up)
  {
    var posed = new Mesh();
    m.Renderer.Cast<SkinnedMeshRenderer>().BakeMesh(posed, true);
    var vs = posed.vertices;
    Object.Destroy(posed);
    if (vs == null || vs.Length == 0)
    {
      return float.NegativeInfinity;
    }
    var t = m.Go.transform;
    var ys = vs.Select(v => Vector3.Dot(model.InverseTransformPoint(t.TransformPoint(v)), up)).OrderBy(y => y).ToArray();
    return ys[(int)(ys.Length * 0.02f)];
  }

  /// <summary>
  /// Dec 19 (Andreas: "can't resize the eliminator hood on terminator"): a skinned piece took no Size or Move, both set
  /// only a rigid piece's transform. Now its mesh is scaled about its centre and moved (the unit's axes: the mesh is in
  /// the unit's model space) before the bindposes, so every joint's share moves together.
  /// </summary>
  static Matrix4x4[] SkinSized(Mounted m)
  {
    var binds = m.SkinBinds!;
    if (Math.Abs(m.Scale - 1f) < 1e-4f && m.Offset == Vector3.zero && m.Turn == Vector3.zero && m.SkinLean == Vector3.zero)
    {
      return binds;
    }
    var c = m.SkinCentre;
    // Dec 22: Turn too (the panel's Turn/Tilt/Lean did nothing on a skinned piece), round the piece's centre in the
    // model's axes, so a hero pad that sits flared on another unit can be leaned back by hand.
    var by = Matrix4x4.Translate(c + m.Offset) * Matrix4x4.Rotate(Quaternion.Euler(m.Turn) * Quaternion.Euler(m.SkinLean)) * Matrix4x4.Scale(Vector3.one * m.Scale)
      * Matrix4x4.Translate(-c);
    var outB = new Matrix4x4[binds.Length];
    for (var i = 0; i < binds.Length; i++)
    {
      outB[i] = binds[i] * by;
    }
    return outB;
  }

  /// <summary>A joint in an anchor joint's axes in the unit's rest pose: from a skin of the unit that has both (its
  /// bindposes), else measured in the default pose. Null when neither works.</summary>
  internal static Matrix4x4? RestIn(Transform model, Transform joint, Transform anchor)
  {
    if (joint.Pointer == anchor.Pointer)
    {
      return Matrix4x4.identity;
    }
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), true))
    {
      var r = c.Cast<SkinnedMeshRenderer>();
      var bones = r.bones;
      var binds = r.sharedMesh != null ? r.sharedMesh.bindposes : null;
      if (bones == null || binds == null || binds.Length != bones.Length)
      {
        continue;
      }
      int ij = -1, ia = -1;
      for (var i = 0; i < bones.Length; i++)
      {
        var b = bones[i];
        if (b == null)
        {
          continue;
        }
        if (b.Pointer == joint.Pointer)
        {
          ij = i;
        }
        if (b.Pointer == anchor.Pointer)
        {
          ia = i;
        }
      }
      // A bone the skin lists but no vertex uses can carry an identity bindpose (Dec 19: the Intercessor's helmet_JNT; the
      // Bladeguard helmet floated a metre to the side): not a rest pose, so look further.
      if (ij >= 0 && ia >= 0 && !Unset(binds[ij]) && !Unset(binds[ia]))
      {
        return binds[ia] * binds[ij].inverse;
      }
    }
    try
    {
      return InDefaultPose(model, () => anchor.worldToLocalMatrix * joint.localToWorldMatrix);
    }
    catch (Exception)
    {
      return null;
    }
  }

  /// <summary>An identity bindpose: a joint the skin lists without a rest pose of its own.</summary>
  static bool Unset(Matrix4x4 m)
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

  /// <summary>
  /// The crew a skinned piece goes on (Dec 19, Andreas: the Cadian arms "on the invictor ... replaces the warsuit arms
  /// instead of the pilot's"): "pilot_" or "rider_" when the unit has that crew's own version of a part the piece
  /// replaces (the Warsuit's pilot_arm_right beside the suit's arm_right); "" otherwise. On a crew the piece rides only
  /// the crew's bones (pilot_R_arm_JNT, never the suit's R_arm_JNT) and hides the crew's parts.
  /// </summary>
  static string CrewOf(Pack pack)
  {
    // Dec 26: a piece of GameParts' names its unit types' crew itself (the Squighog Boy).
    if (GameParts.CrewOn(pack.Id, Picks.Archetype()) is { Length: > 0 } own)
    {
      return own;
    }
    var names = Scene?._archetype?.BodyPartMapping;
    if (pack.Replaces == "" || names == null)
    {
      return "";
    }
    var words = pack.Replaces.Split(',').Select(w => w.Split(':')[0].Trim()).Where(w => w != "" && !int.TryParse(w, out _)).ToArray();
    foreach (var pre in new[] { "pilot_", "rider_" })
    {
      for (var i = 0; i < names.Length; i++)
      {
        if (words.Any(w => string.Equals(names[i] ?? "", pre + w, StringComparison.OrdinalIgnoreCase)))
        {
          return pre;
        }
      }
    }
    return "";
  }

  /// <summary>A replaces list with the crew's prefix on each part name ("arm_right:skin" -> "pilot_arm_right:skin").</summary>
  static string Crewed(string list, string crew) => crew == "" ? list
    : string.Join(",", list.Split(',').Select(w => w.Trim()).Where(w => w != "").Select(w => int.TryParse(w.Split(':')[0], out _) ? w : crew + w));

  /// <summary>The unit's bones a piece hides (part.json "hide_bones"), shrunk to nothing now and after each frame's
  /// animation (Late), back when it comes off.</summary>
  static string Shrink(Mounted m)
  {
    if (m.Pack.HideBones.Length == 0)
    {
      return "";
    }
    var found = new List<string>();
    foreach (var name in m.Pack.HideBones)
    {
      if (Find(m.Model, name) is { } t && m.Shrunk.All(x => x.Bone != t))
      {
        m.Shrunk.Add((t, t.localScale));
        t.localScale = Vector3.zero;
        found.Add(t.name);
      }
    }
    return $"; hid bones {(found.Count > 0 ? string.Join(", ", found) : "none found")}";
  }

  /// <summary>After the animation each frame (Plugin.LateUpdate): hidden bones stay shrunk.</summary>
  internal static void Late()
  {
    foreach (var m in List)
    {
      foreach (var (t, _) in m.Shrunk)
      {
        if (t != null && !t.WasCollected && t.localScale != Vector3.zero)
        {
          t.localScale = Vector3.zero;
        }
      }
    }
  }

  /// <summary>A piece on a clicked spot (0.4.0): the bone it rides, where on it (metres in the bone's axes) and the
  /// surface's turn there (the bone's axes; its +Z out of the surface).</summary>
  internal static string AddAt(Pack pack, string boneName, Vector3 at, Quaternion rot, string paintAs = "")
  {
    var model = Model ?? throw new InvalidOperationException("no Painter model on show");
    Skeleton();
    var bone = Find(model, boneName) ?? throw new InvalidOperationException("no bone " + boneName + " on " + model.name);
    var names = TypeNames();
    if (names.Length == 0)
    {
      throw new NotReadyException();
    }
    var m = Create(pack, model, bone, Custom, paintAs, names);
    SetSpot(m, bone, at, rot);
    Place(m);
    List.Add(m);
    return $"mounted {pack.Id} on {bone.name} (clicked spot) at {FormattableString.Invariant($"({at.x:F3}, {at.y:F3}, {at.z:F3})")} in the bone's axes";
  }

  /// <summary>
  /// A piece on a clicked spot hides the body part it replaces and is sized on it, as on its usual mount, while it sits
  /// near that part; a helmet put on the belt leaves the head as it is. Dec 30 (imperial555551 on Nexus: Click to place a
  /// pauldron, then show another model of the squad: the stock pad was back, through the custom one): AddAt never hid
  /// anything, so every time a clicked piece was put on again (another model, a colour, a restart) the part came back,
  /// in battles too (their recipes take the Painter's rules).
  /// </summary>
  internal static string Cover(Mounted m)
  {
    var pack = m.Pack;
    if (!m.Custom || pack.Replaces == "" || pack.Skin != null || m.Model is not { } model
      || !Table.TryGetValue(pack.Mount, out var spec) || BoneOf(model, spec.Bone) is not { } bone)
    {
      return "";
    }
    var (away, reach, on) = InDefaultPose(model, () =>
    {
      var (frame, surface, _, found) = LocateWhole(pack, model, bone);
      var centre = bone.position + bone.rotation * frame * surface;
      var here = m.Bone.position + m.Bone.rotation * m.Frame * (m.Surface + m.Offset);
      return (Vector3.Distance(centre, here), Math.Max(0.3f, _fitSize.magnitude / 2f), found);
    });
    m.Fit = FitOf(pack, _fitSize);
    // Nothing hidden: the Painter's model data isn't the unit's yet. The rule stays, Replace makes it again.
    var far = Hide.RuleOf(pack.Id) is { Count: > 0 } && away > reach;
    if (far)
    {
      Hide.Clear(pack.Id, model);
    }
    Place(m);
    return FormattableString.Invariant($"; {away:0.00} m from the part it replaces (near: {reach:0.00} m): ") + (far ? "that part stays" : "over " + on);
  }

  /// <summary>Moves a piece onto a clicked spot (Place puts it there).</summary>
  internal static void SetSpot(Mounted m, Transform bone, Vector3 at, Quaternion rot)
  {
    m.Rest = false;
    m.MountName = Custom;
    m.Bone = bone;
    m.Frame = rot;
    m.Surface = Quaternion.Inverse(rot) * at;
    m.Face = Quaternion.Inverse(SitOf(m.Pack, out _));
  }

  /// <summary>Where a mount would put a piece on the model on show, as the bone and the spot in its axes (the bone
  /// view's marks of a piece's usual places). Null when the unit lacks the bone.</summary>
  internal static (Transform Bone, Vector3 At)? SpotOf(Pack pack, string mountName)
  {
    var model = Model;
    if (model == null || !Table.TryGetValue(mountName, out var spec) || BoneOf(model, spec.Bone) is not { } bone)
    {
      return null;
    }
    if (pack.Replaces != "")
    {
      // a whole helmet: its mark at the bone (measuring it would hide the game's helmet)
      return (bone, Vector3.zero);
    }
    var face = FaceOf(pack, mountName);
    var (frame, surface, _, _) = InDefaultPose(model, () => Locate(pack, model, spec, bone, face));
    return (bone, frame * surface);
  }

  /// <summary>A mount's spot on the posed body: the unit's axes as the bone carries them, and the origin found on the
  /// surface in those axes (SurfaceFrom).</summary>
  static (Quaternion Frame, Vector3 Surface, string How, string On) Locate(Pack pack, Transform model, Spec spec, Transform bone, Quaternion face)
  {
    var upper = !(spec.Bone.Contains("leg") || spec.Bone.Contains("knee") || spec.Bone.StartsWith("Hip"));
    var local = FrameOf(model, bone, upper, out var how);
    var frame = bone.rotation * local;
    var origin = bone.position;
    if (spec.Toward != "" && Find(model, spec.Toward) is { } toward)
    {
      origin = Vector3.Lerp(bone.position, toward.position, spec.Along);
    }
    var surface = Quaternion.Inverse(frame) * (origin - bone.position)
      + SurfaceFrom(model, bone, origin, frame, spec.Dir, spec.Radius, spec.Reach, spec.Weights, Footprint(pack, face, spec.Dir), out var on);
    return (local, surface, how, on);
  }

  /// <summary>The piece replaces a head, helmet or hood (part names; numbers count as not).</summary>
  internal static bool InHeadsPlace(Pack pack) => (pack.Replaces + "," + pack.ReplacesAlso).Split(',')
    .Select(x => x.Trim().Split(':')[0].ToLowerInvariant())
    .Any(n => n.Contains("head") || n.Contains("helmet") || n.Contains("hood"));

  /// <summary>A piece that replaces a body part (a whole helmet): that part's own triangles are hidden and the piece's
  /// origin goes to their centre, in the unit's axes as the bone carries them.</summary>
  static (Quaternion Frame, Vector3 Surface, string How, string On) LocateWhole(Pack pack, Transform model, Transform bone, bool rest = false)
  {
    var local = HeadAtRest(model, bone, FrameOf(model, bone, true, out var how), ref how);
    if (rest && IsPad(bone) && PadAtRest(model, bone) is { } pad)
    {
      how = FormattableString.Invariant($"facing from the rest pose ({Quaternion.Angle(local, pad):F1} deg from the shoulders' in this pose)");
      local = pad;
    }
    var parts = Hide.PartsOf(pack.Replaces);
    _fitSize = Vector3.zero;
    if (parts.Count == 0)
    {
      return (local, Vector3.zero, how, $"no body part {pack.Replaces} on this unit: at the bone");
    }
    var also = pack.ReplacesAlso != "" ? Hide.PartsOf(pack.ReplacesAlso) : new List<int>();
    // A built-in toggle only takes something away (the Chaplain's hood): Rem-Forge's helmet stays on with it (Dec 20).
    // A part toggle (the Chaplain's wing, the Company Master's wings, emblem, cloak): islands three quarters hidden go
    // whole (no floating leftovers). Not the hood (a texture box of its own).
    var islands = GameParts.IsToggle(pack.Id) && pack.ReplacesUv == null ? 0.75f : 0f;
    // Rem-Forge's helmet goes off only for a piece in the head's place (Dec 21, Andreas: with the SM2 pad on "the head
    // still disappears": the pad muted the Mark VII, whose own head Rem-Forge had already taken away).
    var mute = !GameParts.IsToggle(pack.Id) && InHeadsPlace(pack);
    var note = Hide.Apply(model, parts.Concat(also), pack.Id, Hide.MatsOf(pack.Replaces + "," + pack.ReplacesAlso), pack.ReplacesUv, mute: mute, islands: islands);
    var axes = bone.rotation * local;
    var (on, centre, size) = Hide.PlaceOf(pack.Id, parts, axes, model);
    var surface = Quaternion.Inverse(axes) * (centre - bone.position);
    // Dec 30: the Company Master's shoulder_left holds more than his pad (1.9 m wide), the Chief Librarian's
    // shoulder_right too: the pad's own shell then gives size and centre.
    if (rest && IsPad(bone) && pack.Fits is { } f && (size.x > f.x * PadTooBig || size.z > f.z * PadTooBig) && PadShell(model, bone, local) is { } shell)
    {
      note += FormattableString.Invariant($", {size.x:0.00} x {size.z:0.00} m is more than a pad: measured on its shell");
      (surface, size) = shell;
    }
    _fitSize = size;
    var names = Scene?._archetype?.BodyPartMapping;
    string Name(int k) => names != null && k >= 0 && k < names.Length ? names[k] : k.ToString();
    LastFit = FormattableString.Invariant($"{pack.Id} on {Name(on)}: {size.x:0.000} x {size.y:0.000} x {size.z:0.000} m");
    return (local, surface, how, $"the hidden {Name(on)} ({note}); size {LastFit}");
  }

  static Vector3 _fitSize;

  /// <summary>
  /// Dec 20 (Andreas: the Warsuit pilot helmet "has a default turn built in" and faced off to one side under the hood):
  /// the shoulders give the body's facing, but in the default pose the head is turned (the Intercessor's idle: 23.5 deg)
  /// and a piece on the head keeps that turn for good. A piece on the head (or a joint under it) faces the way the body
  /// faces when the head sits at rest on the chest (the skins' bindposes), as the skinned hood does.
  /// </summary>
  static Quaternion HeadAtRest(Transform model, Transform bone, Quaternion local, ref string how)
  {
    var head = Find(model, "head_JNT");
    var chest = Find(model, "spline03_JNT");
    if (head == null || chest == null || bone.Pointer != head.Pointer && !bone.IsChildOf(head) || RestIn(model, head, chest) is not { } rest)
    {
      return local;
    }
    var facing = bone.rotation * local;
    var headAtRest = chest.rotation * rest.rotation;
    var turned = Quaternion.Inverse(bone.rotation) * head.rotation * (Quaternion.Inverse(headAtRest) * facing);
    how += FormattableString.Invariant($", the head's own turn ({Quaternion.Angle(local, turned):F1} deg) taken out");
    return turned;
  }

  const float PadTooBig = 1.35f;

  /// <summary>Centre and size (5th to 95th percentile, as Hide.PlaceOf) of the armour that rides a pad's bone alone, in the
  /// given axes from the bone; null when there is too little of it.</summary>
  static (Vector3 Centre, Vector3 Size)? PadShell(Transform model, Transform bone, Quaternion local)
  {
    var back = Quaternion.Inverse(local);
    var pts = Hide.ShellOf(model, bone).Select(p => back * Vector3.Scale(p, bone.lossyScale)).ToArray();
    if (pts.Length < 50)
    {
      return null;
    }
    (float Mid, float Span) Of(Func<Vector3, float> f)
    {
      var k = pts.Select(f).OrderBy(x => x).ToArray();
      float lo = k[(int)(k.Length * 0.05f)], hi = k[Math.Min(k.Length - 1, (int)(k.Length * 0.95f))];
      return ((lo + hi) / 2f, hi - lo);
    }
    var (x, y, z) = (Of(v => v.x), Of(v => v.y), Of(v => v.z));
    return (new Vector3(x.Mid, y.Mid, z.Mid), new Vector3(x.Span, y.Span, z.Span));
  }

  /// <summary>Space Marine 2 models its pads with the arms stretched out, Dawn of War IV with the arms lowered: an SM2 pad
  /// lay on the shoulder with its outer side up. 37 degrees: the roll at which the SM2 pads' sizes match the
  /// Intercessor's own pad (32 to 42 on the plain ones; Andreas had turned his by hand by 40).</summary>
  const float Sm2PadRoll = 37f;

  static Quaternion PadRoll(Pack pack, string mountName) => !pack.Id.StartsWith("sm2-pad-", StringComparison.Ordinal) ? Quaternion.identity
    : Quaternion.Euler(0, 0, mountName == "pauldron-r" ? -Sm2PadRoll : mountName == "pauldron-l" ? Sm2PadRoll : 0f);

  static bool IsPad(Transform bone) => bone.name.Contains("shoulderpauldron", StringComparison.OrdinalIgnoreCase);

  /// <summary>
  /// Dec 30 (the Deathwatch Inquisition pad sat crooked; every SM2 pad did, mostly for want of PadRoll): the pads' joints
  /// are turned in the default pose (rifle in hand; 7 and 15 deg on the Intercessor), and a pad facing as the body does
  /// there keeps that turn for good. As HeadAtRest,
  /// but from the skin alone: the unit's axes in the bone's own, from its bindpose. The skin's space needn't be upright
  /// (Dec 14: 103 deg), so its up and right are the axes nearest to hip-to-chest and left-to-right pad.
  /// Null when no skin has the four joints.
  /// </summary>
  internal static Quaternion? PadAtRest(Transform model, Transform bone)
  {
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), true))
    {
      var r = c.Cast<SkinnedMeshRenderer>();
      var bones = r.bones;
      var binds = r.sharedMesh != null ? r.sharedMesh.bindposes : null;
      if (bones == null || binds == null || binds.Length != bones.Length)
      {
        continue;
      }
      Matrix4x4? own = null;
      Vector3? left = null, right = null, hip = null, chest = null;
      for (var i = 0; i < bones.Length; i++)
      {
        if (bones[i] == null || Unset(binds[i]))
        {
          continue;
        }
        if (bones[i].Pointer == bone.Pointer)
        {
          own = binds[i];
        }
        Vector3 At() => binds[i].inverse.GetColumn(3);
        switch (bones[i].name)
        {
          case "L_shoulderpauldron_JNT": left = At(); break;
          case "R_shoulderpauldron_JNT": right = At(); break;
          case "Hip_JNT": hip = At(); break;
          case "spline03_JNT": chest = At(); break;
        }
      }
      if (own is not { } bind || left is not { } l || right is not { } rr || hip is not { } h || chest is not { } ch || bind.determinant <= 0)
      {
        continue;
      }
      var up = Axis(ch - h);
      var side = Axis(rr - l);
      if (Math.Abs(Vector3.Dot(up, side)) > 0.5f)
      {
        continue;
      }
      return Quaternion.LookRotation(bind.MultiplyVector(Vector3.Cross(side, up)), bind.MultiplyVector(up));
    }
    return null;
  }

  /// <summary>The axis (either way) a direction is nearest to.</summary>
  static Vector3 Axis(Vector3 v)
  {
    var (x, y, z) = (Math.Abs(v.x), Math.Abs(v.y), Math.Abs(v.z));
    return x >= y && x >= z ? new Vector3(Math.Sign(v.x), 0, 0) : y >= z ? new Vector3(0, Math.Sign(v.y), 0) : new Vector3(0, 0, Math.Sign(v.z));
  }

  /// <summary>The size of the part the last whole helmet replaced (dev bridge: a pack's "fits_m" is measured with it).</summary>
  internal static string LastFit = "";

  /// <summary>How much a whole helmet is sized on the part it replaces (its "fits_m" against that part's size, left-right
  /// and front-back: the height runs into the neck), within 0.75 to 1.6; 1 without "fits_m".</summary>
  static float FitOf(Pack pack, Vector3 size)
  {
    if (pack.Fits is not { } f || size.x < 0.02f || size.z < 0.02f)
    {
      return 1f;
    }
    return Math.Clamp((size.x / f.x + size.z / f.z) / 2f, 0.75f, 1.6f);
  }

  /// <summary>Per material type (or its family, the name without its number): the types to use in its place, first
  /// one the army has wins. Necrons have no painted metal, glass, skin or cloth (their warrior's head: bronze_2 36%,
  /// metal_1 29%, metal_2 18%); Skitarii have no rubber, hair, eyes, teeth, flesh or misc.</summary>
  static readonly Dictionary<string, string[]> StandIns = new()
  {
    ["painted_metal_1"] = new[] { "metal_1" },
    ["painted_metal_2"] = new[] { "bronze_2", "metal_2" },
    ["painted_metal_3"] = new[] { "metal_2" },
    ["painted_metal_4"] = new[] { "metal_3" },
    ["painted_metal_5"] = new[] { "bronze_1", "metal_4" },
    ["painted_metal"] = new[] { "metal_1" },
    ["glass"] = new[] { "glass_1", "energy_1", "crystal_1" },
    ["eyes"] = new[] { "glass_1", "energy_1" },
    ["crystal"] = new[] { "glass_1", "energy_1" },
    ["energy"] = new[] { "glass_1", "crystal_1" },
    ["rubber"] = new[] { "rubber_1", "cable_1", "leather_1", "gun_metal_1" },
    ["cable"] = new[] { "rubber_1", "leather_1", "metal_1" },
    ["leather"] = new[] { "leather_1", "rubber_1", "cable_1" },
    ["cloth"] = new[] { "cloth_1", "leather_1", "cable_1" },
    ["rope"] = new[] { "cloth_1", "leather_1", "cable_1" },
    ["hair"] = new[] { "leather_2", "cloth_2", "cable_1" },
    ["skin"] = new[] { "skin", "metal_1" },
    ["flesh"] = new[] { "skin", "metal_1" },
    ["teeth"] = new[] { "skin", "metal_1" },
    ["wood"] = new[] { "leather_1", "cable_1" },
    ["parchment"] = new[] { "cloth_1", "metal_1" },
    ["wax"] = new[] { "cloth_1", "metal_1" },
    ["bronze"] = new[] { "metal_2", "painted_metal_2" },
    ["silver"] = new[] { "metal_1" },
    ["gun_metal"] = new[] { "metal_3", "metal_1" },
  };

  /// <summary>The unit's own type for a piece's material type it doesn't have: the same family's first number
  /// ("painted_metal_5" -> "painted_metal_1"), else StandIns; null when none of them is there either.</summary>
  internal static string? StandIn(string name, string[] names)
  {
    var cut = name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
    var family = cut.EndsWith('_') ? cut[..^1] : name;
    if (family != name)
    {
      var same = names.FirstOrDefault(n => n == family + "_1") ?? names.FirstOrDefault(n => n.StartsWith(family + "_", StringComparison.Ordinal)
        && n.Length > family.Length + 1 && n[(family.Length + 1)..].All(char.IsDigit));
      if (same != null)
      {
        return same;
      }
    }
    foreach (var key in new[] { name, family })
    {
      if (StandIns.TryGetValue(key, out var alts) && alts.FirstOrDefault(a => Array.IndexOf(names, a) >= 0) is { } a)
      {
        return a;
      }
    }
    return null;
  }

  /// <summary>Dec 23 (Andreas, droid heads on Necrons: "B2 and all droids need more zones"; one style covered the shell,
  /// the face and the neck rod): StandIn sends several of a piece's zones to one type of the army (a Necron has no
  /// painted metal: painted_metal_1 took metal_1, which the piece's bare metal_1 already had). "on" (default): a zone
  /// whose stand-in another zone of the piece already took gets a type of its own, one the unit on show wears that no
  /// zone of the piece has (same family as its stand-in first: metal, bronze, gun metal, cable, rubber, leather, cloth;
  /// never glass, energy or skin), while there is one. "off": as 0.4.4. Dev bridge "spread on|off" (mount again after).</summary>
  internal static string SpreadMode = "on";

  static readonly string[] SpreadFamilies = { "metal", "bronze", "gun_metal", "painted_metal", "cable", "rubber", "leather", "cloth" };

  static string FamilyOf(string name)
  {
    var cut = name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
    return cut.EndsWith('_') ? cut[..^1] : name;
  }

  /// <summary>The piece's zones that went to a stand-in (stood, in pack order: the first keeps a shared stand-in) spread
  /// over the unit's free types (SpreadMode). Changes remap in place.</summary>
  static void Spread(Pack pack, string[] names, Dictionary<string, string> remap, List<string> stood)
  {
    var used = PartNumbers.Used();
    var taken = new HashSet<string>();
    foreach (var mat in pack.Materials)
    {
      var now = remap.TryGetValue(mat, out var to) ? to : mat;
      if (now != "" && !stood.Contains(mat))
      {
        taken.Add(now);
      }
    }
    var free = Enumerable.Range(0, Math.Min(names.Length, used.Length))
      .Where(k => used[k] != 0 && names[k] is { Length: > 0 } n && !taken.Contains(n) && SpreadFamilies.Contains(FamilyOf(n)))
      .Select(k => names[k]).ToList();
    foreach (var mat in stood)
    {
      var s = remap[mat];
      if (taken.Add(s))
      {
        free.Remove(s);
        continue;
      }
      var pick = free.FirstOrDefault(n => FamilyOf(n) == FamilyOf(s)) ?? free.FirstOrDefault();
      if (pick == null)
      {
        continue;
      }
      remap[mat] = pick;
      taken.Add(pick);
      free.Remove(pick);
    }
  }

  /// <summary>The piece being put on (from Create until Picks.Put is done with it) and what is being done to it.</summary>
  internal static Mounted? Making;
  internal static string Step = "";

  /// <summary>Dec 26: putting a piece on failed half way: what was made of it goes and what it hid comes back, so the
  /// unit keeps its own head instead of an empty collar.</summary>
  internal static void Undo()
  {
    var m = Making;
    Making = null;
    if (m == null)
    {
      return;
    }
    try
    {
      Remove(m);
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning($"Armoury: {m.Pack.Id}: taking the unfinished piece off: {e}");
    }
  }

  /// <summary>The unit's body: its first skin drawn with the game's unit shader. On the Gunwagon the first skin is the
  /// treads (Dec 26: Buzzsnap's pieces copied their scrolling shader and stayed plain grey); the first skin when none is.</summary>
  internal static SkinnedMeshRenderer? BodyOf(Transform? model)
  {
    if (model == null || model.WasCollected)
    {
      return null;
    }
    SkinnedMeshRenderer? first = null;
    foreach (var r in model.GetComponentsInChildren<SkinnedMeshRenderer>())
    {
      if (r.name.StartsWith("Armoury_"))
      {
        continue;
      }
      first ??= r;
      if (r.sharedMaterial is { } mat && mat.shader is { } sh && sh.name == "DoW/Models")
      {
        return r;
      }
    }
    return first;
  }

  /// <summary>The piece's object with its meshes and a copy of the body's material, not yet placed.</summary>
  static Mounted Create(Pack pack, Transform model, Transform bone, string mountName, string paintAs, string[] names)
  {
    var m = new Mounted { Pack = pack, MountName = mountName, Bone = bone, Model = model, TypeNames = names, PaintAs = paintAs };
    Making = m;
    Step = "building its mesh";
    var remap = paintAs != "" ? Paints.Split(paintAs, paintAs.Contains('=') ? Colourable(pack) : Unpainted(pack)) : new Dictionary<string, string>();
    // Cloth the player left on "auto" takes a layer of the scheme (Andreas, Dec 16): PartNumbers.LinkCloth.
    PartNumbers.LinkCloth(m, remap);
    PartNumbers.LikePart(m, remap);
    // Dec 23: a material type the unit's army doesn't have (a droid head's painted metal on a Necron) takes the nearest
    // one it has (StandIn) instead of the library's first. Only on armies without "misc" (Skitarii, Necrons): where the
    // library has it, unknown names keep going to misc as before, so no piece made so far changes colour.
    var stood = new List<string>();
    foreach (var mat in Array.IndexOf(names, "misc") < 0 ? pack.Materials : Array.Empty<string>())
    {
      var now = remap.TryGetValue(mat, out var to) ? to : mat;
      if (now != "" && Array.IndexOf(names, now) < 0 && StandIn(now, names) is { } s)
      {
        remap[mat] = s;
        stood.Add(mat);
      }
    }
    if (stood.Count > 0 && SpreadMode == "on")
    {
      Spread(pack, names, remap, stood);
    }
    m.Remap = remap.Count > 0 ? remap : null;
    (m.RenderMesh, m.BakeMesh, m.TrianglesPerType) = pack.Meshes(names, m.Remap);
    m.Owned.Add(m.RenderMesh);
    m.Owned.Add(m.BakeMesh);
    m.Go = new GameObject("Armoury_" + pack.Id);
    m.Go.layer = bone.gameObject.layer;
    if (pack.Skin != null)
    {
      m.Renderer = m.Go.AddComponent<SkinnedMeshRenderer>();
    }
    else
    {
      m.Go.AddComponent<MeshFilter>().sharedMesh = m.RenderMesh;
      m.Renderer = m.Go.AddComponent<MeshRenderer>();
    }
    var body = BodyOf(model);
    LightLike(m.Renderer, body);
    // The body's own material, copied, with the piece's base textures: the game's shader draws it like the unit.
    m.Look = body != null && body.sharedMaterial != null ? new Material(body.sharedMaterial) : new Material(Shader.Find("HDRP/Lit"));
    m.Look.name = "Armoury_" + pack.Id;
    // The piece's own textures, shared by its mounts (Pack.BaseTextures): not in Owned.
    var (baseColor, mask, normal) = pack.BaseTextures();
    m.Owned.Add(m.Look);
    m.Look.SetTexture("_BaseColorMap", baseColor);
    m.Look.SetTexture("_MaskMap", mask);
    m.Look.SetTexture("_NormalMap", normal);
    m.Renderer.sharedMaterial = m.Look;
    // Dec 22: plume and fur cards (a cutout pack's second submesh) draw only where their alpha says (Cutout).
    Cutout.Make(m);
    Cutout.Sync(m);
    return m;
  }

  /// <summary>
  /// Dec 24 (SW.RC: SM2 helmets darker and flatter than the stock helmet on the Space Wolves scheme; the Armoury's DoW4
  /// helmets too): a renderer the Armoury makes takes the body's lighting settings. The Painter lights its units on a
  /// rendering layer of their own (512 on the Intercessor, bridge "rprops"); a new renderer sits on layer 1, which the
  /// Painter's key lights leave out, so pieces got the scene's ambient light only. Dev bridge "lookfix off": as before.
  /// </summary>
  internal static void LightLike(Renderer r, Renderer? like)
  {
    if (like == null || like.WasCollected)
    {
      return;
    }
    if (!LookFix)
    {
      r.renderingLayerMask = 1;
      return;
    }
    r.renderingLayerMask = like.renderingLayerMask;
    r.lightProbeUsage = like.lightProbeUsage;
    r.reflectionProbeUsage = like.reflectionProbeUsage;
    r.probeAnchor = like.probeAnchor;
    r.receiveShadows = like.receiveShadows;
  }

  /// <summary>Dev bridge "lookfix on|off": LightLike and WearMatch (on), or the look before Dec 24 (off).</summary>
  internal static bool LookFix = true;

  /// <summary>The body's own facing near the mount, in the bone's space: the line between a left and a right bone (the
  /// shoulders for the torso and head, the legs for the belt and legs) gives its right, the unit gives up. A twisted
  /// aiming torso turns the backpack with it (Dec 14: searching along the unit's facing hit it 5-14 cm off its middle;
  /// the bind pose gave a 103 deg turn, wrong). Without such a pair: the unit's facing.</summary>
  static Quaternion FrameOf(Transform model, Transform bone, bool upper, out string how)
  {
    var (l, r) = upper ? Shoulders(model) : (Find(model, "L_leg_JNT"), Find(model, "R_leg_JNT"));
    var up = model.up;
    if (l != null && r != null)
    {
      var right = Vector3.ProjectOnPlane(r.position - l.position, up);
      if (right.sqrMagnitude > 1e-4f)
      {
        if (Vector3.Dot(right, model.right) < 0)
        {
          right = -right;
        }
        var forward = Vector3.Cross(right.normalized, up);
        how = $"facing from {l.name}/{r.name}";
        return Quaternion.Inverse(bone.rotation) * Quaternion.LookRotation(forward, up);
      }
    }
    how = "facing of the unit (no left/right bones found)";
    return Quaternion.Inverse(bone.rotation) * model.rotation;
  }

  /// <summary>The first left/right pair of shoulder-ish bones: clavicle, shoulder, upper arm, arm.</summary>
  static (Transform? L, Transform? R) Shoulders(Transform model)
  {
    var all = new List<Transform>();
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<Transform>(), true))
    {
      all.Add(c.Cast<Transform>());
    }
    foreach (var word in new[] { "clav", "shoulder", "upperarm", "arm" })
    {
      foreach (var t in all)
      {
        var n = t.name;
        if (n.Length > 2 && (n.StartsWith("L_") || n.StartsWith("l_")) && n.ToLowerInvariant().Contains(word))
        {
          var twin = all.FirstOrDefault(o => o.name == (n[0] == 'L' ? "R" : "r") + n.Substring(1));
          if (twin != null)
          {
            return (t, twin);
          }
        }
      }
    }
    return (null, null);
  }

  /// <summary>Puts the piece at the bone + surface + offset, turned as the bone's frame plus Turn; parented to the bone.</summary>
  internal static void Place(Mounted m)
  {
    if (m.Pack.Skin != null)
    {
      // rides the unit's bones (Skin); Size, Move and Turn change its bindposes
      if (m.SkinBinds != null && m.RenderMesh != null)
      {
        m.RenderMesh.bindposes = SkinSized(m);
      }
      return;
    }
    var unit = m.Bone.rotation * m.Frame;
    m.Go.transform.SetParent(null, false);
    m.Go.transform.position = m.Bone.position + unit * (m.Surface + m.Offset);
    m.Go.transform.rotation = unit * m.Face * Quaternion.Euler(m.Turn);
    var size = m.Scale * m.Fit;
    m.Go.transform.localScale = new Vector3(m.Mirror ? -size : size, size, size);
    // keeps the world position, turn and size in metres whatever the bone's own
    m.Go.transform.SetParent(m.Bone, true);
    if (m.Pack.Hides != null)
    {
      m.HideNote = Hide.Footprint(m);
    }
    if (m.Pack.Conform)
    {
      Conform(m);
    }
  }

  /// <summary>
  /// Bends a piece built flat (part.json "conform") to the armour under it (Dec 16, Andreas: the chest wings "is not
  /// curved, so it doesn't really shape to the power armor"): over a grid on the piece's footprint, rays from 6 cm in
  /// front of its back straight in (along its -Z) find the unit's surface, in the default pose; each vertex moves along
  /// Z by the surface's height there less its height at the piece's origin, and its normal and tangent turn with the
  /// surface. Spots without a surface within 12 cm take their neighbours' height. The unit's triangles the piece hides
  /// (Hide) don't count. Built from the pack's mesh each time, so moves don't add up.
  /// </summary>
  internal static void Conform(Mounted m)
  {
    const int nx = 17, ny = 9;
    const float front = 0.06f, depth = 0.18f;
    var t = m.Go.transform;
    var b = m.Pack.Bounds;
    var h = new float[nx, ny];
    var ok = new bool[nx, ny];
    var h0 = float.NaN;
    var found = 0;
    InDefaultPose(m.Model, () =>
    {
      var meshes = Posed.Read(m.Model);
      var inward = t.TransformDirection(Vector3.back).normalized;
      float? Height(float x, float y)
      {
        var o = t.TransformPoint(new Vector3(x, y, front));
        var hit = Posed.Raycast(meshes, o, inward);
        return hit != null && hit.Dist <= depth ? t.InverseTransformPoint(hit.Point).z : null;
      }
      for (var i = 0; i < nx; i++)
      {
        for (var j = 0; j < ny; j++)
        {
          if (Height(Mathf.Lerp(b.min.x, b.max.x, i / (nx - 1f)), Mathf.Lerp(b.min.y, b.max.y, j / (ny - 1f))) is { } z)
          {
            h[i, j] = z;
            ok[i, j] = true;
            found++;
          }
        }
      }
      h0 = Height(0, 0) ?? float.NaN;
      return 0;
    });
    if (found == 0)
    {
      m.Bent = null;
      m.ConformNote = "no surface under it: left flat";
      return;
    }
    // Holes take the nearest found height, then two smoothing passes.
    for (var i = 0; i < nx; i++)
    {
      for (var j = 0; j < ny; j++)
      {
        if (ok[i, j])
        {
          continue;
        }
        var best = float.MaxValue;
        for (var a = 0; a < nx; a++)
        {
          for (var c = 0; c < ny; c++)
          {
            var d = (a - i) * (a - i) + (c - j) * (c - j);
            if (ok[a, c] && d < best)
            {
              best = d;
              h[i, j] = h[a, c];
            }
          }
        }
      }
    }
    for (var pass = 0; pass < 2; pass++)
    {
      var s = (float[,])h.Clone();
      for (var i = 0; i < nx; i++)
      {
        for (var j = 0; j < ny; j++)
        {
          float sum = 0, n = 0;
          for (var a = Math.Max(0, i - 1); a <= Math.Min(nx - 1, i + 1); a++)
          {
            for (var c = Math.Max(0, j - 1); c <= Math.Min(ny - 1, j + 1); c++)
            {
              sum += h[a, c];
              n++;
            }
          }
          s[i, j] = sum / n;
        }
      }
      h = s;
    }
    float At(float x, float y)
    {
      var fx = Math.Clamp((x - b.min.x) / Math.Max(b.size.x, 1e-6f) * (nx - 1), 0, nx - 1.001f);
      var fy = Math.Clamp((y - b.min.y) / Math.Max(b.size.y, 1e-6f) * (ny - 1), 0, ny - 1.001f);
      int i = (int)fx, j = (int)fy;
      float u = fx - i, v = fy - j;
      return (h[i, j] * (1 - u) + h[i + 1, j] * u) * (1 - v) + (h[i, j + 1] * (1 - u) + h[i + 1, j + 1] * u) * v;
    }
    var zero = float.IsNaN(h0) ? At(0, 0) : h0;
    float Dz(float x, float y) => Math.Clamp(At(x, y) - zero, -0.12f, 0.05f);
    var mesh = m.Pack.Lod0;
    var count = mesh.Vertices;
    var pos = new Vector3[count];
    var nrm = new Vector3[count];
    var tan = new Vector4[count];
    var w = m.Pack.FlipsW ? -1f : 1f;
    const float e = 0.005f;
    for (var i = 0; i < count; i++)
    {
      var p = new Vector3(mesh.Pos[i * 3], mesh.Pos[i * 3 + 1], mesh.Pos[i * 3 + 2]);
      var dz = Dz(p.x, p.y);
      pos[i] = new Vector3(p.x, p.y, p.z + dz);
      var gx = (Dz(p.x + e, p.y) - Dz(p.x - e, p.y)) / (2 * e);
      var gy = (Dz(p.x, p.y + e) - Dz(p.x, p.y - e)) / (2 * e);
      var turn = Quaternion.FromToRotation(Vector3.forward, new Vector3(-gx, -gy, 1).normalized);
      nrm[i] = turn * new Vector3(mesh.Normal[i * 3], mesh.Normal[i * 3 + 1], mesh.Normal[i * 3 + 2]);
      var tv = turn * new Vector3(mesh.Tangent[i * 4], mesh.Tangent[i * 4 + 1], mesh.Tangent[i * 4 + 2]);
      tan[i] = new Vector4(tv.x, tv.y, tv.z, mesh.Tangent[i * 4 + 3] * w);
    }
    m.RenderMesh.vertices = pos;
    m.RenderMesh.normals = nrm;
    m.RenderMesh.tangents = tan;
    m.RenderMesh.RecalculateBounds();
    m.Bent = pos;
    m.MeshVersion++;
    m.ConformNote = FormattableString.Invariant($"bent to the armour: {found} of {nx * ny} spots found, {(At(b.min.x, 0) - zero) * 100:0.0} / {(At(b.max.x, 0) - zero) * 100:0.0} cm at its sides");
  }

  /// <summary>The axes the surface search works in, from the mount's direction: dir, a level sideways axis square to
  /// it, and the band axis square to both (up for a level dir).</summary>
  static (Vector3 Dir, Vector3 Side, Vector3 Band) Axes(Vector3 dir)
  {
    dir = dir.normalized;
    // Sideways is level and square to dir (Dec 15: the thigh's slanted dir took +Z, not square to it, which slid the
    // centre along the leg).
    var side = Vector3.Cross(Vector3.up, dir);
    side = side.sqrMagnitude > 1e-4f ? side.normalized : new Vector3(1, 0, 0);
    return (dir, side, Vector3.Cross(dir, side).normalized);
  }

  /// <summary>The piece's outline seen along the mount's direction: its extent sideways and along the band axis
  /// (Axes), from its origin, turned as it will sit (Face). A seal hangs below its origin, a crest stands above.</summary>
  static (float S0, float S1, float B0, float B1) Footprint(Pack pack, Quaternion face, Vector3 dir)
  {
    var (_, side, band) = Axes(dir);
    var pos = pack.Lod0.Pos;
    float s0 = 0, s1 = 0, b0 = 0, b1 = 0;
    for (var i = 0; i + 2 < pos.Length; i += 3)
    {
      var v = face * new Vector3(pos[i], pos[i + 1], pos[i + 2]);
      var s = Vector3.Dot(v, side);
      var b = Vector3.Dot(v, band);
      s0 = Math.Min(s0, s);
      s1 = Math.Max(s1, s);
      b0 = Math.Min(b0, b);
      b1 = Math.Max(b1, b);
    }
    return (s0, s1, b0, b1);
  }

  readonly record struct Pt(float Along, float Side, float Band);

  /// <summary>Where the piece's origin goes, in the unit's axes: on the posed body surface,
  /// furthest along dir, centred sideways on what sticks out there (the backpack, not the bone, which a twisted
  /// aiming pose moves off the middle: 14 cm on the Intercessor, Dec 14). The slab is the height band (radius) around
  /// the search centre; sideways it reaches the mount's reach. The result is an offset from the search centre.
  /// Dec 15 (Andreas: "can you fix these sort of mounts?"): when what doesn't follow the bone (arms, a held weapon)
  /// covers the piece's outline in front of that spot, the piece moves to the nearest spot on the same body where
  /// little covers it (the Intercessor's chest seal sat behind its arms and bolt rifle in the Painter's pose).</summary>
  static Vector3 SurfaceFrom(Transform model, Transform bone, Vector3 origin, Quaternion frame, Vector3 dirIn, float radius, float reach, Weigh weights,
    (float S0, float S1, float B0, float B1) foot, out string on)
  {
    on = "every vertex near the bone";
    var (dir, side, band) = Axes(dirIn);
    var inv = Quaternion.Inverse(frame);
    // How far above the mount's band the search for a clear spot may go (the upper chest above crossed arms).
    const float Up = 0.24f;
    // Pieces wider than this stay where the search put them, covered or not.
    const float MoveWidth = 0.2f;
    var pts = new List<Pt>();
    var wide = new List<Pt>();
    var cover = new List<Pt>();
    var temp = new Mesh();
    try
    {
      // Only the skins that move with the mount's bone: the body and what it wears there, not the weapon held in front
      // of it (Dec 14: the chest seal landed 76 cm out, on the bolt rifle). Every skin when none lists the bone.
      var skins = new List<SkinnedMeshRenderer>();
      var withBone = new List<SkinnedMeshRenderer>();
      foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
      {
        var r = c.Cast<SkinnedMeshRenderer>();
        if (!r.enabled || r.sharedMesh == null || r.name.StartsWith("Armoury_"))
        {
          continue;
        }
        skins.Add(r);
        var bones = r.bones;
        for (var i = 0; bones != null && i < bones.Length; i++)
        {
          if (bones[i] != null && bones[i].Pointer == bone.Pointer)
          {
            withBone.Add(r);
            break;
          }
        }
      }
      // Dec 15: the Intercessor's bolt rifle and arms are in the same skin as its chest, so the chest seal still went
      // onto the rifle. The search keeps the vertices that follow the mount's bone (skin weight at least a half; at
      // least a fifth when fewer than 12 do). Every vertex only when the weights couldn't be measured: falling back
      // to them put the Assault Intercessor's knee seal 1.47 m out (its chainsword).
      var all = new List<Pt>();
      var own = new List<Pt>();
      var some = new List<Pt>();
      var ownWide = new List<Pt>();
      var measured = false;
      foreach (var r in skins)
      {
        var searched = withBone.Count == 0 || withBone.Contains(r);
        // A skin that doesn't carry the bone only covers (a weapon of its own); without weights nothing is known to cover.
        if (!searched && weights == Weigh.None)
        {
          continue;
        }
        r.BakeMesh(temp, true);
        var v = temp.vertices;
        var w = searched && withBone.Count > 0 && weights != Weigh.None ? WeightsOf(r, bone, v, weights == Weigh.Kids) : null;
        measured |= w != null;
        var rot = r.transform.rotation;
        var pos = r.transform.position;
        for (var i = 0; i < v.Length; i++)
        {
          var local = inv * (pos + rot * v[i] - origin);
          var p = new Pt(Vector3.Dot(local, dir), Vector3.Dot(local, side), Vector3.Dot(local, band));
          if (p.Along <= 0)
          {
            continue;
          }
          if (!searched || (w != null && w[i] < 0.2f))
          {
            cover.Add(p);
            continue;
          }
          if (Math.Abs(p.Side) > reach)
          {
            continue;
          }
          if (p.Band >= -radius && p.Band <= radius + Up && (w == null || w[i] >= 0.5f))
          {
            (w != null ? ownWide : wide).Add(p);
          }
          if (Math.Abs(p.Band) <= radius)
          {
            all.Add(p);
            if (w != null && w[i] >= 0.5f)
            {
              own.Add(p);
            }
            if (w != null && w[i] >= 0.2f)
            {
              some.Add(p);
            }
          }
        }
      }
      if (own.Count >= 12 || (measured && own.Count >= some.Count))
      {
        pts = own;
        wide = ownWide;
        on = $"{own.Count} vertices on {bone.name}";
      }
      else if (measured)
      {
        pts = some;
        wide = ownWide;
        on = $"{some.Count} vertices partly on {bone.name} ({own.Count} fully)";
      }
      else
      {
        pts = all;
        cover.Clear();
        on = "every vertex near the bone (weights not measured)";
      }
    }
    finally
    {
      Object.Destroy(temp);
    }
    if (pts.Count == 0)
    {
      return Vector3.zero;
    }
    var far = pts.Max(p => p.Along);
    var outer = pts.Where(p => p.Along >= far - 0.08f).ToList();
    var centre = (outer.Min(p => p.Side) + outer.Max(p => p.Side)) / 2f;
    var column = pts.Where(p => Math.Abs(p.Side - centre) <= 0.05f).ToList();
    var best = column.Count > 0 ? column.Max(p => p.Along) : far;
    // Dec 24 (SW.RC: "a red candle floats above gold/bone plates"; in game the back candles hung in the air behind the
    // Company Master's, Chief Librarian's and Assault Intercessor's backpacks): a slanted search (back-top: up and back)
    // finds the backpack's top rear edge furthest out, but the spot stayed on the search line through the bone (band 0),
    // out in the air behind a backpack whose edge sits higher than that line (inside one whose edge sits lower). It
    // takes the edge's own place along the band now. Level and upright searches keep band 0: their pieces sit as before.
    var slanted = Math.Abs(dir.y) > 0.2f && Math.Abs(dir.y) < 0.9f;
    var edge = (column.Count > 0 ? column : pts).OrderByDescending(p => p.Along).First();
    var spot = new Pt(best, centre, slanted ? edge.Band : 0f);
    if (slanted)
    {
      on += FormattableString.Invariant($"; on the edge {edge.Band * 100:F0} cm along the band from the search line");
    }
    var blocked = Covered(cover, spot, foot);
    if (blocked > 3 && foot.S1 - foot.S0 > MoveWidth)
    {
      // Dec 16: a piece as wide as the breastplate (chest plate, chest wings) is meant to sit centred on it; moved "to
      // stay in view" it went 17 cm sideways and 30 cm up to the collar. It stays; the weapon covers it in aiming poses.
      on += FormattableString.Invariant($"; {blocked} covering vertices, left centred (pieces over {MoveWidth * 100:F0} cm wide don't move)");
    }
    else if (blocked > 3 && wide.Count > 0)
    {
      // The nearest clear spot on the same body: a 2 cm grid over the band and up to Up above it, each cell's surface
      // the furthest out of its vertices, kept only on the front (no more than 8 cm behind the default spot).
      var cells = new List<(Pt C, int N, float D)>();
      for (var s = -reach; s <= reach + 1e-4f; s += 0.02f)
      {
        for (var b = -radius; b <= radius + Up + 1e-4f; b += 0.02f)
        {
          var top = float.MinValue;
          foreach (var p in wide)
          {
            if (Math.Abs(p.Side - s) <= 0.015f && Math.Abs(p.Band - b) <= 0.015f && p.Along > top)
            {
              top = p.Along;
            }
          }
          if (top < best - 0.08f)
          {
            continue;
          }
          var c = new Pt(top, s, b);
          // Down counts double: pieces hang, and the belt and arms sit below the chest.
          cells.Add((c, Covered(cover, c, foot), (float)Math.Sqrt((s - centre) * (s - centre) + (b < 0 ? 4 * b * b : b * b))));
        }
      }
      var found = spot;
      if (cells.Count > 0)
      {
        // As clear as the clearest cell (or clear outright), then the nearest of those.
        var limit = Math.Max(3, cells.Min(x => x.N) + 3);
        var pick = cells.Where(x => x.N <= limit).OrderBy(x => x.D).First();
        if (pick.N < blocked)
        {
          found = pick.C;
        }
      }
      if (found != spot)
      {
        on += FormattableString.Invariant($"; moved {(found.Side - centre) * 100:F0} cm sideways, {found.Band * 100:F0} cm up to stay in view ({blocked} covering vertices there, {Covered(cover, found, foot)} here)");
        spot = found;
      }
      else
      {
        on += $"; {blocked} covering vertices, no clearer spot found";
      }
    }
    return dir * spot.Along + side * spot.Side + band * spot.Band;
  }

  /// <summary>How many vertices that don't follow the bone sit in front of a piece at spot, inside its outline (1 cm
  /// margin), up to half a metre out.</summary>
  static int Covered(List<Pt> cover, Pt spot, (float S0, float S1, float B0, float B1) foot)
  {
    var n = 0;
    foreach (var c in cover)
    {
      if (c.Along > spot.Along + 0.015f && c.Along < spot.Along + 0.5f
        && c.Side >= spot.Side + foot.S0 - 0.01f && c.Side <= spot.Side + foot.S1 + 0.01f
        && c.Band >= spot.Band + foot.B0 - 0.01f && c.Band <= spot.Band + foot.B1 + 0.01f)
      {
        n++;
      }
    }
    return n;
  }

  /// <summary>How far each vertex of the skin follows the bone (its skin weight there, 0 to 1). The game's meshes can't
  /// be read, so the weights are measured: the bone moved up 1 m with its child bones held where they were, the skin
  /// copied again, each vertex's move taken; then the bones are put back, all in this frame (Freehand's RestByBones
  /// poses bones the same way). before: the skin as baked now, same vertex order. withKids: the child bones move along,
  /// so their vertices count too.</summary>
  static float[]? WeightsOf(SkinnedMeshRenderer r, Transform bone, Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> before, bool withKids)
  {
    var kids = new List<(Transform T, Vector3 P, Quaternion R, Vector3 LP, Quaternion LR)>();
    for (var i = 0; !withKids && i < bone.childCount; i++)
    {
      var c = bone.GetChild(i);
      kids.Add((c, c.position, c.rotation, c.localPosition, c.localRotation));
    }
    var lp = bone.localPosition;
    var temp = new Mesh();
    try
    {
      bone.position += Vector3.up;
      foreach (var k in kids)
      {
        k.T.SetPositionAndRotation(k.P, k.R);
      }
      r.BakeMesh(temp, true);
      var after = temp.vertices;
      if (after.Length != before.Length)
      {
        return null;
      }
      var w = new float[after.Length];
      var most = 0f;
      for (var i = 0; i < w.Length; i++)
      {
        w[i] = (after[i] - before[i]).magnitude;
        most = Math.Max(most, w[i]);
      }
      // a full weight moves the whole metre; scaled units (God Machines' Titans) move by their scale: measured against
      // the vertex that moved most
      if (most < 1e-4f)
      {
        return null;
      }
      for (var i = 0; i < w.Length; i++)
      {
        w[i] /= most;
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
      foreach (var k in kids)
      {
        k.T.localPosition = k.LP;
        k.T.localRotation = k.LR;
      }
      Object.Destroy(temp);
    }
  }

  /// <summary>A bone by name; else one whose name ends with "_" + it (Dec 19: the Outrider's rider bones are
  /// "rider_helmet_JNT" and the like, so the helmet found no bone on it).</summary>
  internal static Transform? Find(Transform root, string name)
  {
    Transform? prefixed = null;
    foreach (var c in root.GetComponentsInChildren(Il2CppType.Of<Transform>(), true))
    {
      var t = c.Cast<Transform>();
      var n = t.name;
      if (n == name)
      {
        return t;
      }
      if (prefixed == null && n.Length > name.Length + 1 && n.EndsWith(name, StringComparison.Ordinal) && n[n.Length - name.Length - 1] == '_')
      {
        prefixed = t;
      }
    }
    return prefixed;
  }

  internal static void Remove(Mounted m)
  {
    foreach (var (t, size) in m.Shrunk)
    {
      if (t != null && !t.WasCollected)
      {
        t.localScale = size;
      }
    }
    m.Shrunk.Clear();
    Bake.Release(m);
    if (m.Alive)
    {
      Object.Destroy(m.Go);
    }
    foreach (var o in m.Owned)
    {
      // A mesh a DoW4 Painter parade copy still draws (PieceParts.Keep) goes when the copy lets go of it.
      if (o != null && !o.WasCollected && !Lease.Held(o))
      {
        Object.Destroy(o);
      }
    }
    m.Owned.Clear();
    List.Remove(m);
    if (m.Pack.Replaces != "" || m.Pack.Hides != null || m.Pack.ReplacesBones.Length > 0 || Hide.Has(m.Pack.Id))
    {
      Hide.Clear(m.Pack.Id, m.Model != null && !m.Model.WasCollected ? m.Model : null);
    }
  }

  /// <summary>Pieces whose model went away (another unit, the Painter closed) are cleaned up.</summary>
  internal static void Tick()
  {
    if (SceneHooks.PainterOpen)
    {
      Skeleton();
    }
    for (var i = List.Count - 1; i >= 0; i--)
    {
      var m = List[i];
      if (!m.Alive || m.Model == null || m.Model.WasCollected)
      {
        Remove(m);
      }
    }
    if (Hide.Active && (Model == null || Model.GetInstanceID() != Hide.ModelId))
    {
      Hide.Reset();
    }
    else if (Hide.Active && Model is { } shown)
    {
      Hide.Check(shown);
    }
    CrestCheck();
    Replace();
    WatchPose();
  }

  static float _nextReplace;

  /// <summary>Whole helmets that hid nothing because the Painter's model data wasn't the unit's yet: hidden and placed
  /// again once it is (Hide.Stale), at most twice a second.</summary>
  static void Replace()
  {
    if (Time.unscaledTime < _nextReplace || Model is not { } model)
    {
      return;
    }
    _nextReplace = Time.unscaledTime + 0.5f;
    if (!Hide.Stale(model))
    {
      return;
    }
    foreach (var m in List.Where(x => x.Alive && (x.Pack.Replaces != "" || HidesBones(x.Pack)) && x.Model == model).ToList())
    {
      if (m.Pack.Replaces == "")
      {
        Plugin.Logger.LogInfo($"Armoury: {m.Pack.Id} hid again once the unit's paint data was ready: {HideBonesOf(m)}");
        continue;
      }
      if (m.Pack.Skin != null)
      {
        var all = Crewed(m.Pack.Replaces + (m.Pack.ReplacesAlso != "" ? "," + m.Pack.ReplacesAlso : ""), CrewOf(m.Pack));
        Plugin.Logger.LogInfo($"Armoury: {m.Pack.Id} hid again once the unit's paint data was ready: {Hide.Apply(model, Hide.PartsOf(all), m.Pack.Id, Hide.MatsOf(all), m.Pack.ReplacesUv, m.HideAbove, m.HideWithin, edge: m.HideEdge)}");
        continue;
      }
      if (m.Custom)
      {
        // on a clicked spot: the hiding and size again, the spot stays the player's
        Plugin.Logger.LogInfo($"Armoury: {m.Pack.Id} looked at again once the unit's paint data was ready{Cover(m)}");
        continue;
      }
      var (frame, surface, how, on) = InDefaultPose(model, () => LocateWhole(m.Pack, model, m.Bone, m.Rest));
      m.Frame = frame;
      m.Surface = surface;
      m.Fit = FitOf(m.Pack, _fitSize);
      Place(m);
      Plugin.Logger.LogInfo($"Armoury: {m.Pack.Id} placed again once the unit's paint data was ready: {on}");
    }
  }

  /// <summary>The head's body parts on every variant (the Intercessor's sergeant_head, the Eliminator's head_sergeant,
  /// the Bladeguard's sergeant_helmet, the Terminator's head_guard).</summary>
  internal const string Heads = "head,sergeant_head,head_sergeant,sergeant_helmet";

  static float _nextCrest;

  /// <summary>A piece that takes the head's place and is a helmet by its group ("DoW4 Helmets", "SM2 HERO HELMETS", "ZC
  /// helmets"...), not one of the bare or droid heads.</summary>
  internal static bool IsHelmet(string id) => Picks.Covers(id) && Panel.GroupOf(id).Contains("helmet", StringComparison.OrdinalIgnoreCase);

  /// <summary>Pieces on top of or beside the helmet (helmet-top, helmet-side) are drawn only where there is a helmet:
  /// on a bare head (Hide.BareHead) only while a whole helmet piece is on too (Dec 19, Andreas: the crest "needs to be
  /// turned off on characters without a helmet").</summary>
  static void CrestCheck()
  {
    if (Time.unscaledTime < _nextCrest)
    {
      return;
    }
    _nextCrest = Time.unscaledTime + 0.5f;
    var model = Model;
    if (model == null || !List.Any(m => m.Alive && m.MountName.StartsWith("helmet-", StringComparison.Ordinal) && !m.Pack.OnBareHeads))
    {
      return;
    }
    // A whole helmet with a mesh, or a face. Dec 31: every helmet group counts (the crest was hidden on SM2 and ZC helmets,
    // which are skinned like a face), and only pieces that cover a head: arms or a chest plate aren't a face, pads no helmet.
    var helmet = List.Any(m => m.Alive && m.Pack.Lod0.Tri.Length > 3 && IsHelmet(m.Pack.Id));
    var face = List.Any(m => m.Alive && m.Pack.Skin != null && Picks.Covers(m.Pack.Id) && !IsHelmet(m.Pack.Id));
    var bare = !helmet && (face || Hide.BareHead(model, Hide.PartsOf(Heads)));
    foreach (var m in List)
    {
      if (!m.Alive || !m.MountName.StartsWith("helmet-", StringComparison.Ordinal) || m.Pack.OnBareHeads)
      {
        continue;
      }
      m.Bare = bare;
      if (m.Renderer.enabled == bare)
      {
        m.Renderer.enabled = !bare;
      }
    }
  }

  // Dec 16 (0.4.0 follow-up): named mounts are measured in the Painter's default pose. They were measured in the pose on
  // show, so in the Infiltrator's stumble animation (head bent down) the helmet-top search found the backpack's top and
  // the crest stood 45 cm above the helmet. Locate's result is kept in the bone's axes, so a mount measured once in the
  // default pose rides the bone the same way in every pose; the same spot every time for a unit type.
  static int _poseModel;
  static bool _poseKnown;
  static int _poseTries;
  static float _poseNext;
  static AnimationClip? _defaultClip;

  /// <summary>How the last named mount was measured (default pose or the pose on show), for the dev bridge.</summary>
  internal static string PoseNote = "";

  static WrappedAnimator? Animator => Scene?._animation?._wrappedAnimator is { } a && !a.WasCollected ? a : null;

  /// <summary>Every frame: the clip a new model plays first is its default (the game's own, as DoW4 Painter's Studio
  /// keeps it; the Studio's other animations only play when asked for).</summary>
  static void WatchPose()
  {
    var model = Model;
    if (model == null)
    {
      return;
    }
    var id = model.GetInstanceID();
    if (id != _poseModel)
    {
      _poseModel = id;
      _poseKnown = false;
      _poseTries = 0;
      _defaultClip = null;
    }
    // Twice a second until found, 40 tries a model (a playable that isn't a clip throws).
    if (_poseKnown || _poseTries >= 40 || Time.unscaledTime < _poseNext)
    {
      return;
    }
    _poseTries++;
    _poseNext = Time.unscaledTime + 0.5f;
    try
    {
      // The animator of this model (not the last unit's, which may still play a Studio animation).
      var a = Animator;
      var animator = a?.Component;
      if (a == null || animator == null || animator.WasCollected || !(animator.transform == model || animator.transform.IsChildOf(model)))
      {
        return;
      }
      var clip = a._currentlyPlayedPlayable.GetAnimationClip();
      if (clip != null && !clip.WasCollected)
      {
        _defaultClip = clip;
        _poseKnown = true;
      }
    }
    catch (Exception)
    {
      // Nothing playing yet.
    }
  }

  /// <summary>For the dev bridge: the default clip of the model on show and how the last named mount was measured.</summary>
  internal static string DescribePose()
  {
    string now;
    try
    {
      now = Animator?._currentlyPlayedPlayable.GetAnimationClip()?.name ?? "none";
    }
    catch (Exception)
    {
      now = "none";
    }
    var animator = Animator?.Component;
    return $"default clip {(_defaultClip != null && !_defaultClip.WasCollected ? _defaultClip.name : "not known")} ({_poseTries} tries), playing now {now}, "
      + $"animator on {(animator != null && !animator.WasCollected ? animator.name : "none")}; last named mount {(PoseNote == "" ? "none yet" : PoseNote)}";
  }

  /// <summary>Runs measure with the model in its default pose (its default clip at 0 s), then puts every transform back
  /// as it was, in the same frame. Without a known default clip: the pose on show.</summary>
  static T InDefaultPose<T>(Transform model, Func<T> measure)
  {
    WatchPose();
    var clip = _defaultClip != null && !_defaultClip.WasCollected ? _defaultClip : null;
    if (clip == null)
    {
      PoseNote = "measured in the pose on show (default clip not known)";
      return measure();
    }
    var animator = Animator?.Component;
    var root = animator != null && !animator.WasCollected ? animator.gameObject : model.gameObject;
    var saved = new List<(Transform T, Vector3 P, Quaternion R, Vector3 S)>();
    foreach (var c in root.GetComponentsInChildren(Il2CppType.Of<Transform>(), true))
    {
      var t = c.Cast<Transform>();
      saved.Add((t, t.localPosition, t.localRotation, t.localScale));
    }
    try
    {
      clip.SampleAnimation(root, 0f);
      var moved = saved.Count(s => Quaternion.Angle(s.R, s.T.localRotation) > 1f || (s.P - s.T.localPosition).sqrMagnitude > 1e-6f);
      PoseNote = $"measured in the default pose ({clip.name} at 0 s; {moved} of {saved.Count} transforms moved for it)";
      return measure();
    }
    finally
    {
      foreach (var s in saved)
      {
        s.T.localPosition = s.P;
        s.T.localRotation = s.R;
        s.T.localScale = s.S;
      }
    }
  }
}

[HarmonyPatch]
internal static class SceneHooks
{
  /// <summary>The Painter baked the unit again (its dirty flag was set going into Update and cleared coming out): the
  /// pieces follow. SetBakerDirty itself isn't hooked: a method that small may be inlined where it's called.</summary>
  internal static bool BakeAsked;
  /// <summary>The frame of the scene manager's last Update: it updates while the Painter is on screen.</summary>
  internal static int LastFrame = -100;

  /// <summary>The Painter is on screen with a model.</summary>
  internal static bool PainterOpen => Time.frameCount - LastFrame < 30 && Mounts.Model is { } m && m.gameObject.activeInHierarchy;

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.Update))]
  static void Updating(ArmyPainterSceneManager __instance, out bool __state) => __state = __instance._bakerDirty;

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.Update))]
  static void Updated(ArmyPainterSceneManager __instance, bool __state)
  {
    Mounts.Scene = __instance;
    LastFrame = Time.frameCount;
    if (__state && !__instance._bakerDirty)
    {
      BakeAsked = true;
    }
  }

  // Dec 23 round 3 (gradients on pieces): a bake draws its layers in RenderCallback, later than Bake() is called; a
  // piece's position map is bound on that command buffer (BakeSpace.PosMap). It takes classes only (DoW4 Painter hooks
  // it too).
  static readonly HashSet<string> Told = new();

  static void Once(string what)
  {
    if (Told.Add(what))
    {
      Plugin.Logger.LogWarning("Armoury: " + what);
    }
  }

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterModelBaker), nameof(ArmyPainterModelBaker.RenderCallback))]
  static void PieceBakeDrawing(ArmyPainterModelBaker __instance, UnityEngine.Rendering.CommandBuffer cmd)
  {
    try
    {
      BakeSpace.OnRenderCallback(__instance, cmd);
    }
    catch (Exception e)
    {
      Once("RenderCallback hook: " + e.Message);
    }
  }
}
