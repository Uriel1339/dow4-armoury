using System.IO.Compression;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using KingArt.Dow.ArmyPainter;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DoW4.Armoury;

/// <summary>
/// Pieces from the game's own models, read while it runs (Dec 20, Dan on Discord: "shoulder swap for the heroes? the
/// captain, chaplain, librarian and chapter master emblems"). No game files are read or shipped.
/// - Hero pauldrons: when a hero is on show in the Painter, everything that rides one of his pauldron bones alone (the
///   pad with its modelled emblem, seals, the Terminator Captain's scroll, the arm's inner ring) is read from his drawn
///   skin (BakeMesh, skin weights measured by moving the bone) with his paint maps, into a skinned piece. On another
///   unit it rides that unit's pauldron bone, placed around it as it sat around his (chest axes), sized by the
///   shoulders' span, and hides what rides that unit's own pauldron bone. Kept in BepInEx/cache on this PC only: a hero
///   shown once makes his pauldrons ready from then on.
/// - The Chaplain's hood (Dan: "we had chaplain without stupid hood all along?"): his model has a whole skull helmet
///   under the hood; a toggle of its own hides the hood's triangles (a built-in piece with no mesh of its own).
/// </summary>
internal static partial class GameParts
{
  internal const string Group = "DoW4 Pauldrons";  // "Hero pauldrons" until Dec 22 (Andreas)
  internal const string HoodId = "chaplain-hood-off";
  const string Prefix = "hero-pauldron-";
  const string Chest = "spline03_JNT";
  /// <summary>2 (Dec 20): with what hangs under the pauldron (Taken.Hang). Copies of 1 still read, without it.</summary>
  const int Format = 2;
  /// <summary>Texels kept round each patch of the source texture (mips and sampling at island edges).</summary>
  const int Pad = 4;

  sealed record Hero(string Key, string Archetype, string Name);

  sealed record Recipe(string Id, Hero Hero, char Side)
  {
    public string Joint => Side + "_shoulderpauldron_JNT";
    public string Name => $"{Hero.Name} {(Side == 'L' ? "left" : "right")} pauldron";
  }

  /// <summary>Dan's four: captain (Cyrus, the Phobos Captain), chaplain, librarian (the Chief Librarian) and "chapter
  /// master" (the Terminator Captain, the Company Master).</summary>
  static readonly Hero[] Heroes =
  {
    new("chaplain", "spm_chaplain", "Chaplain"),
    new("librarian", "spm_librarian", "Chief Librarian"),
    new("captain", "spm_phoboscpt", "Phobos Captain"),
    new("terminator-captain", "spm_terminatorcpt", "Terminator Captain"),
  };

  /// <summary>Built-in turns of hero pauldrons on other units (SkinSpec.Lean). Dec 22: the Phobos Captain's left pad
  /// flared up beside the Intercessor's helmet (his pose lifts it over the cloak); 30 degrees of lean sits it flat. His
  /// right pad sits well as it is.</summary>
  static readonly Dictionary<string, Vector3> Leans = new() { [Prefix + "captain-l"] = new Vector3(0f, 0f, -30f) };

  static readonly Recipe[] Recipes = Heroes.SelectMany(h => new[] { new Recipe(Prefix + h.Key + "-l", h, 'L'), new Recipe(Prefix + h.Key + "-r", h, 'R') }).ToArray();

  /// <summary>Units the pauldrons go on: Space Marine infantry (all have the pauldron bones).</summary>
  static readonly string[] Targets =
  {
    "spm_chaplain", "spm_librarian", "spm_phoboscpt", "spm_terminatorcpt", "spm_primarch", "spm_intercessor", "spm_asintercessor",
    "spm_bladeguard", "spm_eliminator", "spm_eradicator", "spm_infiltrator", "spm_outrider", "spm_terminator",
  };

  /// <summary>The Chaplain's hood on his LOD0 texture (u0, u1, v0, v1): 1,002 triangles of his parts 0 and 1, all hood
  /// (local-parts/hood_rule_chaplain.json, Dec 19).</summary>
  static readonly Vector4 HoodUv = new(0.0006f, 0.1862f, 0.8443f, 0.9366f);

  /// <summary>A built-in toggle: hides body parts of one unit type (by their names in its part list), nothing put on.
  /// Its own row in the panel (Label, the button's text when off and when on).</summary>
  internal sealed record Toggle(string Id, string Unit, string Label, string Name, string Off, string On, string Replaces, Vector4? Uv);

  /// <summary>Dec 20: the hood, and (Andreas, DblArchangel on Discord) the Chaplain's back wing "for non-dark-angel looking
  /// chaplains" and the Company Master's "Bloodraven/dark Angel esk stuff (wings and heraldry)": his wings, the emblem on
  /// his chest and his cloak (front and back cloth), each on its own. Part names from the units' part lists
  /// (tpose/arch_all_parts.json): spm_chaplain 21 raven_wing (1,609 triangles), spm_terminatorcpt 2 wings (789), 9
  /// cloak_front (1,033), 10 cloak_back (1,020). Dec 21 (Andreas): no chest emblem toggle (8 torso_emblem); "leave the
  /// chestplate alone".</summary>
  internal static readonly Toggle[] Toggles =
  {
    new(HoodId, "spm_chaplain", "Hood", "No hood (Chaplain)", "Hood: off (skull helmet)", "Hood: on", "0,1", HoodUv),
    new("chaplain-wing-off", "spm_chaplain", "Wing", "No back wing (Chaplain)", "Wing: off", "Wing: on", "raven_wing", null),
    new("company-master-wings-off", "spm_terminatorcpt", "Wings", "No wings (Company Master)", "Wings: off", "Wings: on", "wings", null),
    new("company-master-cloak-off", "spm_terminatorcpt", "Cloak", "No cloak (Company Master)", "Cloak: off", "Cloak: on", "cloak_front,cloak_back", null),
  };

  /// <summary>The unit's own helmet as one of a squad's mixed helmets (Mix): hides nothing, has no row of its own.</summary>
  static readonly Toggle OwnHelmet = new(Mix.Standard, "", "Helmet", "Standard helmet", "", "", "", null);

  static Toggle? ToggleOf(string id) => id == Mix.Standard ? OwnHelmet : Toggles.FirstOrDefault(t => t.Id == id);

  /// <summary>The toggles of this unit type, in the panel's order.</summary>
  internal static IEnumerable<Toggle> TogglesOn(string archetype) => Toggles.Where(t => Allowed(t.Id, archetype));

  static readonly Dictionary<string, Pack> Packs = new();
  /// <summary>Per hero pauldron read: its copy, for the plain variants made from it (GameParts.Plain.cs).</summary>
  static readonly Dictionary<string, Taken> Takens = new();
  /// <summary>Per piece in Packs: the model it was read from (StampOf).</summary>
  static readonly Dictionary<string, string> Stamps = new();
  /// <summary>Pieces whose cache file didn't read this session (looked at again after a new read).</summary>
  static readonly HashSet<string> Unread = new();
  static readonly Dictionary<string, Pack> Off = new();

