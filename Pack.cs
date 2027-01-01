using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace DoW4.Armoury;

/// <summary>
/// A part pack on disk (BepInEx/plugins/DoW4.Armoury/parts/&lt;id&gt;/): part.json, LOD0-5.glb and the modeller's maps
/// (materials.png with the handoff's flat ID colours, normal.png, ao.png, curvature.png). Read once, kept in memory;
/// the game's paint maps (APid, APmaskA, APnuv) and the fallback base textures are made from them here.
/// </summary>
/// <summary>part.json "hides": the unit's triangles a piece hides under it: of a body part (name or number; "" any) and
/// a material type ("metal_4"; "" any), inside the piece's bounds widened by margin and reaching behind its back by
/// behind (metres).</summary>
internal sealed class HideSpec
{
  public string Part = "";
  public string Material = "";
  public float Margin = 0.01f;
  public float Behind = 0.06f;
}

/// <summary>part.json "skin" (Dec 19, Andreas: Cadian arms and Guard faces on Space Marines): the piece is a skinned
/// mesh that rides the unit's own bones by name instead of sitting on one. Each vertex keeps its place in its source
/// bone's axes (the source mesh's bindposes), sized per joint, so it follows the target unit's pose.</summary>
internal sealed class SkinSpec
{
  public string[] Joints = Array.Empty<string>();
  /// <summary>Per joint: the source mesh's bindpose (Unity's convention, not the glTF file's).</summary>
  public Matrix4x4[] Bind = Array.Empty<Matrix4x4>();
  /// <summary>Per joint: the size in that joint's own axes (1, 1, 1 when not given).</summary>
  public Vector3[] Scale = Array.Empty<Vector3>();
  /// <summary>A joint the unit lacks rides this one instead (jaw_JNT -> head_JNT).</summary>
  public Dictionary<string, string> Fallback = new();
  /// <summary>
  /// part.json skin "place_on" (Dec 19, the Space Marine head library): the piece sits where it sat over this joint of
  /// the source unit ("spline03_JNT", the upper chest), not where it sat on each joint: the Bladeguard's, Eliminator's,
  /// Eradicator's and Chaplain's heads sit 7-8.5 cm lower over the chest than the Intercessor's, so a helmet kept on the
  /// head joint alone sits that much too low or high. Each joint's bindpose becomes inverse(the unit's joint in this
  /// joint's axes, rest pose) x this joint's listed bindpose. "" not used.
  /// </summary>
  public string PlaceOn = "";
  /// <summary>Unit types where place_on is not used (part.json skin "place_on_not", archetype ids or their starts: the
  /// Terminators, whose heads sit deep in the armour, take the head joint's own place).</summary>
  public string[] PlaceOnNot = Array.Empty<string>();
  /// <summary>With place_on (part.json skin "match", Dec 20, hero pauldrons): each other joint keeps the piece where it sat
  /// around that joint, moved to where the unit's own joint rests over the anchor (a Terminator's shoulders sit 34 cm
  /// higher over the chest than a Chaplain's), sized by Span.</summary>
  public bool Match;
  /// <summary>With Match: two joints (skin "span") whose distance at rest on the unit against SpanM (skin "span_m", the
  /// source's, metres) sizes the piece, within 0.7 to 1.6. Empty: not sized.</summary>
  public string[] Span = Array.Empty<string>();
  public float SpanM;
  /// <summary>With Match (Dec 20, hero pauldrons; Andreas: "shoulders misplaced ... the charm still goes through the
  /// arm", Chaplain, Bladeguard, Company Master): the piece's painted metal is fitted to the unit's own painted metal
  /// that rides this joint (Hide.ShellOf). Their tops and outer sides meet (the piece 1 cm over), their middles front to
  /// back too, sized front to back within 0.85 to 1.35. "" not used.</summary>
  public string Fit = "";
  /// <summary>A joint whose share of the piece sits at rest where this other joint's share sits (Dec 20: the upper arm
  /// that what hangs from a hero pauldron rides as well). Where place_on isn't used the share rides the other joint.</summary>
  public Dictionary<string, string> PlaceLike = new();
  /// <summary>Per joint, or empty (Dec 26, Buzzsnap's fingers): how its share is bent first, in the mesh's axes, where the
  /// joint rides its fallback.</summary>
  public Matrix4x4[] Curl = Array.Empty<Matrix4x4>();
  /// <summary>A built-in turn (degrees, the model's axes, round the piece's middle) on every unit but LeanOff's (Dec 22:
  /// the Phobos Captain's left pad flared up beside the helmet on an Intercessor; leaned 30 degrees it sits flat). Zero:
  /// none.</summary>
  public Vector3 Lean;
  /// <summary>The unit type the piece was read from (its own pose: no Lean there).</summary>
  public string LeanOff = "";
  /// <summary>Per joint: not turned by part.json fit_on "turn" but by its "neck_turn" (skin "unturned": joint indices;
  /// Dec 23, Andreas: the droid heads need their neck "stick". The rod rides a second head_JNT entry so the head can be
  /// levelled on a Necron while the rod still runs down into the neck).</summary>
  public bool[] Unturned = Array.Empty<bool>();
  /// <summary>Where the unturned joints turn (skin "neck_pivot", the mesh's axes, metres; Dec 23: the droid's own head
  /// bone, where the rod's top meets the head), carried along with the turned head so the rod stays on it. Null: the
  /// head joint.</summary>
  public Vector3? NeckPivot;
}

/// <summary>A picture only the game's own reader takes (Pack.Load off the main thread): Picks reads the piece on the
/// main thread instead.</summary>
internal sealed class MainThreadOnly : Exception
{
  public MainThreadOnly(string path) : base(path + ": needs the game's picture reader") { }
}

internal sealed class Pack
{
  /// <summary>The handoff's material ID colours (dev_docs/plans/2026-12-14_part-mod-modelling-brief.md).</summary>
  static readonly Dictionary<int, string> Colours = new()
  {
    [0xFF0000] = "painted_metal_1", [0x00FF00] = "painted_metal_2", [0x0000FF] = "painted_metal_3", [0xFF0080] = "painted_metal_4",
    [0x808080] = "metal_1", [0x404040] = "metal_2", [0xFFC000] = "metal_4", [0x00FFFF] = "leather_1", [0x008080] = "leather_2",
    [0xFF00FF] = "cloth_1", [0x800080] = "cloth_2", [0xFF8000] = "parchment", [0x8000FF] = "wax", [0x806000] = "rope",
    [0x202060] = "rubber_1", [0xFFFF00] = "glass_1", [0x00FF80] = "hair", [0xE0E0C0] = "teeth", [0xFFB080] = "skin",
    [0xA00000] = "flesh", [0xA0A0FF] = "eyes",
  };

  public string Id = "";
  public string Name = "";
  public string Mount = "";
  /// <summary>Where the player may put it (part.json "mounts"; the default mount alone when missing).</summary>
  public string[] Mounts = Array.Empty<string>();
  /// <summary>A body part of the unit the piece replaces (part.json "replaces", "helmet" for a whole helmet): its own
  /// triangles are hidden while the piece is on (Hide.cs). "" for a piece that only sits on top.</summary>
  public string Replaces = "";
  /// <summary>More body parts hidden while it is on but not sat on (part.json "replaces_also", Dec 19: the Phobos
  /// Captain's hip helmet, the Eliminator's hood under a whole helmet). "" none.</summary>
  public string ReplacesAlso = "";
  /// <summary>Materials that always paint as the piece's own pair, never the part under it (part.json "own_materials",
  /// Dec 21, Andreas: the SM2 pad's icon zone coloured apart from the pad).</summary>
  public string[] OwnMaterials = Array.Empty<string>();

  /// <summary>Materials whose colour comes from albedo.png (part.json "own_colours"), besides the unpainted ones (Natural).</summary>
  public string[] OwnColours = Array.Empty<string>();
  /// <summary>Zones that look like another one until they are painted themselves: material -> the one it follows (part.json
  /// "follows"; Dec 31, CommissarMoth: the "I" on the Deathwatch pads apart from the trim, without changing pads painted
  /// before that). PartNumbers.Follow.</summary>
  public Dictionary<string, string> Follows = new();

