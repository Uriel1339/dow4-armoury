using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DoW4.Armoury;

/// <summary>
/// Picks travel with scheme codes through DoW4 Painter's SchemeExtras API (mod/docs/scheme-extras-api.md in the Painter's
/// repo). The picks of each of the player's own saved schemes are kept there as one text under this plugin's GUID; the
/// Painter uploads it to dow4painter.com with every scheme code the player creates (extras kind "mods"), puts it on the
/// scheme a redeemed code makes and copies it with Save as new, and each of those calls back here (Received). Andreas,
/// Dec 14: "build it now before we go public so we can have the metadata from day 1". Without the Painter, or on the
/// game's own schemes, picks stay in picks.json on this PC.
/// Text: {"v":1,"u":{"&lt;archetype&gt;":[{"p":pack,"m":mount,"o":[x,y,z],"t":[x,y,z],"s":scale,"c":paintAs (Paints)}]}}, defaults
/// left out, written the same way every time (Export) so a text can be compared with the picks it came from.
/// 0.4.0: a clicked spot is "m":"custom" with "b":bone, "a":[x,y,z] (metres in the bone's axes) and "r":[x,y,z] (the
/// surface's turn, Euler degrees in the bone's axes). An older Armoury reads it as the piece's default mount.
/// Mixed helmets (Dec 30): the first helmet of a mix is an ordinary piece with "x":i; the others are list i of the root's
/// "x":[[{piece}, ...], ...], in their order, a head under an open one ("h":1) after it. Models with the same mix share a list.
/// An older Armoury reads the first helmet only.
/// </summary>
internal static class Share
{
  const int MaxBytes = 4096;
  const int MaxPerUnit = 16;
  /// <summary>A clicked spot's distance from its bone, at most (metres; a vehicle hull's bone can sit deep inside it).</summary>
  const float MaxSpot = 5f;
  static readonly Regex PackId = new("^[a-z0-9][a-z0-9_-]{0,63}$");
  // A unit type, or a unit type and one of its variants ("spm_intercessor|<variant>", Dec 19).
  static readonly Regex Name = new("^[A-Za-z0-9_.-]{1,64}(\\|[A-Za-z0-9_. -]{1,64})?$");
  /// <summary>A variant name the Armoury keys pieces by (the Painter's sub model).</summary>
  internal static readonly Regex VariantName = new("^[A-Za-z0-9_. -]{1,64}$");
  /// <summary>A bone name from another PC: letters, digits and a few joiners (the rigs' names look like "L_kneecap_JNT").</summary>
  static readonly Regex BoneName = new("^[A-Za-z0-9_.:-][A-Za-z0-9_. :-]{0,63}$");
  static readonly HashSet<string> Told = new();
  static bool _linked;

  /// <summary>The last scheme whose picks didn't fit the Painter's 4 KB per mod and scheme (the panel says so).</summary>
  internal static string TooBig = "";

  static string SchemesDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DawnOfWar4", "Schemes");

  /// <summary>One of the player's own saved schemes (its save file exists), so its picks can travel with its codes.</summary>
  internal static bool Own(string scheme) => Name.IsMatch(scheme) && File.Exists(Path.Combine(SchemesDir, scheme + ".scheme"));

  /// <summary>The scheme's save file was there before <paramref name="utc"/> (no file yet: no).</summary>
  internal static bool OlderThan(string scheme, DateTime utc)
  {
    var file = Path.Combine(SchemesDir, scheme + ".scheme");
    return File.Exists(file) && File.GetCreationTimeUtc(file) < utc;
  }

  /// <summary>The game's schemes folder exists (else nothing can be told deleted).</summary>
  internal static bool SchemesFolder => Directory.Exists(SchemesDir);

  internal static bool Painter => PainterExtras.Ready;