  static string Dir => Path.Combine(BepInEx.Paths.CachePath, "DoW4Armoury", "hero-parts");

  static string FileOf(string id) => Path.Combine(Dir, id + ".bin");

  static string Arch(string a) => a.StartsWith("arch_", StringComparison.Ordinal) ? a[5..] : a;

  static bool Is(string a, string u) => a == u || a.StartsWith(u + "_", StringComparison.Ordinal);

  static Recipe? RecipeOf(string id) => Recipes.FirstOrDefault(r => r.Id == id);

  /// <summary>A piece of this file's (a hero pauldron or the hood toggle): Picks asks here, not the parts folder.</summary>
  internal static bool Owns(string id) => ToggleOf(id) != null || RecipeOf(id) != null || VariantOf(id) != null || PieceOf(id) != null;

  /// <summary>A toggle (the hood, the wing ...): its own row in the panel, never in a group.</summary>
  internal static bool IsToggle(string id) => ToggleOf(id) != null;

  /// <summary>The hero pauldrons the panel lists on this unit type.</summary>
  internal static IEnumerable<string> Listed(string archetype) =>
    Recipes.Where(r => Allowed(r.Id, archetype)).Select(r => r.Id).Concat(Variants.Where(v => Allowed(v.Of, archetype)).Select(v => v.Id))
      .Concat(Pieces.Where(p => Allowed(p.Id, archetype)).Select(p => p.Id));

  internal static bool Allowed(string id, string archetype)
  {
    var a = Arch(archetype);
    if (ToggleOf(id) is { } t)
    {
      return a == "" || t.Unit == "" || Is(a, t.Unit);
    }
    if (VariantOf(id) is { } v)
    {
      return Allowed(v.Of, archetype);
    }
    if (PieceOf(id) != null)
    {
      return Panel.Knows(OrkGroup) && (a == "" || OnUnit(id, archetype) != null);
    }
    return RecipeOf(id) != null && (a == "" || Targets.Any(u => Is(a, u)));
  }

  internal static (string Name, string Group) Meta(string id) =>
    ToggleOf(id) is { } t ? (t.Name, t.Label) : RecipeOf(id) is { } r ? (r.Name, Group) : VariantOf(id) is { } v ? (v.Name, Group) : PieceOf(id) is { } p ? (p.Name, OrkGroup) : (id, "Other");

  /// <summary>Read from the hero already (this session or kept on disk): the panel shows the rest greyed.</summary>
  internal static bool Captured(string id) => IsToggle(id) || Packs.ContainsKey(id)
    || (VariantOf(id) is { } v ? Captured(v.Of) : File.Exists(FileOf(id)) && !(IsPiece(id) && Unread.Contains(id)));

  /// <summary>Both hero pauldrons on one side: one at a time there.</summary>
  internal static bool SameSlot(string a, string b) => SourceOf(a) is { } x && SourceOf(b) is { } y && x.Side == y.Side;

  /// <summary>Ready to go on: read this session, or read from its cache file now (main thread). False until the hero
  /// is shown once.</summary>
  internal static bool Ready(string id)
  {
    if (IsToggle(id) || Packs.ContainsKey(id))
    {
      return true;
    }
    if (VariantOf(id) is { } plain)
    {
      if (!Ready(plain.Of) || !Takens.TryGetValue(plain.Of, out var from) || RecipeOf(plain.Of) is not { } of)
      {
        return false;
      }
      try
      {
        Packs[id] = PackOf(of, Plain(plain, from), plain.Id, plain.Name);
        return true;
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo($"Armoury: {id} not made: {e}");
        return false;
      }
    }
    if (PieceOf(id) is { } piece)
    {
      if (Unread.Contains(id) || !File.Exists(FileOf(id)))
      {
        WantPieces();
        return false;
      }
      try
      {
        var kept = Load(id, true);
        Packs[id] = PackOf(piece, kept);
        Stamps[id] = kept.Stamp;
        if (!kept.Stamp.StartsWith($"{Format};{Application.version};", StringComparison.Ordinal))
        {
          // Read from another version of the game: used now, read again meanwhile.
          _old.Add(id);
          WantPieces();
        }
        return true;
      }
      catch (Exception e)
      {
        Unread.Add(id);
        Plugin.Logger.LogInfo($"Armoury: {id}: kept copy not read ({e.Message}); his model is loaded to read it again");
        WantPieces();
        return false;
      }
    }
    if (RecipeOf(id) is not { } r || Unread.Contains(id) || !File.Exists(FileOf(id)))
    {
      return false;
    }
    try
    {
      var t = Load(id);
      Packs[id] = PackOf(r, t);
      Takens[id] = t;
      Stamps[id] = t.Stamp;
      return true;
    }
    catch (Exception e)
    {
      Unread.Add(id);
      Plugin.Logger.LogInfo($"Armoury: {id}: kept copy not read ({e.Message}); show the {r.Hero.Name} in the Painter to read it again");
      return false;
    }
  }

  internal static Pack Get(string id)
  {
    if (ToggleOf(id) is { } toggle)
    {
      return Off.TryGetValue(id, out var made) ? made : Off[id] = Made(toggle);
    }
    if (Ready(id))
    {
      return IsPiece(id) ? ForUnit(Packs[id], Picks.Archetype()) : Packs[id];
    }
    if (PieceOf(id) is { } piece)
    {
      throw new InvalidOperationException($"{piece.Name}: still loading (it is read from Buzzsnap's model)");
    }
    var r = SourceOf(id) ?? throw new InvalidOperationException("no game part " + id);
    throw new InvalidOperationException($"{r.Name}: show the {r.Hero.Name} in the Painter once (his pauldrons are read from his model)");
  }

  /// <summary>For the panel's group: what the pieces are and which heroes are still to be shown.</summary>
  internal static string Note()
  {
    var missing = Heroes.Where(h => Recipes.Any(r => r.Hero == h && !Captured(r.Id))).Select(h => h.Name).ToArray();
    var head = "From the heroes' own models on this PC; the unit's own pauldron is hidden under one.";
    return missing.Length == 0 ? head
      : head + $" Greyed: show the {string.Join(", the ", missing)} in the Painter once and his pauldrons are ready.";
  }

  // --- Reading the hero on show ---

  static float _next;
  static IntPtr _seen;
  static float _seenAt;
  static int _tries;
  static bool _done;

