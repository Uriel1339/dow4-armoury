using Il2CppInterop.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoW4.Armoury;

/// <summary>
/// Buzzsnap's pieces for other Orks (Dec 26, Andreas: "can we make buzzsnap head an armoury tool thing for other orks?
/// same with his custom back banner and bionic arm and the waist skulls"). Read from his own model while it runs, as the
/// hero pauldrons are, kept in BepInEx/cache on this PC only. He needn't be shown first: GameParts.Load.cs loads him.
/// - Buzzsnap is archetype ork_wurrboyuniq (the plain Wurrboy is ork_wurrboy). His parts: 0 body (with the head), 1
///   brain (goggles and brain), 2 left_arm (the bionic arm), 3 and 4 cables, 6 trophy (the banner), 9 belt.
/// - Unlike a pauldron, which rides one bone, the head and arm bend at several: each vertex keeps its share on every
///   joint (measured by moving the bone, Hide.Follows), its place at rest is taken back out of the pose on show with
///   those shares, and on another Ork it rides that Ork's joints of the same names with his bindposes. The common Ork
///   rigs have the same bone axes, so most need no fit; the bigger ones are sized in Units.
/// - Public since Dec 26 (Andreas cleared the group): release.json first_version. No files ship: the zip holds none of
///   his model.
/// Cuts, sizes and hides were checked offline on the unit meshes at rest, not in the game yet.
/// </summary>
internal static partial class GameParts
{
  internal const string OrkGroup = "DoW4 Ork Parts";
  const string Buzzsnap = "ork_wurrboyuniq";

  /// <summary>One unit type a piece goes on: its size and move there (about the piece's first joint, his model's axes,
  /// metres), body parts hidden with it, and the prefix of the rider's bones on a mount (several with commas: one copy on
  /// each of a crew). Fist: the unit lists finger joints its own closed hand doesn't use, so his fingers are closed too.</summary>
  sealed record On(string Unit, float Size = 1f, Vector3 Move = default, string Parts = "", string Crew = "", bool Fist = false);

  /// <summary>A triangle of his as the cuts ask for it: its part and material type, the least of its three corners' shares
  /// on some joints, its middle at rest (his model's space).</summary>
  sealed record Face(string Part, string Material, Func<string[], float> Least, Func<Vector3> Middle)
  {
    public float On(params string[] joints) => Least(joints);
  }

  /// <summary>Joints: the ones it rides, the first is where it is sized from. Apart: bones under those whose share isn't
  /// the piece's. Bones, Except: the unit's own triangles hidden under it (Hide.ApplyBones with half a share).</summary>
  sealed record Piece(string Id, string Name, string Place, int Expect, string[] Joints, string[] Apart, Func<Face, bool> Cut,
    string[] Bones, string[] Except, string Under, On[] Units);

  const string Trophies = "trophy,trophy_skull,torphy_gear,banners";  // "torphy_gear" is the Mekboy's own spelling

  const string Gunners = "ork0_,ork1_,ork2_";  // the Gun Wagon's three: left, right, top

  static readonly string[] Fingers = new[] { "thumb", "index", "middle", "ring", "pinky" }
    .SelectMany(f => new[] { 1, 2, 3 }.Select(i => $"L_{f}_0{i}_JNT")).ToArray();

  static readonly string[] HeadJoints = { "head_JNT", "jaw_JNT", "neck_JNT" };
  static readonly string[] CableJoints = { "head_JNT", "jaw_JNT", "neck_JNT", "head_cables_JNT", "back_cables_JNT", "spline03_JNT" };

  /// <summary>His joints another Ork lacks, and what their share rides there.</summary>
  static readonly Dictionary<string, string> Instead = new()
  {
    ["jaw_JNT"] = "head_JNT", ["neck_JNT"] = "spline03_JNT", ["head_cables_JNT"] = "spline03_JNT", ["back_cables_JNT"] = "spline03_JNT",
    ["R_shoulder_JNT"] = "spline03_JNT", ["L_shoulder_JNT"] = "spline03_JNT", ["generator_JNT"] = "spline03_JNT",
    ["L_arm_piston_inner_01"] = "L_elbow_JNT", ["L_arm_piston_outer_01"] = "L_elbow_JNT",
    ["L_arm_piston_inner_02"] = "L_hand_JNT", ["L_arm_piston_outer_02"] = "L_hand_JNT",
  };

