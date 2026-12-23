using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DoW4.Armoury.Updater;

/// <summary>
/// One update check (a copy of DoW4 Painter's): the latest release of <see cref="Repo"/> on GitHub. GitHub releases carry
/// the code only (DoW4-Armoury-code-x.y.z.zip: the plugin DLL and this updater); the pieces come from Nexus Mods. When the
/// release is newer than the installed plugin, its code zip is downloaded, checked against the SHA-256 in the release
/// notes (or GitHub's digest of the file), and only DLLs directly in BepInEx/plugins/DoW4.Armoury and the files of
/// BepInEx/patchers/DoW4.Armoury are written. parts/, the config and everything else stay as they are. A file in use
/// (this updater) is renamed to .old and removed on the next start.
/// Every check also notes the pack set the latest release goes with ("Packs: x.y.z" in its notes) for the Armoury panel,
/// which says when there are newer pieces on Nexus Mods (PackNotice.cs).
/// </summary>
public static class UpdateCheck
{
  public const string Repo = "Uriel1339/dow4-armoury";
  const string PluginDir = "BepInEx/plugins/DoW4.Armoury/";
  const string PatcherDir = "BepInEx/patchers/DoW4.Armoury/";

#if UPDATER_TEST
  // Updater/Tests only: a local stand-in for GitHub. Release builds compile the constants below, so nothing can point
  // them anywhere else.
  internal static string Api = "https://api.github.com";
  internal static string Web = "https://github.com";
#else
  const string Api = "https://api.github.com";
  const string Web = "https://github.com";
#endif

  /// <param name="packsFile">Where the latest release's pack set goes (PackNotice reads it).</param>
  /// <param name="installed">The installed version; read from the plugin DLL when null.</param>
  public static void Run(string gameRoot, string stampFile, string packsFile, TimeSpan every, Action<string> info, Action<string> warn,
    Version? installed = null)
  {
    var stamped = false;
    try
    {
      Cleanup(gameRoot);
      var dll = Path.Combine(gameRoot, "BepInEx", "plugins", "DoW4.Armoury", "DoW4.Armoury.dll");
      if (!File.Exists(dll))
      {
        return;
      }
      if (File.Exists(stampFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(stampFile) < every)
      {
        return;
      }
      Directory.CreateDirectory(Path.GetDirectoryName(stampFile)!);
      File.WriteAllText(stampFile, DateTime.UtcNow.ToString("o"));
      stamped = true;

      var current = Norm(installed ?? AssemblyName.GetAssemblyName(dll).Version ?? new Version(0, 0, 0));
      var release = Latest(current, info);
      var packs = Regex.Match(release.Notes, @"\bPacks:\s*v?(\d+\.\d+(?:\.\d+)?)");
      if (packs.Success)
      {
        Directory.CreateDirectory(Path.GetDirectoryName(packsFile)!);
        File.WriteAllText(packsFile, packs.Groups[1].Value);
      }
      if (!Version.TryParse(release.Tag.TrimStart('v', 'V'), out var parsed) || Norm(parsed) <= current)
      {
        info($"DoW4 Armoury {current} is up to date" + (packs.Success ? $" (pieces: {packs.Groups[1].Value})" : ""));
        return;
      }
      var latest = Norm(parsed);
      var name = $"DoW4-Armoury-code-{latest}.zip";
      string? url = null, digest = null;
      if (release.Assets == null)
      {
        // Read from the release page: the asset's address is the release's download address.
        url = $"{Web}/{Repo}/releases/download/{Uri.EscapeDataString(release.Tag)}/{name}";
      }
      else
      {
        foreach (var a in release.Assets)
        {
          if (a.Name == name)
          {
            url = a.Url;
            digest = a.Digest;
          }
        }
      }
      if (url == null || !url.StartsWith($"{Web}/{Repo}/releases/download/", StringComparison.Ordinal))
      {
        warn($"Update to {latest}: the release has no {name}");
        return;
      }
      var notes = release.Notes;
      var m = Regex.Match(notes, Regex.Escape(name) + @"`?:\s*`?([0-9a-fA-F]{64})");
      var want = m.Success ? m.Groups[1].Value.ToLowerInvariant()
        : digest != null && digest.StartsWith("sha256:", StringComparison.Ordinal) ? digest[7..].ToLowerInvariant() : null;
      if (want == null)
      {
        warn($"Update to {latest}: the release has no SHA-256 for {name}; not installed");
        return;
      }
      using var download = Client(TimeSpan.FromSeconds(60), current);
      var zip = download.GetByteArrayAsync(url).GetAwaiter().GetResult();
      if (Convert.ToHexString(SHA256.HashData(zip)).ToLowerInvariant() != want)
      {
        warn($"Update to {latest}: the download doesn't match the SHA-256 in the release notes; not installed");
        return;
      }
      var n = Install(gameRoot, zip);
      info($"Updated DoW4 Armoury {current} -> {latest} ({n} files; pieces stay, new ones come from Nexus Mods)");
    }
    catch (Exception ex)
    {
      warn("Update check skipped: " + ex.Message + (stamped ? "; next try in an hour" : ""));
      if (stamped)
      {
        // A failed check is tried again in an hour, not after the full wait (as the Painter's: GitHub's rate limit).
        try
        {
          File.SetLastWriteTimeUtc(stampFile, DateTime.UtcNow - every + TimeSpan.FromHours(1));
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
        }
      }
    }
  }

  sealed record Asset(string? Name, string? Url, string? Digest);

  sealed record Release(string Tag, string Notes, List<Asset>? Assets);

  /// <summary>The latest release: from GitHub's API, else (its 60 calls an hour per address used up, or the API down)
  /// from github.com itself: the tag from the latest-release address, the notes from the release page.</summary>
  static Release Latest(Version current, Action<string> info)
  {
    try
    {
      using var api = Client(TimeSpan.FromSeconds(3), current);
      using var doc = JsonDocument.Parse(api.GetStringAsync($"{Api}/repos/{Repo}/releases/latest").GetAwaiter().GetResult());
      var r = doc.RootElement;
      var assets = r.GetProperty("assets").EnumerateArray().Select(a => new Asset(
        a.GetProperty("name").GetString(),
        a.GetProperty("browser_download_url").GetString(),
        a.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null)).ToList();
      return new Release(r.GetProperty("tag_name").GetString() ?? "", r.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "", assets);
    }
    catch (Exception apiError)
    {
      try
      {
        var release = FromPage(current);
        info($"GitHub's API refused the update check ({apiError.Message}); read the release page instead");
        return release;
      }
      catch (Exception pageError)
      {
        throw new HttpRequestException($"{apiError.Message}; release page: {pageError.Message}");
      }
    }
  }

  static Release FromPage(Version current)
  {
    string tag;
    using (var handler = new HttpClientHandler { AllowAutoRedirect = false })
    using (var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) })
    {
      c.DefaultRequestHeaders.UserAgent.ParseAdd("DoW4Armoury-Updater/" + current);
      using var r = c.GetAsync($"{Web}/{Repo}/releases/latest").GetAwaiter().GetResult();
      var to = r.Headers.Location?.ToString() ?? throw new HttpRequestException($"no latest release ({(int)r.StatusCode})");
      var m = Regex.Match(to, @"/releases/tag/([^/?#]+)$");
      if (!m.Success)
      {
        throw new HttpRequestException("no latest release tag in " + to);
      }
      tag = Uri.UnescapeDataString(m.Groups[1].Value);
    }
    using var page = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
    page.DefaultRequestHeaders.UserAgent.ParseAdd("DoW4Armoury-Updater/" + current);
    var html = page.GetStringAsync($"{Web}/{Repo}/releases/tag/{Uri.EscapeDataString(tag)}").GetAwaiter().GetResult();
    // The notes as text, for the SHA-256 line ("DoW4-Armoury-code-x.y.z.zip: <sha256>") and the Packs line.
    return new Release(tag, WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", "")), null);
  }

