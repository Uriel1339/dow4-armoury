using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.Dow.ArmyPainter;
using KingArt.Rendering.DecalBaker;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoW4.Armoury;

/// <summary>
/// Paints a mounted piece with the scheme on show: the piece gets model data of its own (APid/APmaskA/APnuv made from
/// its maps, a bake mesh split by material type) and a baker of the game's own kind, run over the same modifier stack
/// as the unit's first baker. Mode b (default) applies the baked textures to the piece's material copy; mode a uses the
/// render texture's own material.
/// </summary>
internal static class Bake
{
  internal static bool Auto;
  internal static bool ShareStack;

  /// <summary>The piece's bake also draws the Painter's selection layer (its yellow fill), so a selected piece, or the
  /// part a piece takes its paint from, shows selected like the unit (step 2). Off since Dec 20 (Andreas: "selecting
  /// custom helmets still ruins them", the Sentinel dashboard "loses all its textures" when clicked; the layer's own
  /// maps are the unit's, so on a piece's layout they drew patches of the unit's texture). Dev bridge "selbake on".</summary>
  internal static bool WithSelection;

  /// <summary>The piece's baked maps get their smaller mip levels made again after each bake (Dec 16, Andreas: emblems
  /// "I zoom in ... turn grey. I zoom out they are blue-gold pattern weird"; the likely cause: the bake writes only the
  /// top level, so from further away the piece showed what an earlier bake or allocation left in the smaller levels).
  /// Off (dev bridge "mips off"): as before.</summary>
  internal static bool Mips = true;

  /// <summary>The modifier stack a piece bakes with: the scheme's layers (the unit baker holds them only while it bakes,
  /// Dec 14: 0 between bakes, so the piece kept its own colours; the Painter's scene keeps them all the time), as a list of
  /// our own (Andreas, Dec 14: the backpack stopped taking styles while a piece was on: handing the baker the scene's
  /// list itself let the bake change it under the Painter; ShareStack: the old way, for the dev bridge's test), and the
  /// selection layer.</summary>
  static Il2CppSystem.Collections.Generic.List<IModelTextureModifier<ArmyPainterModelBaker>>? Stack(ArmyPainterModelBakerScope src)
  {
    var stack = src._stack is { Count: > 0 } own ? own : Mounts.Scene?._modelTextureModifiers;
    if (ShareStack || stack == null)
    {
      return stack;
    }
    var copy = new Il2CppSystem.Collections.Generic.List<IModelTextureModifier<ArmyPainterModelBaker>>();
    for (var i = 0; i < stack.Count; i++)
    {
      copy.Add(stack[i]);
    }
    var sel = Mounts.Scene?._selectionModifiers;
    for (var i = 0; WithSelection && sel != null && i < sel.Count; i++)
    {
      if (sel[i] != null && !copy.Contains(sel[i]))
      {
        copy.Add(sel[i]);
      }
    }
    return copy;
  }

  internal static string Run(Mounted m, string mode)
  {
    var src = Mounts.FirstBaker ?? throw new InvalidOperationException("no Painter baker");
    var stack = Stack(src);
    var (painted, selected) = PartNumbers.Paint(stack);
    return Run(m, mode, src, stack, painted, selected);
  }

