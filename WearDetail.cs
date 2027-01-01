namespace DoW4.Armoury;

/// <summary>
/// Where the wear of a piece sits. Dec 31 (Andreas, on Dan's report: white dirt on the pieces "looks more like an edge highlight"; the
/// game's own tool should "apply as expected and as the current in-game models apply it"): the amounts already came from the unit
/// (WearMatch), but the piece's map only knew edges and corners. The Intercessor's own map, looked at plate by plate, has scratches
/// across every plate beside the worn edges (red), streaks over the shading (green) and clustered specks (blue). The same is made here
/// from the piece's shape alone, in metres and in the piece's own space, so it has no seams and the same size on a helmet and a pauldron.
/// </summary>
internal static class WearDetail
{
  /// <summary>Per texel, 0 to 255: scratches, streaks, specks.</summary>
  internal sealed record Maps(byte[] Scratch, byte[] Streak, byte[] Speck);

  /// <summary>How much each counts beside the edges (scratches) or the hidden places (streaks, specks). Dev bridge "weardetail".</summary>
  internal static float Scratches = 1.6f, Streaks = 0.35f, Specks = 1f, Hidden = 1.2f;

  /// <summary>How much the single dots and the torn flecks count beside the cloud they sit in (most of all three together: 1.5).</summary>
  const float Dots = 0.3f, Flecks = 0.5f;

  /// <summary>How many were made and the time they took (dev bridge "weardetail").</summary>
  internal static long Milliseconds;
  internal static int Count;

  const int Tile = 512;
  const float TileMetres = 0.41f;

  static byte[]? _scratches;

  /// <summary>The last few made, newest last: 12 MB each for a pauldron's 2048 map, so not for every piece looked at.</summary>
  static readonly List<(Pack Pack, Maps Maps)> Made = new();
  const int Keep = 4;

  internal static Maps Of(Pack p)
  {
    var known = Made.FindIndex(m => ReferenceEquals(m.Pack, p));
    if (known >= 0)
    {
      var have = Made[known];
      Made.RemoveAt(known);
      Made.Add(have);
      return have.Maps;
    }
    var clock = System.Diagnostics.Stopwatch.StartNew();
    var size = p.Size;
    var at = Places(p.Lod0, size, p.TwoSided);
    var maps = new Maps(new byte[size * size], new byte[size * size], new byte[size * size]);
    var lines = _scratches ??= DrawScratches();
    var flat = (float)Math.Sqrt(p.Surface() / Math.Max(1, p.Mat.Count(k => k != 0)));
    System.Threading.Tasks.Parallel.For(0, size, y =>
    {
      for (var x = 0; x < size; x++)
      {
        var i = y * size + x;
        if (p.Mat[i] == 0)
        {
          continue;
        }
        float px = at[i * 4], py = at[i * 4 + 1], pz = at[i * 4 + 2];
        var axis = (int)at[i * 4 + 3];
        if (axis == 0)
        {
          // a texel no triangle covers (an island's rim): its place in the map
          (px, py, pz, axis) = (x * flat, y * flat, 0, 3);
        }
        var (u, v) = axis switch { 1 => (pz, py), 2 => (px, pz), _ => (px, py) };
        maps.Scratch[i] = Line(lines, u + axis * 0.137f, v + axis * 0.071f);
        var streak = 0.6f * Noise(px / 0.07f, py / 0.012f, pz / 0.07f, 1) + 0.4f * Noise(px / 0.022f, py / 0.022f, pz / 0.022f, 2);
        maps.Streak[i] = (byte)(255 * streak);
        // clouds with torn edges, and single dots of 1 to 6 mm in loose groups
        var cloud = 0.34f * Noise(px / 0.045f, py / 0.045f, pz / 0.045f, 3) + 0.22f * Noise(px / 0.019f, py / 0.019f, pz / 0.019f, 4)
          + 0.18f * Noise(px / 0.008f, py / 0.008f, pz / 0.008f, 5) + 0.15f * Noise(px / 0.0035f, py / 0.0035f, pz / 0.0035f, 6) + 0.11f * Noise(px / 0.0017f, py / 0.0017f, pz / 0.0017f, 7);
        var group = Math.Clamp((Noise(px / 0.03f, py / 0.03f, pz / 0.03f, 8) - 0.3f) * 2f, 0f, 1f);
        var dot = Math.Max(Dot(px, py, pz, 0.006f, 0.5f * group, 20, 0.12f, 0.30f), Dot(px, py, pz, 0.013f, 0.3f * group, 30, 0.10f, 0.26f));
        // flecks: torn patches of 3 to 12 mm in groups of their own (Jan 1: a style's dirt often shows only from a high value on, and
        // there the unit's plates have small patches where the cloud alone had a few big ones)
        float fx = 0.8f * px - 0.6f * py, fy = 0.6f * px + 0.8f * py;
        var torn = 0.55f * Noise(fx / 0.0065f, fy / 0.0045f, pz / 0.0065f, 9) + 0.3f * Noise(fx / 0.0028f, fy / 0.0022f, pz / 0.0028f, 10) + 0.15f * Noise(fx / 0.0014f, fy / 0.0014f, pz / 0.0014f, 11);
        var where = Math.Clamp((Noise(px / 0.05f, py / 0.035f, pz / 0.05f, 12) - 0.45f) * 3f, 0f, 1f);
        maps.Speck[i] = (byte)(255 / 1.5f * (0.7f * cloud + Dots * dot + Flecks * where * Math.Clamp((torn - 0.56f) * 7f, 0f, 1f)));
      }
    });
    Made.Add((p, maps));
    if (Made.Count > Keep)
    {
      Made.RemoveAt(0);
    }
    Milliseconds += clock.ElapsedMilliseconds;
    Count++;
    return maps;
  }

