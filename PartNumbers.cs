using KingArt.Dow.ArmyPainter;
using UnityEngine;
using Object = UnityEngine.Object;
using V3 = System.Numerics.Vector3;

namespace DoW4.Armoury;

/// <summary>
/// Step 2, the Armoury's side (Andreas, Dec 16: part numbers saved; "everything needs to come over via our website and
/// back as well as locally", the decals' rules). The game paints by pairs (body part P, material type M). Each piece
/// gets a body part number of its own (N: one the unit has no material on, "_none" names first), kept in its pick and
/// in the scheme code text ("n"), so a style the player puts on the piece stays on that piece after a reload and on
/// another PC. Until the scheme paints the piece's own pair (N, M), the piece takes the paint of the unit's part under
/// it for that material (inherit until painted), else of a part of the unit with that material (the torso first), so
/// it looks like the armour it sits on; a material the unit has nowhere (wax, parchment on the Intercessor) keeps the
/// piece's own colour until the player paints it. Dec 16 bug this also fixes: every piece baked as body part 0
/// ("base" on Space Marines), where Andreas's scheme had one style for all four painted metals, so the colour presets
/// ("scheme 1..4") all looked the same.
/// </summary>
internal static class PartNumbers
{
  /// <summary>Which body parts the unit has each material type on (bit P of [M]), over all its bakers.</summary>
  internal static int[] Used()
  {
    var used = new int[32];
    var bakers = Mounts.Scene?._bakers;
    for (var i = 0; bakers != null && i < bakers.Count; i++)
    {
      var lk = bakers[i]?._modelData?._regionMaskLookup;
      for (var k = 0; lk != null && k < lk.Length && k < 32; k++)
      {
        used[k] |= lk[k];
      }
    }
    return used;
  }

  internal static string BodyName(int p)
  {
    var names = Mounts.Scene?._archetype?.BodyPartMapping;
    return names != null && p >= 0 && p < names.Length ? names[p] ?? "" : "";
  }

  /// <summary>The body parts no material of the unit is on, "_none" names first (the others, like the Intercessor's
  /// jetpack and chainsword numbers, may belong to its other wargear).</summary>
  internal static List<int> Free()
  {
    var any = 0;
    foreach (var u in Used())
    {
      any |= u;
    }
    return Enumerable.Range(1, 31).Where(p => (any & (1 << p)) == 0)
      .OrderBy(p => BodyName(p) == "_none" ? 0 : 1).ThenBy(p => p).ToList();
  }

  /// <summary>The piece's own number: the pick's when it is still free on this unit and no other piece on show has it,
  /// else (Dec 31) the one the same piece has on another model of the unit, else the first one no piece of the unit has,
  /// else the first free one on this model, else a spare one (-1: not even that; the piece then bakes as body part 0, as
  /// before step 2).</summary>
  internal static int Assign(int? wanted, Mounted self)
  {
    var free = Free();
    var taken = Mounts.List.Where(m => m != self && m.Alive && m.N >= 0).Select(m => m.N).ToHashSet();
    if (wanted is { } w && !taken.Contains(w) && (free.Contains(w) || free.All(taken.Contains) && BodyName(w) == "_none"))
    {
      return w;
    }
    var (mine, others) = Picks.Numbers(self.Pack.Id);
    var open = free.Where(p => !taken.Contains(p)).ToList();
    if (open.Count > 0)
    {
      return open.OrderBy(p => others.Contains(p) ? 2 : mine.Contains(p) ? 0 : 1).First(); // (a stable sort: the first of the best)
    }
    var own = self.Pack.OwnTypes(self.TypeNames, self.Remap);
    return Spare(taken.Concat(others).ToHashSet(), own) is var n and >= 0 ? n : Spare(taken, own);
  }

  /// <summary>Dec 31 (Imperial555551: the visor of a helmet on the Infiltrator and the groin of its armour took each other's
  /// colour): the Infiltrator's part mask has stray dots of every number, so none counted as free, the piece got none of its own
  /// and baked as body part 0, "base". A number without a name ("_none") is no part of the unit, only such dots: the one the
  /// fewest of the piece's own materials are on.</summary>
  static int Spare(HashSet<int> taken, IEnumerable<int> types)
  {
    var used = Used();
    var own = types.Where(k => k >= 0 && k < used.Length).ToList();
    int Dots(IEnumerable<int> of, int p) => of.Count(k => (used[k] & (1 << p)) != 0);
    return Enumerable.Range(1, 31).Where(p => BodyName(p) == "_none" && !taken.Contains(p))
      .OrderBy(p => Dots(own, p)).ThenBy(p => Dots(Enumerable.Range(0, used.Length), p)).ThenBy(p => p).FirstOrDefault(-1);
  }