  static readonly Piece[] Pieces =
  {
    // The head, goggles and brain, with the cables whole: they run into the back and close the head's open rear.
    new("buzzsnap-head", "Buzzsnap's head", "head", 4243, new[] { "head_JNT", "jaw_JNT", "neck_JNT", "head_cables_JNT", "back_cables_JNT", "spline03_JNT", "R_shoulder_JNT", "L_shoulder_JNT" },
      Array.Empty<string>(),
      f => f.Part is "body" or "brain" && f.On(HeadJoints) >= 0.5f || f.Part is "brain" or "cable_1" or "cable_2" && f.On(CableJoints) > 0.98f,
      new[] { "head_JNT" }, Array.Empty<string>(), "head,pilot_helmet,pilot_body,body",
      new On[]
      {
        new("ork_boy"), new("ork_wurrboy", Parts: "cable_1,cable_2"), new("ork_beastboy"), new("ork_stormboy"), new("ork_mekboy"), new("ork_flashgitz"),
        new("ork_nob", 1.12f), new("ork_meganob", 1.1f), new("ork_beastboss", 1.25f), new("ork_warboss", 1.45f), new("ork_squighogboy", Crew: "beastboy_"),
        new("ork_beastbosssquig", 1.25f, Crew: "bboss_"), new("ork_deffkopta", Crew: "pilot_"), new("ork_gunwagon", Crew: Gunners),
      }),
    // The skull glyph, its two lightning bolts and the three poles. Not on the Stormboy (his rocket is there) or the
    // Warboss (it sinks into his machinery). The Beastboss keeps his trophy: under it his shoulder is open. Not on the
    // Deffkopta (the rotor's mast is there); on the Gun Wagon only the top gunner (the others stand under its roof).
    new("buzzsnap-banner", "Buzzsnap's back banner", "", 2344, new[] { "spline03_JNT", "generator_JNT" }, new[] { "generator_cloth_JNT", "generator_stub_JNT" },
      f => f.Part == "trophy" && f.On("generator_JNT") >= Hide.Full,
      Array.Empty<string>(), Array.Empty<string>(), "trophy,backpack,back,engine,torso,pilot_armour,body",
      new On[]
      {
        new("ork_boy", Parts: Trophies), new("ork_wurrboy", Parts: Trophies), new("ork_beastboy", Parts: Trophies), new("ork_mekboy", Parts: Trophies),
        new("ork_flashgitz", Parts: Trophies), new("ork_nob", 1.1f, Parts: Trophies), new("ork_meganob", 1.2f, Parts: Trophies), new("ork_beastboss", 1.25f),
        new("ork_squighogboy", Crew: "beastboy_"), new("ork_beastbosssquig", 1.25f, Crew: "bboss_"), new("ork_gunwagon", Crew: "ork2_"),
      }),
    // From the elbow down. A weapon on att_L_hand stays in the hand. Not on the Warboss (gaps at the elbow).
    new("buzzsnap-arm", "Buzzsnap's bionic left arm", "arm_left", 2389,
      new[] { "L_elbow_JNT", "L_hand_JNT", "L_arm_piston_inner_01", "L_arm_piston_inner_02", "L_arm_piston_outer_01", "L_arm_piston_outer_02" }.Concat(Fingers).ToArray(),
      Array.Empty<string>(), f => f.Part == "left_arm",
      new[] { "L_elbow_JNT" }, new[] { "att_L_hand" }, "arm_left,power_claw,pilot_body,body",
      new On[]
      {
        new("ork_boy"), new("ork_wurrboy"), new("ork_beastboy", 1.15f), new("ork_stormboy", 1.08f, Fist: true), new("ork_mekboy", 1.06f), new("ork_flashgitz"),
        new("ork_nob", 1.24f), new("ork_meganob", 1.45f), new("ork_beastboss", 1.4f), new("ork_squighogboy", Crew: "beastboy_", Fist: true),
        new("ork_beastbosssquig", 1.4f, Crew: "bboss_"), new("ork_deffkopta", Crew: "pilot_", Fist: true), new("ork_gunwagon", Crew: Gunners, Fist: true),
      }),
    // The two skulls on chains, without the belt they hang from. Not on the Squighog Boy, the mounted Beastboss (the
    // squig is in front of it) or the Deffkopta (hidden behind its front).
    new("buzzsnap-skulls", "Buzzsnap's waist skulls", "", 994, new[] { "Hip_JNT" },
      new[] { "L_leg_JNT", "R_leg_JNT", "generator_JNT", "apron_back_01_JNT", "apron_front_01_JNT" },
      f => f.Part == "belt" && f.Material is not ("leather_1" or "leather_2" or "metal_2" or "metal_3") && f.On("Hip_JNT") >= Hide.Full
        && f.Middle() is var c && c.y < 1.2f && c.z > 0.2f && Math.Abs(c.x) < 0.3f,
      Array.Empty<string>(), Array.Empty<string>(), "belt,loin_cloth,loin_guard,legs,pants,pilot_armour,body",
      new On[]
      {
        new("ork_boy"), new("ork_wurrboy"), new("ork_beastboy", 1.05f, new Vector3(0f, 0f, 0.03f)), new("ork_stormboy"), new("ork_mekboy", 1f, new Vector3(0f, 0f, 0.02f)),
        new("ork_flashgitz"), new("ork_nob", 1.15f), new("ork_meganob", 1.3f), new("ork_beastboss", 1.25f), new("ork_warboss", 1.5f),
        new("ork_gunwagon", Crew: Gunners),
      }),
  };

