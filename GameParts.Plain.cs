using UnityEngine;

namespace DoW4.Armoury;

/// <summary>
/// Hero pauldrons without their symbols (Dec 21, Andreas: "remove the blood raven logo on the left librarian shoulder in
/// lieu of just having a smooth shoulder pauldron? or removing the book from the right librarian one"). A plain variant
/// is made from the hero pauldron's own read copy, here, each time it is loaded:
/// - Paint: the symbol's texels (its paint types, in one patch mostly ringed by the pad's own type) take the pad's type,
///   and their colour, mask, effects and relief come from texels of the pad in the same island of the map (random ones
///   of the pad's usual shade, so the pad's grain carries on). The Librarian's raven is painted on, not modelled.
/// - Cut: triangles of the symbol's own types go. Chain: of these types only the islands much smaller than the type's
///   biggest one (the book's chain links; the pad's inner shell is one big sheet of the same metal). Bits left floating
///   go too.
/// Checked offline on the read copies (scratchpad pads/plain.py) before this port.
/// </summary>
internal static partial class GameParts
{
  /// <summary>A plain variant of a hero pauldron (Of): Field is the pad's paint type.
  /// Reshade: the pad's own texels inside the region that are off its usual look (the book's shadow baked into the
  /// pad) are refilled as well.</summary>
  internal sealed record Variant(string Id, string Of, string Name, string Field, string[] Paint, string[] Cut, string[] Chain, bool Within, float Enclosed, bool Reshade = false);

  static readonly string[] None = Array.Empty<string>();

  internal static readonly Variant[] Variants =
  {
    new(Prefix + "librarian-l-plain", Prefix + "librarian-l", "Chief Librarian left pauldron, no emblem", "painted_metal_2",
      new[] { "painted_metal_3", "painted_metal_1" }, None, None, false, 0.5f),
    // Dec 21 (Andreas): the cuts of the book, the Company Master's emblem and his name scroll left holes in the pads
    // ("definitely a no-no"); only the Librarian left without the raven stays. The three as they were, for a later
    // try with a hole fill:
    // new(Prefix + "librarian-r-plain", Prefix + "librarian-r", "Chief Librarian right pauldron, no book", "painted_metal_2",
    //   new[] { "painted_metal_4", "painted_metal_3" },
    //   new[] { "misc", "leather_2", "metal_4", "metal_5", "metal_6", "metal_7", "parchment", "wax", "glass_2", "glass_3", "glass_4", "cloth_2", "eyes", "skin", "_none" },
    //   new[] { "metal_2", "painted_metal_4", "painted_metal_3" }, true, 0f, true),
    // // The Company Master's (Astoran's): the modelled emblem (and the name scroll, the feather, on the right) go, the
    // // plate under them takes the pad's look.
    // new(Prefix + "terminator-captain-l-plain", Prefix + "terminator-captain-l", "Terminator Captain left pauldron, no emblem", "painted_metal_2",
    //   new[] { "painted_metal_1", "misc", "glass_1", "metal_1" }, new[] { "misc", "glass_1", "metal_1" }, None, true, 0f, true),
    // new(Prefix + "terminator-captain-r-plain", Prefix + "terminator-captain-r", "Terminator Captain right pauldron, no emblem or name scroll", "painted_metal_2",
    //   new[] { "painted_metal_1", "metal_1", "metal_2", "metal_4", "metal_6", "misc", "wax" }, new[] { "metal_1", "metal_2", "metal_4", "metal_6", "misc", "wax" }, None, true, 0f, true),
  };

  static Variant? VariantOf(string id) => Variants.FirstOrDefault(v => v.Id == id);

  /// <summary>The hero pauldron a piece is read from: itself, or the one a plain variant is made from.</summary>
  static Recipe? SourceOf(string id) => RecipeOf(id) ?? (VariantOf(id) is { } v ? RecipeOf(v.Of) : null);