  /// <summary>The pairs the scheme on show paints (a brush layer's regions hold them), as P * 32 + M, and the pairs the
  /// Painter has selected.</summary>
  internal static (HashSet<int> Painted, HashSet<int> Selected) Paint(Il2CppSystem.Collections.Generic.List<KingArt.Rendering.DecalBaker.IModelTextureModifier<ArmyPainterModelBaker>>? stack)
  {
    var painted = new HashSet<int>();
    for (var i = 0; stack != null && i < stack.Count; i++)
    {
      var layer = stack[i]?.Cast<Il2CppSystem.Object>()?.TryCast<ArmyPainterBrushLayer>();
      var regs = layer?._regions;
      for (var r = 0; regs != null && r < regs.Count; r++)
      {
        var p = regs[r];
        if (p.x >= 0 && p.x < 32 && p.y >= 0 && p.y < 32)
        {
          painted.Add(p.x * 32 + p.y);
        }
      }
    }
    var selected = new HashSet<int>();
    var sel = Mounts.Scene?._selectedBodyParts;
    for (var i = 0; sel != null && i < sel.Count; i++)
    {
      selected.Add(sel[i].x * 32 + sel[i].y);
    }
    return (painted, selected);
  }

  /// <summary>Which of the piece's zones take another zone's paint now (Pack.Follows): the ones the scheme doesn't paint and
  /// the player gave no colour. Before every bake; Choose then goes by it. A click still finds the zone itself
  /// (PieceParts), so a style put on it paints the piece's own pair and it stops following.</summary>
  internal static void Follow(Mounted m, HashSet<int> painted)
  {
    Dictionary<string, string>? now = null;
    foreach (var (zone, other) in m.Pack.Follows)
    {
      var k = Array.IndexOf(m.TypeNames, zone);
      if (m.Remap?.ContainsKey(zone) == true || (m.N >= 0 && k >= 0 && painted.Contains(m.N * 32 + k)))
      {
        continue;
      }
      (now ??= new Dictionary<string, string>())[zone] = m.Remap != null && m.Remap.TryGetValue(other, out var to) ? to : other;
    }
    m.Following = now;
  }

  /// <summary>Per material type the piece has, the body part its texels say: its own number when the scheme paints the
  /// piece's own pair, else the part under the piece when the scheme paints that pair,
  /// else another part of the unit with that material (the torso first), else its own number (its own colour).</summary>
  internal static int[] Choose(Mounted m, HashSet<int> painted, HashSet<int> selected)
  {
    var own = m.N >= 0 ? m.N : 0;
    var used = Used();
    var body = Enumerable.Repeat(-1, 32).ToArray();
    var mine = m.Pack.OwnTypes(m.TypeNames, m.BakeRemap);
    foreach (var k in m.Pack.TypesOf(m.TypeNames, m.BakeRemap))
    {
      if (mine.Contains(k))
      {
        body[k] = own;
        continue;
      }
      // Dec 19 (Andreas: a clicked helmet "turned into a weird grey texture", kept until removed): selecting the piece's
      // own pair no longer switches it to that pair while the scheme has no paint for it. A style put on the selection
      // makes the scheme paint the pair, and the piece then takes it.
      if (m.N >= 0 && painted.Contains(m.N * 32 + k))
      {
        body[k] = m.N;
      }
      else if (m.Force != null && m.Force.TryGetValue(k, out var forced) && painted.Contains(forced * 32 + k))
      {
        body[k] = forced;
      }
      else if (m.Native >= 0 && painted.Contains(m.Native * 32 + k))
      {
        body[k] = m.Native;
      }
      else if (Replaced(m, k, painted, used) is var r and >= 0)
      {
        body[k] = r;
      }
      else
      {
        body[k] = Fallback(k, painted, used) is var f and >= 0 ? f : own;
      }
    }
    return body;
  }