  static Piece? PieceOf(string id) => Pieces.FirstOrDefault(p => p.Id == id);

  static On? OnUnit(string id, string archetype)
  {
    var a = Arch(archetype);
    return PieceOf(id)?.Units.FirstOrDefault(u => Is(a, u.Unit));
  }

  /// <summary>A piece that takes the head's place (Picks.Covers).</summary>
  internal static bool CoversHead(string id) => PieceOf(id)?.Place == "head";

  /// <summary>The place a piece takes (Slots), "" none.</summary>
  internal static string PlaceTaken(string id) => PieceOf(id)?.Place ?? "";

  /// <summary>The prefix of the bones it rides on this unit type ("beastboy_": the Squighog Boy's rider; the plain names
  /// there are his squig's).</summary>
  internal static string CrewOn(string id, string archetype) => OnUnit(id, archetype)?.Crew is { } c && !c.Contains(',') ? c : "";

  static readonly Dictionary<(string Id, string Unit), (Pack Of, Pack Made)> UnitPacks = new();

  /// <summary>The piece for this unit type: as read, or for a crew a copy of its mesh on each one's bones (named in full),
  /// and where the hand is a closed fist with his fingers on the hand (their joints under names no unit has).</summary>
  static Pack ForUnit(Pack pack, string archetype)
  {
    if (OnUnit(pack.Id, archetype) is not { } on || pack.Skin is not { } skin)
    {
      return pack;
    }
    var crew = on.Crew.Contains(',') ? on.Crew.Split(',') : new[] { "" };
    var fist = on.Fist && skin.Joints.Any(j => Fingers.Contains(j));
    if (crew.Length == 1 && !fist)
    {
      return pack;
    }
    if (UnitPacks.TryGetValue((pack.Id, on.Unit), out var made) && ReferenceEquals(made.Of, pack))
    {
      return made.Made;
    }
    string Named(string pre, string j) => pre + (fist && Fingers.Contains(j) ? "closed_" : "") + j;
    T[] Each<T>(Func<string, IEnumerable<T>> of) => crew.SelectMany(of).ToArray();
    var n = skin.Joints.Length;
    var spec = new SkinSpec
    {
      Joints = Each(c => skin.Joints.Select(j => Named(c, j))),
      Bind = Each(_ => skin.Bind),
      Scale = Each(_ => skin.Scale),
      Fallback = crew.SelectMany(c => skin.Fallback.Select(f => (From: Named(c, f.Key), To: Named(c, f.Value)))).ToDictionary(f => f.From, f => f.To),
      Curl = Each(_ => skin.Curl),
    };
    var m = pack.Lod0;
    var count = m.Vertices;
    var mesh = new GlbMesh
    {
      Pos = Each(_ => m.Pos), Normal = Each(_ => m.Normal), Tangent = Each(_ => m.Tangent), Uv = Each(_ => m.Uv), Weights = Each(_ => m.Weights),
      Tri = crew.SelectMany((_, k) => m.Tri.Select(v => v + k * count)).ToArray(),
      Joints = crew.SelectMany((_, k) => m.Joints.Select(j => j + k * n)).ToArray(),
      AllNegativeW = m.AllNegativeW, WrongW = m.WrongW * crew.Length, CheckedW = m.CheckedW * crew.Length,
    };
    var o = pack.With(mesh, spec);
    o.ReplacesBones = Each(c => pack.ReplacesBones.Select(b => c + b));
    o.ReplacesExcept = Each(c => pack.ReplacesExcept.Select(b => c + b));
    UnitPacks[(pack.Id, on.Unit)] = (pack, o);
    return o;
  }

