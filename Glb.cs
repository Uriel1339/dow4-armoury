using System.Text.Json;

namespace DoW4.Armoury;

/// <summary>
/// One mesh read from a binary glTF (.glb), converted to Unity's conventions: glTF is right-handed with +X to the
/// model's left and UV (0,0) at the image's top left; Unity is left-handed with UV (0,0) at the bottom left. So X is
/// negated (positions, normals, tangents), the triangle winding is reversed, tangent handedness flips and v becomes 1 - v.
/// All primitives of all meshes are joined. Node transforms are ignored: the handoff asks for none.
/// </summary>
internal sealed class GlbMesh
{
  public float[] Pos = Array.Empty<float>();
  public float[] Normal = Array.Empty<float>();
  public float[] Tangent = Array.Empty<float>();
  public float[] Uv = Array.Empty<float>();
  public int[] Tri = Array.Empty<int>();
  /// <summary>Skinned packs (part.json "skin", Dec 19): per vertex four joints (indexes into the pack's skin joints) and
  /// their weights (JOINTS_0, WEIGHTS_0). Empty for a plain piece.</summary>
  public int[] Joints = Array.Empty<int>();
  public float[] Weights = Array.Empty<float>();
  public int Vertices => Pos.Length / 3;
  /// <summary>Every tangent in the file has w &lt; 0 (ChatGPT's packs, Dec 16 modelling note: w = -1 with green-up
  /// normal maps, which lights the relief upside down if the maps are right; the modelling pipeline writes w = +1).</summary>
  public bool AllNegativeW;

  /// <summary>Triangles whose UVs call for the other handedness than the file's w (glTF: cross(N, T) * w points to
  /// image-up, decreasing v, for green-up maps), and triangles checked. Dec 16: every triangle of all five installed
  /// packs and the twelve concept GLBs (w = -1 everywhere; their normal maps read as green-up by the curl test).</summary>
  public int WrongW, CheckedW;

  /// <summary>The file's handedness is wrong: every w negative and the UVs call for +1 on nine in ten triangles or more.</summary>
  public bool FlipW => AllNegativeW && CheckedW > 0 && WrongW * 10 >= CheckedW * 9;