  /// <summary>What Choose would say with the piece on the unit's other role: the part under it is then the sergeant's
  /// ("helmet" to "sergeant_helmet"), or the trooper's for a sergeant on show. Null when the unit has no such pair of parts,
  /// or nothing changes.</summary>
  internal static int[]? OtherRole(Mounted m)
  {
    const string Sergeant = "sergeant_";
    if (m.Native < 0 || m.BodyOf.Length == 0)
    {
      return null;
    }
    var name = BodyName(m.Native);
    var other = name.StartsWith(Sergeant, StringComparison.OrdinalIgnoreCase) ? name[Sergeant.Length..] : Sergeant + name;
    var names = Mounts.Scene?._archetype?.BodyPartMapping;
    var at = -1;
    for (var i = 0; name != "" && names != null && i < names.Length && i < 32; i++)
    {
      if (string.Equals(names[i] ?? "", other, StringComparison.OrdinalIgnoreCase))
      {
        at = i;
        break;
      }
    }
    if (at < 0)
    {
      return null;
    }
    var (painted, selected) = Paint(Mounts.Scene?._modelTextureModifiers);
    var own = m.Native;
    try
    {
      m.Native = at;
      var body = Choose(m, painted, selected);
      return body.SequenceEqual(m.BodyOf) ? null : body;
    }
    finally
    {
      m.Native = own;
    }
  }

  /// <summary>
  /// Dec 25 (a player: the same helmet looked dirty on some units; compared on the Bladeguard and the Captain): a part the
  /// piece replaces that the scheme paints with this material, in the order the pack lists them. The Captain's head
  /// part is his bare head (flesh, hair), so the helmet's painted metal came from his torso, with the torso's grime; his
  /// own helmet (part 2, on the hip) has it. -1 when none (then the torso fallback).
  /// </summary>
  static int Replaced(Mounted m, int k, HashSet<int> painted, int[] used)
  {
    if (m.Pack.Replaces == "")
    {
      return -1;
    }
    foreach (var p in Hide.PartsOf(m.Pack.Replaces))
    {
      if (p >= 0 && p < 32 && p != m.Native && (used[k] & (1 << p)) != 0 && painted.Contains(p * 32 + k))
      {
        return p;
      }
    }
    return -1;
  }

  /// <summary>A part of the unit (not another piece's own number) the scheme paints with that material: the torso or
  /// chest by name, else any but the base, else the base.</summary>
  static int Fallback(int k, HashSet<int> painted, int[] used)
  {
    var with = Enumerable.Range(0, 32).Where(p => (used[k] & (1 << p)) != 0 && painted.Contains(p * 32 + k)).ToList();
    if (with.Count == 0)
    {
      return -1;
    }
    foreach (var name in new[] { "torso", "chest", "body" })
    {
      var p = with.FirstOrDefault(x => BodyName(x).Contains(name, StringComparison.OrdinalIgnoreCase), -1);
      if (p >= 0)
      {
        return p;
      }
    }
    var notBase = with.FirstOrDefault(x => !BodyName(x).Equals("base", StringComparison.OrdinalIgnoreCase), -1);
    return notBase >= 0 ? notBase : with[0];
  }

  /// <summary>The colour each pair ends up with before wear and edge light: the last layer over it that has no channel of its own.</summary>
  internal static Dictionary<int, Color> Colours(Il2CppSystem.Collections.Generic.List<KingArt.Rendering.DecalBaker.IModelTextureModifier<ArmyPainterModelBaker>>? stack)
  {
    var res = new Dictionary<int, Color>();
    for (var i = 0; stack != null && i < stack.Count; i++)
    {
      var layer = stack[i]?.Cast<Il2CppSystem.Object>()?.TryCast<ArmyPainterBrushLayer>();
      if (layer == null || (int)layer.effectMask.channels != 0)
      {
        continue;
      }
      var regs = layer._regions;
      for (var r = 0; regs != null && r < regs.Count; r++)
      {
        res[regs[r].x * 32 + regs[r].y] = layer.color;
      }
    }
    return res;
  }

  /// <summary>The Basic colour (its identifier) the game gives each pair of the unit type on show.</summary>
  internal static Dictionary<int, string> BasicOf()
  {
    var res = new Dictionary<int, string>();
    var vm = PainterHooks.Painter;
    var data = vm?._workingScheme ?? vm?.SelectedPreset?.SchemeData;
    var arch = Mounts.Scene?._archetype?.Identifier ?? "";
    if (data == null || arch == "" || !data.TryGetArchetypeData(arch, out var ad) || ad?.BaseMaterialTargets is not { } targets)
    {
      return res;
    }
    for (var i = 0; i < targets.Count; i++)
    {
      if (targets[i]?.MaterialTargets is not { } list)
      {
        continue;
      }
      for (var j = 0; j < list.Count; j++)
      {
        res[list[j].x * 32 + list[j].y] = targets[i].AssignedMaterialIdentifier ?? "";
      }
    }
    return res;
  }