  /// <summary>The plain variant's copy: the source's maps and mesh changed as the variant says.</summary>
  static Taken Plain(Variant v, Taken src)
  {
    var names = new[] { "" }.Concat(src.Materials).ToArray();
    byte Index(string n) => (byte)Math.Max(0, Array.IndexOf(names, n));
    HashSet<byte> Set(string[] list) => list.Where(n => Array.IndexOf(names, n) > 0).Select(Index).ToHashSet();
    var t = new Taken
    {
      Stamp = src.Stamp, Size = src.Size, Materials = src.Materials, Bind = src.Bind, Anchor = src.Anchor, Span = src.Span,
      Mat = (byte[])src.Mat.Clone(), Base = (byte[])src.Base.Clone(), Mask = (byte[])src.Mask.Clone(), Fx = (byte[])src.Fx.Clone(),
      Nxy = (byte[])src.Nxy.Clone(), Hang = src.Hang,
      Mesh = new GlbMesh { Pos = src.Mesh.Pos, Normal = src.Mesh.Normal, Tangent = src.Mesh.Tangent, Uv = src.Mesh.Uv, Tri = src.Mesh.Tri },
    };
    var notes = new List<string>();
    if (v.Cut.Length > 0 || v.Chain.Length > 0)
    {
      notes.Add(Cut(t, Set(v.Cut), Set(v.Chain)));
    }
    var field = Index(v.Field);
    if (v.Paint.Length > 0 && field > 0)
    {
      notes.Add(PaintOver(t, Set(v.Paint), field, v.Within, v.Enclosed, v.Reshade));
    }
    Weigh(t);
    Plugin.Logger.LogInfo($"Armoury: {v.Id}: " + string.Join("; ", notes));
    return t;
  }

  /// <summary>Each triangle's paint type: the texel under its centre.</summary>
  static byte[] TriTypes(Taken t)
  {
    var s = t.Size;
    var uv = t.Mesh.Uv;
    var tri = t.Mesh.Tri;
    var o = new byte[tri.Length / 3];
    for (var i = 0; i < o.Length; i++)
    {
      float u = 0, w = 0;
      for (var k = 0; k < 3; k++)
      {
        u += uv[tri[i * 3 + k] * 2];
        w += uv[tri[i * 3 + k] * 2 + 1];
      }
      var x = Math.Clamp((int)(u / 3f * s), 0, s - 1);
      var y = Math.Clamp((int)(w / 3f * s), 0, s - 1);
      o[i] = t.Mat[y * s + x];
    }
    return o;
  }

  static int Root(int[] par, int x)
  {
    while (par[x] != x)
    {
      par[x] = par[par[x]];
      x = par[x];
    }
    return x;
  }

  static void Join(int[] par, int a, int b)
  {
    a = Root(par, a);
    b = Root(par, b);
    if (a != b)
    {
      par[b] = a;
    }
  }

  static Vector3 P(float[] pos, int v) => new(pos[v * 3], pos[v * 3 + 1], pos[v * 3 + 2]);