  /// <summary>Once, on the main thread after every plugin loaded: listens to the Painter, sends it the picks it lacks and
  /// takes the ones that arrived while the Armoury wasn't installed.</summary>
  internal static void Link()
  {
    if (_linked)
    {
      return;
    }
    _linked = true;
    if (!PainterExtras.Ready)
    {
      Plugin.Logger.LogInfo("Armoury: DoW4 Painter isn't loaded, so pieces stay on this PC (they travel with scheme codes when it is)");
      return;
    }
    PainterExtras.OnChanged(Plugin.Guid, Received);
    var sent = 0;
    var got = 0;
    foreach (var scheme in Picks.Schemes().Where(Own).ToList())
    {
      if (Publish(scheme))
      {
        sent++;
      }
    }
    if (Directory.Exists(SchemesDir))
    {
      foreach (var file in Directory.GetFiles(SchemesDir, "*.scheme"))
      {
        var scheme = Path.GetFileNameWithoutExtension(file);
        if (Name.IsMatch(scheme) && !Picks.Has(scheme) && PainterExtras.Get(Plugin.Guid, scheme) is { Length: > 0 } text && Take(scheme, text))
        {
          got++;
        }
      }
    }
    Plugin.Logger.LogInfo($"Armoury: linked to DoW4 Painter's scheme extras (pieces travel with scheme codes); {sent} scheme(s) sent, {got} taken over");
  }

  /// <summary>After picks changed: the scheme's text with the Painter brought up to date. True when it changed there.</summary>
  internal static bool Publish(string scheme)
  {
    if (!_linked || !PainterExtras.Ready || !Own(scheme))
    {
      return false;
    }
    try
    {
      var text = Export(scheme);
      if (PainterExtras.Get(Plugin.Guid, scheme) == text)
      {
        return false;
      }
      if (text != null && Encoding.UTF8.GetByteCount(text) > MaxBytes)
      {
        TooBig = scheme;
        if (Told.Add("big|" + scheme))
        {
          Plugin.Logger.LogWarning($"Armoury: the pieces of scheme {scheme} need {Encoding.UTF8.GetByteCount(text)} bytes, over the {MaxBytes} that travel with a scheme code; the codes keep the last set that fit");
        }
        return false;
      }
      if (TooBig == scheme)
      {
        TooBig = "";
      }
      return PainterExtras.Set(Plugin.Guid, scheme, text);
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Armoury: picks not handed to DoW4 Painter: " + e.Message);
      return false;
    }
  }

