using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace DoW4.Armoury;

/// <summary>
/// What battle support holds on the graphics card (Dec 23, 17:08: the PC hung during a battle's load with the build that
/// made a part mask copy per battle bake and released the one before it while the bake's command buffer could still
/// draw into it). Counted from the objects themselves (size, format, mip levels): the piece bakes' textures, their
/// position and part maps, the part mask copies; the part masks read back (main memory) and the mesh copies alongside.
/// Logged when a battle starts and ends and each time it grows past another 256 MB, and capped by [Battle]
/// MaxTextureMB: a texture that would go past it isn't made, and a battle over it turns its pieces off.
/// </summary>
internal static class BattleBudget
{
  internal sealed class Count
  {
    public int Textures;
    public long Bytes;
    public int Kinds;
    public long KindBytes;
    public int MaskCopies;
    public long MaskBytes;
    public int CpuMasks;
    public long CpuMaskBytes;
    public int MeshCopies;
    public int PieceMeshes;

    public override string ToString() =>
      $"{Textures} texture(s) {Mb(Bytes)} MB ({BattleKinds.Shrunk} piece(s) made smaller; piece bakes of {Kinds} kind(s) {Mb(KindBytes)} MB, {MaskCopies} part mask copies {Mb(MaskBytes)} MB), "
      + $"{CpuMasks} part mask(s) read back {Mb(CpuMaskBytes)} MB of main memory, {MeshCopies} hide mesh copies, {PieceMeshes} piece mesh(es)";
  }

  static long Mb(long bytes) => (bytes + 524288) / 1048576;

  internal static long Cap => Plugin.Cfg.MaxTextureMB.Value > 0 ? Plugin.Cfg.MaxTextureMB.Value * 1048576L : long.MaxValue;

  static readonly HashSet<string> Told = new();
  static long _loggedStep;

  /// <summary>A texture's graphics memory, estimated: its blocks at its format, a third more with mip levels.</summary>
  internal static long Bytes(Texture? t)
  {
    if (t == null || t.WasCollected)
    {
      return 0;
    }
    try
    {
      var f = t.graphicsFormat;
      long bw = Math.Max(1u, GraphicsFormatUtility.GetBlockWidth(f));
      long bh = Math.Max(1u, GraphicsFormatUtility.GetBlockHeight(f));
      long size = Math.Max(1u, GraphicsFormatUtility.GetBlockSize(f));
      var b = (t.width + bw - 1) / bw * ((t.height + bh - 1) / bh) * size;
      return t.mipmapCount > 1 ? b * 4 / 3 : b;
    }
    catch (Exception)
    {
      return (long)t.width * t.height * 4;
    }
  }

  internal static Count Measure()
  {
    var c = new Count { Kinds = BattleKinds.All.Count };
    var seen = new HashSet<IntPtr>();
    foreach (var t in BattleKinds.HeldTextures())
    {
      if (t != null && !t.WasCollected && seen.Add(t.Pointer))
      {
        var b = Bytes(t);
        c.Textures++;
        c.Bytes += b;
        c.KindBytes += b;
      }
    }
    foreach (var t in BattleKinds.MaskCopies())
    {
      if (t != null && !t.WasCollected && seen.Add(t.Pointer))
      {
        var b = Bytes(t);
        c.Textures++;
        c.Bytes += b;
        c.MaskCopies++;
        c.MaskBytes += b;
      }
    }
    (c.CpuMasks, c.CpuMaskBytes) = BattleHide.MaskMemory();
    c.MeshCopies = BattleHide.CopyCount;
    c.PieceMeshes = BattleKinds.MeshCount;
    return c;
  }

  /// <summary>May a texture of this size be made now? No when the battle's textures would go past [Battle]
  /// MaxTextureMB (logged once per kind of texture).</summary>
  internal static bool Allow(long bytes, string what, out string why)
  {
    why = "";
    if (Cap == long.MaxValue)
    {
      return true;
    }
    var held = Measure().Bytes;
    if (held + bytes <= Cap)
    {
      return true;
    }
    why = $"{what} ({Mb(bytes)} MB) would take the battle pieces' textures past [Battle] MaxTextureMB ({Plugin.Cfg.MaxTextureMB.Value} MB; {Mb(held)} MB held)";
    if (Told.Add(what))
    {
      Plugin.Logger.LogWarning("Armoury: battle: " + why);
    }
    return false;
  }

  /// <summary>Three quarters of the cap are held: painted pieces go to smaller textures (BattleKinds.Shrink).</summary>
  internal static bool Short() => Cap != long.MaxValue && Measure().Bytes > Cap / 4 * 3;

  /// <summary>The game process's memory (working set and private bytes), for the battle log lines.</summary>
  internal static string Process()
  {
    try
    {
      using var p = System.Diagnostics.Process.GetCurrentProcess();
      return $"game process: working set {Mb(p.WorkingSet64)} MB, private {Mb(p.PrivateMemorySize64)} MB";
    }
    catch (Exception e)
    {
      return "game process: " + e.Message;
    }
  }

  /// <summary>Battle start and end (BattleUnits): one line with what is held and the process's memory.</summary>
  internal static void Log(string when)
  {
    var c = Measure();
    _loggedStep = c.Bytes / (256L * 1048576);
    Plugin.Logger.LogInfo($"Armoury: battle textures {when}: {c}; {Process()}");
  }

  /// <summary>Every 2 seconds in a battle with pieces: a line each time the textures grow past another 256 MB, and
  /// the reason to turn pieces off when they are over the cap (else "").</summary>
  internal static string Check()
  {
    var c = Measure();
    var step = c.Bytes / (256L * 1048576);
    if (step > _loggedStep)
    {
      _loggedStep = step;
      Plugin.Logger.LogInfo($"Armoury: battle textures now: {c}; {Process()}");
    }
    return c.Bytes > Cap && !BattleKinds.Freeing
      ? $"the battle pieces' textures ({Mb(c.Bytes)} MB) are over [Battle] MaxTextureMB ({Plugin.Cfg.MaxTextureMB.Value} MB)"
      : "";
  }
}