  internal static string ArmourBridge()
  {
    var colours = Colours(Mounts.Scene?._modelTextureModifiers);
    var basic = BasicOf();
    var names = Mounts.TypeNames();
    var o = new List<string>();
    foreach (var g in colours.Where(kv => names.Length > kv.Key % 32 && names[kv.Key % 32].StartsWith("painted_metal", StringComparison.Ordinal)).OrderBy(kv => kv.Key % 32).ThenBy(kv => kv.Key / 32).GroupBy(kv => kv.Key % 32))
    {
      o.Add(names[g.Key] + ": " + string.Join(" ", g.Select(kv => $"{kv.Key / 32}{BodyName(kv.Key / 32)}=#{ColorUtility.ToHtmlStringRGB(kv.Value)}/{(basic.TryGetValue(kv.Key, out var b) ? b : "-")}")));
    }
    return string.Join("\n", o);
  }

  internal static readonly string[] Cloths = { "cloth_1", "cloth_2" };

  /// <summary>
  /// Cloth on a piece follows the scheme (Andreas, Dec 16: "cloth should link to a scheme painted layer"), unless the
  /// player picked a colour or "own" for it. In order: the unit's own layer of that cloth (nothing to change: the bake
  /// takes it, the part under the piece first); the unit's other cloth layer; a parchment layer; the scheme's Secondary
  /// colour on this unit type, then its Primary (the Basic slot's first pair the scheme paints whose material type the
  /// piece doesn't use itself). Adds to <paramref name="remap"/> (cloth -> the type it bakes as) and sets m.Force (that
  /// type -> the slot's body part). Runs when the piece goes on (another scheme or unit puts it on again).
  /// </summary>
  internal static void LinkCloth(Mounted m, Dictionary<string, string> remap)
  {
    m.ClothHow.Clear();
    var cloths = m.Pack.Materials.Where(c => Cloths.Contains(c) && !remap.ContainsKey(c) && Paints.Raw(m.PaintAs, c) != "own").ToList();
    if (cloths.Count == 0)
    {
      return;
    }
    var (painted, _) = Paint(Mounts.Scene?._modelTextureModifiers);
    if (painted.Count == 0)
    {
      return;
    }
    var names = m.TypeNames;
    int Index(string n) => Array.IndexOf(names, n);
    bool Painted(int k) => k >= 0 && Enumerable.Range(0, 32).Any(p => painted.Contains(p * 32 + k));
    // Types the piece's other texels bake as: a slot's pair must not be one of them (its body part would move them too).
    var own = m.Pack.Materials.Where(x => !cloths.Contains(x)).Select(x => remap.TryGetValue(x, out var to) ? to : x).Select(Index).ToHashSet();
    foreach (var c in cloths)
    {
      var other = c == "cloth_1" ? "cloth_2" : "cloth_1";
      if (Painted(Index(c)))
      {
        m.ClothHow[c] = "its own " + c.Replace('_', ' ') + " layer";
      }
      else if (Painted(Index(other)))
      {
        remap[c] = other;
        m.ClothHow[c] = "the unit's " + other.Replace('_', ' ') + " layer";
      }
      else if (Painted(Index("parchment")))
      {
        remap[c] = "parchment";
        m.ClothHow[c] = "the unit's parchment layer";
      }
      else if (Slot(painted, own, "Secondary") is { } sec)
      {
        Link(m, remap, c, sec, "scheme Secondary");
      }
      else if (Slot(painted, own, "Primary") is { } pri)
      {
        Link(m, remap, c, pri, "scheme Primary");
      }
      else
      {
        m.ClothHow[c] = "own (no scheme layer found)";
      }
    }
  }