  /// <summary>part.json "paint_like": zone -> the unit's body part whose paint of that type it takes until the scheme
  /// paints the zone itself (Jan 1: a crest or halo in the gold of the shoulder trim, not the helmet's or backpack's steel).</summary>
  public Dictionary<string, string> PaintLike = new();
  /// <summary>What a zone is called in the panel and the Painter instead of its material (part.json "zone_names").</summary>
  public Dictionary<string, string> ZoneNames = new();
  /// <summary>The size (metres, the unit's left-right, up, front-back) of the part it was made to replace (part.json
  /// "fits_m"): on a bigger or smaller one it is sized to match (Dec 19: the Lion). Null: never sized.</summary>
  public Vector3? Fits;
  /// <summary>A helmet-top or helmet-side piece that shows on bare heads too (part.json "on_bare_heads": true; Dec 19:
  /// the Eliminator hood). Others there (the crest) show only on a helmet (Mounts.CrestCheck).</summary>
  public bool OnBareHeads;
  /// <summary>Of the parts it replaces, only the triangles in this patch of the texture (part.json "replaces_uv": u0, u1,
  /// v0, v1 in Unity's convention, v up); null all.</summary>
  public Vector4? ReplacesUv;
  /// <summary>A skinned piece (part.json "skin"); null for one that sits on a bone.</summary>
  public SkinSpec? Skin;
  /// <summary>The unit's bones shrunk to nothing while the piece is on (part.json "hide_bones", Dec 19: the Scout
  /// Sentinel's own pilot under the Warsuit pilot).</summary>
  public string[] HideBones = Array.Empty<string>();
  /// <summary>The unit's bones whose own triangles the piece hides (part.json "replaces_bones", Dec 20, hero pauldrons):
  /// the triangles that follow those bones (and the bones under them) alone. A pad, its emblem and its seals ride the
  /// pauldron bone; its part mask is no help there (the Terminator Captain's knee shares texture with a shoulder).</summary>
  public string[] ReplacesBones = Array.Empty<string>();
  /// <summary>With ReplacesBones (Dec 26, Buzzsnap's head and arm): the share of the bones from which a triangle counts,
  /// and bones under them that don't (a weapon in the hand).</summary>
  public float ReplacesShare = Hide.Full;
  public string[] ReplacesExcept = Array.Empty<string>();
  /// <summary>The panel's group (part.json "group"; else from the id: Panel.GroupOf).</summary>
  public string Group = "";
  /// <summary>What of the unit the piece hides under it (part.json "hides"); null nothing (Hide.Footprint).</summary>
  public HideSpec? Hides;
  /// <summary>The piece bends to the armour under it (part.json "conform": true; Mounts.Conform). Pieces built flat for
  /// it: the chest wings, Dec 16.</summary>
  public bool Conform;
  /// <summary>LOD0's bounds in the piece's own space (metres; set by Finish).</summary>
  public Bounds Bounds;
  public string Folder = "";
  /// <summary>The pack this one is, turned half round for the other shoulder (part.json "turn_of", a folder beside it;
  /// Dec 26, Andreas: the Deathwatch pads on both sides. Turned and not mirrored: their lettering would read backwards).
  /// Mesh and maps are that pack's own files, the mesh turned as it is read; this folder holds a part.json alone. ""
  /// none. Rigid pieces only.</summary>
  public string TurnOf = "";
  /// <summary>Where the mesh and maps are: Folder, or the turned pack's.</summary>
  internal string Files = "";
  public int Size;
  public GlbMesh Lod0 = null!;
  /// <summary>Per texel (Unity order: row 0 at the bottom): 1 + the material's place in Materials, 0 outside the UV
  /// islands (MaterialOf).</summary>
  public byte[] Mat = Array.Empty<byte>();
  /// <summary>The piece's materials, sorted.</summary>
  public string[] Materials = Array.Empty<string>();
  public byte[] Ao = Array.Empty<byte>();
  /// <summary>albedo.png (Dec 20, RGBA; empty when the pack has none): the source unit's own colour texture. Skin,
  /// hair, eyes, teeth, flesh and glass take their base colour from it instead of Look's flat colour (Andreas: the
  /// Chief Librarian's face looked painted next to the game's own).</summary>
  public byte[] Albedo = Array.Empty<byte>();
  public string Problems = "";
  /// <summary>part.json "two_sided" (Dec 20, two_sided.py): the second half of the triangles are the first half's back
  /// faces; the normal raster reads the first half only.</summary>
  public bool TwoSided;
  /// <summary>part.json "cutout" (Dec 22, the SM2 plumes and fur: flat cards whose alpha holds the strands): texels whose
  /// albedo.png alpha is under this (0-1) aren't drawn (Cutout.cs). 0: no alpha test.</summary>
  public float Cutout;

  /// <summary>albedo.png's alpha per texel for a cutout pack (empty otherwise).</summary>
  internal byte[] CutoutAlpha = Array.Empty<byte>();

  // From the pictures and the mesh (the cache keeps them); dropped once PrepareSurface made the fixed maps.
  internal byte[] NormalPng = Array.Empty<byte>();
  internal byte[] Curvature = Array.Empty<byte>();
  /// <summary>Per texel x, y, z: the surface normal in the piece's own space (Y up), from the mesh; zero outside the
  /// islands.</summary>
  internal float[] ObjectNormal = Array.Empty<float>();

  // The piece's fixed maps (RGBA, made once, the same on every unit; Dec 19: made per mount on the main thread they
  // were most of a 1.4 s freeze on the Painter's first frame) and their textures, shared by every mount of the piece.
  byte[] _base = Array.Empty<byte>(), _mask = Array.Empty<byte>(), _normal = Array.Empty<byte>();
  byte[] _fx = Array.Empty<byte>(), _nuv = Array.Empty<byte>();
  /// <summary>Pairs: a texel outside the islands, the island texel Dilate's four passes copy into it.</summary>
  int[] _fill = Array.Empty<int>();
  /// <summary>Made from the game's own maps (Made): base colour and mask are kept as given.</summary>
  bool _ownMaps;
  Texture2D? _baseTex, _maskTex, _normalTex, _fxTex, _nuvTex;
  readonly float[] _lo = new float[3], _hi = new float[3];

  /// <summary>The pack a part.json turns ("" none); a plain folder name only.</summary>
  static string TurnIn(JsonElement root)
  {
    var id = root.TryGetProperty("turn_of", out var to) && to.ValueKind == JsonValueKind.String ? to.GetString() ?? "" : "";
    return id == "" || id == Path.GetFileName(id) && id != "." && id != ".." ? id : throw new InvalidDataException("turn_of must be a pack's folder name");
  }