  /// <summary>The Painter's text for a scheme changed (a redeemed code, Save as new, or our own Publish).</summary>
  static void Received(string scheme)
  {
    try
    {
      if (!Name.IsMatch(scheme ?? ""))
      {
        return;
      }
      var text = PainterExtras.Get(Plugin.Guid, scheme!);
      if (string.IsNullOrEmpty(text) || text == Export(scheme!))
      {
        return;
      }
      if (Take(scheme!, text))
      {
        // Also fires when Discard Changes puts the Painter's extras back (before EditRestore), so no cause is named.
        Plugin.Logger.LogInfo($"Armoury: pieces for scheme {scheme} taken from DoW4 Painter's extras (a code, a copy or a discarded edit)");
        // A copy made with the Painter's Copy button: the original's battle recipes fit it.
        if (!BattleRecipes.Has(scheme!) && Picks.Schemes().ToList().FirstOrDefault(s => s != scheme && BattleRecipes.Has(s) && Export(s) == text) is { } twin)
        {
          Plugin.Logger.LogInfo($"Armoury: {BattleRecipes.Copy(twin, scheme!)} battle recipe(s) of {twin} serve {scheme} too");
        }
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Armoury: pieces from DoW4 Painter not taken: " + e.Message);
    }
  }

  /// <summary>A text's picks replace the scheme's own. False when it holds none (or isn't ours to read).</summary>
  static bool Take(string scheme, string text)
  {
    var units = Parse(text);
    if (units == null || units.Count == 0)
    {
      return false;
    }
    Picks.Replace(scheme, units);
    return true;
  }

  /// <summary>The scheme's picks as the text the Painter keeps, or null when it has none.</summary>
  internal static string? Export(string scheme)
  {
    var units = Picks.Of(scheme);
    if (units.Count == 0)
    {
      return null;
    }
    // the mixes' other helmets, each set written once
    var mixes = new List<List<Pick>>();
    var texts = new List<string>();
    using var ms = new MemoryStream();
    using (var w = new Utf8JsonWriter(ms))
    {
      w.WriteStartObject();
      w.WriteNumber("v", 1);
      w.WriteStartObject("u");
      foreach (var (archetype, picks) in units.OrderBy(u => u.Key, StringComparer.Ordinal))
      {
        w.WriteStartArray(archetype);
        foreach (var p in picks)
        {
          w.WriteStartObject();
          Write(w, p);
          if (p.Mix is { Count: > 0 } mix)
          {
            var others = mix.Where(x => x.Pack != p.Pack && x.Under != p.Pack || x.Pack == p.Pack && x.Under != null && x.Under != p.Pack).ToList();
            var text = JsonSerializer.Serialize(others);
            var at = texts.IndexOf(text);
            if (at < 0)
            {
              at = mixes.Count;
              mixes.Add(others);
              texts.Add(text);
            }
            w.WriteNumber("x", at);
          }
          w.WriteEndObject();
        }
        w.WriteEndArray();
      }
      w.WriteEndObject();
      if (mixes.Count > 0)
      {
        w.WriteStartArray("x");
        foreach (var mix in mixes)
        {
          w.WriteStartArray();
          foreach (var p in mix)
          {
            w.WriteStartObject();
            Write(w, p);
            if (p.Under != null)
            {
              w.WriteNumber("h", 1);
            }
            w.WriteEndObject();
          }
          w.WriteEndArray();
        }
        w.WriteEndArray();
      }
      w.WriteEndObject();
    }
    return Encoding.UTF8.GetString(ms.ToArray());
  }

  /// <summary>One piece's fields, defaults left out.</summary>
  static void Write(Utf8JsonWriter w, Pick p)
  {
    w.WriteString("p", p.Pack);
    if (p.Mount != "")
    {
      w.WriteString("m", p.Mount);
    }
    if (p.Custom)
    {
      w.WriteString("b", p.Bone);
      Vec(w, "a", p.At ?? new float[3], 4);
      Vec(w, "r", p.Rot ?? new float[3], 1);
    }
    Vec(w, "o", p.Offset, 4);
    Vec(w, "t", p.Turn, 2);
    if (p.Rest == true)
    {
      w.WriteNumber("f", 1);
    }
    if (Math.Abs(p.Scale - 1f) > 1e-4f)
    {
      w.WriteNumber("s", Math.Round(p.Scale, 4));
    }
    if (p.PaintAs != "")
    {
      w.WriteString("c", p.PaintAs);
    }
    if (p.N is >= 0 and < 32)
    {
      w.WriteNumber("n", p.N.Value);
    }
  }

  static void Vec(Utf8JsonWriter w, string name, float[] v, int digits)
  {
    if (v is not { Length: >= 3 } || v.Take(3).All(x => Math.Abs(x) < 1e-5f))
    {
      return;
    }
    w.WriteStartArray(name);
    for (var i = 0; i < 3; i++)
    {
      w.WriteNumberValue(Math.Round(v[i], digits));
    }
    w.WriteEndArray();
  }

  /// <summary>
  /// A text another player's PC may have written: read defensively. Unknown fields are ignored; pack ids are plain
  /// folder names (never a path), mounts and colours must be ones the Armoury knows, numbers are clamped (moves to
  /// 0.5 m, turns to 360 degrees, size to the panel's 30-300%), at most 16 pieces per unit. Null when it isn't ours.
  /// </summary>
  internal static Dictionary<string, List<Pick>>? Parse(string text)
  {
    if (Encoding.UTF8.GetByteCount(text) > MaxBytes * 2)
    {
      return null;
    }
    using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 8 });
    var root = doc.RootElement;
    if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("u", out var u) || u.ValueKind != JsonValueKind.Object)
    {
      return null;
    }
    var mounts = Mounts.MountNames.ToHashSet();
    var units = new Dictionary<string, List<Pick>>();
    var mixes = root.TryGetProperty("x", out var x) && x.ValueKind == JsonValueKind.Array
      ? x.EnumerateArray().Take(MaxMixes).Select(m => ReadMix(m, mounts)).ToList() : new List<List<Pick>>();
    foreach (var unit in u.EnumerateObject())
    {
      if (!Name.IsMatch(unit.Name) || unit.Value.ValueKind != JsonValueKind.Array)
      {
        continue;
      }
      var list = new List<Pick>();
      foreach (var e in unit.Value.EnumerateArray())
      {
        if (e.ValueKind != JsonValueKind.Object || list.Count >= MaxPerUnit)
        {
          continue;
        }
        if (Read(e, mounts) is not { } pick || list.Any(p => p.Pack == pick.Pack))
        {
          continue;
        }
        if (Num(e, "x", -1) is var i and >= 0 && i < mixes.Count && list.All(p => p.Mix == null))
        {
          // the mix's first helmet, then the others (Picks.Follow finds the head under it)
          pick.Mix = mixes[(int)i].Where(p => p.Pack != pick.Pack || p.Under != null).Select(p => p.Plain()).Prepend(pick.Plain()).ToList();
        }
        list.Add(pick);
      }
      // A variant's empty list: none on that variant while its unit type has pieces.
      if (list.Count > 0 || unit.Name.Contains('|'))
      {
        units[unit.Name] = list;
      }
    }
    return units;
  }

  const int MaxMixes = 64;

  /// <summary>One piece of the text; null when it has no plain pack id.</summary>
  static Pick? Read(JsonElement e, HashSet<string> mounts)
  {
    var pack = Str(e, "p");
    if (!PackId.IsMatch(pack))
    {
      return null;
    }
    var mount = Str(e, "m");
    var paint = Str(e, "c");
    // 0.4.0: a clicked spot names its bone; without a plain bone name it goes on the piece's default mount.
    var bone = Str(e, "b");
    var custom = mount == Mounts.Custom && BoneName.IsMatch(bone);
    return new Pick
    {
      Pack = pack,
      Mount = custom || mounts.Contains(mount) ? mount : "",
      Bone = custom ? bone : null,
      At = custom ? Vec(e, "a", MaxSpot) : null,
      Rot = custom ? Vec(e, "r", 360f) : null,
      Offset = Vec(e, "o", 0.5f),
      Turn = Vec(e, "t", 360f),
      Rest = !custom && Num(e, "f", 0) == 1f ? true : null,
      Scale = Math.Clamp(Num(e, "s", 1f), 0.3f, 3f),
      PaintAs = Paints.Valid(paint) ? paint : "",
      // Step 2: the piece's own body part number (checked free on this PC's unit when it goes on).
      N = Num(e, "n", -1) is var n and >= 0 and < 32 && Math.Abs(n - Math.Round(n)) < 1e-3 ? (int)Math.Round(n) : null,
    };
  }

  /// <summary>A mix's other helmets, a head ("h":1) under the helmet before it.</summary>
  static List<Pick> ReadMix(JsonElement e, HashSet<string> mounts)
  {
    var o = new List<Pick>();
    if (e.ValueKind != JsonValueKind.Array)
    {
      return o;
    }
    string? helmet = null;
    foreach (var x in e.EnumerateArray())
    {
      if (x.ValueKind != JsonValueKind.Object || Read(x, mounts) is not { } p)
      {
        continue;
      }
      if (Num(x, "h", 0) == 1f)
      {
        if (helmet != null && o.All(y => y.Under != helmet))
        {
          p.Under = helmet;
          o.Add(p);
        }
      }
      else if (o.Count(y => y.Under == null) < Mix.Max - 1 && o.All(y => y.Under != null || y.Pack != p.Pack))
      {
        helmet = p.Pack;
        o.Add(p);
      }
      else
      {
        helmet = null;
      }
    }
    return o;
  }

  static string Str(JsonElement e, string name) =>
    e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

  static float Num(JsonElement e, string name, float d) =>
    e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var x) && double.IsFinite(x) ? (float)x : d;

  static float[] Vec(JsonElement e, string name, float max)
  {
    var r = new float[3];
    if (e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array && v.GetArrayLength() == 3)
    {
      var i = 0;
      foreach (var x in v.EnumerateArray())
      {
        r[i++] = x.ValueKind == JsonValueKind.Number && x.TryGetDouble(out var d) && double.IsFinite(d) ? (float)Math.Clamp(d, -max, max) : 0f;
      }
    }
    return r;
  }
}