  static string Run(Mounted m, string mode, ArmyPainterModelBakerScope src,
    Il2CppSystem.Collections.Generic.List<IModelTextureModifier<ArmyPainterModelBaker>>? stack, HashSet<int> painted, HashSet<int> selected)
  {
    var srcData = src._modelData;
    if (m.Native == -2)
    {
      m.Native = PartNumbers.NativeUnder(m, out m.NativeHow);
    }
    // Which body part each material's texels say: when that changes (the player painted the piece, or the part under
    // it), the part map is made again and the piece gets a new baker.
    PartNumbers.Follow(m, painted);
    var body = PartNumbers.Choose(m, painted, selected);
    if (m.Data != null && !body.SequenceEqual(m.BodyOf))
    {
      Release(m);
    }
    // Dec 23: gradients (and patterns) read the bake mesh's positions: the piece's as it sits on the unit (BakeSpace),
    // set before a new baker is made too.
    var space = BakeSpace.Apply(m);
    if (m.Data == null)
    {
      m.BodyOf = body;
      // The bake's inputs are the piece's own textures (Pack.BaseTextures), never what the material shows: after a bake
      // it shows the last bake's render textures, and a new part map (Release above) disposes those first. Dec 20
      // (Andreas: "selecting custom helmet still breaks their texture"; the Eradicator helmet went black after a style
      // went on it): the new bake read the disposed textures and came out black.
      OwnLook(m);
      // The piece's own, shared by its mounts (Pack.SurfaceMaps): not in Owned.
      var oldFx = m.FxTex;
      (m.FxTex, m.NuvTex) = m.Pack.SurfaceMaps();
      if (oldFx != null && oldFx != m.FxTex && m.Owned.Remove(oldFx) && !oldFx.WasCollected)
      {
        Object.Destroy(oldFx);
      }
      // Dec 24: its wear map in the value proportions of the unit pairs it takes its paint from (WearMatch; in Owned).
      if (WearMatch.For(m, src) is { } matched)
      {
        m.FxTex = matched;
        m.Owned.Add(matched);
      }
      if (m.IdTex != null)
      {
        m.Owned.Remove(m.IdTex);
        if (!m.IdTex.WasCollected)
        {
          Object.Destroy(m.IdTex);
        }
      }
      var (id, lookup) = m.Pack.IdMap(m.TypeNames, body, m.BakeRemap);
      m.IdTex = id;
      m.Owned.Add(id);
      var data = ScriptableObject.CreateInstance(Il2CppType.Of<ArmyPainterModelData>()).Cast<ArmyPainterModelData>();
      data.name = "Armoury_" + m.Pack.Id;
      data._regionMaskTexture = id;
      data._effectMaskTexture = m.FxTex;
      data._meshDataTexture = m.NuvTex;
      data._regionMaskLookup = (Il2CppStructArray<int>)lookup;
      data._mesh = m.BakeMesh;
      var source = new Material(srcData._material) { name = "Armoury_" + m.Pack.Id + "_source" };
      foreach (var tex in new[] { "_BaseColorMap", "_NormalMap", "_MaskMap" })
      {
        source.SetTexture(tex, m.Look.GetTexture(tex));
      }
      m.Owned.Add(source);
      data._material = source;
      data._library = srcData._library;
      data._mipmaps = Mips;
      data._compression = false;
      data._culling = srcData._culling;
      m.Data = data;
      m.Owned.Add(data);
      m.Baker = new ArmyPainterModelBaker(data, src._library);
      // DoW4 Painter's mask clean leaves "Armoury_" model data alone (Painter agent, Dec 16): before that it handed every
      // later baker of a piece the piece's first part map (all colour presets looked alike until a restart). Needs a
      // DoW4 Painter newer than 0.10.1.
      m.Rt = m.Baker.Allocate(m.Look);
      m.CheckAt = Time.frameCount + CheckFrames;
    }
    else if (m.Blank > 0)
    {
      m.CheckAt = Time.frameCount + CheckFrames;
    }
    m.Baker!._stack = stack;
    var t = System.Diagnostics.Stopwatch.StartNew();
    // Dec 23 round 3: the piece's own position map (gradients), drawn for this bake and bound when it draws
    // (BakeSpace.Begin, SceneHooks).
    var posNote = BakeSpace.Begin(m, src._library);
    m.Baker.Bake(m.Rt!);
    var ms = t.Elapsed.TotalMilliseconds;
    Material shown;
    if (mode == "a")
    {
      shown = m.Rt!.Material;
    }
    else
    {
      m.Rt!.Apply(m.Look);
      shown = m.Look;
    }
    m.Renderer.sharedMaterial = shown;
    // A cutout pack (plume cards): the bake's base colour gets the piece's alpha back before the mips are made, and the
    // cards' material shows the bake too.
    var alpha = m.Pack.Cutout > 0f ? Cutout.RestoreAlpha(m, shown) : "";
    Cutout.Sync(m);
    var mips = (Mips ? RemakeMips(shown) : "") + alpha;
    Auto = true;
    return $"baked {m.Pack.Id} (mode {(mode == "a" ? "a" : "b")}, own part {m.N}, under it {m.Native}, parts {PartNumbers.Describe(m)}, {stack?.Count ?? 0} modifiers, {ms:F1} ms{mips}{space}{posNote})";
  }