  /// <summary>The body parts it hides whole on this unit type.</summary>
  internal static string PartsOn(string id, string archetype) => OnUnit(id, archetype)?.Parts ?? "";

  /// <summary>Its size and move on this unit type (as part.json "fit_on"); null for the other game parts.</summary>
  internal static (float Size, Vector3 Move, Vector3 Turn, Vector3 NeckTurn)? FitOn(string id, string archetype) =>
    OnUnit(id, archetype) is { } u ? (u.Size, u.Move, Vector3.zero, Vector3.zero) : null;

  /// <summary>The unit's part whose paint it takes: the one it hides most of, else the first of its list the unit has.</summary>
  internal static int PaintUnder(string id)
  {
    if (PieceOf(id) is not { } p)
    {
      return -1;
    }
    var most = Hide.MostHidden(id, Enumerable.Range(0, 32));
    if (most >= 0)
    {
      return most;
    }
    var any = PartNumbers.Used().Aggregate(0, (a, u) => a | u);
    return Hide.PartsOf(p.Under).FirstOrDefault(k => k is >= 0 and < 32 && (any & (1 << k)) != 0, -1);
  }

  /// <summary>For the panel's group: what the pieces are, and that they are still loading.</summary>
  internal static string OrkNote() => "From Buzzsnap's own model on this PC."
    + (Pieces.All(p => Captured(p.Id)) ? "" : PiecesLoading ? " Loading them, a moment."
      : " They didn't load: click one to try again, or show Buzzsnap in the Painter once.");

  /// <summary>Reads his pieces off the model on show, unless read from this same model before ("" then).</summary>
  static string ReadPieces(Transform model, bool force) =>
    ReadPieces(new Source(model, Skins(model), Mounts.TypeNames(), Hide.PartNames(), sk => Hide.PairsOf(model, sk)), force);

