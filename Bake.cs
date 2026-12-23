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
      (m.FxTex, m.NuvTex) = m.Pack.SurfaceMaps();
      if (m.IdTex != null)
      {
        m.Owned.Remove(m.IdTex);
        if (!m.IdTex.WasCollected)
        {
          Object.Destroy(m.IdTex);
        }
      }
      var (id, lookup) = m.Pack.IdMap(m.TypeNames, body, m.Remap);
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
      o.Add(Run(m, mode, src, stack, painted, selected));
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