/// <summary>
/// DoW4 Painter's SchemeExtras API by reflection (the class its mod/docs/scheme-extras-api.md hands out), so the
/// Armoury loads with or without the Painter.
/// </summary>
internal static class PainterExtras
{
  static readonly Type? Api = AppDomain.CurrentDomain.GetAssemblies()
    .Select(a => a.GetType("DoW4Painter.InGame.SchemeExtras"))
    .FirstOrDefault(t => t != null);

  static MethodInfo? M(string name) => Api?.GetMethod(name, BindingFlags.Public | BindingFlags.Static);

  /// <summary>The Painter is loaded and speaks API version 1.</summary>
  public static bool Ready => Api?.GetField("ApiVersion")?.GetValue(null) is 1;

  public static string? Get(string mod, string scheme) => M("Get")?.Invoke(null, new object[] { mod, scheme }) as string;

  public static bool Set(string mod, string scheme, string? text) => M("Set")?.Invoke(null, new object?[] { mod, scheme, text }) is true;

  public static void OnChanged(string mod, Action<string> changed) => M("OnChanged")?.Invoke(null, new object[] { mod, changed });
}

/// <summary>
/// Colours for a piece's materials that the unit's scheme doesn't paint (wax, parchment, cloth on the Intercessor), as
/// one text: "" (their own colours), one painted type for all ("painted_metal_2", 0.2.0 picks), or one per material
/// ("wax=painted_metal_1;parchment=painted_metal_3", 0.3.0: Andreas, Dec 14, couldn't colour the seal's wax and parchment
/// apart).
/// </summary>
internal static class Paints
{
  static readonly Regex Material = new("^[a-z0-9_]{1,32}$");