  /// <summary>How long after a new bake its look is read back: the bake draws in a later frame.</summary>
  const int CheckFrames = 20;

  static readonly HashSet<string> FailTold = new();
  static int _checkedLogs;
  static float _retryAt;
  static int _retries;

  /// <summary>A bake failed: said once per piece and cause, the piece shown in its own look, and tried again (Tick).</summary>
  internal static void Failed(Mounted m, Exception e)
  {
    if (FailTold.Add(m.Pack.Id + "|" + e.Message))
    {
      Plugin.Logger.LogWarning($"Armoury: {m.Pack.Id}: painting it failed, shown in its own colours: {e}");
    }
    try
    {
      if (m.Alive && m.Look != null && !m.Look.WasCollected)
      {
        OwnLook(m);
        m.Renderer.sharedMaterial = m.Look;
        Cutout.Sync(m);
      }
    }
    catch (Exception x)
    {
      Plugin.Logger.LogWarning($"Armoury: {m.Pack.Id}: its own look: {x.Message}");
    }
    if (_retries < 5)
    {
      _retries++;
      _retryAt = Time.unscaledTime + 1f;
    }
  }

  /// <summary>A piece just went on: failed bakes may be tried again.</summary>
  internal static void Fresh() => _retries = 0;

  /// <summary>Every frame: a failed bake again (five times at most, a second apart), and new bakes checked.</summary>
  internal static void Tick()
  {
    if (_retryAt > 0f && Time.unscaledTime >= _retryAt)
    {
      _retryAt = 0f;
      SceneHooks.BakeAsked = true;
      Auto = true;
    }
    foreach (var m in Mounts.List)
    {
      if (m.CheckAt > 0 && Time.frameCount >= m.CheckAt && m.Alive)
      {
        m.CheckAt = 0;
        CheckLook(m);
        return;
      }
    }
  }

  /// <summary>
  /// Dec 26 (Nexus reports: helmets invisible without DoW4 Painter): the baked colour and mask maps read back small. Both
  /// empty: the bake drew nothing; it runs once more, and then the piece keeps its own look rather than an empty one. The
  /// first ones of a session go in the log, so a player's log says whether the paint arrived.
  /// </summary>
  static void CheckLook(Mounted m)
  {
    var (colour, colourNote) = Sum(m.Look, "_BaseColorMap", true);
    var (mask, maskNote) = Sum(m.Look, "_MaskMap", false);
    var empty = colour == 0 && mask == 0;
    if (empty || _checkedLogs < 5)
    {
      _checkedLogs++;
      var mat = m.Renderer.sharedMaterial;
      Plugin.Logger.LogInfo($"Armoury: {m.Pack.Id}: paint {(empty ? "EMPTY" : "arrived")} (colour {colourNote}; mask {maskNote}); "
        + $"drawn {m.Renderer.enabled && m.Go.activeInHierarchy}, on camera {m.Renderer.isVisible}, layer {m.Go.layer}, light layers {m.Renderer.renderingLayerMask}, "
        + $"material {(mat != null ? mat.shader.name + " queue " + mat.renderQueue : "none")}, DoW4 Painter {(Share.Painter ? "on" : "not loaded")}");
    }
    if (!empty)
    {
      m.Blank = 0;
      return;
    }
    if (++m.Blank == 1)
    {
      SceneHooks.BakeAsked = true;
      return;
    }
    Plugin.Logger.LogWarning($"Armoury: {m.Pack.Id}: the Painter's bake drew nothing on it twice: shown in its own colours");
    OwnLook(m);
    m.Renderer.sharedMaterial = m.Look;
    Cutout.Sync(m);
  }