  /// <summary>A turned piece whose source pack isn't installed (the SM2 pauldrons are an optional download): not listed.</summary>
  internal static bool Orphan(string folder)
  {
    if (File.Exists(Path.Combine(folder, "LOD0.glb")))
    {
      return false;
    }
    try
    {
      using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "part.json")));
      var of = TurnIn(doc.RootElement);
      return of != "" && !File.Exists(Path.Combine(PackFolders.Of(of), "LOD0.glb"));
    }
    catch (Exception)
    {
      // Load says what is wrong with it.
      return false;
    }
  }

  /// <summary>Reads a piece and makes its fixed maps. offMain (Picks.Ready, a worker thread): no Unity calls, Finish
  /// follows on the main thread; a picture PngReader can't read throws MainThreadOnly.</summary>
  internal static Pack Load(string folder, bool offMain = false)
  {
    var p = new Pack { Folder = folder, Files = folder };
    var shift = new float[3];
    using (var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "part.json"))))
    {
      var r = doc.RootElement;
      p.Id = r.GetProperty("id").GetString() ?? Path.GetFileName(folder);
      p.Name = r.TryGetProperty("name", out var n) ? n.GetString() ?? p.Id : p.Id;
      p.Mount = r.TryGetProperty("mount", out var m) ? m.GetString() ?? "" : "";
      if (r.TryGetProperty("mounts", out var ms) && ms.ValueKind == JsonValueKind.Array)
      {
        p.Mounts = ms.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x != "").ToArray();
      }
      if (p.Mount == "" && p.Mounts.Length > 0)
      {
        p.Mount = p.Mounts[0];
      }
      if (p.Mounts.Length == 0 && p.Mount != "")
      {
        p.Mounts = new[] { p.Mount };
      }
      p.Size = r.TryGetProperty("map_size", out var s) ? s.GetInt32() : 1024;
      p.Replaces = r.TryGetProperty("replaces", out var rp) ? rp.GetString() ?? "" : "";
      p.ReplacesAlso = r.TryGetProperty("replaces_also", out var ra) && ra.ValueKind == JsonValueKind.String ? ra.GetString() ?? "" : "";
      p.OwnMaterials = r.TryGetProperty("own_materials", out var om) && om.ValueKind == JsonValueKind.Array
        ? om.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString() ?? "").Where(x => x != "").ToArray()
        : Array.Empty<string>();
      p.OwnColours = r.TryGetProperty("own_colours", out var oc) && oc.ValueKind == JsonValueKind.Array
        ? oc.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString() ?? "").ToArray()
        : Array.Empty<string>();
      p.Follows = Names(r, "follows");
      p.PaintLike = Names(r, "paint_like");
      p.ZoneNames = Names(r, "zone_names");
      if (r.TryGetProperty("fits_m", out var fm) && fm.ValueKind == JsonValueKind.Array && fm.GetArrayLength() == 3)
      {
        var f = fm.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number ? x.GetSingle() : 0f).ToArray();
        p.Fits = f.All(x => x > 0.01f) ? new Vector3(f[0], f[1], f[2]) : null;
      }
      p.Group = r.TryGetProperty("group", out var g) ? g.GetString() ?? "" : "";
      p.Conform = r.TryGetProperty("conform", out var cf) && cf.ValueKind == JsonValueKind.True;
      p.OnBareHeads = r.TryGetProperty("on_bare_heads", out var ob) && ob.ValueKind == JsonValueKind.True;
      if (r.TryGetProperty("replaces_uv", out var ru) && ru.ValueKind == JsonValueKind.Array && ru.GetArrayLength() == 4)
      {
        var f = ru.EnumerateArray().Select(x => x.GetSingle()).ToArray();
        p.ReplacesUv = new Vector4(f[0], f[1], f[2], f[3]);
      }
      if (r.TryGetProperty("hide_bones", out var hb) && hb.ValueKind == JsonValueKind.Array)
      {
        p.HideBones = hb.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x != "").ToArray();
      }
      if (r.TryGetProperty("replaces_bones", out var rb) && rb.ValueKind == JsonValueKind.Array)
      {
        p.ReplacesBones = rb.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x != "").ToArray();
      }
      // a whole figure keeps the unit's own weapon: the share from which a triangle counts, and the bones that don't (Dec 31)
      if (r.TryGetProperty("replaces_except", out var re) && re.ValueKind == JsonValueKind.Array)
      {
        p.ReplacesExcept = re.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x != "").ToArray();
        p.ReplacesShare = r.TryGetProperty("replaces_share", out var rs) && rs.ValueKind == JsonValueKind.Number ? rs.GetSingle() : 0.5f;
      }
      if (r.TryGetProperty("skin", out var sk) && sk.ValueKind == JsonValueKind.Object)
      {
        p.Skin = ReadSkin(sk);
      }
      p.TurnOf = TurnIn(r);
      if (p.TurnOf != "")
      {
        if (p.Skin != null)
        {
          throw new InvalidDataException($"{p.Id}: turn_of is for rigid pieces");
        }
        if (r.TryGetProperty("shift_m", out var sm) && sm.ValueKind == JsonValueKind.Array && sm.GetArrayLength() == 3)
        {
          shift = sm.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number ? x.GetSingle() : 0f).ToArray();
        }
        p.Files = folder = PackFolders.Of(p.TurnOf);
      }
      p.TwoSided = r.TryGetProperty("two_sided", out var ts) && ts.ValueKind == JsonValueKind.True;
      p.Cutout = r.TryGetProperty("cutout", out var co) && co.ValueKind == JsonValueKind.Number ? Math.Clamp(co.GetSingle(), 0f, 1f) : 0f;
      if (r.TryGetProperty("hides", out var hd) && hd.ValueKind == JsonValueKind.Object)
      {
        string S(string k) => hd.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        float F(string k, float d) => hd.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : d;
        p.Hides = new HideSpec { Part = S("part"), Material = S("material"), Margin = F("margin", 0.01f), Behind = F("behind", 0.06f) };
      }
    }
    p.Lod0 = GlbMesh.Read(Path.Combine(folder, "LOD0.glb"));
    if (!Cache.TryRead(p))
    {
      var problems = new List<string>();
      var mat = Png(Path.Combine(folder, "materials.png"), p.Size, offMain);
      var at = new string[p.Size * p.Size];
      var unknown = 0;
      for (var i = 0; i < at.Length; i++)
      {
        var key = (mat[i * 4] << 16) | (mat[i * 4 + 1] << 8) | mat[i * 4 + 2];
        if (key == 0)
        {
          at[i] = "";
        }
        else if (Colours.TryGetValue(key, out var name))
        {
          at[i] = name;
        }
        else
        {
          at[i] = "";
          unknown++;
        }
      }
      if (unknown > 0)
      {
        problems.Add($"{unknown} texels with colours not in the table");
      }
      p.SetMaterials(at);
      p.NormalPng = Png(Path.Combine(folder, "normal.png"), p.Size, offMain);
      p.Ao = Red(Png(Path.Combine(folder, "ao.png"), p.Size, offMain));
      p.Curvature = Red(Png(Path.Combine(folder, "curvature.png"), p.Size, offMain));
      if (File.Exists(Path.Combine(folder, "albedo.png")))
      {
        p.Albedo = Png(Path.Combine(folder, "albedo.png"), p.Size, offMain);
      }
      p.ObjectNormal = RasterNormals(p.Lod0, p.Size, p.TwoSided);
      p.Problems = string.Join("; ", problems);
      Cache.Write(p);
    }
    if (p.TurnOf != "")
    {
      // After the maps: the cache is the source pack's own, and of its rasterised normals only the height is used.
      p.Lod0.TurnRound(shift[0], shift[1], shift[2]);
    }
    p.Measure();
    p.PrepareMaterials();
    p.PrepareSurface();
    return offMain ? p : p.Finish();
  }

  /// <summary>LOD0's area in square metres.</summary>
  internal double Surface()
  {
    double sum = 0;
    var (v, t) = (Lod0.Pos, Lod0.Tri);
    for (var i = 0; i + 2 < t.Length; i += 3)
    {
      int a = t[i] * 3, b = t[i + 1] * 3, c = t[i + 2] * 3;
      double ux = v[b] - v[a], uy = v[b + 1] - v[a + 1], uz = v[b + 2] - v[a + 2], wx = v[c] - v[a], wy = v[c + 1] - v[a + 1], wz = v[c + 2] - v[a + 2];
      double nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx;
      sum += Math.Sqrt(nx * nx + ny * ny + nz * nz) / 2;
    }
    return sum;
  }

  /// <summary>LOD0's extent (Finish makes Bounds of it).</summary>
  void Measure()
  {
    for (var k = 0; k < 3; k++)
    {
      _lo[k] = float.MaxValue;
      _hi[k] = -float.MaxValue;
    }
    for (var i = 0; i + 2 < Lod0.Pos.Length; i += 3)
    {
      for (var k = 0; k < 3; k++)
      {
        var v = Lod0.Pos[i + k];
        _lo[k] = v < _lo[k] ? v : _lo[k];
        _hi[k] = v > _hi[k] ? v : _hi[k];
      }
    }
  }

  /// <summary>
  /// A piece made in memory (Dec 20, GameParts: a hero's pauldron read from the game's own model while it runs; no
  /// files). Its maps are the game's own, cut to the piece's square (RGBA, row 0 at the bottom): base colour, mask, wear
  /// (APmaskA); normalXy holds the normal's x and y per texel, as the game's position map carries them. Main thread.
  /// </summary>
  internal static Pack Made(string id, string name, GlbMesh lod0, int size, string[] materials, byte[] mat, byte[] baseColor, byte[] mask, byte[] fx, byte[] normalXy)
  {
    var n = size * size;
    if (mat.Length != n || baseColor.Length != n * 4 || mask.Length != n * 4 || fx.Length != n * 4 || normalXy.Length != n * 2)
    {
      throw new InvalidDataException($"{id}: maps don't match the size {size}");
    }
    var p = new Pack { Id = id, Name = name, Size = size, Lod0 = lod0, Materials = materials, Mat = mat, _ownMaps = true };
    p.Measure();
    // Dilate's pairs only (own maps)
    p.PrepareMaterials();
    p._base = baseColor;
    p._mask = mask;
    p._fx = fx;
    var nm = new byte[n * 4];
    var nuv = new byte[n * 4];
    for (var i = 0; i < n; i++)
    {
      var o = i * 4;
      byte r = normalXy[i * 2], g = normalXy[i * 2 + 1];
      nm[o] = 255;
      nm[o + 1] = g;
      nm[o + 2] = g;
      nm[o + 3] = r;
      nuv[o] = (byte)(i % size * 255 / Math.Max(1, size - 1));
      nuv[o + 1] = g;
      nuv[o + 2] = (byte)(i / size * 255 / Math.Max(1, size - 1));
      nuv[o + 3] = r;
    }
    p._normal = nm;
    p._nuv = nuv;
    return p.Finish();
  }

  /// <summary>The same piece (its maps shared) with another mesh and skin (GameParts.ForUnit).</summary>
  internal Pack With(GlbMesh mesh, SkinSpec skin)
  {
    var p = (Pack)MemberwiseClone();
    p.Lod0 = mesh;
    p.Skin = skin;
    return p;
  }

  /// <summary>The main thread's part of a load: what needs Unity's types.</summary>
  internal Pack Finish()
  {
    var lo = new Vector3(_lo[0], _lo[1], _lo[2]);
    var hi = new Vector3(_hi[0], _hi[1], _hi[2]);
    Bounds = new Bounds((lo + hi) / 2, hi - lo);
    return this;
  }

  internal string MaterialOf(int texel) => Mat[texel] == 0 ? "" : Materials[Mat[texel] - 1];

  /// <summary>Sets each texel's material ("" none).</summary>
  internal void SetMaterials(string[] at)
  {
    var names = at.Where(x => x != "").Distinct().OrderBy(x => x).ToArray();
    if (names.Length > 254)
    {
      throw new InvalidDataException($"{names.Length} materials, 254 at most");
    }
    var index = names.Select((x, k) => (x, k)).ToDictionary(t => t.x, t => (byte)(t.k + 1));
    var mat = new byte[at.Length];
    for (var i = 0; i < at.Length; i++)
    {
      mat[i] = at[i] == "" ? (byte)0 : index[at[i]];
    }
    Materials = names;
    Mat = mat;
  }

  /// <summary>A PNG, RGBA, in Unity's order (row 0 at the bottom, which matches the mesh's flipped v).</summary>
  static byte[] Png(string path, int size, bool offMain)
  {
    var file = File.ReadAllBytes(path);
    var px = PngReader.Rgba(file, out var w, out var h);
    if (px == null)
    {
      if (offMain)
      {
        throw new MainThreadOnly(path);
      }
      px = UnityPng(file, path, out w, out h);
    }
    if (w != size || h != size)
    {
      throw new InvalidDataException($"{path}: {w}x{h}, part.json says {size}");
    }
    return px;
  }

  /// <summary>A PNG as the game reads it (main thread only), RGBA, row 0 at the bottom.</summary>
  internal static byte[] UnityPng(byte[] file, string path, out int w, out int h)
  {
    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
    try
    {
      if (!ImageConversion.LoadImage(tex, (Il2CppStructArray<byte>)file, false))
      {
        throw new InvalidDataException(path + ": not an image");
      }
      w = tex.width;
      h = tex.height;
      Color32[] px = tex.GetPixels32();
      return MemoryMarshal.AsBytes(px.AsSpan()).ToArray();
    }
    finally
    {
      UnityEngine.Object.Destroy(tex);
    }
  }

  static byte[] Red(byte[] rgba)
  {
    var o = new byte[rgba.Length / 4];
    for (var i = 0; i < o.Length; i++)
    {
      o[i] = rgba[i * 4];
    }
    return o;
  }

  /// <summary>Each texel's surface normal (piece space, x y z), by drawing the triangles in UV space.</summary>
  static float[] RasterNormals(GlbMesh m, int size, bool twoSided)
  {
    var o = new float[size * size * 3];
    var t = m.Tri;
    var nn = m.Normal;
    var end = twoSided ? t.Length / 6 * 3 : t.Length;
    for (var i = 0; i + 2 < end; i += 3)
    {
      int a = t[i], b = t[i + 1], c = t[i + 2];
      float ax = m.Uv[a * 2] * size, ay = m.Uv[a * 2 + 1] * size;
      float bx = m.Uv[b * 2] * size, by = m.Uv[b * 2 + 1] * size;
      float cx = m.Uv[c * 2] * size, cy = m.Uv[c * 2 + 1] * size;
      var d = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy);
      if (MathF.Abs(d) < 1e-9f)
      {
        continue;
      }
      int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(ax, MathF.Min(bx, cx)))), x1 = Math.Min(size - 1, (int)MathF.Ceiling(MathF.Max(ax, MathF.Max(bx, cx))));
      int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(ay, MathF.Min(by, cy)))), y1 = Math.Min(size - 1, (int)MathF.Ceiling(MathF.Max(ay, MathF.Max(by, cy))));
      for (var y = y0; y <= y1; y++)
      {
        for (var x = x0; x <= x1; x++)
        {
          float px = x + 0.5f, py = y + 0.5f;
          var l0 = ((by - cy) * (px - cx) + (cx - bx) * (py - cy)) / d;
          var l1 = ((cy - ay) * (px - cx) + (ax - cx) * (py - cy)) / d;
          var l2 = 1 - l0 - l1;
          if (l0 < -0.01f || l1 < -0.01f || l2 < -0.01f)
          {
            continue;
          }
          // As Unity's Vector3: (na * l0 + nb * l1 + nc * l2).normalized
          var nx = nn[a * 3] * l0 + nn[b * 3] * l1 + nn[c * 3] * l2;
          var ny = nn[a * 3 + 1] * l0 + nn[b * 3 + 1] * l1 + nn[c * 3 + 1] * l2;
          var nz = nn[a * 3 + 2] * l0 + nn[b * 3 + 2] * l1 + nn[c * 3 + 2] * l2;
          var mag = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
          var j = (y * size + x) * 3;
          if (mag > 1e-5f)
          {
            o[j] = nx / mag;
            o[j + 1] = ny / mag;
            o[j + 2] = nz / mag;
          }
          else
          {
            o[j] = o[j + 1] = o[j + 2] = 0;
          }
        }
      }
    }
    return o;
  }

  /// <summary>The piece's base colour and mask maps (mask: R metal, G occlusion, B glass, A smoothness) and Dilate's
  /// copies. Off the main thread when Picks loads the piece; again after the bridge's "remap".</summary>
  internal void PrepareMaterials()
  {
    var size = Size;
    var n = size * size;
    // Dilate's four passes on texel numbers: which island texel ends up in each border texel.
    var from = new int[n];
    for (var i = 0; i < n; i++)
    {
      from[i] = Mat[i] != 0 ? i : -1;
    }
    for (var pass = 0; pass < 4; pass++)
    {
      var src = (int[])from.Clone();
      for (var y = 0; y < size; y++)
      {
        for (var x = 0; x < size; x++)
        {
          var i = y * size + x;
          if (src[i] != -1)
          {
            continue;
          }
          if (x > 0 && src[i - 1] != -1) { from[i] = src[i - 1]; }
          else if (x < size - 1 && src[i + 1] != -1) { from[i] = src[i + 1]; }
          else if (y > 0 && src[i - size] != -1) { from[i] = src[i - size]; }
          else if (y < size - 1 && src[i + size] != -1) { from[i] = src[i + size]; }
        }
      }
    }
    var fill = new List<int>();
    for (var i = 0; i < n; i++)
    {
      if (Mat[i] == 0 && from[i] != -1)
      {
        fill.Add(i);
        fill.Add(from[i]);
      }
    }
    _fill = fill.ToArray();
    if (_ownMaps)
    {
      return;
    }
    var look = Materials.Select(Look).ToArray();
    var glass = Materials.Select(x => x.StartsWith("glass") ? (byte)54 : (byte)0).ToArray();
    var own = Albedo.Length == n * 4 ? Materials.Select(m => Natural(m) || OwnColours.Contains(m)).ToArray() : new bool[Materials.Length];
    var cut = Cutout > 0f && Albedo.Length == n * 4;
    var bc = new byte[n * 4];
    var mk = new byte[n * 4];
    for (var i = 0; i < n; i++)
    {
      var o = i * 4;
      mk[o + 1] = Ao[i];
      var j = Mat[i] - 1;
      if (j < 0)
      {
        // Outside the islands a cutout pack's alpha stays solid: filtering and smaller mips there never thin the edges of
        // its solid parts.
        bc[o + 3] = cut ? (byte)255 : (byte)0;
        continue;
      }
      var l = look[j];
      bc[o] = own[j] ? Albedo[o] : l.R;
      bc[o + 1] = own[j] ? Albedo[o + 1] : l.G;
      bc[o + 2] = own[j] ? Albedo[o + 2] : l.B;
      bc[o + 3] = cut ? Albedo[o + 3] : (byte)255;
      mk[o] = l.Metal;
      mk[o + 2] = glass[j];
      mk[o + 3] = l.Gloss;
    }
    Fill(bc);
    Fill(mk);
    _base = bc;
    _mask = mk;
    if (cut)
    {
      var alpha = new byte[n];
      for (var i = 0; i < n; i++)
      {
        alpha[i] = bc[i * 4 + 3];
      }
      CutoutAlpha = alpha;
    }
  }

  /// <summary>The normal map (packed as the game's: x in A, y in G), the wear map (APmaskA) and the position map (APnuv):
  /// they depend on the pictures and the mesh only. The pictures they come from go afterwards.</summary>
  internal void PrepareSurface()
  {
    var size = Size;
    var n = size * size;
    var nm = new byte[n * 4];
    var fx = new byte[n * 4];
    var nuv = new byte[n * 4];
    for (var i = 0; i < n; i++)
    {
      var o = i * 4;
      byte r = NormalPng[o], g = NormalPng[o + 1];
      nm[o] = 255;
      nm[o + 1] = g;
      nm[o + 2] = g;
      nm[o + 3] = r;
      var zen = ObjectNormal[i * 3 + 1];
      var edge = Math.Max(0, Curvature[i] - 128) / 127f;
      // Alpha is 18 or more everywhere, so Dilate never changed this map.
      fx[o] = (byte)Math.Clamp(edge * 212, 0, 255);
      fx[o + 1] = (byte)Math.Clamp(72 + 51 * zen, 0, 255);
      fx[o + 2] = (byte)Math.Clamp(77 + 65 * zen + 65 * edge, 0, 255);
      fx[o + 3] = (byte)Math.Clamp(18 + 131 * Math.Max(-zen, 0), 0, 255);
      var x = i % size;
      var y = i / size;
      nuv[o] = (byte)(x * 255 / Math.Max(1, size - 1));
      nuv[o + 1] = g;
      nuv[o + 2] = (byte)(y * 255 / Math.Max(1, size - 1));
      nuv[o + 3] = r;
    }
    _normal = nm;
    _fx = fx;
    _nuv = nuv;
    NormalPng = Array.Empty<byte>();
    Curvature = Array.Empty<byte>();
    ObjectNormal = Array.Empty<float>();
  }

  /// <summary>Border texels take their island texel's colour (Dilate, worked out in PrepareMaterials).</summary>
  void Fill(byte[] px)
  {
    for (var k = 0; k < _fill.Length; k += 2)
    {
      Buffer.BlockCopy(px, _fill[k + 1] * 4, px, _fill[k] * 4, 4);
    }
  }

  /// <summary>After the bridge's "remap": the base colour and mask textures are made again at the next mount.</summary>
  internal void ForgetMaterialTextures()
  {
    _baseTex = null;
    _maskTex = null;
  }

  /// <summary>Tangent handedness fix for packs whose GLB has w &lt; 0 on every tangent while its UVs call for +1
  /// (ChatGPT's): "auto" (default) flips them, "off" reads them as written (bridge "tangents auto|off"). Dec 16: all five
  /// installed packs have w = -1 where every triangle's UVs call for +1, and their normal maps are green-up (curl test),
  /// so as written the relief was lit upside down along v.</summary>
  internal static string TangentFix = "auto";

  /// <summary>This pack's tangents are flipped (TangentFix "auto" and its LOD0's handedness wrong: GlbMesh.FlipW).</summary>
  internal bool FlipsW => TangentFix == "auto" && Lod0.FlipW;

  static SkinSpec ReadSkin(JsonElement sk)
  {
    var spec = new SkinSpec();
    spec.Joints = sk.GetProperty("joints").EnumerateArray().Select(x => x.GetString() ?? "").ToArray();
    var binds = sk.GetProperty("bindposes").EnumerateArray().ToArray();
    if (binds.Length != spec.Joints.Length)
    {
      throw new InvalidDataException($"skin: {spec.Joints.Length} joints but {binds.Length} bindposes");
    }
    spec.Bind = binds.Select(b =>
    {
      var f = b.EnumerateArray().Select(x => x.GetSingle()).ToArray();
      if (f.Length != 16)
      {
        throw new InvalidDataException("skin: a bindpose needs 16 numbers");
      }
      var m = new Matrix4x4();
      for (var i = 0; i < 16; i++)
      {
        m[i / 4, i % 4] = f[i];
      }
      return m;
    }).ToArray();
    spec.Scale = spec.Joints.Select(_ => Vector3.one).ToArray();
    if (sk.TryGetProperty("scales", out var sc) && sc.ValueKind == JsonValueKind.Object)
    {
      foreach (var e in sc.EnumerateObject())
      {
        var k = Array.IndexOf(spec.Joints, e.Name);
        var f = e.Value.EnumerateArray().Select(x => x.GetSingle()).ToArray();
        if (k >= 0 && f.Length == 3)
        {
          spec.Scale[k] = new Vector3(f[0], f[1], f[2]);
        }
      }
    }
    spec.PlaceOn = sk.TryGetProperty("place_on", out var po) && po.ValueKind == JsonValueKind.String && Array.IndexOf(spec.Joints, po.GetString()) >= 0 ? po.GetString() ?? "" : "";
    if (sk.TryGetProperty("place_on_not", out var pn) && pn.ValueKind == JsonValueKind.Array)
    {
      spec.PlaceOnNot = pn.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x != "").ToArray();
    }
    spec.Match = sk.TryGetProperty("match", out var mt) && mt.ValueKind == JsonValueKind.True;
    if (sk.TryGetProperty("span", out var sp) && sp.ValueKind == JsonValueKind.Array && sp.GetArrayLength() == 2)
    {
      spec.Span = sp.EnumerateArray().Select(x => x.GetString() ?? "").ToArray();
    }
    spec.SpanM = sk.TryGetProperty("span_m", out var sm) && sm.ValueKind == JsonValueKind.Number ? sm.GetSingle() : 0f;
    if (sk.TryGetProperty("fallback", out var fb) && fb.ValueKind == JsonValueKind.Object)
    {
      foreach (var e in fb.EnumerateObject())
      {
        spec.Fallback[e.Name] = e.Value.GetString() ?? "";
      }
    }
    spec.Unturned = new bool[spec.Joints.Length];
    if (sk.TryGetProperty("unturned", out var ut) && ut.ValueKind == JsonValueKind.Array)
    {
      foreach (var e in ut.EnumerateArray())
      {
        if (e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var k) && k >= 0 && k < spec.Joints.Length)
        {
          spec.Unturned[k] = true;
        }
      }
    }
    if (sk.TryGetProperty("neck_pivot", out var np) && np.ValueKind == JsonValueKind.Array && np.GetArrayLength() == 3)
    {
      var f = np.EnumerateArray().Select(x => x.GetSingle()).ToArray();
      spec.NeckPivot = new Vector3(f[0], f[1], f[2]);
    }
    return spec;
  }

  /// <summary>The render mesh (one submesh) and the bake mesh (one submesh per game material type, as the game's own
  /// bake meshes are split: the Intercessor's has 35 submeshes for 32 types).</summary>
  internal (Mesh Render, Mesh Bake, int[] TrianglesPerType) Meshes(string[] typeNames, IReadOnlyDictionary<string, string>? remap = null)
  {
    var m = Lod0;
    var v = new Vector3[m.Vertices];
    var n = new Vector3[m.Vertices];
    var t = new Vector4[m.Vertices];
    var u = new Vector2[m.Vertices];
    var w = FlipsW ? -1f : 1f;
    for (var i = 0; i < m.Vertices; i++)
    {
      v[i] = new Vector3(m.Pos[i * 3], m.Pos[i * 3 + 1], m.Pos[i * 3 + 2]);
      n[i] = new Vector3(m.Normal[i * 3], m.Normal[i * 3 + 1], m.Normal[i * 3 + 2]);
      t[i] = new Vector4(m.Tangent[i * 4], m.Tangent[i * 4 + 1], m.Tangent[i * 4 + 2], m.Tangent[i * 4 + 3] * w);
      u[i] = new Vector2(m.Uv[i * 2], m.Uv[i * 2 + 1]);
    }
    Mesh Make(string name)
    {
      var mesh = new Mesh { name = name };
      if (m.Vertices > 65000)
      {
        mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
      }
      mesh.vertices = v;
      mesh.normals = n;
      mesh.tangents = t;
      mesh.uv = u;
      return mesh;
    }
    var render = Make("Armoury_" + Id);
    var (solid, cards) = SplitCards();
    if (cards.Length > 0)
    {
      // A cutout pack: its cards in a second submesh, drawn with an alpha-tested material (Cutout.cs).
      render.subMeshCount = 2;
      render.SetTriangles((Il2CppStructArray<int>)solid, 0);
      render.SetTriangles((Il2CppStructArray<int>)cards, 1);
    }
    else
    {
      render.SetTriangles((Il2CppStructArray<int>)m.Tri, 0);
    }
    render.RecalculateBounds();
    // Each triangle's material: the material map at its UV centre.
    var lists = new List<int>[typeNames.Length];
    for (var k = 0; k < lists.Length; k++)
    {
      lists[k] = new List<int>();
    }
    // The first of a name: the Guard's library repeats "_none" (Dec 19, the Scout Sentinel).
    var index = typeNames.Select((name, k) => (name, k)).GroupBy(x => x.name).ToDictionary(g => g.Key, g => g.First().k);
    var fallback = index.TryGetValue("misc", out var misc) ? misc : 0;
    for (var i = 0; i + 2 < m.Tri.Length; i += 3)
    {
      int a = m.Tri[i], b = m.Tri[i + 1], c = m.Tri[i + 2];
      var cu = (m.Uv[a * 2] + m.Uv[b * 2] + m.Uv[c * 2]) / 3f;
      var cv = (m.Uv[a * 2 + 1] + m.Uv[b * 2 + 1] + m.Uv[c * 2 + 1]) / 3f;
      var x = Math.Clamp((int)(cu * Size), 0, Size - 1);
      var y = Math.Clamp((int)(cv * Size), 0, Size - 1);
      var name = As(MaterialOf(y * Size + x), remap);
      var k = name != "" && index.TryGetValue(name, out var found) ? found : fallback;
      lists[k].Add(a);
      lists[k].Add(b);
      lists[k].Add(c);
    }
    var bake = Make("Armoury_" + Id + "_bake");
    bake.subMeshCount = typeNames.Length;
    for (var k = 0; k < lists.Length; k++)
    {
      bake.SetTriangles((Il2CppStructArray<int>)lists[k].ToArray(), k);
    }
    bake.RecalculateBounds();
    return (render, bake, lists.Select(l => l.Count / 3).ToArray());
  }

  /// <summary>Base colour, mask and normal textures for the piece's own look (before the scheme's paint, and the bake's
  /// inputs), shared by every mount of the piece: not the mount's to destroy.</summary>
  internal (Texture2D BaseColor, Texture2D Mask, Texture2D Normal) BaseTextures() =>
    (Shared(ref _baseTex, "BaseColorMap", _base, false), Shared(ref _maskTex, "MaskMap", _mask, true), Shared(ref _normalTex, "NormalMap", _normal, true));

  /// <summary>A cutout pack's triangles split: the cards (albedo.png alpha under 255 at the triangle's UV centre; the
  /// build caps card texels at 254) and the rest. No cards: all triangles solid.</summary>
  internal (int[] Solid, int[] Cards) SplitCards()
  {
    var t = Lod0.Tri;
    if (Cutout <= 0f || CutoutAlpha.Length != Size * Size)
    {
      return (t, Array.Empty<int>());
    }
    var solid = new List<int>(t.Length);
    var cards = new List<int>();
    var uv = Lod0.Uv;
    for (var i = 0; i + 2 < t.Length; i += 3)
    {
      var u = (uv[t[i] * 2] + uv[t[i + 1] * 2] + uv[t[i + 2] * 2]) / 3f;
      var v = (uv[t[i] * 2 + 1] + uv[t[i + 1] * 2 + 1] + uv[t[i + 2] * 2 + 1]) / 3f;
      var x = Math.Clamp((int)(u * Size), 0, Size - 1);
      var y = Math.Clamp((int)(v * Size), 0, Size - 1);
      (CutoutAlpha[y * Size + x] < 255 ? cards : solid).AddRange(new[] { t[i], t[i + 1], t[i + 2] });
    }
    return (solid.ToArray(), cards.ToArray());
  }

  Texture2D? _alphaTex;

  /// <summary>A cutout pack's alpha as a grey texture (dev bridge "matset ... tex ... alpha"); white for other packs.</summary>
  internal Texture2D AlphaTexture()
  {
    var n = Size * Size;
    var px = new byte[n * 4];
    for (var i = 0; i < n; i++)
    {
      var v = CutoutAlpha.Length == n ? CutoutAlpha[i] : (byte)255;
      px[i * 4] = px[i * 4 + 1] = px[i * 4 + 2] = px[i * 4 + 3] = v;
    }
    return Shared(ref _alphaTex, "Alpha", px, true);
  }

  // The game's paint maps for this piece: APid (R body part, G material type, both as index * 255 / 31), APmaskA (wear,
  // light from above, edges, shade below) and APnuv (u, normal y, v, normal x), in the layout the game painted when
  // tested on Dec 14.

  /// <summary>A material as the bake sees it: the player's "colours" choice paints materials the unit's scheme has no
  /// colour for (cloth, rope, wax, parchment on the Intercessor) as one of the armour's painted types.</summary>
  static string As(string name, IReadOnlyDictionary<string, string>? remap) =>
    remap != null && name != "" && remap.TryGetValue(name, out var to) ? to : name;

  /// <summary>The game's material types the piece's texels have, with the player's colour choices (unknown names count
  /// as "misc", as in IdMap).</summary>
  internal int[] TypesOf(string[] typeNames, IReadOnlyDictionary<string, string>? remap)
  {
    var fallback = Math.Max(0, Array.IndexOf(typeNames, "misc"));
    return Materials.Select(m => Array.IndexOf(typeNames, As(m, remap)) is var k and >= 0 ? k : fallback).Where(k => k < 32).Distinct().OrderBy(k => k).ToArray();
  }

  /// <summary>A part.json object of plain texts ("follows", "zone_names").</summary>
  static Dictionary<string, string> Names(JsonElement r, string key)
  {
    var d = new Dictionary<string, string>();
    if (r.TryGetProperty(key, out var o) && o.ValueKind == JsonValueKind.Object)
    {
      foreach (var kv in o.EnumerateObject())
      {
        if (kv.Value.ValueKind == JsonValueKind.String && kv.Value.GetString() is { Length: > 0 } v)
        {
          d[kv.Name] = v;
        }
      }
    }
    return d;
  }

  HashSet<string>? _zones;

  /// <summary>The zones that follow another one and have texels in this copy of the piece's map (an older download of the
  /// optional pads has none).</summary>
  internal string[] FollowZones()
  {
    _zones ??= Mat.Distinct().Where(j => j > 0 && j <= Materials.Length).Select(j => Materials[j - 1]).ToHashSet();
    return Follows.Keys.Where(_zones.Contains).ToArray();
  }

  /// <summary>The material types of "own_materials" (the piece's own pair always), but the ones the player gave one of
  /// the scheme's colours.</summary>
  internal HashSet<int> OwnTypes(string[] typeNames, IReadOnlyDictionary<string, string>? remap) =>
    OwnMaterials.Where(m => As(m, remap) == m).Select(m => Array.IndexOf(typeNames, m)).Where(k => k >= 0 && k < 32).ToHashSet();

  /// <summary>The part map (APid) alone, with a body part per material type (step 2: bodyOf[type], PartNumbers.Choose;
  /// a type without one says body part 0), and its region lookup. The mount's own texture.</summary>
  internal (Texture2D Id, int[] Lookup) IdMap(string[] typeNames, int[] bodyOf, IReadOnlyDictionary<string, string>? remap = null)
  {
    var (id, lookup) = IdBytes(typeNames, bodyOf, remap);
    var idTex = Tex("APid", id, true);
    idTex.filterMode = FilterMode.Point;
    return (idTex, lookup);
  }

  internal (byte[] Id, int[] Lookup) IdBytes(string[] typeNames, int[] bodyOf, IReadOnlyDictionary<string, string>? remap = null)
  {
    var n = Size * Size;
    var lookup = new int[32];
    // The first of a name: the Guard's library repeats "_none" (Dec 19, the Scout Sentinel).
    var index = typeNames.Select((name, k) => (name, k)).GroupBy(x => x.name).ToDictionary(g => g.Key, g => g.First().k);
    var fallback = index.TryGetValue("misc", out var misc) ? misc : 0;
    // Per material: its colour in the map (a material the choices turn into "" has none).
    var r = new byte[Materials.Length + 1];
    var g = new byte[Materials.Length + 1];
    var on = new bool[Materials.Length + 1];
    var gaps = false;
    for (var j = 1; j <= Materials.Length; j++)
    {
      var name = As(Materials[j - 1], remap);
      if (name == "")
      {
        gaps = true;
        continue;
      }
      // Unknown names count as "misc", as the bake mesh's split does (Meshes).
      var k = index.TryGetValue(name, out var found) ? found : fallback;
      var body = k < bodyOf.Length && bodyOf[k] is >= 0 and < 32 ? bodyOf[k] : 0;
      r[j] = (byte)Math.Round(body * 255f / 31f);
      g[j] = (byte)Math.Round(k * 255f / 31f);
      on[j] = true;
      if (k < 32)
      {
        lookup[k] |= body == 31 ? int.MinValue : 1 << body;
      }
    }
    var id = new byte[n * 4];
    for (var i = 0; i < n; i++)
    {
      var j = Mat[i];
      if (!on[j])
      {
        continue;
      }
      var o = i * 4;
      id[o] = r[j];
      id[o + 1] = g[j];
      id[o + 3] = 255;
    }
    if (gaps)
    {
      Dilate(id, Size);
    }
    else
    {
      Fill(id);
    }
    return (id, lookup);
  }

  /// <summary>The wear map (APmaskA) and the position map (APnuv): they don't depend on the part numbers. Shared by
  /// every mount of the piece.</summary>
  /// <summary>The wear map's bytes (APmaskA, RGBA, row 0 at the bottom; dev bridge "fxset").</summary>
  internal byte[] FxBytes => _fx;

  internal (Texture2D Effect, Texture2D MeshData) SurfaceMaps() =>
    (Shared(ref _fxTex, "APmaskA", _fx, true), Shared(ref _nuvTex, "APnuv", _nuv, true));

  // Grows the islands by a few texels into the empty border, so sampling at island edges doesn't pick up black (RGBA;
  // only for a part map whose islands differ from the piece's: Fill does the rest).
  static void Dilate(byte[] px, int size)
  {
    for (var pass = 0; pass < 4; pass++)
    {
      var src = (byte[])px.Clone();
      for (var y = 0; y < size; y++)
      {
        for (var x = 0; x < size; x++)
        {
          var i = y * size + x;
          if (src[i * 4 + 3] != 0)
          {
            continue;
          }
          var from = x > 0 && src[(i - 1) * 4 + 3] != 0 ? i - 1
            : x < size - 1 && src[(i + 1) * 4 + 3] != 0 ? i + 1
            : y > 0 && src[(i - size) * 4 + 3] != 0 ? i - size
            : y < size - 1 && src[(i + size) * 4 + 3] != 0 ? i + size
            : -1;
          if (from >= 0)
          {
            Buffer.BlockCopy(src, from * 4, px, i * 4, 4);
          }
        }
      }
    }
  }

  /// <summary>One texture per piece for every mount (made at first use; kept through scene changes).</summary>
  Texture2D Shared(ref Texture2D? t, string what, byte[] px, bool linear)
  {
    if (t is null || t.WasCollected || t == null)
    {
      t = Tex(what, px, linear);
      t.hideFlags = HideFlags.DontUnloadUnusedAsset;
    }
    return t;
  }

  Texture2D Tex(string what, byte[] px, bool linear)
  {
    var t = new Texture2D(Size, Size, TextureFormat.RGBA32, false, linear) { name = $"Armoury_{Id}_{what}", wrapMode = TextureWrapMode.Clamp };
    t.LoadRawTextureData((Il2CppStructArray<byte>)px);
    t.Apply(false, false);
    return t;
  }

  /// <summary>The materials whose colour comes from albedo.png when the pack has one: the unpainted ones.</summary>
  static bool Natural(string m) => m is "skin" or "hair" or "teeth" or "flesh" or "eyes" || m.StartsWith("glass");

  /// <summary>The piece's own look per material: colour, metal, smoothness.</summary>
  static (byte R, byte G, byte B, byte Metal, byte Gloss) Look(string m)
  {
    if (m.StartsWith("painted_metal")) return (96, 96, 100, 28, 106);
    return m switch
    {
      "metal_1" => (118, 131, 145, 182, 138),
      "metal_2" => (54, 61, 69, 158, 93),
      "metal_4" => (195, 157, 91, 192, 153),
      "leather_1" => (92, 62, 40, 0, 70),
      "leather_2" => (50, 36, 28, 0, 60),
      "cloth_1" => (130, 36, 40, 0, 40),
      "cloth_2" => (70, 24, 30, 0, 40),
      "parchment" => (214, 198, 160, 0, 40),
      "wax" => (140, 22, 24, 0, 130),
      "rope" => (160, 128, 76, 0, 30),
      "rubber_1" => (22, 26, 34, 0, 52),
      "glass_1" => (254, 47, 21, 42, 216),
      "hair" => (70, 56, 44, 0, 60),
      "teeth" => (222, 210, 182, 0, 80),
      "skin" => (200, 150, 122, 0, 70),
      "flesh" => (150, 40, 42, 0, 120),
      "eyes" => (240, 236, 200, 0, 200),
      _ => (110, 110, 110, 150, 110),
    };
  }
}