  /// <summary>Material -> painted type, for the materials of <paramref name="unpainted"/> that get one.</summary>
  internal static Dictionary<string, string> Split(string paintAs, string[] unpainted)
  {
    var d = new Dictionary<string, string>();
    if (string.IsNullOrEmpty(paintAs))
    {
      return d;
    }
    if (!paintAs.Contains('='))
    {
      foreach (var m in unpainted)
      {
        if (paintAs != Own)
        {
          d[m] = paintAs;
        }
      }
      return d;
    }
    foreach (var pair in paintAs.Split(';', StringSplitOptions.RemoveEmptyEntries))
    {
      var kv = pair.Split('=', 2);
      if (kv.Length == 2 && unpainted.Contains(kv[0]) && kv[1] != "" && kv[1] != Own && Panel.ColourChoices.Contains(kv[1]))
      {
        d[kv[0]] = kv[1];
      }
    }
    return d;
  }

  /// <summary>Cloth's explicit "own colour" (Dec 16: cloth follows the scheme unless the player says own).</summary>
  internal const string Own = "own";

  /// <summary>One material's choice: "" = its own colour (cloth: the scheme's layer, PartNumbers.LinkCloth).</summary>
  internal static string Of(string paintAs, string material, string[] unpainted) =>
    Split(paintAs, unpainted).TryGetValue(material, out var c) ? c : Raw(paintAs, material) == Own ? Own : "";

  /// <summary>One material's choice as written, "own" included ("" when none).</summary>
  internal static string Raw(string paintAs, string material)
  {
    if (string.IsNullOrEmpty(paintAs))
    {
      return "";
    }
    if (!paintAs.Contains('='))
    {
      return paintAs;
    }
    foreach (var pair in paintAs.Split(';', StringSplitOptions.RemoveEmptyEntries))
    {
      var kv = pair.Split('=', 2);
      if (kv.Length == 2 && kv[0] == material)
      {
        return kv[1];
      }
    }
    return "";
  }

  /// <summary>The text with one material's choice moved to the next one.</summary>
  internal static string Next(string paintAs, string material, string[] unpainted)
  {
    var d = Split(paintAs, unpainted);
    foreach (var m in unpainted.Where(x => Raw(paintAs, x) == Own))
    {
      d[m] = Own;
    }
    // "own" is a choice for cloth only (other materials keep their own colour on "").
    var choices = PartNumbers.Cloths.Contains(material) ? Panel.ColourChoices : Panel.ColourChoices.Where(x => x != Own).ToArray();
    var next = choices[(Array.IndexOf(choices, d.TryGetValue(material, out var c) ? c : "") + 1) % choices.Length];
    if (next == "")
    {
      d.Remove(material);
    }
    else
    {
      d[material] = next;
    }
    return string.Join(";", d.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value));
  }

  /// <summary>A text from another PC: "", a known painted type, or known types per plain material name.</summary>
  internal static bool Valid(string paintAs) =>
    paintAs == "" || Panel.ColourChoices.Contains(paintAs)
    || (paintAs.Length <= 256 && paintAs.Split(';').All(pair => pair.Split('=') is { Length: 2 } kv && Material.IsMatch(kv[0]) && kv[1] != "" && Panel.ColourChoices.Contains(kv[1])));
}