  /// <summary>Takes out the triangles of the cut types, the small islands of the chain types and what is left floating;
  /// the mesh keeps only the vertices still used.</summary>
  static string Cut(Taken t, HashSet<byte> cut, HashSet<byte> chain)
  {
    var m = t.Mesh;
    var types = TriTypes(t);
    var n = types.Length;
    var drop = new bool[n];
    for (var i = 0; i < n; i++)
    {
      drop[i] = cut.Contains(types[i]);
    }
    var cutCount = drop.Count(x => x);
    var chained = 0;
    foreach (var c in chain)
    {
      // islands of this type joined by their own vertices (the map's islands), by area
      var par = Enumerable.Range(0, m.Vertices).ToArray();
      for (var i = 0; i < n; i++)
      {
        if (types[i] == c)
        {
          Join(par, m.Tri[i * 3], m.Tri[i * 3 + 1]);
          Join(par, m.Tri[i * 3], m.Tri[i * 3 + 2]);
        }
      }
      var area = new Dictionary<int, float>();
      for (var i = 0; i < n; i++)
      {
        if (types[i] == c)
        {
          var a = P(m.Pos, m.Tri[i * 3]);
          var r = Root(par, m.Tri[i * 3]);
          area[r] = area.GetValueOrDefault(r) + 0.5f * Vector3.Cross(P(m.Pos, m.Tri[i * 3 + 1]) - a, P(m.Pos, m.Tri[i * 3 + 2]) - a).magnitude;
        }
      }
      if (area.Count == 0)
      {
        continue;
      }
      var big = area.Values.Max();
      for (var i = 0; i < n; i++)
      {
        if (types[i] == c && !drop[i] && area[Root(par, m.Tri[i * 3])] < 0.1f * big)
        {
          drop[i] = true;
          chained++;
        }
      }
    }
    // what is left floating: pieces of the kept mesh (joined where vertices share a place) under 3% of it
    var weld = new Dictionary<(int, int, int), int>();
    var at = new int[m.Vertices];
    for (var v = 0; v < m.Vertices; v++)
    {
      var key = ((int)Math.Round(m.Pos[v * 3] * 1e5), (int)Math.Round(m.Pos[v * 3 + 1] * 1e5), (int)Math.Round(m.Pos[v * 3 + 2] * 1e5));
      if (!weld.TryGetValue(key, out var w))
      {
        weld[key] = w = weld.Count;
      }
      at[v] = w;
    }
    var wp = Enumerable.Range(0, weld.Count).ToArray();
    var kept = 0;
    for (var i = 0; i < n; i++)
    {
      if (!drop[i])
      {
        kept++;
        Join(wp, at[m.Tri[i * 3]], at[m.Tri[i * 3 + 1]]);
        Join(wp, at[m.Tri[i * 3]], at[m.Tri[i * 3 + 2]]);
      }
    }
    var size = new Dictionary<int, int>();
    for (var i = 0; i < n; i++)
    {
      if (!drop[i])
      {
        var r = Root(wp, at[m.Tri[i * 3]]);
        size[r] = size.GetValueOrDefault(r) + 1;
      }
    }
    var floating = 0;
    for (var i = 0; i < n; i++)
    {
      if (!drop[i] && size[Root(wp, at[m.Tri[i * 3]])] < kept * 0.03f)
      {
        drop[i] = true;
        floating++;
      }
    }
    // the mesh with the used vertices only
    var map = Enumerable.Repeat(-1, m.Vertices).ToArray();
    var tri = new List<int>();
    var used = new List<int>();
    for (var i = 0; i < n; i++)
    {
      if (drop[i])
      {
        continue;
      }
      for (var k = 0; k < 3; k++)
      {
        var v = m.Tri[i * 3 + k];
        if (map[v] < 0)
        {
          map[v] = used.Count;
          used.Add(v);
        }
        tri.Add(map[v]);
      }
    }
    float[] Pick(float[] a, int per) => a.Length < m.Vertices * per ? a : used.SelectMany(v => Enumerable.Range(0, per).Select(k => a[v * per + k])).ToArray();
    t.Mesh = new GlbMesh { Pos = Pick(m.Pos, 3), Normal = Pick(m.Normal, 3), Tangent = Pick(m.Tangent, 4), Uv = Pick(m.Uv, 2), Tri = tri.ToArray() };
    t.Hang = t.Hang.Length >= m.Vertices ? used.Select(v => t.Hang[v]).ToArray() : t.Hang;
    return $"cut {cutCount} triangles, {chained} of chains, {floating} left floating; {tri.Count / 3} of {n} kept";
  }