  /// <summary>Zones that take their paint from a named body part of the unit (part.json "paint_like").</summary>
  internal static void LikePart(Mounted m, Dictionary<string, string> remap)
  {
    foreach (var (zone, part) in m.Pack.PaintLike)
    {
      var k = Array.IndexOf(m.TypeNames, zone);
      var p = Enumerable.Range(0, 32).FirstOrDefault(x => BodyName(x) == part, -1);
      if (k >= 0 && k < 32 && p >= 0 && !remap.ContainsKey(zone) && m.Force?.ContainsKey(k) != true)
      {
        (m.Force ??= new Dictionary<int, int>())[k] = p;
      }
    }
  }

  static void Link(Mounted m, Dictionary<string, string> remap, string cloth, (int P, int M) pair, string how)
  {
    remap[cloth] = m.TypeNames[pair.M];
    (m.Force ??= new Dictionary<int, int>())[pair.M] = pair.P;
    m.ClothHow[cloth] = $"{how} ({pair.P} {BodyName(pair.P)}, {m.TypeNames[pair.M].Replace('_', ' ')})";
  }

  /// <summary>The first pair a Basic colour's material targets on the unit type on show that the scheme paints and whose
  /// type isn't in <paramref name="avoid"/>; null when none.</summary>
  static (int P, int M)? Slot(HashSet<int> painted, HashSet<int> avoid, string colour)
  {
    try
    {
      var vm = PainterHooks.Painter;
      var data = vm?._workingScheme ?? vm?.SelectedPreset?.SchemeData;
      var arch = Mounts.Scene?._archetype?.Identifier ?? "";
      if (data?.BaseValues == null || arch == "" || !data.TryGetArchetypeData(arch, out var ad) || ad?.BaseMaterialTargets is not { } targets)
      {
        return null;
      }
      var type = colour == "Secondary" ? Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter.SimpleColorType.Secondary
        : Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter.SimpleColorType.Primary;
      var link = data.BaseValues.GetStructureColorData(type)?.MaterialLink;
      if (string.IsNullOrEmpty(link))
      {
        return null;
      }
      for (var i = 0; i < targets.Count; i++)
      {
        if (targets[i]?.AssignedMaterialIdentifier != link || targets[i].MaterialTargets is not { } list)
        {
          continue;
        }
        for (var j = 0; j < list.Count; j++)
        {
          var v = list[j];
          if (v.x >= 0 && v.x < 32 && v.y >= 0 && v.y < 32 && !avoid.Contains(v.y) && painted.Contains(v.x * 32 + v.y))
          {
            return (v.x, v.y);
          }
        }
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Armoury: scheme slots for cloth: " + e.Message);
    }
    return null;
  }

  /// <summary>Per material the piece has: "wax 7 own", "painted metal 1 from 4" (dev bridge, bake lines).</summary>
  internal static string Describe(Mounted m)
  {
    var o = new List<string>();
    for (var k = 0; k < m.BodyOf.Length; k++)
    {
      if (m.BodyOf[k] < 0)
      {
        continue;
      }
      var name = k < m.TypeNames.Length ? m.TypeNames[k].Replace('_', ' ') : "type " + k;
      var b = m.BodyOf[k];
      o.Add(b == m.N ? $"{name} {m.N}/{k} own" : $"{name} from {b} {BodyName(b)}{(b == m.Native ? " (under it)" : "")}");
    }
    o.AddRange((m.Following ?? new Dictionary<string, string>()).Select(kv => $"{kv.Key.Replace('_', ' ')} like {kv.Value.Replace('_', ' ')}"));
    o.AddRange(m.ClothHow.Select(kv => $"{kv.Key.Replace('_', ' ')} as {kv.Value}"));
    return o.Count == 0 ? "none" : string.Join(", ", o);
  }

  /// <summary>
  /// The unit's body part under a piece: a ray from just outside the piece's origin back along its outward axis onto the
  /// unit's drawn meshes in the pose on show, the hit's texture coordinates read on the unit's part mask (the game's
  /// APid). -1 when nothing is under it or the mask can't be read.
  /// </summary>
  internal static int NativeUnder(Mounted m, out string how)
  {
    how = "";
    var model = m.Model;
    if (model == null || model.WasCollected || !m.Alive)
    {
      how = "no model";
      return -1;
    }
    // Dec 21 (Andreas, the SM2 pad: "why the material disappears based on position"): a piece in a part's place
    // (part.json "replaces") takes that part's paint wherever it sits. The ray below is for pieces on top of the armour.
    if (m.Pack.Replaces != "" && !GameParts.IsToggle(m.Pack.Id))
    {
      var listed = Hide.PartsOf(m.Pack.Replaces);
      if (Hide.MostHidden(m.Pack.Id, listed) is var rp and >= 0)
      {
        how = $"in the place of part {rp}";
        return rp;
      }
      // Its rule hid nothing yet, or another piece's rule had hidden the part first (Dec 21: the ZC pad put on over the
      // SM2 pad took foot_left's paint): the first listed part the unit has paint on.
      var any = Used().Aggregate(0, (a, u) => a | u);
      if (listed.FirstOrDefault(p => p >= 0 && p < 32 && (any & (1 << p)) != 0, -1) is var lp and >= 0)
      {
        how = $"in the place of part {lp} (listed)";
        return lp;
      }
    }
    // Dec 26 (Buzzsnap's pieces): the unit's part they hide most of, or hang at.
    if (GameParts.PaintUnder(m.Pack.Id) is var gp and >= 0)
    {
      how = $"in the place of part {gp}";
      return gp;
    }
    // Out of the surface: a named mount's search direction in the unit's axes as the bone carries them; for a clicked
    // spot the frame is the surface's own (+Z out), which DirOf gives as +Z.
    var outward = (m.Bone.rotation * m.Frame * Mounts.DirOf(m.MountName)).normalized;
    var origin = m.Go.transform.position;
    var hit = Posed.Raycast(model, origin + outward * 0.15f, -outward);
    if (hit == null || hit.Dist > 0.4f)
    {
      // Nothing straight under it (a piece standing off an edge): the nearest point of the unit's meshes.
      hit = Nearest(model, origin);
      how = "nearest vertex";
    }
    else
    {
      how = FormattableString.Invariant($"under it, {(hit.Dist - 0.15f) * 100:0.0} cm");
    }
    if (hit == null || hit.Uv.x < 0)
    {
      how += hit == null ? "; no surface" : "; no texture coordinates";
      return -1;
    }
    var part = UnitMask.At(hit.Uv, hit.MeshName);
    how += part is { } pp ? $"; mask {pp.x}/{pp.y} at uv {hit.Uv.x:0.000},{hit.Uv.y:0.000}" : "; no part in the mask there";
    return part?.x ?? -1;
  }

  /// <summary>The unit's mesh vertex nearest a point, as a hit with its texture coordinates.</summary>
  static Hit? Nearest(Transform model, Vector3 at)
  {
    var p = new V3(at.x, at.y, at.z);
    Hit? best = null;
    var bestD = float.MaxValue;
    foreach (var mesh in Posed.Read(model))
    {
      for (var i = 0; i < mesh.V.Length; i++)
      {
        var d = V3.DistanceSquared(mesh.V[i], p);
        if (d < bestD && mesh.Uv.Length == mesh.V.Length)
        {
          bestD = d;
          best = new Hit { Renderer = mesh.R, Skin = mesh.Skin, Dist = (float)Math.Sqrt(d), Uv = mesh.Uv[i], MeshName = mesh.MeshName };
        }
      }
    }
    return best;
  }
}

/// <summary>The unit's part mask (APid: R body part, G material type, as index * 255 / 31; A coverage), read one texel
/// area at a time through a render target (the game's masks aren't readable), the way DoW4 Painter reads them.</summary>
internal static class UnitMask
{
  /// <summary>The pair at texture coordinates on the unit's mesh of that name (its own model data's mask first; else the
  /// first mask with a part there): the covered texel nearest the point within 4 texels.</summary>
  internal static Vector2Int? At(Vector2 uv, string meshName)
  {
    var datas = new List<ArmyPainterModelData>();
    var bakers = Mounts.Scene?._bakers;
    for (var i = 0; bakers != null && i < bakers.Count; i++)
    {
      if (bakers[i]?._modelData is { } md && !md.WasCollected)
      {
        datas.Add(md);
      }
    }
    // Dec 21: with Rem-Forge's Mark VII on, the skin's mesh is its copy "RemForge_MkVII_main_LOD0"; matched as the game's
    // mesh it copies (Hide.MeshKey), or the first mask with a part there was another mesh's (a helmet took the left
    // foot's paint, the SM2 pad the base's).
    var key = Hide.MeshKey(meshName);
    var own = datas.Where(md => md.SourceMesh is { } sm && Hide.MeshKey(sm.name) == key).ToList();
    foreach (var md in own.Concat(datas.Except(own)))
    {
      if (md._regionMaskTexture is { } tex && Read(tex, uv) is { } part)
      {
        return part;
      }
    }
    return null;
  }