/// <summary>
/// The decoded pictures and the rasterised normals of a piece on disk (BepInEx/cache/DoW4Armoury/&lt;id&gt;.bin, gzip),
/// stamped with the sizes and times of its files: the next load skips the PNG decoding and the normal rasterising
/// (Dec 18: a few seconds per piece on the Painter's first frames). Written on a worker thread after the first load; a
/// stale or broken cache file is simply rebuilt.
/// </summary>
internal static class Cache
{
  const int Format = 2;
  static readonly string[] Files = { "part.json", "LOD0.glb", "materials.png", "normal.png", "ao.png", "curvature.png", "albedo.png" };

  static string Dir => Path.Combine(BepInEx.Paths.CachePath, "DoW4Armoury");

  static string FileOf(Pack p) => Path.Combine(Dir, string.Concat((p.TurnOf != "" ? p.TurnOf : p.Id).Split(Path.GetInvalidFileNameChars())) + ".bin");

  static string Stamp(Pack p) => Format + ";" + p.Size + ";" + string.Join(";", Files.Select(f =>
  {
    var i = new FileInfo(Path.Combine(p.Files, f));
    return i.Exists ? $"{f}:{i.Length}:{i.LastWriteTimeUtc.Ticks}" : f + ":-";
  }));

  internal static bool TryRead(Pack p)
  {
    try
    {
      var file = FileOf(p);
      if (!File.Exists(file))
      {
        return false;
      }
      using var fs = File.OpenRead(file);
      using var gz = new GZipStream(fs, CompressionMode.Decompress);
      using var r = new BinaryReader(gz);
      if (r.ReadString() != Stamp(p))
      {
        return false;
      }
      var n = p.Size * p.Size;
      var names = new string[r.ReadInt32()];
      if (names.Length > 254)
      {
        return false;
      }
      for (var i = 0; i < names.Length; i++)
      {
        names[i] = r.ReadString();
      }
      var idx = r.ReadBytes(n);
      var normal = r.ReadBytes(n * 4);
      var ao = r.ReadBytes(n);
      var curv = r.ReadBytes(n);
      var objn = r.ReadBytes(n * 12);
      var albedo = r.ReadBytes(r.ReadInt32());
      var problems = r.ReadString();
      if (idx.Length != n || normal.Length != n * 4 || ao.Length != n || curv.Length != n || objn.Length != n * 12)
      {
        return false;
      }
      // idx is 1 + the place in names; Mat counts in the sorted list.
      var sorted = names.OrderBy(x => x).ToArray();
      var to = new byte[names.Length + 1];
      for (var k = 0; k < names.Length; k++)
      {
        to[k + 1] = (byte)(Array.IndexOf(sorted, names[k]) + 1);
      }
      var mat = new byte[n];
      for (var i = 0; i < n; i++)
      {
        if (idx[i] > names.Length)
        {
          return false;
        }
        mat[i] = to[idx[i]];
      }
      p.Mat = mat;
      p.Materials = sorted;
      p.NormalPng = normal;
      p.Ao = ao;
      p.Curvature = curv;
      p.ObjectNormal = MemoryMarshal.Cast<byte, float>(objn).ToArray();
      p.Albedo = albedo.Length == n * 4 ? albedo : Array.Empty<byte>();
      p.Problems = problems;
      return true;
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo($"Armoury cache: {p.Id} rebuilt ({e.Message})");
      return false;
    }
  }