  /// <summary>Per texel x, y, z in metres and the axis its surface faces most (1 x, 2 y, 3 z; 0: no triangle there).</summary>
  static float[] Places(GlbMesh m, int size, bool twoSided)
  {
    var o = new float[size * size * 4];
    var (t, v, nn) = (m.Tri, m.Pos, m.Normal);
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
      float nx = MathF.Abs(nn[a * 3] + nn[b * 3] + nn[c * 3]), ny = MathF.Abs(nn[a * 3 + 1] + nn[b * 3 + 1] + nn[c * 3 + 1]), nz = MathF.Abs(nn[a * 3 + 2] + nn[b * 3 + 2] + nn[c * 3 + 2]);
      var axis = nx >= ny && nx >= nz ? 1 : ny >= nz ? 2 : 3;
      int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(ax, MathF.Min(bx, cx))) - 1), x1 = Math.Min(size - 1, (int)MathF.Ceiling(MathF.Max(ax, MathF.Max(bx, cx))) + 1);
      int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(ay, MathF.Min(by, cy))) - 1), y1 = Math.Min(size - 1, (int)MathF.Ceiling(MathF.Max(ay, MathF.Max(by, cy))) + 1);
      // one texel over the edge, so an island's rim gets a place too
      var rim = 1f / MathF.Max(1f, MathF.Sqrt(MathF.Abs(d)));
      for (var y = y0; y <= y1; y++)
      {
        for (var x = x0; x <= x1; x++)
        {
          float px = x + 0.5f, py = y + 0.5f;
          var l0 = ((by - cy) * (px - cx) + (cx - bx) * (py - cy)) / d;
          var l1 = ((cy - ay) * (px - cx) + (ax - cx) * (py - cy)) / d;
          var l2 = 1 - l0 - l1;
          var inside = l0 >= 0 && l1 >= 0 && l2 >= 0;
          var j = (y * size + x) * 4;
          if (!inside && (l0 < -rim || l1 < -rim || l2 < -rim || o[j + 3] != 0))
          {
            continue;
          }
          for (var k = 0; k < 3; k++)
          {
            o[j + k] = v[a * 3 + k] * l0 + v[b * 3 + k] * l1 + v[c * 3 + k] * l2;
          }
          o[j + 3] = axis;
        }
      }
    }
    return o;
  }

  /// <summary>A square of 41 cm that repeats, as on the unit's plates (Jan 1): a few deep scratches of 9 to 27 cm in groups, most of them
  /// along one way, faint ones between them and a few short ones.</summary>
  static byte[] DrawScratches()
  {
    var res = new float[Tile * Tile];
    var rnd = new Random(40031);
    double R() => rnd.NextDouble();
    double Way() => (R() - 0.5) * (R() < 0.75 ? 0.7 : 2.6) + (R() < 0.5 ? Math.PI : 0);
    void Scratch(double x, double y, double way, double length, double strength, double width, double bend)
    {
      var (turn, phase, steps) = ((R() - 0.5) * bend, R() * 6, (int)(length * 2));
      for (var s = 0; s < steps; s++)
      {
        var f = s / (double)steps;
        var now = strength * Math.Min(1, 4 * Math.Min(f, 1 - f)) * (0.8 + 0.2 * Math.Sin(s * 0.05 + phase));
        x += Math.Cos(way) * 0.5;
        y += Math.Sin(way) * 0.5;
        way += turn / steps + (R() - 0.5) * 0.02;
        int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y);
        for (var dy = -2; dy <= 2; dy++)
        {
          for (var dx = -2; dx <= 2; dx++)
          {
            double ox = ix + dx + 0.5 - x, oy = iy + dy + 0.5 - y;
            var w = (float)(now * Math.Exp(-(ox * ox + oy * oy) / (2 * width * width)));
            var at = ((iy + dy) % Tile + Tile) % Tile * Tile + ((ix + dx) % Tile + Tile) % Tile;
            res[at] = Math.Max(res[at], w);
          }
        }
      }
    }
    for (var i = 0; i < 13; i++)
    {
      var (x, y, way) = (R() * Tile, R() * Tile, Way());
      for (var j = rnd.Next(1, 5); j > 0; j--)
      {
        Scratch(x + (R() - 0.5) * 60, y + (R() - 0.5) * 60, way + (R() - 0.5) * 0.3, 110 + R() * 220, 0.4 + 0.6 * Math.Pow(R(), 1.5), 0.42 + R() * 0.35, 1.5);
      }
    }
    for (var i = 0; i < 80; i++)
    {
      Scratch(R() * Tile, R() * Tile, Way(), 90 + R() * 200, 0.08 + 0.2 * R(), 0.4 + 0.3 * R(), 1.5);
    }
    for (var i = 0; i < 70; i++)
    {
      Scratch(R() * Tile, R() * Tile, Way(), 8 + R() * 30, 0.08 + 0.3 * Math.Pow(R(), 2), 0.4 + 0.3 * R(), 0.8);
    }
    return res.Select(v => (byte)Math.Clamp(255 * v, 0, 255)).ToArray();
  }

  static byte Line(byte[] map, float u, float v)
  {
    float x = u / TileMetres * Tile, y = v / TileMetres * Tile;
    int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
    float tx = x - ix, ty = y - iy;
    byte At(int a, int b) => map[(b & Tile - 1) * Tile + (a & Tile - 1)];
    var low = At(ix, iy) + (At(ix + 1, iy) - At(ix, iy)) * tx;
    var high = At(ix, iy + 1) + (At(ix + 1, iy + 1) - At(ix, iy + 1)) * tx;
    return (byte)(low + (high - low) * ty);
  }

  /// <summary>Single round dots: a cube of space holds one with that chance, its size (share of the cube) and strength by dice. The cubes
  /// stand turned to the piece, so no rows show.</summary>
  static float Dot(float x, float y, float z, float cube, float chance, int l, float least, float most)
  {
    (x, y) = (0.8f * x - 0.6f * y, 0.6f * x + 0.8f * y);
    (y, z) = (0.8f * y - 0.6f * z, 0.6f * y + 0.8f * z);
    (x, y, z) = (x / cube, y / cube, z / cube);
    int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y), iz = (int)MathF.Floor(z);
    if (Dice(ix, iy, iz, l) >= chance)
    {
      return 0f;
    }
    var size = Dice(ix, iy, iz, l + 1);
    size = least + (most - least) * size * size;
    float dx = x - ix - 0.35f - 0.3f * Dice(ix, iy, iz, l + 2), dy = y - iy - 0.35f - 0.3f * Dice(ix, iy, iz, l + 3), dz = z - iz - 0.35f - 0.3f * Dice(ix, iy, iz, l + 4);
    return Math.Clamp(1.6f * (1f - MathF.Sqrt(dx * dx + dy * dy + dz * dz) / size), 0f, 1f) * (0.5f + 0.5f * Dice(ix, iy, iz, l + 5));
  }

  /// <summary>Smooth noise in space, 0 to 1.</summary>
  static float Noise(float x, float y, float z, int l)
  {
    int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y), iz = (int)MathF.Floor(z);
    float tx = x - ix, ty = y - iy, tz = z - iz;
    tx = tx * tx * (3 - 2 * tx);
    ty = ty * ty * (3 - 2 * ty);
    tz = tz * tz * (3 - 2 * tz);
    float Mix(float a, float b, float t) => a + (b - a) * t;
    float Row(int b, int c) => Mix(Dice(ix, b, c, l), Dice(ix + 1, b, c, l), tx);
    return Mix(Mix(Row(iy, iz), Row(iy + 1, iz), ty), Mix(Row(iy, iz + 1), Row(iy + 1, iz + 1), ty), tz);
  }

  static float Dice(int x, int y, int z, int l)
  {
    var h = unchecked((uint)x * 374761393u + (uint)y * 668265263u + (uint)z * 2147483647u + (uint)l * 2246822519u);
    h = unchecked((h ^ (h >> 13)) * 1274126177u);
    return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
  }
}