  /// <summary>The sum of a map's channels (the colour map's without alpha) over 32 x 32 samples, and a note.</summary>
  internal static (long Sum, string Note) Sum(Material look, string name, bool colour)
  {
    var tex = look != null && !look.WasCollected ? look.GetTexture(name) : null;
    if (tex == null || tex.WasCollected)
    {
      return (0, "none");
    }
    long r = 0, g = 0, b = 0, a = 0;
    var px = WearMatch.Read(tex, 32, 32, colour);
    foreach (var c in px)
    {
      r += c.r;
      g += c.g;
      b += c.b;
      a += c.a;
    }
    var n = Math.Max(1, px.Length);
    return (r + g + b + (colour ? 0 : a), $"{tex.width}x{tex.height} mean {r / n},{g / n},{b / n},{a / n}");
  }

  static readonly HashSet<string> MipsTold = new();

  /// <summary>Each render texture the material shows with a mip chain the game doesn't fill gets its smaller levels from
  /// its top level now. Returns a note for the bake line ("" nothing to do).</summary>
  static string RemakeMips(Material mat)
  {
    var notes = new List<string>();
    foreach (var n in new[] { "_BaseColorMap", "_MaskMap", "_NormalMap" })
    {
      var tex = mat.HasProperty(n) ? mat.GetTexture(n) : null;
      if (tex == null || tex.WasCollected || tex.mipmapCount <= 1)
      {
        continue;
      }
      if (tex.TryCast<RenderTexture>() is { } rt && rt.useMipMap && !rt.autoGenerateMips && rt.IsCreated())
      {
        rt.GenerateMips();
        notes.Add($"{n} {rt.mipmapCount} mips made");
      }
      else
      {
        notes.Add($"{n} {tex.GetIl2CppType().Name} {tex.mipmapCount} mips left");
      }
    }
    var note = notes.Count > 0 ? ", " + string.Join(", ", notes) : "";
    if (note != "" && MipsTold.Add(note))
    {
      Plugin.Logger.LogInfo("Armoury: piece bake mips" + note);
    }
    return note;
  }

  internal static string All(string mode = "b")
  {
    var src = Mounts.FirstBaker ?? throw new InvalidOperationException("no Painter baker");
    var stack = Stack(src);
    var (painted, selected) = PartNumbers.Paint(stack);
    var o = new List<string>();
    foreach (var m in Mounts.List.ToArray())
    {
      // Dec 26: a piece that can't be baked keeps its own look; the others still get their paint.
      try
      {
        // a toggle only hides parts of the unit: nothing of it is drawn
        if (!GameParts.IsToggle(m.Pack.Id))
        {
          o.Add(Run(m, mode, src, stack, painted, selected));
        }
      }
      catch (Exception e)
      {
        Failed(m, e);
        o.Add($"{m.Pack.Id}: {e.Message}");
      }
    }
    return o.Count == 0 ? "nothing mounted" : string.Join("\n", o);
  }

  /// <summary>The bake's own objects go; the piece goes back to its own look.</summary>
  internal static void Release(Mounted m)
  {
    try
    {
      m.Rt?.Dispose();
      m.Baker?.Dispose();
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Armoury: releasing a bake: " + e.Message);
    }
    m.Rt = null;
    m.Baker = null;
    if (m.Data != null && !m.Data.WasCollected)
    {
      // The material copy made for this model data goes with it (a part map change makes both again).
      if (m.Data._material is { } source && !source.WasCollected && source.name.EndsWith("_source"))
      {
        m.Owned.Remove(source);
        Object.Destroy(source);
      }
      m.Owned.Remove(m.Data);
      Object.Destroy(m.Data);
    }
    m.Data = null;
    if (m.Alive && m.Look != null && !m.Look.WasCollected)
    {
      // Its own textures again: the bake's, which it showed, are gone.
      OwnLook(m);
      m.Renderer.sharedMaterial = m.Look;
      Cutout.Sync(m);
    }
  }

  /// <summary>The piece's material shows its own base colour, mask and normal textures again.</summary>
  static void OwnLook(Mounted m)
  {
    if (m.Look == null || m.Look.WasCollected)
    {
      return;
    }
    var (baseColor, mask, normal) = m.Pack.BaseTextures();
    m.Look.SetTexture("_BaseColorMap", baseColor);
    m.Look.SetTexture("_MaskMap", mask);
    m.Look.SetTexture("_NormalMap", normal);
  }
}