  /// <summary>Once a second in the Painter: a hero on show for 2 s whose pauldrons aren't read from this model yet are
  /// read (at most three tries a model).</summary>
  internal static void Tick()
  {
    LoadTick();
    if (Time.unscaledTime < _next)
    {
      return;
    }
    _next = Time.unscaledTime + 1f;
    if (!SceneHooks.PainterOpen || Mounts.Model is not { } model)
    {
      return;
    }
    if (model.Pointer != _seen)
    {
      _seen = model.Pointer;
      _seenAt = Time.unscaledTime;
      _tries = 0;
      _done = false;
      return;
    }
    var arch = Arch(Picks.Archetype());
    Mk7Hood(model, arch);
    var hero = Heroes.FirstOrDefault(h => Is(arch, h.Archetype));
    var orks = hero == null && Is(arch, Buzzsnap) && Panel.Knows(OrkGroup);
    if (hero == null && !orks || _done || _tries >= 3 || Time.unscaledTime - _seenAt < 2f)
    {
      return;
    }
    _tries++;
    try
    {
      var note = hero != null ? Read(model, hero, false) : ReadPieces(model, false);
      _done = true;
      if (note != "")
      {
        Plugin.Logger.LogInfo("Armoury: " + note);
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo($"Armoury: {(hero != null ? $"the {hero.Name}'s pauldrons" : "Buzzsnap's pieces")} not read yet ({_tries} of 3): {e.Message}");
    }
  }

  const string Mk7HoodKey = "remforge-mk7-hood";

  /// <summary>Dec 21 (Andreas, bike Chaplain: "hood pieces still showing when MK7 selected from remforge with hood on.
  /// however hood off + mark vii works fine"): while Rem-Forge's Mark VII helmet is drawn on a Chaplain, his hood goes
  /// as with the hood toggle. Nothing is saved: the rule follows Rem-Forge's helmet, checked once a second.</summary>
  static void Mk7Hood(Transform model, string arch)
  {
    var want = Is(arch, "spm_chaplain") && !Mounts.List.Any(m => m.Alive && m.Pack.Id == HoodId) && RemForgeHelmetOn(model);
    if (want == Hide.Has(Mk7HoodKey))
    {
      return;
    }
    if (want)
    {
      Plugin.Logger.LogInfo("Armoury: Rem-Forge's Mark VII on the Chaplain, his hood off: "
        + Hide.Apply(model, Hide.PartsOf("0,1"), Mk7HoodKey, Hide.MatsOf("0,1"), HoodUv, mute: false));
    }
    else
    {
      Hide.Clear(Mk7HoodKey, model);
    }
  }

  /// <summary>A Rem-Forge helmet drawn on the unit (not one an Armoury helmet switched off).</summary>
  static bool RemForgeHelmetOn(Transform model)
  {
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<Renderer>(), false))
    {
      var r = c.Cast<Renderer>();
      if (r.enabled && !r.forceRenderingOff && r.gameObject.activeInHierarchy && Hide.IsRemForge(r))
      {
        return true;
      }
    }
    return false;
  }

  /// <summary>Dev bridge "heropauldrons read": the hero on show again now.</summary>
  internal static string ReadNow()
  {
    var model = Mounts.Model ?? throw new InvalidOperationException("no Painter model on show");
    var arch = Arch(Picks.Archetype());
    if (Is(arch, Buzzsnap))
    {
      return ReadPieces(model, true);
    }
    var hero = Heroes.FirstOrDefault(h => Is(arch, h.Archetype)) ?? throw new InvalidOperationException(arch + " is none of " + string.Join(", ", Heroes.Select(h => h.Archetype)) + ", " + Buzzsnap);
    return Read(model, hero, true);
  }

  /// <summary>Dev bridge "heropauldrons": each piece's state.</summary>
  internal static string Describe() => string.Join("\n", Recipes.Select(r =>
    $"{r.Id}: {(Packs.TryGetValue(r.Id, out var p) ? $"read ({p.Lod0.Tri.Length / 3} triangles, map {p.Size})" : File.Exists(FileOf(r.Id)) ? "kept on disk" : "not read")}")
    .Concat(Variants.Select(v => $"{v.Id}: {(Packs.TryGetValue(v.Id, out var p) ? $"made ({p.Lod0.Tri.Length / 3} triangles)" : "not made yet")}"))
    .Concat(Pieces.Select(p => $"{p.Id}: {(Packs.TryGetValue(p.Id, out var k) ? $"read ({k.Lod0.Tri.Length / 3} triangles, map {k.Size})" : File.Exists(FileOf(p.Id)) ? "kept on disk" : "not read")}")))
    + $"\ncache {Dir}";

  /// <summary>Reads both pauldrons of the hero on show, unless read from this same model before ("" then).</summary>
  static string Read(Transform model, Hero hero, bool force)
  {
    var names = Mounts.TypeNames();
    if (names.Length == 0)
    {
      throw new InvalidOperationException("no Painter baker yet");
    }
    var skins = Skins(model);
    if (skins.Count == 0)
    {
      throw new InvalidOperationException("no paint data for his skins yet");
    }
    var stamp = StampOf(skins);
    var notes = new List<string>();
    foreach (var r in Recipes.Where(x => x.Hero == hero))
    {
      if (!force && ((Stamps.TryGetValue(r.Id, out var s) && s == stamp) || StampOnDisk(r.Id) == stamp))
      {
        continue;
      }
      var clock = System.Diagnostics.Stopwatch.StartNew();
      var (t, note) = Take(model, r, skins, names, stamp);
      Packs[r.Id] = PackOf(r, t);
      Takens[r.Id] = t;
      foreach (var v in Variants.Where(v => v.Of == r.Id))
      {
        Packs.Remove(v.Id);
      }
      Stamps[r.Id] = stamp;
      Unread.Remove(r.Id);
      Task.Run(() =>
      {
        try
        {
          Save(r.Id, t);
        }
        catch (Exception e)
        {
          Plugin.Logger.LogInfo($"Armoury: {r.Id} not kept on disk: {e.Message}");
        }
      });
      notes.Add($"{(r.Side == 'L' ? "left" : "right")} {note} ({clock.ElapsedMilliseconds} ms)");
    }
    if (notes.Count == 0)
    {
      return "";
    }
    Panel.Refresh();
    return $"read the {hero.Name}'s pauldrons from his model: " + string.Join("; ", notes);
  }

  /// <summary>The unit's skins the Painter paints (each with its own paint data), drawn or drawn by a stand-in.</summary>
  static List<(SkinnedMeshRenderer R, ArmyPainterModelData Data)> Skins(Transform model)
  {
    var o = new List<(SkinnedMeshRenderer, ArmyPainterModelData)>();
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
    {
      var r = c.Cast<SkinnedMeshRenderer>();
      if (!r.enabled || r.forceRenderingOff || r.sharedMesh == null || r.gameObject.name.StartsWith("Armoury", StringComparison.Ordinal) || Hide.IsRemForge(r)
        || (r.shadowCastingMode == ShadowCastingMode.ShadowsOnly && !Hide.Copied(r)))
      {
        continue;
      }
      if (DataFor(r.sharedMesh) is { } md)
      {
        o.Add((r, md));
      }
    }
    return o;
  }

  /// <summary>The Painter's paint data for a mesh: by name, else the unit's only one (as Hide's masks).</summary>
  static ArmyPainterModelData? DataFor(Mesh mesh)
  {
    var name = Hide.MeshKey(mesh.name);
    var bakers = Mounts.Scene?._bakers;
    ArmyPainterModelData? only = null;
    var count = 0;
    for (var i = 0; bakers != null && i < bakers.Count; i++)
    {
      var md = bakers[i]?._modelData;
      if (md == null || md.WasCollected || md.SourceMesh is not { } sm || md._regionMaskTexture == null)
      {
        continue;
      }
      var n = sm.name.Replace(" Instance", "");
      if (n.StartsWith("Armoury_", StringComparison.Ordinal) || n.StartsWith("RemForge", StringComparison.OrdinalIgnoreCase))
      {
        continue;
      }
      if (n == name)
      {
        return md;
      }
      count++;
      only = md;
    }
    return count == 1 ? only : null;
  }

  /// <summary>Which model a read came from: the game's version and the skins' meshes. Another means read again.</summary>
  static string StampOf(List<(SkinnedMeshRenderer R, ArmyPainterModelData Data)> skins) =>
    $"{Format};{Application.version};" + string.Join(",", skins.Select(s => $"{Hide.MeshKey(s.R.sharedMesh.name)}:{s.R.sharedMesh.vertexCount}").OrderBy(x => x));

  /// <summary>A rectangle of texels (plain C#: read per texel in the copy loops).</summary>
  readonly record struct Box(int x, int y, int width, int height)
  {
    public int xMax => x + width;
    public int yMax => y + height;
  }

  /// <summary>What a read took, as kept on disk.</summary>
  sealed class Taken
  {
    public string Stamp = "";
    public int Size;
    public string[] Materials = Array.Empty<string>();
    public byte[] Mat = Array.Empty<byte>(), Base = Array.Empty<byte>(), Mask = Array.Empty<byte>(), Fx = Array.Empty<byte>(), Nxy = Array.Empty<byte>();
    public GlbMesh Mesh = new();
    /// <summary>The pauldron bone's and the chest's bindposes in the piece's mesh space; the shoulders' span (metres).</summary>
    public Matrix4x4 Bind, Anchor;
    public float Span;
    /// <summary>Per vertex: its share on the unit's upper arm (what hangs from a joint under the pauldron); empty none.</summary>
    public float[] Hang = Array.Empty<float>();
    /// <summary>A piece on several joints (GameParts.Orks.cs): their names and bindposes; the mesh has its own weights.
    /// Empty for a pauldron.</summary>
    public string[] Joints = Array.Empty<string>();
    public Matrix4x4[] Binds = Array.Empty<Matrix4x4>();
  }

  /// <summary>One skin's share of a read.</summary>
  sealed class From
  {
    public ArmyPainterModelData Data = null!;
    public SkinnedMeshRenderer R = null!;
    /// <summary>Per vertex: its share on the unit's upper arm (Take).</summary>
    public float[] Hang = Array.Empty<float>();
    public Vector3[] V = Array.Empty<Vector3>(), N = Array.Empty<Vector3>();
    public Vector4[] T = Array.Empty<Vector4>();
    public Vector2[] Uv = Array.Empty<Vector2>();
    public List<int> Tri = new();
    public Matrix4x4 ToMesh;
    /// <summary>Per vertex instead of ToMesh, for a piece on several joints, with its joints and weights (four each).</summary>
    public Func<int, Matrix4x4>? Rest;
    public int[] Joint = Array.Empty<int>();
    public float[] Weight = Array.Empty<float>();
    public int W, H;
    /// <summary>Its patches of the source texture (texels, padded) and each used vertex's patch.</summary>
    public List<Box> Rects = new();
    public Dictionary<int, int> RectOf = new();
    /// <summary>The texture block read (all its patches) and the maps in it (RGBA; null: the map is missing).</summary>
    public Box Block;
    public byte[]? Id, Fx, Nuv, Base, Mask;
  }

  /// <summary>
  /// One pauldron off the model on show: the triangles that follow its bone fully (all three corners), in the bone's
  /// rest space; their patches of the paint data's texture packed into one square map at the source's texel size (or
  /// smaller when that won't fit 2048); the base colour and mask from the unit's own material, the wear and normal from
  /// its paint maps, the material types from its part map.
  /// </summary>
  static (Taken T, string Note) Take(Transform model, Recipe r, List<(SkinnedMeshRenderer R, ArmyPainterModelData Data)> skins, string[] names, string stamp)
  {
    var bone = Mounts.Find(model, r.Joint) ?? throw new InvalidOperationException("no bone " + r.Joint);
    var chest = Mounts.Find(model, Chest) ?? throw new InvalidOperationException("no bone " + Chest);
    var bind = BindOf(model, bone) ?? throw new InvalidOperationException("no rest pose for " + bone.name);
    var rest = Mounts.RestIn(model, bone, chest) ?? throw new InvalidOperationException($"no rest pose of {bone.name} over the chest");
    var span = 0f;
    if (Mounts.Find(model, (r.Side == 'L' ? 'R' : 'L') + "_shoulderpauldron_JNT") is { } other && Mounts.RestIn(model, other, chest) is { } ro)
    {
      span = (rest.MultiplyPoint3x4(Vector3.zero) - ro.MultiplyPoint3x4(Vector3.zero)).magnitude;
    }
    // world -> the bone's rest space of the source mesh (bone space is the same on every skin)
    var toMesh = bind.inverse * bone.worldToLocalMatrix;
    var froms = new List<From>();
    foreach (var (sk, md) in skins)
    {
      var posed = new Mesh();
      try
      {
        sk.BakeMesh(posed, true);
        Vector3[] v = posed.vertices;
        Vector2[] uv = posed.uv;
        if (v.Length == 0 || uv == null || uv.Length != v.Length)
        {
          continue;
        }
        var w = Hide.Follows(sk, bone, v);
        if (w == null)
        {
          continue;
        }
        var f = new From { Data = md, R = sk, V = v, Uv = uv, ToMesh = toMesh * Hide.SkinToWorld(sk) };
        for (var sub = 0; sub < posed.subMeshCount; sub++)
        {
          int[] tri = posed.GetTriangles(sub);
          for (var i = 0; i + 2 < tri.Length; i += 3)
          {
            // Collapsed triangles (hidden by a piece on him, or Rem-Forge's head) aren't taken.
            if (tri[i] == tri[i + 1] && tri[i + 1] == tri[i + 2])
            {
              continue;
            }
            if (w[tri[i]] >= Hide.Full && w[tri[i + 1]] >= Hide.Full && w[tri[i + 2]] >= Hide.Full)
            {
              f.Tri.Add(tri[i]);
              f.Tri.Add(tri[i + 1]);
              f.Tri.Add(tri[i + 2]);
            }
          }
        }
        if (f.Tri.Count == 0)
        {
          continue;
        }
        Vector3[] n = posed.normals;
        Vector4[] t = posed.tangents;
        f.N = n.Length == v.Length ? n : new Vector3[v.Length];
        f.T = t.Length == v.Length ? t : new Vector4[v.Length];
        froms.Add(f);
      }
      finally
      {
        Object.Destroy(posed);
      }
    }
    if (froms.Count == 0)
    {
      throw new InvalidOperationException("nothing rides " + bone.name + " alone");
    }
    // Dec 20 (Andreas: "the charm still goes through the arm"): what hangs from a joint under the pauldron (the Company
    // Master's shoulder charm, 514 of his right pauldron's 1,967 vertices) rides the unit's upper arm as well, a quarter
    // where it hangs from up to all of it at its far end, so the arm swings it along instead of through it.
    foreach (var f in froms)
    {
      f.Hang = new float[f.V.Length];
      for (var c = 0; c < bone.childCount; c++)
      {
        var kid = bone.GetChild(c);
        if (Hide.Follows(f.R, kid, f.V) is not { } kw)
        {
          continue;
        }
        var on = Enumerable.Range(0, f.V.Length).Where(v => kw[v] >= 0.5f).ToList();
        if (on.Count == 0)
        {
          continue;
        }
        var pivot = toMesh.MultiplyPoint3x4(kid.position);
        var far = on.Max(v => (f.ToMesh.MultiplyPoint3x4(f.V[v]) - pivot).magnitude);
        foreach (var v in on)
        {
          var d = far > 1e-4f ? (f.ToMesh.MultiplyPoint3x4(f.V[v]) - pivot).magnitude / far : 1f;
          f.Hang[v] = Math.Max(f.Hang[v], Math.Clamp(kw[v], 0f, 1f) * (0.25f + 0.75f * d));
        }
      }
    }
    var (taken, note) = Finish(froms, names, stamp);
    taken.Bind = bind;
    taken.Anchor = rest * bind;
    taken.Span = span;
    Weigh(taken);
    return (taken, note);
  }

  /// <summary>The rest of a read: the chosen triangles' patches packed into one map, and the mesh.</summary>
  static (Taken T, string Note) Finish(List<From> froms, string[] names, string stamp)
  {
    var hanging = 0;
    foreach (var f in froms)
    {
      Patches(f);
      ReadMaps(f);
    }
    // The part map must be this unit's (at a unit change the bakers hold the last one's for a moment).
    var covered = 0;
    var total = 0;
    foreach (var f in froms)
    {
      for (var i = 0; i < f.Tri.Count; i += 3, total++)
      {
        var c = (f.Uv[f.Tri[i]] + f.Uv[f.Tri[i + 1]] + f.Uv[f.Tri[i + 2]]) / 3f;
        covered += f.Id != null && Texel(f, f.Id, c) is var s and >= 0 && f.Id[s * 4 + 3] >= 128 ? 1 : 0;
      }
    }
    if (covered < total * 0.8f)
    {
      throw new InvalidOperationException($"only {covered} of {total} triangles on its part map (paint data not this unit's yet, or the map read upside down)");
    }
    // The material types the piece's triangles use (texels of other islands in its patches don't count).
    var used = new HashSet<string>();
    foreach (var f in froms)
    {
      for (var i = 0; i < f.Tri.Count; i += 3)
      {
        var c = (f.Uv[f.Tri[i]] + f.Uv[f.Tri[i + 1]] + f.Uv[f.Tri[i + 2]]) / 3f;
        if (Texel(f, f.Id!, c) is var s and >= 0 && TypeAt(f.Id!, s, names) is { Length: > 0 } name)
        {
          used.Add(name);
        }
      }
    }
    var materials = used.OrderBy(x => x, StringComparer.Ordinal).ToArray();
    var index = materials.Select((x, k) => (x, k)).ToDictionary(p => p.x, p => (byte)(p.k + 1));
    // Pack the patches.
    var items = froms.SelectMany((f, fi) => f.Rects.Select((rect, ri) => (F: fi, R: ri, rect.width, rect.height))).ToList();
    var size = 0;
    var scale = 1f;
    (int X, int Y)[] at = Array.Empty<(int, int)>();
    foreach (var s in new[] { 128, 256, 512, 1024, 2048 })
    {
      if (Shelf(items.Select(x => (x.width, x.height)).ToList(), s, out at))
      {
        size = s;
        break;
      }
    }
    for (var f = 0.75f; size == 0 && f > 0.1f; f *= 0.75f)
    {
      var ff = f;
      if (Shelf(items.Select(x => (Math.Max(1, (int)Math.Ceiling(x.width * ff)), Math.Max(1, (int)Math.Ceiling(x.height * ff)))).ToList(), 2048, out at))
      {
        size = 2048;
        scale = f;
      }
    }
    if (size == 0)
    {
      throw new InvalidOperationException("its patches don't fit a 2048 map");
    }
    var n2 = size * size;
    var mat = new byte[n2];
    var bc = new byte[n2 * 4];
    var mk = new byte[n2 * 4];
    var fx = new byte[n2 * 4];
    var nxy = new byte[n2 * 2];
    for (var i = 0; i < n2; i++)
    {
      Put(bc, i, 128, 128, 128, 255);
      Put(mk, i, 0, 255, 0, 128);
      Put(fx, i, 0, 72, 77, 18);
      nxy[i * 2] = 128;
      nxy[i * 2 + 1] = 128;
    }
    var spots = new Dictionary<(int F, int R), (int X, int Y)>();
    for (var k = 0; k < items.Count; k++)
    {
      var (fi, ri, _, _) = items[k];
      spots[(fi, ri)] = at[k];
      var f = froms[fi];
      var rect = f.Rects[ri];
      var aw = Math.Max(1, (int)Math.Ceiling(rect.width * scale));
      var ah = Math.Max(1, (int)Math.Ceiling(rect.height * scale));
      for (var j = 0; j < ah; j++)
      {
        var sy = Math.Min(rect.yMax - 1, rect.y + (int)((j + 0.5f) / scale));
        for (var i = 0; i < aw; i++)
        {
          var sx = Math.Min(rect.xMax - 1, rect.x + (int)((i + 0.5f) / scale));
          var s = (sy - f.Block.y) * f.Block.width + (sx - f.Block.x);
          var d = (at[k].Y + j) * size + at[k].X + i;
          if (f.Id![s * 4 + 3] >= 128 && TypeAt(f.Id, s, names) is { Length: > 0 } name && index.TryGetValue(name, out var b))
          {
            mat[d] = b;
          }
          if (f.Base != null)
          {
            Buffer.BlockCopy(f.Base, s * 4, bc, d * 4, 4);
          }
          if (f.Mask != null)
          {
            Buffer.BlockCopy(f.Mask, s * 4, mk, d * 4, 4);
          }
          if (f.Fx != null)
          {
            Buffer.BlockCopy(f.Fx, s * 4, fx, d * 4, 4);
          }
          if (f.Nuv != null)
          {
            // the game's position map: normal x in A, y in G
            nxy[d * 2] = f.Nuv[s * 4 + 3];
            nxy[d * 2 + 1] = f.Nuv[s * 4 + 1];
          }
        }
      }
    }
    // The mesh: the used vertices in the bone's rest space, texture coordinates moved to the new map.
    var pos = new List<float>();
    var nor = new List<float>();
    var tan = new List<float>();
    var uvs = new List<float>();
    var tris = new List<int>();
    var hang = new List<float>();
    var joints = new List<int>();
    var weights = new List<float>();
    for (var fi = 0; fi < froms.Count; fi++)
    {
      var f = froms[fi];
      var flip = (f.Rest != null ? f.Rest(f.Tri[0]) : f.ToMesh).determinant < 0;
      var map = new Dictionary<int, int>();
      int Vert(int v)
      {
        if (map.TryGetValue(v, out var o))
        {
          return o;
        }
        o = pos.Count / 3;
        map[v] = o;
        var to = f.Rest != null ? f.Rest(v) : f.ToMesh;
        for (var c = 0; c < 4 && f.Joint.Length > 0; c++)
        {
          joints.Add(f.Joint[v * 4 + c]);
          weights.Add(f.Weight[v * 4 + c]);
        }
        var p = to.MultiplyPoint3x4(f.V[v]);
        var nn = to.MultiplyVector(f.N[v]).normalized;
        var t4 = f.T[v];
        var tt = to.MultiplyVector(new Vector3(t4.x, t4.y, t4.z)).normalized;
        pos.AddRange(new[] { p.x, p.y, p.z });
        hang.Add(f.Hang[v]);
        if (f.Hang[v] > 0f)
        {
          hanging++;
        }
        nor.AddRange(new[] { nn.x, nn.y, nn.z });
        tan.AddRange(new[] { tt.x, tt.y, tt.z, (t4.w < 0 ? -1f : 1f) * (flip ? -1f : 1f) });
        var ri = f.RectOf[v];
        var rect = f.Rects[ri];
        var spot = spots[(fi, ri)];
        var u = f.Uv[v];
        uvs.Add((spot.X + (u.x * f.W - rect.x) * scale) / size);
        uvs.Add((spot.Y + (u.y * f.H - rect.y) * scale) / size);
        return o;
      }
      for (var i = 0; i + 2 < f.Tri.Count; i += 3)
      {
        int a = Vert(f.Tri[i]), b = Vert(f.Tri[i + 1]), c = Vert(f.Tri[i + 2]);
        tris.AddRange(flip ? new[] { a, c, b } : new[] { a, b, c });
      }
    }
    var mesh = new GlbMesh
    {
      Pos = pos.ToArray(), Normal = nor.ToArray(), Tangent = tan.ToArray(), Uv = uvs.ToArray(), Tri = tris.ToArray(),
      Joints = joints.ToArray(), Weights = weights.ToArray(),
    };
    var taken = new Taken
    {
      Stamp = stamp, Size = size, Materials = materials, Mat = mat, Base = bc, Mask = mk, Fx = fx, Nxy = nxy, Mesh = mesh,
      Hang = hanging > 0 ? hang.ToArray() : Array.Empty<float>(),
    };
    return (taken, $"{tris.Count / 3} triangles from {froms.Count} skin(s), {items.Count} patches on a {size} map"
      + (scale < 1f ? FormattableString.Invariant($" at {scale:0.00} of their size") : "") + $", materials [{string.Join(", ", materials)}]"
      + (hanging > 0 ? $", {hanging} hanging vertices ride the arm too" : ""));
  }

  /// <summary>The piece's skin weights: all on the pauldron (joint 0), what hangs shared with the upper arm (joint 2).</summary>
  static void Weigh(Taken t)
  {
    var verts = t.Mesh.Vertices;
    t.Mesh.Joints = new int[verts * 4];
    t.Mesh.Weights = new float[verts * 4];
    for (var v = 0; v < verts; v++)
    {
      var h = v < t.Hang.Length ? Math.Clamp(t.Hang[v], 0f, 1f) : 0f;
      t.Mesh.Weights[v * 4] = 1f - h;
      if (h > 0f)
      {
        t.Mesh.Joints[v * 4 + 1] = 2;
        t.Mesh.Weights[v * 4 + 1] = h;
      }
    }
  }

  static void Put(byte[] px, int i, byte r, byte g, byte b, byte a)
  {
    px[i * 4] = r;
    px[i * 4 + 1] = g;
    px[i * 4 + 2] = b;
    px[i * 4 + 3] = a;
  }

  /// <summary>The texel of a texture coordinate in a skin's block; -1 outside it.</summary>
  static int Texel(From f, byte[] px, Vector2 uv)
  {
    var x = (int)(uv.x * f.W) - f.Block.x;
    var y = (int)(uv.y * f.H) - f.Block.y;
    return x >= 0 && y >= 0 && x < f.Block.width && y < f.Block.height && px.Length >= f.Block.width * f.Block.height * 4 ? y * f.Block.width + x : -1;
  }

  /// <summary>The material type a part map texel names ("" uncovered).</summary>
  static string TypeAt(byte[] id, int s, string[] names)
  {
    if (id[s * 4 + 3] < 128)
    {
      return "";
    }
    var k = (id[s * 4 + 1] * 31 + 127) / 255;
    return k < names.Length ? names[k] ?? "" : "";
  }

  /// <summary>A skin's patches: each island of its triangles (joined by shared vertices) as a padded rectangle of the
  /// part map's texels, overlapping ones merged.</summary>
  static void Patches(From f)
  {
    var tex = f.Data._regionMaskTexture;
    f.W = tex.width;
    f.H = tex.height;
    var up = new Dictionary<int, int>();
    int Root(int x)
    {
      while (up.TryGetValue(x, out var p) && p != x)
      {
        up[x] = up.TryGetValue(p, out var pp) ? pp : p;
        x = p;
      }
      return x;
    }
    void Join(int a, int b)
    {
      up.TryAdd(a, a);
      up.TryAdd(b, b);
      a = Root(a);
      b = Root(b);
      if (a != b)
      {
        up[a] = b;
      }
    }
    for (var i = 0; i + 2 < f.Tri.Count; i += 3)
    {
      Join(f.Tri[i], f.Tri[i + 1]);
      Join(f.Tri[i + 1], f.Tri[i + 2]);
    }
    var boxes = new Dictionary<int, (float X0, float Y0, float X1, float Y1)>();
    foreach (var v in up.Keys.ToList())
    {
      var root = Root(v);
      var x = f.Uv[v].x * f.W;
      var y = f.Uv[v].y * f.H;
      boxes[root] = boxes.TryGetValue(root, out var b) ? (Math.Min(b.X0, x), Math.Min(b.Y0, y), Math.Max(b.X1, x), Math.Max(b.Y1, y)) : (x, y, x, y);
    }
    var rects = new List<(Box R, List<int> Roots)>();
    foreach (var (root, b) in boxes)
    {
      var x0 = Math.Clamp((int)Math.Floor(b.X0) - Pad, 0, f.W - 1);
      var y0 = Math.Clamp((int)Math.Floor(b.Y0) - Pad, 0, f.H - 1);
      var x1 = Math.Clamp((int)Math.Ceiling(b.X1) + Pad, x0 + 1, f.W);
      var y1 = Math.Clamp((int)Math.Ceiling(b.Y1) + Pad, y0 + 1, f.H);
      rects.Add((new Box(x0, y0, x1 - x0, y1 - y0), new List<int> { root }));
    }
    for (var merged = true; merged;)
    {
      merged = false;
      for (var i = 0; i < rects.Count && !merged; i++)
      {
        for (var j = i + 1; j < rects.Count && !merged; j++)
        {
          var a = rects[i].R;
          var b = rects[j].R;
          if (a.x < b.xMax && b.x < a.xMax && a.y < b.yMax && b.y < a.yMax)
          {
            var x0 = Math.Min(a.x, b.x);
            var y0 = Math.Min(a.y, b.y);
            rects[i] = (new Box(x0, y0, Math.Max(a.xMax, b.xMax) - x0, Math.Max(a.yMax, b.yMax) - y0), rects[i].Roots.Concat(rects[j].Roots).ToList());
            rects.RemoveAt(j);
            merged = true;
          }
        }
      }
    }
    var rectOfRoot = new Dictionary<int, int>();
    for (var i = 0; i < rects.Count; i++)
    {
      f.Rects.Add(rects[i].R);
      foreach (var root in rects[i].Roots)
      {
        rectOfRoot[root] = i;
      }
    }
    foreach (var v in up.Keys.ToList())
    {
      f.RectOf[v] = rectOfRoot[Root(v)];
    }
  }

  /// <summary>Shelf packing, tallest first: each size's corner in a square of side s; false when they don't fit.</summary>
  static bool Shelf(List<(int W, int H)> sizes, int s, out (int X, int Y)[] at)
  {
    at = new (int X, int Y)[sizes.Count];
    var order = Enumerable.Range(0, sizes.Count).OrderByDescending(i => sizes[i].H).ThenByDescending(i => sizes[i].W).ToArray();
    int x = 0, y = 0, shelf = 0;
    foreach (var i in order)
    {
      var (w, h) = sizes[i];
      if (w > s || h > s)
      {
        return false;
      }
      if (x + w > s)
      {
        y += shelf;
        x = 0;
        shelf = 0;
      }
      if (y + h > s)
      {
        return false;
      }
      at[i] = (x, y);
      x += w;
      shelf = Math.Max(shelf, h);
    }
    return true;
  }

  /// <summary>The block of a skin's maps that holds all its patches: part map, wear and position maps (paint data) and
  /// the unit's base colour and mask (its material), each read at the part map's size.</summary>
  static void ReadMaps(From f)
  {
    var x0 = f.Rects.Min(r => r.x);
    var y0 = f.Rects.Min(r => r.y);
    f.Block = new Box(x0, y0, f.Rects.Max(r => r.xMax) - x0, f.Rects.Max(r => r.yMax) - y0);
    var md = f.Data;
    f.Id = Block(md._regionMaskTexture, f, false);
    f.Fx = Block(md._effectMaskTexture, f, false);
    f.Nuv = Block(md._meshDataTexture, f, false);
    var m = md._material;
    Texture? Of(string name) => m != null && !m.WasCollected && m.HasProperty(name) ? m.GetTexture(name) : null;
    f.Base = Block(Of("_BaseColorMap"), f, true);
    f.Mask = Block(Of("_MaskMap"), f, false);
    if (f.Id == null)
    {
      throw new InvalidOperationException("its part map didn't read");
    }
  }

  /// <summary>A texture's block (RGBA, row 0 at the bottom), drawn at the part map's size first; null without one.</summary>
  static byte[]? Block(Texture? tex, From f, bool srgb)
  {
    if (tex == null || tex.WasCollected)
    {
      return null;
    }
    var rt = RenderTexture.GetTemporary(f.W, f.H, 0, RenderTextureFormat.ARGB32, srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
    var before = RenderTexture.active;
    Texture2D? read = null;
    try
    {
      Graphics.Blit(tex, rt);
      RenderTexture.active = rt;
      read = new Texture2D(f.Block.width, f.Block.height, TextureFormat.RGBA32, false, !srgb);
      read.ReadPixels(new Rect(f.Block.x, f.Block.y, f.Block.width, f.Block.height), 0, 0, false);
      read.Apply(false);
      Color32[] px = read.GetPixels32();
      return MemoryMarshal.AsBytes(px.AsSpan()).ToArray();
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

  /// <summary>A bone's bindpose from a skin of the model that lists it with one of its own.</summary>
  static Matrix4x4? BindOf(Transform model, Transform bone)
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
      for (var i = 0; i < bones.Length; i++)
      {
        if (bones[i] != null && bones[i].Pointer == bone.Pointer && binds[i] != Matrix4x4.identity)
        {
          return binds[i];
        }
      }
    }
    return null;
  }

  /// <summary>A hero pauldron as a skinned piece: rides the unit's pauldron bone of its side, placed over the chest
  /// (skin "place_on" with "match" and "span"), hides what rides that bone.</summary>
  static Pack PackOf(Recipe r, Taken t, string? id = null, string? name = null)
  {
    var p = Pack.Made(id ?? r.Id, name ?? r.Name, t.Mesh, t.Size, t.Materials, t.Mat, t.Base, t.Mask, t.Fx, t.Nxy);
    p.Mount = "skin";
    p.Mounts = new[] { "skin" };
    p.Group = Group;
    p.ReplacesBones = new[] { r.Joint };
    // Joint 2, the upper arm: what hangs rides it as well, placed where the pauldron's share sits (Dec 20).
    var arm = r.Side + "_arm_JNT";
    p.Skin = new SkinSpec
    {
      Joints = new[] { r.Joint, Chest, arm },
      Bind = new[] { t.Bind, t.Anchor, t.Bind },
      Scale = new[] { Vector3.one, Vector3.one, Vector3.one },
      Fallback = new() { [arm] = r.Joint },
      PlaceLike = new() { [arm] = r.Joint },
      PlaceOn = Chest,
      Match = true,
      Span = new[] { "L_shoulderpauldron_JNT", "R_shoulderpauldron_JNT" },
      SpanM = t.Span,
      Fit = r.Joint,
      Lean = Leans.TryGetValue(r.Id, out var lean) ? lean : Vector3.zero,
      LeanOff = r.Hero.Archetype,
    };
    return p;
  }

  /// <summary>A toggle as a piece with one empty triangle that hides its parts (the hood: the Chaplain's parts 0 and 1
  /// inside the hood's patch of the texture, so his own skull helmet shows). Placed and kept like any whole helmet piece
  /// (mount "helmet": the head is on every unit type these are for).</summary>
  static Pack Made(Toggle toggle)
  {
    const int size = 8;
    const int n = size * size;
    byte[] Rgba(byte r, byte g, byte b, byte a)
    {
      var px = new byte[n * 4];
      for (var i = 0; i < n; i++)
      {
        Put(px, i, r, g, b, a);
      }
      return px;
    }
    var mesh = new GlbMesh
    {
      Pos = new float[9],
      Normal = new float[] { 0, 0, 1, 0, 0, 1, 0, 0, 1 },
      Tangent = new float[] { 1, 0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 1 },
      Uv = new[] { 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f },
      Tri = new[] { 0, 1, 2 },
    };
    var nxy = Enumerable.Repeat((byte)128, n * 2).ToArray();
    var p = Pack.Made(toggle.Id, toggle.Name, mesh, size, new[] { "painted_metal_1" }, Enumerable.Repeat((byte)1, n).ToArray(),
      Rgba(96, 96, 100, 255), Rgba(28, 255, 0, 106), Rgba(0, 72, 77, 18), nxy);
    p.Mount = "helmet";
    p.Mounts = new[] { "helmet" };
    p.Group = toggle.Label;
    p.Replaces = toggle.Replaces;
    p.ReplacesUv = toggle.Uv;
    return p;
  }

  // --- Kept on disk (this PC only) ---

  static void Save(string id, Taken t)
  {
    Directory.CreateDirectory(Dir);
    var path = FileOf(id);
    var temp = path + ".tmp";
    using (var file = File.Create(temp))
    using (var gz = new GZipStream(file, System.IO.Compression.CompressionLevel.Fastest))
    using (var w = new BinaryWriter(gz))
    {
      w.Write(t.Stamp);
      w.Write(id);
      w.Write(t.Size);
      w.Write(t.Materials.Length);
      foreach (var m in t.Materials)
      {
        w.Write(m);
      }
      foreach (var b in new[] { t.Mat, t.Base, t.Mask, t.Fx, t.Nxy })
      {
        w.Write(b.Length);
        w.Write(b);
      }
      foreach (var a in new[] { t.Mesh.Pos, t.Mesh.Normal, t.Mesh.Tangent, t.Mesh.Uv })
      {
        Floats(w, a);
      }
      w.Write(t.Mesh.Tri.Length);
      w.Write(MemoryMarshal.AsBytes(t.Mesh.Tri.AsSpan()));
      Floats(w, Row(t.Bind));
      Floats(w, Row(t.Anchor));
      w.Write(t.Span);
      Floats(w, t.Hang);
      if (t.Joints.Length > 0)
      {
        w.Write(t.Joints.Length);
        for (var i = 0; i < t.Joints.Length; i++)
        {
          w.Write(t.Joints[i]);
          Floats(w, Row(t.Binds[i]));
        }
        w.Write(t.Mesh.Joints.Length);
        w.Write(MemoryMarshal.AsBytes(t.Mesh.Joints.AsSpan()));
        Floats(w, t.Mesh.Weights);
      }
    }
    File.Move(temp, path, true);
  }

  static void Floats(BinaryWriter w, float[] a)
  {
    w.Write(a.Length);
    w.Write(MemoryMarshal.AsBytes(a.AsSpan()));
  }

  static float[] Row(Matrix4x4 m)
  {
    var o = new float[16];
    for (var i = 0; i < 16; i++)
    {
      o[i] = m[i / 4, i % 4];
    }
    return o;
  }

  static Matrix4x4 Matrix(float[] f)
  {
    var m = new Matrix4x4();
    for (var i = 0; i < 16; i++)
    {
      m[i / 4, i % 4] = f[i];
    }
    return m;
  }

  /// <summary>The stamp of a piece's kept copy ("" none or unreadable).</summary>
  static string StampOnDisk(string id)
  {
    try
    {
      if (!File.Exists(FileOf(id)))
      {
        return "";
      }
      using var file = File.OpenRead(FileOf(id));
      using var gz = new GZipStream(file, CompressionMode.Decompress);
      using var r = new BinaryReader(gz);
      return r.ReadString();
    }
    catch (Exception)
    {
      return "";
    }
  }

  /// <summary>joints: a piece on several joints, whose names, bindposes and weights follow (Save).</summary>
  static Taken Load(string id, bool joints = false)
  {
    using var file = File.OpenRead(FileOf(id));
    using var gz = new GZipStream(file, CompressionMode.Decompress);
    using var r = new BinaryReader(gz);
    var t = new Taken { Stamp = r.ReadString() };
    var format = t.Stamp.StartsWith(Format + ";", StringComparison.Ordinal) ? Format : t.Stamp.StartsWith("1;", StringComparison.Ordinal) ? 1 : 0;
    if (format == 0 || r.ReadString() != id)
    {
      throw new InvalidDataException("another format or piece");
    }
    t.Size = r.ReadInt32();
    t.Materials = new string[r.ReadInt32()];
    for (var i = 0; i < t.Materials.Length; i++)
    {
      t.Materials[i] = r.ReadString();
    }
    byte[] Bytes() => r.ReadBytes(r.ReadInt32());
    float[] Floats() => MemoryMarshal.Cast<byte, float>(r.ReadBytes(r.ReadInt32() * 4)).ToArray();
    t.Mat = Bytes();
    t.Base = Bytes();
    t.Mask = Bytes();
    t.Fx = Bytes();
    t.Nxy = Bytes();
    t.Mesh = new GlbMesh { Pos = Floats(), Normal = Floats(), Tangent = Floats(), Uv = Floats() };
    t.Mesh.Tri = MemoryMarshal.Cast<byte, int>(r.ReadBytes(r.ReadInt32() * 4)).ToArray();
    t.Bind = Matrix(Floats());
    t.Anchor = Matrix(Floats());
    t.Span = r.ReadSingle();
    // A copy of format 1 has no hanging shares: read again when the hero is shown (the stamp changed with the format).
    t.Hang = format >= 2 ? Floats() : Array.Empty<float>();
    if (!joints)
    {
      Weigh(t);
      return t;
    }
    t.Joints = new string[r.ReadInt32()];
    t.Binds = new Matrix4x4[t.Joints.Length];
    for (var i = 0; i < t.Joints.Length; i++)
    {
      t.Joints[i] = r.ReadString();
      t.Binds[i] = Matrix(Floats());
    }
    t.Mesh.Joints = MemoryMarshal.Cast<byte, int>(r.ReadBytes(r.ReadInt32() * 4)).ToArray();
    t.Mesh.Weights = Floats();
    return t;
  }
}