  static Version Norm(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

  static HttpClient Client(TimeSpan timeout, Version current)
  {
    var c = new HttpClient { Timeout = timeout };
    c.DefaultRequestHeaders.UserAgent.ParseAdd("DoW4Armoury-Updater/" + current);
    c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    return c;
  }

  /// <summary>Writes this mod's files from the zip into the game folder; returns how many.</summary>
  static int Install(string gameRoot, byte[] zip)
  {
    // Read and check everything first, so a bad zip changes nothing.
    var root = Path.GetFullPath(gameRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    var files = new List<(string Path, byte[] Data)>();
    using (var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
    {
      foreach (var e in archive.Entries)
      {
        var rel = e.FullName.Replace('\\', '/');
        if (rel.EndsWith("/", StringComparison.Ordinal) || rel.Contains("..", StringComparison.Ordinal) || rel.Contains(':') || !Allowed(rel))
        {
          continue;
        }
        var path = Path.GetFullPath(Path.Combine(root, rel));
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
          throw new InvalidDataException("a file in the zip points outside the game folder");
        }
        using var s = e.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        files.Add((path, ms.ToArray()));
      }
    }
    var plugin = Path.GetFullPath(Path.Combine(root, PluginDir + "DoW4.Armoury.dll"));
    if (!files.Any(f => string.Equals(f.Path, plugin, StringComparison.OrdinalIgnoreCase)))
    {
      throw new InvalidDataException("the zip has no DoW4.Armoury.dll");
    }
    foreach (var (path, data) in files)
    {
      Directory.CreateDirectory(Path.GetDirectoryName(path)!);
      var fresh = path + ".new";
      File.WriteAllBytes(fresh, data);
      if (File.Exists(path))
      {
        // A loaded DLL can't be overwritten but can be renamed.
        var old = path + ".old";
        File.Delete(old);
        File.Move(path, old);
      }
      File.Move(fresh, path);
    }
    return files.Count;
  }

  /// <summary>What an update may write: a DLL directly in the plugin folder (never parts/ or another file there) or a
  /// file directly in the updater's folder.</summary>
  static bool Allowed(string rel) =>
    rel.StartsWith(PluginDir, StringComparison.OrdinalIgnoreCase) && rel.IndexOf('/', PluginDir.Length) < 0
      && rel.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
    || rel.StartsWith(PatcherDir, StringComparison.OrdinalIgnoreCase) && rel.IndexOf('/', PatcherDir.Length) < 0;

  /// <summary>Removes what an earlier update renamed or left half-written (in those two folders only, not below).</summary>
  static void Cleanup(string gameRoot)
  {
    foreach (var dir in new[] { PluginDir, PatcherDir }.Select(p => Path.Combine(gameRoot, p)))
    {
      if (!Directory.Exists(dir))
      {
        continue;
      }
      foreach (var f in Directory.GetFiles(dir, "*.old").Concat(Directory.GetFiles(dir, "*.new")))
      {
        try
        {
          File.Delete(f);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
        }
      }
    }
  }
}