/// <summary>
/// Dec 24 (SW.RC: SM2 helmets came out darker and greyer than the stock helmet on the Space Wolves scheme; the
/// Armoury's DoW4 helmets too): the scheme's layers paint by the wear map's channels (APmaskA; each layer reads one
/// channel through a threshold and contrast), and a piece's map (Pack.SurfaceMaps, made from its curvature and normals)
/// holds other values than the unit's authored one, so the layers covered other shares of it. With the unit pair's mean
/// values on every texel the Mk VIII's painted metal still baked 15% darker (bridge "fxset"/"colourcheck"). Each material
/// of a piece now takes, channel by channel, the value distribution of the unit pair it takes its paint from (histogram
/// matching), in the unit's proportions; which texels take the high values is set per channel (Modes). The unit's maps
/// are read once per model from its first baker. Pieces read from the game's own models (GameParts) keep their
/// authored maps.
/// </summary>
internal static class WearMatch
{
  /// <summary>Fewer unit texels than this for a pair (at the map's full size): not matched to it.</summary>
  const int MinTexels = 256;

  /// <summary>MinTexels in the samples read (Load).</summary>
  static int _min = MinTexels;

  /// <summary>How each channel (R, G, B, A) is matched. 'm': by the piece's own value (its order kept: R, edge wear, sits
  /// on its edges). 'o': ranked by the piece's ambient occlusion, the most hidden texels taking the unit's highest values.
  /// 'n': ranked by a fixed noise (the unit's values spread evenly). '-': kept as made. Dec 24 in game: all four by the
  /// piece's own value darkened the tops of SM2 helmets to brown (the made map's G and B rise with the up-facing normal,
  /// so the unit's highest dirt and grime values all went on top). Compared on the Mk VIII (Ultramarines, then the Space
  /// Wolves scheme): "moo-" came out as the stock helmet; "mo--" and "mon-" greyer, "mm--" a black top. A (dust, a
  /// faint layer) stays as made. Dev bridge "wearmatch".</summary>
  internal static string Modes = "moo-";

  static IntPtr _for;
  static readonly Dictionary<int, int[]> Unit = new();
  static readonly HashSet<string> Told = new();