  internal static GlbMesh Read(string path)
  {
    var b = File.ReadAllBytes(path);
    if (b.Length < 20 || BitConverter.ToUInt32(b, 0) != 0x46546C67)
    {
      throw new InvalidDataException(path + ": not a .glb");
    }
    JsonDocument? json = null;
    var binStart = -1;
    var at = 12;
    while (at + 8 <= b.Length)
    {
      var len = BitConverter.ToInt32(b, at);
      var kind = BitConverter.ToUInt32(b, at + 4);
      if (kind == 0x4E4F534A)
      {
        json = JsonDocument.Parse(new ReadOnlyMemory<byte>(b, at + 8, len));
      }
      else if (kind == 0x004E4942)
      {
        binStart = at + 8;
      }
      at += 8 + len;
    }
    if (json == null || binStart < 0)
    {
      throw new InvalidDataException(path + ": no JSON or binary chunk");
    }
    var root = json.RootElement;
    var accessors = root.GetProperty("accessors");
    var views = root.GetProperty("bufferViews");

    float[] Floats(int index, int comps)
    {
      var a = accessors[index];
      var v = views[a.GetProperty("bufferView").GetInt32()];
      var count = a.GetProperty("count").GetInt32();
      if (a.GetProperty("componentType").GetInt32() != 5126)
      {
        throw new InvalidDataException(path + ": vertex data must be float");
      }
      var start = binStart + (v.TryGetProperty("byteOffset", out var vo) ? vo.GetInt32() : 0) + (a.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0);
      var stride = v.TryGetProperty("byteStride", out var s) ? s.GetInt32() : comps * 4;
      var o = new float[count * comps];
      for (var i = 0; i < count; i++)
      {
        for (var c = 0; c < comps; c++)
        {
          o[i * comps + c] = BitConverter.ToSingle(b, start + i * stride + c * 4);
        }
      }
      return o;
    }

    int[] Ints(int index)
    {
      var a = accessors[index];
      var v = views[a.GetProperty("bufferView").GetInt32()];
      var count = a.GetProperty("count").GetInt32();
      var type = a.GetProperty("componentType").GetInt32();
      var start = binStart + (v.TryGetProperty("byteOffset", out var vo) ? vo.GetInt32() : 0) + (a.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0);
      var o = new int[count];
      for (var i = 0; i < count; i++)
      {
        o[i] = type switch
        {
          5121 => b[start + i],
          5123 => BitConverter.ToUInt16(b, start + i * 2),
          5125 => (int)BitConverter.ToUInt32(b, start + i * 4),
          _ => throw new InvalidDataException(path + ": index type " + type),
        };
      }
      return o;
    }

    // Several numbers per element (JOINTS_0: VEC4 of bytes or shorts).
    int[] IntsN(int index, int comps)
    {
      var a = accessors[index];
      var v = views[a.GetProperty("bufferView").GetInt32()];
      var count = a.GetProperty("count").GetInt32();
      var type = a.GetProperty("componentType").GetInt32();
      var size = type switch { 5121 => 1, 5123 => 2, 5125 => 4, _ => throw new InvalidDataException(path + ": joint type " + type) };
      var start = binStart + (v.TryGetProperty("byteOffset", out var vo) ? vo.GetInt32() : 0) + (a.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0);
      var stride = v.TryGetProperty("byteStride", out var st) ? st.GetInt32() : comps * size;
      var o = new int[count * comps];
      for (var i = 0; i < count; i++)
      {
        for (var c = 0; c < comps; c++)
        {
          var at = start + i * stride + c * size;
          o[i * comps + c] = size == 1 ? b[at] : size == 2 ? BitConverter.ToUInt16(b, at) : (int)BitConverter.ToUInt32(b, at);
        }
      }
      return o;
    }

    var joints = new List<int>();
    var weights = new List<float>();
    var pos = new List<float>();
    var nor = new List<float>();
    var tan = new List<float>();
    var uv = new List<float>();
    var tri = new List<int>();
    int negative = 0, tangents = 0, wrong = 0, checkedW = 0;
    foreach (var mesh in root.GetProperty("meshes").EnumerateArray())
    {
      foreach (var prim in mesh.GetProperty("primitives").EnumerateArray())
      {
        var attrs = prim.GetProperty("attributes");
        var p = Floats(attrs.GetProperty("POSITION").GetInt32(), 3);
        var n = attrs.TryGetProperty("NORMAL", out var ni) ? Floats(ni.GetInt32(), 3) : new float[p.Length];
        var t = attrs.TryGetProperty("TANGENT", out var ti) ? Floats(ti.GetInt32(), 4) : new float[p.Length / 3 * 4];
        if (ti.ValueKind == JsonValueKind.Number)
        {
          for (var i = 3; i < t.Length; i += 4)
          {
            tangents++;
            negative += t[i] < 0 ? 1 : 0;
          }
        }
        var u = Floats(attrs.GetProperty("TEXCOORD_0").GetInt32(), 2);
        var count = p.Length / 3;
        var idx = prim.TryGetProperty("indices", out var ii) ? Ints(ii.GetInt32()) : Enumerable.Range(0, count).ToArray();
        if (ti.ValueKind == JsonValueKind.Number)
        {
          Handedness(p, n, t, u, idx, ref wrong, ref checkedW);
        }
        var baseVertex = pos.Count / 3;
        if (attrs.TryGetProperty("JOINTS_0", out var ji) && attrs.TryGetProperty("WEIGHTS_0", out var wi))
        {
          // Missing on an earlier primitive: those vertices ride joint 0.
          while (joints.Count < baseVertex * 4)
          {
            joints.Add(0);
            weights.Add(joints.Count % 4 == 1 ? 1f : 0f);
          }
          joints.AddRange(IntsN(ji.GetInt32(), 4).Take(count * 4));
          weights.AddRange(Floats(wi.GetInt32(), 4).Take(count * 4));
        }
        for (var i = 0; i < count; i++)
        {
          pos.Add(-p[i * 3]); pos.Add(p[i * 3 + 1]); pos.Add(p[i * 3 + 2]);
          nor.Add(-n[i * 3]); nor.Add(n[i * 3 + 1]); nor.Add(n[i * 3 + 2]);
          tan.Add(-t[i * 4]); tan.Add(t[i * 4 + 1]); tan.Add(t[i * 4 + 2]); tan.Add(-t[i * 4 + 3]);
          uv.Add(u[i * 2]); uv.Add(1f - u[i * 2 + 1]);
        }
        for (var i = 0; i + 2 < idx.Length; i += 3)
        {
          tri.Add(baseVertex + idx[i]);
          tri.Add(baseVertex + idx[i + 2]);
          tri.Add(baseVertex + idx[i + 1]);
        }
      }
    }
    if (joints.Count > 0)
    {
      while (joints.Count < pos.Count / 3 * 4)
      {
        joints.Add(0);
        weights.Add(joints.Count % 4 == 1 ? 1f : 0f);
      }
    }
    return new GlbMesh { Pos = pos.ToArray(), Normal = nor.ToArray(), Tangent = tan.ToArray(), Uv = uv.ToArray(), Tri = tri.ToArray(), AllNegativeW = tangents > 0 && negative == tangents,
      WrongW = wrong, CheckedW = checkedW, Joints = joints.ToArray(), Weights = weights.ToArray() };
  }