  static string ReadPieces(Source source, bool force)
  {
    var (model, skins, names, _, _) = source;
    if (names.Length == 0)
    {
      throw new InvalidOperationException("no Painter baker yet");
    }
    if (skins.Count == 0)
    {
      throw new InvalidOperationException("no paint data for his skins yet");
    }
    var stamp = StampOf(skins) + ";joints";
    var due = Pieces.Where(p => force || !((Stamps.TryGetValue(p.Id, out var s) && s == stamp) || StampOnDisk(p.Id) == stamp)).ToArray();
    if (due.Length == 0)
    {
      return "";
    }
    var clock = System.Diagnostics.Stopwatch.StartNew();
    // All cut before any is kept: a read of a half loaded model keeps nothing.
    var read = due.Select(p => (Piece: p, Froms: new List<From>())).ToArray();
    var rides = due.SelectMany(p => p.Joints).Distinct().ToDictionary(j => j, j =>
    {
      var bone = Mounts.Find(model, j) ?? throw new InvalidOperationException("no bone " + j);
      return (Bone: bone, Bind: BindOf(model, bone) ?? throw new InvalidOperationException("no rest pose for " + j));
    });
    var parts = source.Parts ?? throw new InvalidOperationException("no part list yet");
    foreach (var (sk, md) in skins)
    {
      var posed = new Mesh();
      try
      {
        sk.BakeMesh(posed, true);
        Vector3[] v = posed.vertices;
        Vector2[] uv = posed.uv;
        if (v.Length == 0 || uv == null || uv.Length != v.Length || source.Pairs(sk) is not { } pair)
        {
          continue;
        }
        Vector3[] n = posed.normals;
        Vector4[] t = posed.tangents;
        var tris = new List<int>();
        for (var sub = 0; sub < posed.subMeshCount; sub++)
        {
          tris.AddRange((int[])posed.GetTriangles(sub));
        }
        var toWorld = Hide.SkinToWorld(sk);
        var follows = new Dictionary<string, float[]>();
        // his model's space at rest -> the world as posed, per joint
        var poses = rides.ToDictionary(r => r.Key, r => r.Value.Bone.localToWorldMatrix * r.Value.Bind);
        foreach (var (p, froms) in read)
        {
          if (Shares(model, sk, v, p, follows) is not { } shares)
          {
            continue;
          }
          var rest = new Matrix4x4?[v.Length];
          // The skin's space -> his model's space at rest, by the vertex's own shares.
          Matrix4x4 Rest(int i)
          {
            if (rest[i] is { } known)
            {
              return known;
            }
            var m = new Matrix4x4();
            var sum = 0f;
            foreach (var j in p.Joints)
            {
              var w = shares[j][i];
              if (w <= 0f)
              {
                continue;
              }
              sum += w;
              var b = poses[j];
              for (var k = 0; k < 16; k++)
              {
                m[k] += b[k] * w;
              }
            }
            for (var k = 0; k < 16; k++)
            {
              m[k] /= Math.Max(sum, 1e-6f);
            }
            var r = m.inverse * toWorld;
            rest[i] = r;
            return r;
          }
          var f = new From { Data = md, R = sk, V = v, Uv = uv, N = n.Length == v.Length ? n : new Vector3[v.Length], T = t.Length == v.Length ? t : new Vector4[v.Length], Hang = new float[v.Length], Rest = Rest };
          for (var i = 0; i + 2 < tris.Count; i += 3)
          {
            int a = tris[i], b = tris[i + 1], c = tris[i + 2];
            if (a == b && b == c)
            {
              continue;
            }
            var (part, mat) = pair((uv[a] + uv[b] + uv[c]) / 3f);
            if (part < 0 || part >= parts.Length)
            {
              continue;
            }
            float Sum(string[] joints, int i) => joints.Sum(j => shares[j][i]);
            var face = new Face(parts[part], mat >= 0 && mat < names.Length ? names[mat] ?? "" : "",
              joints => Math.Min(Sum(joints, a), Math.Min(Sum(joints, b), Sum(joints, c))),
              () => (Rest(a).MultiplyPoint3x4(v[a]) + Rest(b).MultiplyPoint3x4(v[b]) + Rest(c).MultiplyPoint3x4(v[c])) / 3f);
            if (p.Cut(face))
            {
              f.Tri.Add(a);
              f.Tri.Add(b);
              f.Tri.Add(c);
            }
          }
          if (f.Tri.Count == 0)
          {
            continue;
          }
          (f.Joint, f.Weight) = TopFour(p, shares, f.Tri, v.Length);
          froms.Add(f);
        }
      }
      finally
      {
        Object.Destroy(posed);
      }
    }
    foreach (var (p, froms) in read)
    {
      var count = froms.Sum(f => f.Tri.Count) / 3;
      if (count < p.Expect * 0.7f || count > p.Expect * 1.3f)
      {
        throw new InvalidOperationException($"{p.Id}: {count} triangles, {p.Expect} expected (his model isn't whole yet, or the game changed it)");
      }
    }
    var notes = new List<string>();
    var done = new List<(Piece Piece, Taken Taken)>();
    foreach (var (p, froms) in read)
    {
      var (t, note) = Finish(froms, names, stamp);
      t.Joints = p.Joints;
      t.Binds = p.Joints.Select(j => rides[j].Bind).ToArray();
      done.Add((p, t));
      notes.Add($"{p.Id} {note}");
    }
    foreach (var (p, t) in done)
    {
      Packs[p.Id] = PackOf(p, t);
      Stamps[p.Id] = stamp;
      Unread.Remove(p.Id);
      Task.Run(() =>
      {
        try
        {
          Save(p.Id, t);
        }
        catch (Exception e)
        {
          Plugin.Logger.LogInfo($"Armoury: {p.Id} not kept on disk: {e.Message}");
        }
      });
    }
    Panel.Refresh();
    return $"read Buzzsnap's pieces from his model ({clock.ElapsedMilliseconds} ms): " + string.Join("; ", notes);
  }