  /// <summary>A texture's texels (row 0 at the bottom) through a temporary render texture, at w x h (point: sampled
  /// without blending, for part numbers), copied out of the interop array in one go.</summary>
  internal static Color32[] Read(Texture tex, int w, int h, bool srgb, bool point = false)
  {
    var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
    var before = RenderTexture.active;
    var filter = tex.filterMode;
    Texture2D? read = null;
    try
    {
      if (point)
      {
        tex.filterMode = FilterMode.Point;
      }
      Graphics.Blit(tex, rt);
      tex.filterMode = filter;
      RenderTexture.active = rt;
      read = new Texture2D(w, h, TextureFormat.RGBA32, false, !srgb);
      read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
      read.Apply(false);
      return read.GetPixels32().AsSpan().ToArray();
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

  /// <summary>The unit's wear map histograms per (part, material type) pair, read when the model data changed.</summary>
  static bool Load(ArmyPainterModelData? md)
  {
    var id = md?._regionMaskTexture;
    var fx = md?._effectMaskTexture;
    if (md == null || id == null || fx == null)
    {
      return false;
    }
    if (_for == fx.Pointer && Unit.Count > 0)
    {
      return true;
    }
    Unit.Clear();
    _for = IntPtr.Zero;
    var clock = System.Diagnostics.Stopwatch.StartNew();
    // Dec 24 in game: both maps read at full size took 600 ms on the Intercessor (4096x2048) and 1.3 s on the Company
    // Master (4096x4096), nearly all of it the readback. At most 1024 texels a side, point sampled (part numbers don't
    // blend): the proportions stay; a pair needs as many samples as 256 full-size texels make there (at least 16).
    int fw = id.width, fh = id.height;
    var scale = Math.Min(1f, 1024f / Math.Max(fw, fh));
    int w = Math.Max(1, (int)(fw * scale)), h = Math.Max(1, (int)(fh * scale));
    var ids = Read(id, w, h, false, true);
    var fxs = Read(fx, w, h, false, true);
    _min = Math.Max(16, (int)(MinTexels * (double)w * h / ((double)fw * fh)));
    var read = clock.ElapsedMilliseconds;
    for (var t = 0; t < ids.Length; t++)
    {
      var c = ids[t];
      if (c.a < 128)
      {
        continue;
      }
      var key = ((c.r * 31 + 127) / 255) * 32 + (c.g * 31 + 127) / 255;
      if (!Unit.TryGetValue(key, out var hist))
      {
        Unit[key] = hist = new int[1024];
      }
      var f = fxs[t];
      hist[f.r]++;
      hist[256 + f.g]++;
      hist[512 + f.b]++;
      hist[768 + f.a]++;
    }
    _for = fx.Pointer;
    Plugin.Logger.LogInfo($"Armoury: unit wear map read for matching ({md.name}, {fw}x{fh} read at {w}x{h}, {Unit.Count} pairs, {read} ms reading, {clock.ElapsedMilliseconds} ms in all)");
    return true;
  }

  static int Count(int[] hist)
  {
    var n = 0;
    for (var v = 0; v < 256; v++)
    {
      n += hist[v];
    }
    return n;
  }

  /// <summary>Dec 29 (SW.RC: helmets that don't match on the Eliminator, Eradicator, Captain, Chief Librarian, Company Master...): the colour
  /// was right, the dirt wasn't. Those units have a few grimy texels of painted metal on the head part (a collar, a mask), and the whole
  /// helmet got their dirt. A part dirtier than the unit's armour plates by this much (0 to 255, dirt and grime together) no longer counts:
  /// the plates give the wear. "armour": always the plates, "part": always the part (as before).</summary>
  internal static string From = "auto";
  internal static float DirtMore = 20f;

  /// <summary>Mean of the dirt and grime channels (G and B).</summary>
  static float Dirt(int[] hist)
  {
    double sum = 0, n = 0;
    for (var v = 0; v < 256; v++)
    {
      sum += v * ((double)hist[256 + v] + hist[512 + v]);
      n += hist[256 + v] + hist[512 + v];
    }
    return n == 0 ? 0 : (float)(sum / n);
  }

  static readonly string[] PlateNames = { "torso", "chest", "arm", "leg", "shoulder", "foot", "backpack" };

  /// <summary>The wear of the unit's armour plates of a material type: torso, arms, legs, feet, shoulders and backpack together (all parts
  /// that have the type when none of those does); null when too little.</summary>
  static int[]? Plates(int k)
  {
    foreach (var named in new[] { true, false })
    {
      int[]? sum = null;
      foreach (var (key, hist) in Unit)
      {
        if (key % 32 != k || named && !PlateNames.Any(n => PartNumbers.BodyName(key / 32).Contains(n, StringComparison.OrdinalIgnoreCase)))
        {
          continue;
        }
        sum ??= new int[1024];
        for (var i = 0; i < sum.Length; i++)
        {
          sum[i] += hist[i];
        }
      }
      if (sum != null && Count(sum) >= _min)
      {
        return sum;
      }
    }
    return null;
  }

  /// <summary>Dev bridge "wearstats": per painted metal every part's texels and dirt, and the plates' together.</summary>
  internal static string Stats(string[] names) => string.Join("\n", Unit.Where(u => u.Key % 32 < names.Length && names[u.Key % 32].StartsWith("painted_metal", StringComparison.Ordinal))
    .GroupBy(u => u.Key % 32).OrderBy(g => g.Key).Select(g => $"{names[g.Key]}: plates {(Plates(g.Key) is { } p ? $"{Count(p)} dirt {Dirt(p):0}" : "none")};"
      + string.Join("", g.OrderBy(u => u.Key).Select(u => $" {PartNumbers.BodyName(u.Key / 32)} {Count(u.Value)}/{Dirt(u.Value):0}"))));

  /// <summary>The unit pair a material's histogram comes from: the pair it takes its paint from, else the part under
  /// the piece, else the unit's biggest pair of that material type (a piece painted on its own number).</summary>
  static int[]? Source(Mounted m, int k)
  {
    var b = k < m.BodyOf.Length ? m.BodyOf[k] : -1;
    var name = k < m.TypeNames.Length ? m.TypeNames[k] : "";
    var plates = name.StartsWith("painted_metal", StringComparison.Ordinal) && From != "part" ? Plates(k) : null;
    if (plates != null && (From == "armour" || b >= 0 && Unit.TryGetValue(b * 32 + k, out var its) && Count(its) >= _min && Dirt(its) > Dirt(plates) + DirtMore))
    {
      return plates;
    }
    if (b >= 0 && Unit.TryGetValue(b * 32 + k, out var h) && Count(h) >= _min)
    {
      return h;
    }
    if (m.Native >= 0 && Unit.TryGetValue(m.Native * 32 + k, out h) && Count(h) >= _min)
    {
      return h;
    }
    int[]? best = null;
    var most = _min - 1;
    foreach (var (key, hist) in Unit)
    {
      if (key % 32 == k && Count(hist) is var n && n > most)
      {
        most = n;
        best = hist;
      }
    }
    return best;
  }

  /// <summary>Texels in rising order: by occlusion (255 - ambient occlusion, the most hidden last), ties and the noise
  /// order broken by a fixed hash of the texel, so the same piece always comes out the same.</summary>
  static int[] Ranked(List<int> texels, byte[]? ao)
  {
    var keys = new long[texels.Count];
    var idx = texels.ToArray();
    for (var i = 0; i < idx.Length; i++)
    {
      var hsh = unchecked((uint)idx[i] * 2654435761u);
      hsh ^= hsh >> 15;
      keys[i] = ((long)(ao != null ? 255 - ao[idx[i]] : 0) << 32) | hsh;
    }
    Array.Sort(keys, idx);
    return idx;
  }

  /// <summary>The piece's wear map matched to the unit (a new texture for the mount to own); null when off, a game part,
  /// or nothing matched.</summary>
  internal static Texture2D? For(Mounted m, ArmyPainterModelBakerScope src) => For(m, src._modelData, null);

  /// <summary>A unit histogram as 256 evenly spread values per channel: small enough for the recipe, close enough to match by.</summary>
  static byte[] Spread(int[] hist)
  {
    var res = new byte[1024];
    for (var c = 0; c < 4; c++)
    {
      double total = 0, below = 0;
      for (var v = 0; v < 256; v++)
      {
        total += hist[c * 256 + v];
      }
      var u = 0;
      for (var i = 0; i < 256; i++)
      {
        while (u < 255 && (below + hist[c * 256 + u]) / total < (i + 0.5) / 256)
        {
          below += hist[c * 256 + u];
          u++;
        }
        res[c * 256 + i] = (byte)u;
      }
    }
    return res;
  }

  static int[]? Gather(string text)
  {
    var px = Convert.FromBase64String(text);
    if (px.Length != 1024)
    {
      return null;
    }
    var hist = new int[1024];
    for (var i = 0; i < 1024; i++)
    {
      hist[i / 256 * 256 + px[i]]++;
    }
    return hist;
  }

  /// <summary>md: the unit's model data. kept: the unit's wear per material as the Painter wrote it down (battles, Dec 29: they painted
  /// with the piece's own wear map, which buried helmets in dirt); null: read from md.</summary>
  internal static Texture2D? For(Mounted m, ArmyPainterModelData? md, Dictionary<string, string>? kept)
  {
    if (kept == null)
    {
      m.Wear = null;
    }
    var p = m.Pack;
    if (!Mounts.LookFix || GameParts.Owns(p.Id) || p.FxBytes.Length != p.Size * p.Size * 4 || p.Mat.Length != p.Size * p.Size)
    {
      return null;
    }
    try
    {
      if (kept == null && !Load(md))
      {
        return null;
      }
      var modes = Modes.Length == 4 ? Modes : "moo-";
      if (modes == "----")
      {
        return null;
      }
      var px = (byte[])p.FxBytes.Clone();
      var ao = p.Ao.Length == p.Mat.Length ? p.Ao : null;
      var matched = new List<string>();
      var remap = m.BakeRemap;
      // A zone that follows another one counts as part of it: its wear comes out as if the two were one zone.
      var asOne = Enumerable.Range(0, p.Materials.Length + 1).ToArray();
      foreach (var (zone, other) in p.Follows)
      {
        int z = Array.IndexOf(p.Materials, zone), o = Array.IndexOf(p.Materials, other);
        if (z >= 0 && o >= 0 && remap != null && remap.TryGetValue(zone, out var like) && like == (remap.TryGetValue(other, out var its) ? its : other))
        {
          asOne[z + 1] = o + 1;
        }
      }
      var mine = new int[1024];
      var lut = new byte[1024];
      var texels = new List<int>();
      for (var j = 0; j < p.Materials.Length; j++)
      {
        var name = p.Materials[j];
        var asName = remap != null && remap.TryGetValue(name, out var to) ? to : name;
        var k = Array.IndexOf(m.TypeNames, asName);
        if (k < 0 || (kept == null ? Source(m, k) : kept.TryGetValue(asName, out var text) ? Gather(text) : null) is not { } unit)
        {
          continue;
        }
        if (kept == null)
        {
          (m.Wear ??= new Dictionary<string, string>())[asName] = Convert.ToBase64String(Spread(unit));
        }
        Array.Clear(mine, 0, mine.Length);
        texels.Clear();
        for (var t = 0; t < p.Mat.Length; t++)
        {
          if (asOne[p.Mat[t]] != j + 1)
          {
            continue;
          }
          texels.Add(t);
          mine[px[t * 4]]++;
          mine[256 + px[t * 4 + 1]]++;
          mine[512 + px[t * 4 + 2]]++;
          mine[768 + px[t * 4 + 3]]++;
        }
        var n = texels.Count;
        if (n == 0)
        {
          continue;
        }
        var total = (double)Count(unit);
        int[]? byAo = null, byNoise = null;
        for (var c = 0; c < 4; c++)
        {
          var mode = modes[c] == 'o' && ao == null ? 'n' : modes[c];
          if (mode == 'm')
          {
            // each piece value goes to the unit value at the same place in its distribution (the middle of its own run)
            double below = 0, ub = 0;
            var u = 0;
            for (var v = 0; v < 256; v++)
            {
              var mid = (below + mine[c * 256 + v] / 2.0) / n;
              below += mine[c * 256 + v];
              while (u < 255 && (ub + unit[c * 256 + u]) / total < mid)
              {
                ub += unit[c * 256 + u];
                u++;
              }
              lut[c * 256 + v] = (byte)u;
            }
            foreach (var t in texels)
            {
              px[t * 4 + c] = lut[c * 256 + px[t * 4 + c]];
            }
          }
          else if (mode is 'o' or 'n')
          {
            // the piece's texels in rank order take the unit's values in rising order
            var order = mode == 'o' ? byAo ??= Ranked(texels, ao) : byNoise ??= Ranked(texels, null);
            double ub = 0;
            var u = 0;
            for (var r = 0; r < n; r++)
            {
              var q = (r + 0.5) / n;
              while (u < 255 && (ub + unit[c * 256 + u]) / total < q)
              {
                ub += unit[c * 256 + u];
                u++;
              }
              px[order[r] * 4 + c] = (byte)u;
            }
          }
        }
        matched.Add(name);
      }
      if (matched.Count == 0)
      {
        return null;
      }
      var tex = new Texture2D(p.Size, p.Size, TextureFormat.RGBA32, false, true) { name = $"Armoury_{p.Id}_APmaskA_matched", wrapMode = TextureWrapMode.Clamp };
      tex.LoadRawTextureData((Il2CppStructArray<byte>)px);
      tex.Apply(false, false);
      return tex;
    }
    catch (Exception e)
    {
      if (Told.Add(p.Id))
      {
        Plugin.Logger.LogInfo($"Armoury: {p.Id}: wear map kept as made ({e.Message})");
      }
      return null;
    }
  }
}