  /// <summary>The mesh turned half round its upright axis, then moved (part.json "turn_of", "shift_m": a left pad on the
  /// right shoulder). A turn, no mirror: the winding, the tangents' handedness and any lettering stay as they are.</summary>
  internal void TurnRound(float x, float y, float z)
  {
    for (var i = 0; i + 2 < Pos.Length; i += 3)
    {
      Pos[i] = x - Pos[i];
      Pos[i + 1] += y;
      Pos[i + 2] = z - Pos[i + 2];
      Normal[i] = -Normal[i];
      Normal[i + 2] = -Normal[i + 2];
    }
    for (var i = 0; i + 3 < Tangent.Length; i += 4)
    {
      Tangent[i] = -Tangent[i];
      Tangent[i + 2] = -Tangent[i + 2];
    }
  }

  /// <summary>Per triangle, in the file's own (glTF) frame: the handedness its UVs call for against the stored w of its
  /// first vertex.</summary>
  static void Handedness(float[] p, float[] n, float[] t, float[] u, int[] idx, ref int wrong, ref int checkedW)
  {
    for (var i = 0; i + 2 < idx.Length; i += 3)
    {
      int a = idx[i], b = idx[i + 1], c = idx[i + 2];
      float e1x = p[b * 3] - p[a * 3], e1y = p[b * 3 + 1] - p[a * 3 + 1], e1z = p[b * 3 + 2] - p[a * 3 + 2];
      float e2x = p[c * 3] - p[a * 3], e2y = p[c * 3 + 1] - p[a * 3 + 1], e2z = p[c * 3 + 2] - p[a * 3 + 2];
      float d1u = u[b * 2] - u[a * 2], d1v = u[b * 2 + 1] - u[a * 2 + 1];
      float d2u = u[c * 2] - u[a * 2], d2v = u[c * 2 + 1] - u[a * 2 + 1];
      var det = d1u * d2v - d2u * d1v;
      if (Math.Abs(det) < 1e-12f)
      {
        continue;
      }
      // dP/du and dP/dv (the det's sign cancels in the test below, so no division).
      float tx = e1x * d2v - e2x * d1v, ty = e1y * d2v - e2y * d1v, tz = e1z * d2v - e2z * d1v;
      float bx = e2x * d1u - e1x * d2u, by = e2y * d1u - e1y * d2u, bz = e2z * d1u - e1z * d2u;
      float nx = n[a * 3] + n[b * 3] + n[c * 3], ny = n[a * 3 + 1] + n[b * 3 + 1] + n[c * 3 + 1], nz = n[a * 3 + 2] + n[b * 3 + 2] + n[c * 3 + 2];
      // cross(N, dP/du) against image-up (-dP/dv); both carry the det once more, so its square keeps the sign.
      float cx = ny * tz - nz * ty, cy = nz * tx - nx * tz, cz = nx * ty - ny * tx;
      var want = -(cx * bx + cy * by + cz * bz);
      if (want == 0)
      {
        continue;
      }
      checkedW++;
      wrong += (want > 0) != (t[a * 4 + 3] > 0) ? 1 : 0;
    }
  }
}