  /// <summary>Per joint of a piece: each vertex's own share on it (what follows the joint less what follows the piece's
  /// other joints, and the Apart bones, under it). Null when the skin can't be measured. follows: measured before.</summary>
  static Dictionary<string, float[]>? Shares(Transform model, SkinnedMeshRenderer sk, Vector3[] v, Piece p, Dictionary<string, float[]> follows)
  {
    var bones = new List<(string Name, Transform Bone)>();
    foreach (var j in p.Joints.Concat(p.Apart))
    {
      if (Mounts.Find(model, j) is not { } bone)
      {
        continue;
      }
      if (!follows.ContainsKey(j))
      {
        if (Hide.Follows(sk, bone, v) is not { } w)
        {
          return null;
        }
        follows[j] = w;
      }
      bones.Add((j, bone));
    }
    // The nearest of the list above each bone.
    string Above(Transform bone)
    {
      for (var t = bone.parent; t != null; t = t.parent)
      {
        var at = bones.FindIndex(b => b.Bone.Pointer == t.Pointer);
        if (at >= 0)
        {
          return bones[at].Name;
        }
      }
      return "";
    }
    var o = bones.ToDictionary(b => b.Name, b => (float[])follows[b.Name].Clone());
    foreach (var (name, bone) in bones)
    {
      if (Above(bone) is { Length: > 0 } up)
      {
        var from = o[up];
        var take = follows[name];
        for (var i = 0; i < from.Length; i++)
        {
          from[i] -= take[i];
        }
      }
    }
    foreach (var w in o.Values)
    {
      for (var i = 0; i < w.Length; i++)
      {
        // under half a percent is the measuring's own noise
        w[i] = w[i] < 0.005f ? 0f : Math.Min(1f, w[i]);
      }
    }
    return o;
  }

  /// <summary>The four biggest shares of each used vertex, as joint numbers and weights that sum to 1.</summary>
  static (int[] Joint, float[] Weight) TopFour(Piece p, Dictionary<string, float[]> shares, List<int> tri, int vertices)
  {
    var joint = new int[vertices * 4];
    var weight = new float[vertices * 4];
    foreach (var i in tri.Distinct())
    {
      var best = p.Joints.Select((j, k) => (K: k, W: shares[j][i])).Where(x => x.W > 0f).OrderByDescending(x => x.W).Take(4).ToArray();
      var sum = best.Sum(x => x.W);
      if (sum <= 0f)
      {
        weight[i * 4] = 1f;
        continue;
      }
      for (var c = 0; c < best.Length; c++)
      {
        joint[i * 4 + c] = best[c].K;
        weight[i * 4 + c] = best[c].W / sum;
      }
    }
    return (joint, weight);
  }

  /// <summary>One of his pieces as a skinned piece on the unit's joints of the same names (Mounts.Skin).</summary>
  static Pack PackOf(Piece p, Taken t)
  {
    var pack = Pack.Made(p.Id, p.Name, t.Mesh, t.Size, t.Materials, t.Mat, t.Base, t.Mask, t.Fx, t.Nxy);
    pack.Mount = "skin";
    pack.Mounts = new[] { "skin" };
    pack.Group = OrkGroup;
    pack.ReplacesBones = p.Bones;
    pack.ReplacesExcept = p.Except;
    pack.ReplacesShare = 0.5f;
    pack.Skin = new SkinSpec
    {
      Joints = t.Joints,
      Bind = t.Binds,
      Scale = t.Joints.Select(_ => Vector3.one).ToArray(),
      Fallback = t.Joints.Where(j => Instead.ContainsKey(j) || Fingers.Contains(j)).ToDictionary(j => j, j => Instead.TryGetValue(j, out var i) ? i : "L_hand_JNT"),
      Curl = Curls(t.Joints, t.Binds),
    };
    return pack;
  }

  /// <summary>Most Orks have no finger joints (their fist is modelled closed), his hand is modelled open: a finger whose
  /// share rides the hand joint is closed to a fist first, each joint turned about its own length's cross axis (+Z).
  /// Degrees from the knuckle out: fingers 30, 45, 50, thumb -15, 20, 20 (room for a weapon's grip, checked on the Boy).</summary>
  static Matrix4x4[] Curls(string[] joints, Matrix4x4[] binds)
  {
    var o = joints.Select(_ => Matrix4x4.identity).ToArray();
    for (var f = 0; f < Fingers.Length; f += 3)
    {
      var c = Matrix4x4.identity;
      var turns = f == 0 ? new[] { -15f, 20f, 20f } : new[] { 30f, 45f, 50f };
      for (var i = 0; i < 3; i++)
      {
        var k = Array.IndexOf(joints, Fingers[f + i]);
        if (k < 0)
        {
          break;
        }
        c = c * binds[k].inverse * Matrix4x4.Rotate(Quaternion.AngleAxis(turns[i], Vector3.forward)) * binds[k];
        o[k] = c;
      }
    }
    return o;
  }
}