  /// <summary>Texels the mesh's triangles cover in the map (with a little margin), of the listed triangles or all.</summary>
  static bool[] Covered(Taken t, Func<int, bool>? which = null)
  {
    var s = t.Size;
    var uv = t.Mesh.Uv;
    var tri = t.Mesh.Tri;
    var cov = new bool[s * s];
    for (var i = 0; i < tri.Length / 3; i++)
    {
      if (which != null && !which(i))
      {
        continue;
      }
      float x0 = uv[tri[i * 3] * 2] * s, y0 = uv[tri[i * 3] * 2 + 1] * s;
      float x1 = uv[tri[i * 3 + 1] * 2] * s, y1 = uv[tri[i * 3 + 1] * 2 + 1] * s;
      float x2 = uv[tri[i * 3 + 2] * 2] * s, y2 = uv[tri[i * 3 + 2] * 2 + 1] * s;
      var den = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2);
      if (Math.Abs(den) < 1e-12f)
      {
        continue;
      }
      var e = -0.75f / Math.Max(1f, MathF.Sqrt(Math.Abs(den)));
      var xa = Math.Max(0, (int)MathF.Floor(Math.Min(x0, Math.Min(x1, x2))));
      var xb = Math.Min(s - 1, (int)MathF.Ceiling(Math.Max(x0, Math.Max(x1, x2))));
      var ya = Math.Max(0, (int)MathF.Floor(Math.Min(y0, Math.Min(y1, y2))));
      var yb = Math.Min(s - 1, (int)MathF.Ceiling(Math.Max(y0, Math.Max(y1, y2))));
      for (var y = ya; y <= yb; y++)
      {
        for (var x = xa; x <= xb; x++)
        {
          float gx = x + 0.5f, gy = y + 0.5f;
          var w0 = ((y1 - y2) * (gx - x2) + (x2 - x1) * (gy - y2)) / den;
          var w1 = ((y2 - y0) * (gx - x2) + (x0 - x2) * (gy - y2)) / den;
          if (w0 >= e && w1 >= e && 1f - w0 - w1 >= e)
          {
            cov[y * s + x] = true;
          }
        }
      }
    }
    return cov;
  }

  static readonly (int X, int Y)[] Eight = { (-1, -1), (0, -1), (1, -1), (-1, 0), (1, 0), (-1, 1), (0, 1), (1, 1) };
  static readonly (int X, int Y)[] Four = { (0, -1), (-1, 0), (1, 0), (0, 1) };

  /// <summary>Gives the symbol's texels the pad's type and the pad's look (see the class note).</summary>
  static string PaintOver(Taken t, HashSet<byte> paint, byte field, bool within, float enclosed, bool reshade)
  {
    var s = t.Size;
    var n = s * s;
    var mat = t.Mat;
    var cov = Covered(t);
    bool[] region;
    if (within)
    {
      var types = TriTypes(t);
      region = Covered(t, i => types[i] == field);
    }
    else
    {
      region = cov;
    }
    // patches of the symbol's types (8-connected), taken when the pad's type rings them enough
    var hole = new bool[n];
    var seen = new bool[n];
    var queue = new Queue<int>();
    var px = new List<int>();
    var blobs = 0;
    var taken = 0;
    for (var i0 = 0; i0 < n; i0++)
    {
      if (seen[i0] || !region[i0] || !paint.Contains(mat[i0]))
      {
        continue;
      }
      blobs++;
      px.Clear();
      int onField = 0, ring = 0;
      seen[i0] = true;
      queue.Enqueue(i0);
      while (queue.Count > 0)
      {
        var i = queue.Dequeue();
        px.Add(i);
        int x = i % s, y = i / s;
        foreach (var (dx, dy) in Eight)
        {
          int xx = x + dx, yy = y + dy;
          if (xx < 0 || yy < 0 || xx >= s || yy >= s)
          {
            continue;
          }
          var j = yy * s + xx;
          if (region[j] && paint.Contains(mat[j]))
          {
            if (!seen[j])
            {
              seen[j] = true;
              queue.Enqueue(j);
            }
          }
          else if (mat[j] != 0 && cov[j])
          {
            ring++;
            onField += mat[j] == field ? 1 : 0;
          }
        }
      }
      if (ring == 0 ? enclosed <= 0f : (float)onField / ring >= enclosed)
      {
        taken++;
        foreach (var i in px)
        {
          hole[i] = true;
        }
      }
    }
    // specks of other types touching the hole and nothing but the hole and the pad (outlines, seams)
    var specks = 0;
    var seen2 = new bool[n];
    for (var i0 = 0; i0 < n; i0++)
    {
      if (seen2[i0] || !cov[i0] || hole[i0] || mat[i0] == field || mat[i0] == 0)
      {
        continue;
      }
      px.Clear();
      int inside = 0, outside = 0;
      seen2[i0] = true;
      queue.Enqueue(i0);
      while (queue.Count > 0)
      {
        var i = queue.Dequeue();
        px.Add(i);
        if (px.Count > 64)
        {
          outside++;
        }
        int x = i % s, y = i / s;
        foreach (var (dx, dy) in Eight)
        {
          int xx = x + dx, yy = y + dy;
          if (xx < 0 || yy < 0 || xx >= s || yy >= s)
          {
            continue;
          }
          var j = yy * s + xx;
          if (cov[j] && !hole[j] && mat[j] != field && mat[j] != 0)
          {
            if (!seen2[j])
            {
              seen2[j] = true;
              queue.Enqueue(j);
            }
          }
          else if (cov[j])
          {
            if (hole[j])
            {
              inside++;
            }
            else if (mat[j] != field)
            {
              outside++;
            }
          }
        }
      }
      if (inside > 0 && outside == 0)
      {
        specks++;
        foreach (var i in px)
        {
          hole[i] = true;
        }
      }
    }
    var holes = 0;
    for (var i = 0; i < n; i++)
    {
      if (hole[i])
      {
        mat[i] = field;
        holes++;
      }
    }
    if (holes == 0 && !reshade)
    {
      return $"no symbol texels ({blobs} patches, none ringed by {t.Materials[field - 1]})";
    }
    // the hole and a ring of two texels of the pad round it are filled
    var fill = (bool[])hole.Clone();
    for (var r = 0; r < 2; r++)
    {
      var grow = (bool[])fill.Clone();
      for (var i = 0; i < n; i++)
      {
        if (!fill[i])
        {
          continue;
        }
        int x = i % s, y = i / s;
        foreach (var (dx, dy) in Four)
        {
          int xx = x + dx, yy = y + dy;
          if (xx >= 0 && yy >= 0 && xx < s && yy < s && mat[yy * s + xx] == field && cov[yy * s + xx])
          {
            grow[yy * s + xx] = true;
          }
        }
      }
      fill = grow;
    }
    var src = new bool[n];
    var lum = new float[n];
    for (var i = 0; i < n; i++)
    {
      src[i] = mat[i] == field && !fill[i] && cov[i];
      lum[i] = (t.Base[i * 4] + t.Base[i * 4 + 1] + t.Base[i * 4 + 2]) / 3f;
    }
    // islands of the map (covered texels, 4-connected) holding fill texels: each filled from its own pad texels
    var island = Enumerable.Repeat(-1, n).ToArray();
    var islands = new List<List<int>>();
    for (var i0 = 0; i0 < n; i0++)
    {
      if (!(fill[i0] || (reshade && region[i0] && mat[i0] == field)) || island[i0] >= 0)
      {
        continue;
      }
      var all = new List<int>();
      island[i0] = islands.Count;
      queue.Enqueue(i0);
      while (queue.Count > 0)
      {
        var i = queue.Dequeue();
        all.Add(i);
        int x = i % s, y = i / s;
        foreach (var (dx, dy) in Four)
        {
          int xx = x + dx, yy = y + dy;
          if (xx >= 0 && yy >= 0 && xx < s && yy < s && cov[yy * s + xx] && island[yy * s + xx] < 0)
          {
            island[yy * s + xx] = islands.Count;
            queue.Enqueue(yy * s + xx);
          }
        }
      }
      islands.Add(all);
    }
    var rng = new System.Random(7);
    var global = Pool(t, Enumerable.Range(0, n).Where(i => src[i]).ToList(), out var nearAll, out var lowAll);
    var shaded = 0;
    var filled = 0;
    var outline = 0;
    var hidden = 0;
    foreach (var all in islands)
    {
      var own = all.Where(i => src[i]).ToList();
      var dst = all.Where(i => fill[i]).ToList();
      var pool = global;
      if (reshade && own.Count > 0)
      {
        // an island of the pad the symbol hid (painted darker or otherwise than the pad on show): all of its pad
        // texels in the region take the pad's look from the whole piece
        var shades = own.Select(i => lum[i]).OrderBy(x => x).ToArray();
        var offMask = own.Count(i => !nearAll(i));
        if (shades[shades.Length / 2] < lowAll - 25f || offMask * 2 > own.Count)
        {
          var take = own.Where(i => region[i]).ToList();
          hidden++;
          shaded += take.Count;
          dst = dst.Concat(take).Distinct().ToList();
          own = new List<int>();
        }
      }
      if (own.Count >= 30)
      {
        pool = Pool(t, own, out var near, out var low);
        if (reshade)
        {
          // the pad's texels under where the symbol sat, darker than its usual shade or off its mask (baked shadow)
          var dark = own.Where(i => region[i] && (!near(i) || lum[i] < low - 25f)).ToList();
          shaded += dark.Count;
          dst.AddRange(dark);
          dst = dst.Distinct().ToList();
        }
        // the symbol's engraved outline in the pad (off the pad's usual mask) within 4 texels of the fill
        var close = new HashSet<int>(dst);
        for (var r = 0; r < 4; r++)
        {
          foreach (var i in close.ToList())
          {
            int x = i % s, y = i / s;
            foreach (var (dx, dy) in Four)
            {
              int xx = x + dx, yy = y + dy;
              if (xx >= 0 && yy >= 0 && xx < s && yy < s)
              {
                close.Add(yy * s + xx);
              }
            }
          }
        }
        var inDst = new HashSet<int>(dst);
        var edge = own.Where(i => !near(i) && close.Contains(i) && !inDst.Contains(i)).ToList();
        outline += edge.Count;
        dst.AddRange(edge);
      }
      if (pool.Count == 0)
      {
        pool = global;
      }
      if (pool.Count == 0)
      {
        continue;
      }
      foreach (var d in dst)
      {
        var from = pool[rng.Next(pool.Count)];
        Buffer.BlockCopy(t.Base, from * 4, t.Base, d * 4, 4);
        Buffer.BlockCopy(t.Mask, from * 4, t.Mask, d * 4, 4);
        Buffer.BlockCopy(t.Fx, from * 4, t.Fx, d * 4, 4);
        Buffer.BlockCopy(t.Nxy, from * 2, t.Nxy, d * 2, 2);
        filled++;
      }
    }
    return $"{holes} symbol texels of {taken} of {blobs} patches and {specks} specks to {t.Materials[field - 1]}, {filled} texels refilled ({outline} of the outline) in {islands.Count} islands{(reshade ? $", {shaded} shadow texels of the pad ({hidden} hidden islands)" : "")}";
  }

  /// <summary>Pad texels of the usual look among these: mask colour near their median, shade in the middle half.</summary>
  static List<int> Pool(Taken t, List<int> texels, out Func<int, bool> near, out float low)
  {
    low = 0f;
    if (texels.Count == 0)
    {
      near = _ => false;
      return new List<int>();
    }
    int Median(Func<int, int> f)
    {
      var h = new int[256];
      foreach (var i in texels)
      {
        h[f(i)]++;
      }
      for (int v = 0, sum = 0; v < 256; v++)
      {
        sum += h[v];
        if (sum * 2 >= texels.Count)
        {
          return v;
        }
      }
      return 255;
    }
    var mask = t.Mask;
    int mr = Median(i => mask[i * 4]), mg = Median(i => mask[i * 4 + 1]), mb = Median(i => mask[i * 4 + 2]);
    near = i => Math.Abs(mask[i * 4] - mr) <= 40 && Math.Abs(mask[i * 4 + 1] - mg) <= 40 && Math.Abs(mask[i * 4 + 2] - mb) <= 40;
    var shades = texels.Select(i => (t.Base[i * 4] + t.Base[i * 4 + 1] + t.Base[i * 4 + 2]) / 3f).OrderBy(x => x).ToArray();
    float lo = shades[shades.Length / 4], hi = shades[shades.Length * 3 / 4];
    low = lo;
    var ok = near;
    return texels.Where(i =>
    {
      var l = (t.Base[i * 4] + t.Base[i * 4 + 1] + t.Base[i * 4 + 2]) / 3f;
      return ok(i) && l >= lo && l <= hi;
    }).ToList();
  }
}
