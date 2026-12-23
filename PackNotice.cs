using System.Diagnostics;

namespace DoW4.Armoury;

/// <summary>
/// 0.4.2: the updater (Updater/, a preloader patcher) installs new code from GitHub, but the pieces come from Nexus Mods
/// only. Each release's notes say which pack set it goes with ("Packs: 0.4.1"); the updater writes the latest one into
/// BepInEx/cache/dow4-armoury-packs-latest.txt, and the Nexus zip carries the installed set in parts/packs-version.txt
/// (package.ps1). When the installed set is older, the panel shows one line with a Nexus Mods button.
/// Plain .NET: the updater's tests build this file too.
/// </summary>
internal static class PackNotice
{
  internal const string Url = "https://www.nexusmods.com/warhammer40000dawnofwariv/mods/121";

  /// <summary>In BepInEx/cache; Updater/Updater.cs writes the same name.</summary>
  internal const string LatestFile = "dow4-armoury-packs-latest.txt";

  /// <summary>In the parts folder, from the Nexus zip.</summary>
  internal const string InstalledFile = "packs-version.txt";

  /// <summary>"New pieces in 0.4.3" when the latest release goes with newer pieces than the installed ones; null when it
  /// doesn't, or when either side is unknown (no check yet, or pieces that didn't come from a Nexus zip of 0.4.2 or
  /// later).</summary>
  internal static string? Text(string partsDir, string latestPath)
  {
    var latest = Read(latestPath);
    var have = Read(Path.Combine(partsDir, InstalledFile));
    return latest != null && have != null && latest > have ? $"New pieces in {latest}" : null;
  }

  static Version? Read(string path)
  {
    try
    {
      return File.Exists(path) && Version.TryParse(File.ReadAllText(path).Trim(), out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null;
    }
    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
    {
      return null;
    }
  }

  /// <summary>The mod's Nexus Mods page in the browser.</summary>
  internal static void Open(Action<string> warn)
  {
    try
    {
      Process.Start(new ProcessStartInfo(Url) { UseShellExecute = true });
    }
    catch (Exception e)
    {
      warn("Couldn't open " + Url + ": " + e.Message);
    }
  }
}
