namespace DoW4.Armoury;

/// <summary>
/// Where the pieces are (Jan 1 2027, 0.6.0; Andreas: a base file and small Update files, as God Machines does it). The main file has the
/// plugin and its pieces in BepInEx/plugins/DoW4.Armoury. An Update installs beside it, in DoW4.Armoury.Update, with a newer plugin and only the
/// pieces that are new or changed since. BepInEx loads the newer of two plugins with the same id, so nothing is overwritten, and
/// removing the Update brings the main file back. An Update (parts/update-for.txt says so) reads the main file's pieces too; a
/// piece in both counts as the Update's. The main file's own plugin never looks at an Update. Only folders on this PC are read.
/// </summary>
internal static class PackFolders
{
  const string Marker = "update-for.txt";

  static readonly string Here = Path.GetDirectoryName(typeof(Plugin).Assembly.Location)!;
  static string[]? _roots;

  /// <summary>An Update's main file: the version to name ("0.5.10") and its piece set ("0.5.9"); empty in the main file itself.</summary>
  static string _wantsFile = "", _wantsSet = "";

  /// <summary>What the panel says when an Update lacks its main file or has an older one; "" when all is well.</summary>
  internal static string Problem { get; private set; } = "";

  /// <summary>The parts folders, this plugin's first.</summary>
  internal static string[] Roots => _roots ??= Find();

  static string[] Find()
  {
    var own = Path.Combine(Here, "parts");
    var marker = Path.Combine(own, Marker);
    if (!File.Exists(marker))
    {
      return new[] { own };
    }
    var said = File.ReadAllText(marker).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    (_wantsFile, _wantsSet) = (said.ElementAtOrDefault(0) ?? "", said.ElementAtOrDefault(1) ?? "");
    string? main = null;
    try
    {
      main = Mains().OrderByDescending(SetOf).FirstOrDefault();
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Armoury: main file not looked for: " + e.Message);
    }
    if (main == null)
    {
      Problem = $"This is only the small Update. Most pieces are in the main file: download DoW4 Armoury {_wantsFile} from the same mod page too.";
    }
    else if (Version.TryParse(_wantsSet, out var want) && SetOf(main) < want)
    {
      Problem = $"Your main file is older than this Update. Download the main file DoW4 Armoury {_wantsFile} from the same mod page.";
    }
    Plugin.Logger.LogInfo($"Armoury: an Update for the main file {_wantsFile}; " + (main == null ? "main file not found" : $"main file's pieces {SetOf(main)} in {Path.GetFileName(Path.GetDirectoryName(main))}"));
    return main == null ? new[] { own } : new[] { own, main };
  }

  /// <summary>Parts folders of other Armoury installs under BepInEx/plugins (the usual place first, then up to three folders deep).</summary>
  static IEnumerable<string> Mains()
  {
    var open = new List<(string Dir, int Deep)> { (BepInEx.Paths.PluginPath, 0) };
    for (var i = 0; i < open.Count; i++)
    {
      var (dir, deep) = open[i];
      var parts = Path.Combine(dir, "parts");
      if (!string.Equals(Path.GetFullPath(dir), Path.GetFullPath(Here), StringComparison.OrdinalIgnoreCase)
        && File.Exists(Path.Combine(dir, "DoW4.Armoury.dll")) && Directory.Exists(parts) && !File.Exists(Path.Combine(parts, Marker)))
      {
        yield return parts;
        continue;
      }
      if (deep < 3)
      {
        open.AddRange(Directory.GetDirectories(dir).Where(d => Path.GetFileName(d) != "parts").Select(d => (d, deep + 1)));
      }
    }
  }

  static Version SetOf(string parts)
  {
    var file = Path.Combine(parts, "packs-version.txt");
    return File.Exists(file) && Version.TryParse(File.ReadAllText(file).Trim(), out var v) ? v : new Version(0, 0);
  }

  /// <summary>A piece's folder (one that isn't installed: where it would be).</summary>
  internal static string Of(string id)
  {
    foreach (var root in Roots)
    {
      var dir = Path.Combine(root, id);
      if (File.Exists(Path.Combine(dir, "part.json")))
      {
        return dir;
      }
    }
    return Path.Combine(Roots[0], id);
  }

  internal static bool Has(string id) => Roots.Any(r => Directory.Exists(Path.Combine(r, id)));

  /// <summary>Every piece folder with a part.json, each id once.</summary>
  internal static IEnumerable<string> All()
  {
    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    return Roots.Where(Directory.Exists).SelectMany(Directory.GetDirectories).Where(d => File.Exists(Path.Combine(d, "part.json")) && seen.Add(Path.GetFileName(d)));
  }

  /// <summary>Dev bridge "folders".</summary>
  internal static string Describe() => string.Join("\n", Roots.Select(r => $"{r}: {(Directory.Exists(r) ? Directory.GetDirectories(r).Length : 0)} folders, set {SetOf(r)}")) + $"\n{All().Count()} pieces in all{(Problem == "" ? "" : "; " + Problem)}";
}