  static Vector2Int? Read(Texture tex, Vector2 uv)
  {
    const int R = 4;
    int w = tex.width, h = tex.height;
    var cx = Math.Clamp((int)((uv.x - Mathf.Floor(uv.x)) * w), 0, w - 1);
    var cy = Math.Clamp((int)((uv.y - Mathf.Floor(uv.y)) * h), 0, h - 1);
    int x0 = Math.Max(0, cx - R), y0 = Math.Max(0, cy - R);
    int x1 = Math.Min(w - 1, cx + R), y1 = Math.Min(h - 1, cy + R);
    int bw = x1 - x0 + 1, bh = y1 - y0 + 1;
    var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
    var before = RenderTexture.active;
    Texture2D? read = null;
    try
    {
      Graphics.Blit(tex, rt);
      RenderTexture.active = rt;
      read = new Texture2D(bw, bh, TextureFormat.RGBA32, false, true);
      read.ReadPixels(new Rect(x0, y0, bw, bh), 0, 0, false);
      read.Apply(false);
      var px = read.GetPixels32();
      Vector2Int? best = null;
      var bestD = int.MaxValue;
      for (var y = 0; y < bh; y++)
      {
        for (var x = 0; x < bw; x++)
        {
          var c = px[y * bw + x];
          var d = (x0 + x - cx) * (x0 + x - cx) + (y0 + y - cy) * (y0 + y - cy);
          if (c.a >= 128 && d < bestD)
          {
            bestD = d;
            best = new Vector2Int((c.r * 31 + 127) / 255, (c.g * 31 + 127) / 255);
          }
        }
      }
      return best;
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

/// <summary>
/// Dev probe (bridge "watchsel"): where the game drops a selection of a piece's pair. Dec 16, selpart 17/7 on the
/// Intercessor: the scene held 17/7, 0.4 s later 8/1 (the part under the cursor) or nothing, while a native pair (5/22)
/// stayed. This logs each change of the scene's selected parts (frame, time, the hovered part) and every call of
/// SetSelectedBodyParts with its managed callers (a call from the game's own code shows no mod frame).
/// </summary>
[HarmonyLib.HarmonyPatch]
internal static class SelWatch
{
  internal static bool On;
  static string _last = "";

  static string Now()
  {
    var sel = Mounts.Scene?._selectedBodyParts;
    return sel == null ? "none" : $"{sel.Count}: " + string.Join(" ", Enumerable.Range(0, sel.Count).Select(i => $"{sel[i].x}/{sel[i].y}"));
  }

  /// <summary>Every frame (Driver).</summary>
  internal static void Tick()
  {
    if (!On || Mounts.Scene == null)
    {
      return;
    }
    var now = Now();
    if (now != _last)
    {
      Plugin.Logger.LogInfo($"Armoury watchsel: frame {Time.frameCount} t {Time.unscaledTime:0.000}: selected {_last} -> {now}; hovered {Mounts.Scene._hoveredBodyPart}; selection layers {Mounts.Scene._selectionModifiers?.Count ?? 0}");
      _last = now;
    }
  }

  [HarmonyLib.HarmonyPrefix, HarmonyLib.HarmonyPatch(typeof(Assets.Code.ArmyPainter.ArmyPainterSceneManager), nameof(Assets.Code.ArmyPainter.ArmyPainterSceneManager.SetSelectedBodyParts))]
  static void Setting(Il2CppSystem.Collections.Generic.List<Vector2Int> parts)
  {
    if (!On)
    {
      return;
    }
    try
    {
      var list = parts == null ? "null" : $"{parts.Count}: " + string.Join(" ", Enumerable.Range(0, Math.Min(parts.Count, 12)).Select(i => $"{parts[i].x}/{parts[i].y}"));
      var callers = new System.Diagnostics.StackTrace(1, false).GetFrames()
        .Select(f => f.GetMethod()).Where(m => m != null).Take(6)
        .Select(m => $"{m!.DeclaringType?.Name}.{m.Name}");
      Plugin.Logger.LogInfo($"Armoury watchsel: frame {Time.frameCount} SetSelectedBodyParts({list}) from {string.Join(" < ", callers)}");
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Armoury watchsel: " + e.Message);
    }
  }
}