  internal static void Write(Pack p)
  {
    var stamp = Stamp(p);
    var file = FileOf(p);
    var names = p.Materials;
    var idx = p.Mat;
    var normal = p.NormalPng;
    var ao = p.Ao;
    var curv = p.Curvature;
    var objn = p.ObjectNormal;
    var albedo = p.Albedo;
    var problems = p.Problems;
    Task.Run(() =>
    {
      try
      {
        Directory.CreateDirectory(Dir);
        var tmp = file + ".tmp";
        using (var fs = File.Create(tmp))
        using (var gz = new GZipStream(fs, System.IO.Compression.CompressionLevel.Fastest))
        using (var w = new BinaryWriter(gz))
        {
          w.Write(stamp);
          w.Write(names.Length);
          foreach (var x in names)
          {
            w.Write(x);
          }
          w.Write(idx);
          w.Write(normal);
          w.Write(ao);
          w.Write(curv);
          w.Write(MemoryMarshal.AsBytes(objn.AsSpan()));
          w.Write(albedo.Length);
          w.Write(albedo);
          w.Write(problems);
        }
        File.Move(tmp, file, true);
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo($"Armoury cache: {p.Id} not written ({e.Message})");
      }
    });
  }
}

/// <summary>
/// PNGs without the game (any thread): 8-bit grey, grey + alpha, RGB and RGBA, not interlaced, no tRNS: what the
/// modelling handoff makes (Dec 19: all 24 installed pieces). Anything else: null, and the game's reader takes it.
/// Gives RGBA in Unity's row order (row 0 at the bottom), grey as r = g = b, alpha 255 where the file has none.
/// </summary>
internal static class PngReader
{
  internal static byte[]? Rgba(byte[] f, out int w, out int h)
  {
    w = h = 0;
    if (f.Length < 33 || f[0] != 0x89 || f[1] != 'P' || f[2] != 'N' || f[3] != 'G')
    {
      return null;
    }
    int depth = 0, type = -1, interlace = 0;
    var idat = new MemoryStream();
    for (var at = 8; at + 12 <= f.Length;)
    {
      var len = BinaryPrimitives.ReadInt32BigEndian(f.AsSpan(at));
      if (len < 0 || at + 12 + len > f.Length)
      {
        return null;
      }
      var kind = System.Text.Encoding.ASCII.GetString(f, at + 4, 4);
      var data = at + 8;
      if (kind == "IHDR")
      {
        w = BinaryPrimitives.ReadInt32BigEndian(f.AsSpan(data));
        h = BinaryPrimitives.ReadInt32BigEndian(f.AsSpan(data + 4));
        depth = f[data + 8];
        type = f[data + 9];
        interlace = f[data + 12];
      }
      else if (kind == "IDAT")
      {
        idat.Write(f, data, len);
      }
      else if (kind == "tRNS")
      {
        return null;
      }
      else if (kind == "IEND")
      {
        break;
      }
      at += 12 + len;
    }
    var ch = type switch { 0 => 1, 2 => 3, 4 => 2, 6 => 4, _ => 0 };
    if (depth != 8 || ch == 0 || interlace != 0 || w <= 0 || h <= 0 || (long)w * h > 1 << 26)
    {
      return null;
    }
    var stride = w * ch;
    var raw = new byte[(stride + 1) * h];
    idat.Position = 0;
    using (var z = new ZLibStream(idat, CompressionMode.Decompress))
    {
      var got = 0;
      while (got < raw.Length)
      {
        var read = z.Read(raw, got, raw.Length - got);
        if (read <= 0)
        {
          return null;
        }
        got += read;
      }
    }
    var cur = new byte[stride];
    var prev = new byte[stride];
    var o = new byte[w * h * 4];
    for (var y = 0; y < h; y++)
    {
      var row = y * (stride + 1);
      var filter = raw[row];
      if (filter > 4)
      {
        return null;
      }
      for (var i = 0; i < stride; i++)
      {
        int a = i >= ch ? cur[i - ch] : 0, b = prev[i], c = i >= ch ? prev[i - ch] : 0;
        var add = filter switch
        {
          1 => a,
          2 => b,
          3 => (a + b) >> 1,
          4 => Paeth(a, b, c),
          _ => 0,
        };
        cur[i] = (byte)(raw[row + 1 + i] + add);
      }
      var dst = (h - 1 - y) * w * 4;
      for (var x = 0; x < w; x++)
      {
        var s = x * ch;
        var d = dst + x * 4;
        switch (ch)
        {
          case 1:
            o[d] = o[d + 1] = o[d + 2] = cur[s];
            o[d + 3] = 255;
            break;
          case 2:
            o[d] = o[d + 1] = o[d + 2] = cur[s];
            o[d + 3] = cur[s + 1];
            break;
          case 3:
            o[d] = cur[s];
            o[d + 1] = cur[s + 1];
            o[d + 2] = cur[s + 2];
            o[d + 3] = 255;
            break;
          default:
            Buffer.BlockCopy(cur, s, o, d, 4);
            break;
        }
      }
      (cur, prev) = (prev, cur);
    }
    return o;
  }

  static int Paeth(int a, int b, int c)
  {
    var p = a + b - c;
    int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
    return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
  }
}
