using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DoW4.Armoury;
using DoW4.Armoury.Updater;

// The updater against a fake GitHub on localhost: a newer release installs its code, the same version does nothing, a
// wrong SHA-256 installs nothing, the code zip never writes outside the plugin's DLLs and the updater's folder (parts/,
// config, other mods), the release page stands in when the API refuses, and the Packs line reaches the panel's notice.
// With the release zips and notes (dotnet run -- dist\DoW4-Armoury-code-<v>.zip dist\release-notes.md
// dist\DoW4-Armoury-<v>.zip, as package.ps1 does), those are checked too.
var fake = new FakeGitHub();
UpdateCheck.Api = fake.Base;
UpdateCheck.Web = fake.Base;
var failed = 0;

void Check(bool ok, string what)
{
  Console.WriteLine((ok ? "ok    " : "FAIL  ") + what);
  if (!ok)
  {
    failed++;
  }
}

const string Plugin = "BepInEx/plugins/DoW4.Armoury/";
const string Patcher = "BepInEx/patchers/DoW4.Armoury/";

// A code zip as package.ps1 builds it, plus entries the updater must leave alone.
byte[] Zip(string version, bool extras = true)
{
  var files = new Dictionary<string, string>
  {
    [Plugin + "DoW4.Armoury.dll"] = "plugin " + version,
    [Patcher + "DoW4.Armoury.Updater.dll"] = "patcher " + version,
  };
  if (extras)
  {
    files[Plugin + "parts/helmet-test/part.json"] = "evil";
    files[Plugin + "parts/helmet-test/LOD0.glb"] = "evil";
    files[Plugin + "parts/helmet-new/LOD0.glb"] = "evil";
    files[Plugin + "parts/helmet-new/albedo.png"] = "evil";
    files[Plugin + "parts/packs-version.txt"] = "9.9.9";
    files[Plugin + "parts/evil.dll"] = "evil";
    files[Plugin + "README.txt"] = "evil";
    files[Plugin + "CREDITS.txt"] = "evil";
    files[Patcher + "sub/evil.dll"] = "evil";
    files["BepInEx/config/com.dow4painter.armoury.cfg"] = "evil";
    files["BepInEx/config/DoW4.Armoury/picks.json"] = "evil";
    files["BepInEx/plugins/DoW4Painter/DoW4Painter.InGame.dll"] = "evil";
    files["BepInEx/plugins/DoW4.ArmouryX/evil.dll"] = "evil";
    files[Plugin + "../DoW4Painter/evil.dll"] = "evil";
    files[Plugin + "evil.txt:x.dll"] = "evil";
    files["../outside.txt"] = "evil";
    files["DawnOfWar4.exe"] = "evil";
  }
  using var ms = new MemoryStream();
  using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
  {
    foreach (var (name, text) in files)
    {
      using var s = z.CreateEntry(name).Open();
      s.Write(Encoding.UTF8.GetBytes(text));
    }
  }
  return ms.ToArray();
}

string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

string Notes(string version, string sha, string packs = "0.4.1") =>
  $"- Updates itself.\n\n**Requirements:** BepInEx.\n\nPacks: {packs} (the pieces this version goes with, in the Nexus Mods download)\n\n"
  + $"**SHA-256**\n- `DoW4-Armoury-{version}.zip`: `{new string('0', 64)}`\n- `DoW4-Armoury-code-{version}.zip`: `{sha}`\n";

// A game folder with the plugin installed at the test assembly's version (0.4.2), its pieces and the user's own files.
string Game()
{
  var g = Path.Combine(Path.GetTempPath(), "dow4-armoury-updater-test-" + Guid.NewGuid().ToString("N")[..8]);
  foreach (var d in new[] { Plugin + "parts/helmet-test", Patcher, "BepInEx/config/DoW4.Armoury", "BepInEx/plugins/DoW4Painter" })
  {
    Directory.CreateDirectory(Path.Combine(g, d));
  }
  File.Copy(typeof(FakeGitHub).Assembly.Location, Path.Combine(g, Plugin, "DoW4.Armoury.dll"));
  File.WriteAllText(Path.Combine(g, Plugin, "README.txt"), "mine");
  File.WriteAllText(Path.Combine(g, Plugin, "CREDITS.txt"), "mine");
  File.WriteAllText(Path.Combine(g, Plugin, "parts/helmet-test/part.json"), "mine");
  File.WriteAllText(Path.Combine(g, Plugin, "parts/helmet-test/LOD0.glb"), "mine");
  File.WriteAllText(Path.Combine(g, Plugin, "parts/packs-version.txt"), "0.4.1");
  File.WriteAllText(Path.Combine(g, Patcher, "DoW4.Armoury.Updater.dll"), "patcher old");
  File.WriteAllText(Path.Combine(g, "BepInEx/config/com.dow4painter.armoury.cfg"), "mine");
  File.WriteAllText(Path.Combine(g, "BepInEx/config/DoW4.Armoury/picks.json"), "mine");
  File.WriteAllText(Path.Combine(g, "BepInEx/plugins/DoW4Painter/DoW4Painter.InGame.dll"), "painter");
  return g;
}

string PacksFile(string game) => Path.Combine(game, "BepInEx", "cache", PackNotice.LatestFile);

List<string> Run(string game, double hours = 6, Version? installed = null)
{
  var log = new List<string>();
  UpdateCheck.Run(game, Path.Combine(game, "BepInEx", "cache", "dow4-armoury-update-check.txt"), PacksFile(game), TimeSpan.FromHours(hours),
    s => log.Add("info: " + s), s => log.Add("warn: " + s), installed);
  foreach (var l in log)
  {
    Console.WriteLine("      " + l);
  }
  return log;
}

string Read(string game, string rel) => File.Exists(Path.Combine(game, rel)) ? File.ReadAllText(Path.Combine(game, rel)) : "(missing)";

// Every file in the game folder that the test didn't put there or that the updater may write.
string[] Stray(string game, params string[] allowed)
{
  var mine = new[]
  {
    Plugin + "DoW4.Armoury.dll", Plugin + "README.txt", Plugin + "CREDITS.txt", Plugin + "parts/helmet-test/part.json",
    Plugin + "parts/helmet-test/LOD0.glb", Plugin + "parts/packs-version.txt", Patcher + "DoW4.Armoury.Updater.dll",
    "BepInEx/config/com.dow4painter.armoury.cfg", "BepInEx/config/DoW4.Armoury/picks.json",
    "BepInEx/plugins/DoW4Painter/DoW4Painter.InGame.dll", "BepInEx/cache/dow4-armoury-update-check.txt", "BepInEx/cache/" + PackNotice.LatestFile,
  };
  return Directory.GetFiles(game, "*", SearchOption.AllDirectories)
    .Select(f => Path.GetRelativePath(game, f).Replace('\\', '/'))
    .Where(f => !mine.Contains(f) && !allowed.Contains(f))
    .ToArray();
}

bool Untouched(string game) =>
  Read(game, "BepInEx/config/com.dow4painter.armoury.cfg") == "mine"
  && Read(game, "BepInEx/config/DoW4.Armoury/picks.json") == "mine"
  && Read(game, Plugin + "README.txt") == "mine"
  && Read(game, Plugin + "CREDITS.txt") == "mine"
  && Read(game, Plugin + "parts/helmet-test/part.json") == "mine"
  && Read(game, Plugin + "parts/helmet-test/LOD0.glb") == "mine"
  && Read(game, Plugin + "parts/packs-version.txt") == "0.4.1"
  && Read(game, "BepInEx/plugins/DoW4Painter/DoW4Painter.InGame.dll") == "painter"
  && !File.Exists(Path.Combine(Path.GetDirectoryName(game)!, "outside.txt"));

var games = new List<string>();
try
{
  Console.WriteLine("1. A newer release installs its code, nothing else");
  {
    var g = Game();
    games.Add(g);
    var zip = Zip("0.4.3");
    fake.Set("v0.4.3", Notes("0.4.3", Sha(zip), packs: "0.4.3"), "DoW4-Armoury-code-0.4.3.zip", zip);
    var log = Run(g);
    Check(log.Any(l => l.Contains("Updated DoW4 Armoury 0.4.2 -> 0.4.3 (2 files;")), "logs the update, 2 files");
    Check(Read(g, Plugin + "DoW4.Armoury.dll") == "plugin 0.4.3", "plugin DLL replaced");
    Check(Read(g, Patcher + "DoW4.Armoury.Updater.dll") == "patcher 0.4.3", "patcher replaced");
    Check(Untouched(g), "parts/, README, config and other mods untouched");
    var stray = Stray(g, Plugin + "DoW4.Armoury.dll.old", Patcher + "DoW4.Armoury.Updater.dll.old");
    Check(stray.Length == 0, "no file written outside the plugin DLL and the updater's folder" + (stray.Length > 0 ? ": " + string.Join(", ", stray) : ""));
    Check(Read(g, "BepInEx/cache/" + PackNotice.LatestFile) == "0.4.3", "notes the latest pack set (0.4.3)");
    Check(PackNotice.Text(Path.Combine(g, Plugin, "parts"), PacksFile(g)) == "New pieces in 0.4.3", "the panel says: New pieces in 0.4.3");
    var requests = fake.Requests;
    Run(g);
    Check(!File.Exists(Path.Combine(g, Patcher, "DoW4.Armoury.Updater.dll.old")) && !File.Exists(Path.Combine(g, Plugin, "DoW4.Armoury.dll.old")),
      "next start removes .old");
    Check(fake.Requests == requests, "next start within CheckHours asks GitHub nothing");
  }

  Console.WriteLine("2. The same version does nothing (and notes the pack set)");
  {
    var g = Game();
    games.Add(g);
    var zip = Zip("0.4.2");
    fake.Set("v0.4.2", Notes("0.4.2", Sha(zip)), "DoW4-Armoury-code-0.4.2.zip", zip);
    var before = fake.Downloads;
    var log = Run(g);
    Check(log.Any(l => l.Contains("DoW4 Armoury 0.4.2 is up to date (pieces: 0.4.1)")), "logs up to date");
    Check(fake.Downloads == before, "downloads nothing");
    Check(Read(g, Patcher + "DoW4.Armoury.Updater.dll") == "patcher old" && Untouched(g) && Stray(g).Length == 0, "files unchanged");
    Check(PackNotice.Text(Path.Combine(g, Plugin, "parts"), PacksFile(g)) == null, "no new-pieces line (0.4.1 installed, 0.4.1 latest)");
  }

  Console.WriteLine("3. A code update whose pieces didn't change shows no line");
  {
    var g = Game();
    games.Add(g);
    var zip = Zip("0.4.3", extras: false);
    fake.Set("v0.4.3", Notes("0.4.3", Sha(zip), packs: "0.4.1"), "DoW4-Armoury-code-0.4.3.zip", zip);
    var log = Run(g);
    Check(log.Any(l => l.Contains("-> 0.4.3")) && PackNotice.Text(Path.Combine(g, Plugin, "parts"), PacksFile(g)) == null, "updated, no line");
  }

  Console.WriteLine("4. A wrong SHA-256 installs nothing");
  {
    var g = Game();
    games.Add(g);
    var zip = Zip("0.4.3");
    fake.Set("v0.4.3", Notes("0.4.3", Sha(Zip("0.4.4"))), "DoW4-Armoury-code-0.4.3.zip", zip);
    var log = Run(g);
    Check(log.Any(l => l.Contains("doesn't match the SHA-256")), "logs the mismatch");
    Check(Read(g, Plugin + "DoW4.Armoury.dll") != "plugin 0.4.3" && Read(g, Patcher + "DoW4.Armoury.Updater.dll") == "patcher old", "code unchanged");
    Check(Untouched(g) && Stray(g).Length == 0, "nothing else written");
  }

  Console.WriteLine("5. The Nexus zip's hash alone (no code zip line) installs nothing");
  {
    var g = Game();
    games.Add(g);
    var zip = Zip("0.4.3");
    fake.Set("v0.4.3", $"Packs: 0.4.1\n- `DoW4-Armoury-0.4.3.zip`: `{Sha(zip)}`\n", "DoW4-Armoury-code-0.4.3.zip", zip);
    var log = Run(g);
    Check(log.Any(l => l.Contains("has no SHA-256 for DoW4-Armoury-code-0.4.3.zip")) && Read(g, Patcher + "DoW4.Armoury.Updater.dll") == "patcher old", "not installed");
  }

  Console.WriteLine("6. A release with only the Nexus zip attached installs nothing");
  {
    var g = Game();
    games.Add(g);
    var zip = Zip("0.4.3");
    fake.Set("v0.4.3", Notes("0.4.3", Sha(zip)), "DoW4-Armoury-0.4.3.zip", zip);
    var log = Run(g);
    Check(log.Any(l => l.Contains("the release has no DoW4-Armoury-code-0.4.3.zip")) && Stray(g).Length == 0, "not installed");
  }

  Console.WriteLine("7. The API refuses (rate limit): the release page stands in, Packs line included");
  {
    var g = Game();
    games.Add(g);
    var zip = Zip("0.4.3");
    fake.Set("v0.4.3", Notes("0.4.3", Sha(zip), packs: "0.4.3"), "DoW4-Armoury-code-0.4.3.zip", zip, apiStatus: 403);
    var log = Run(g);
    Check(log.Any(l => l.Contains("read the release page instead")), "logs the fallback");
    Check(Read(g, Plugin + "DoW4.Armoury.dll") == "plugin 0.4.3" && Untouched(g), "installed, nothing else written");
    Check(Read(g, "BepInEx/cache/" + PackNotice.LatestFile) == "0.4.3", "pack set read from the page");
  }

  Console.WriteLine("8. GitHub unreachable, or no release yet: the game starts");
  {
    var g = Game();
    games.Add(g);
    fake.Set("v0.4.3", "", "x.zip", Array.Empty<byte>(), apiStatus: 500, pageStatus: 500);
    var log = Run(g);
    Check(log.Any(l => l.StartsWith("warn: Update check skipped") && l.Contains("next try in an hour")) && Stray(g).Length == 0, "logs and goes on");
    var none = Game();
    games.Add(none);
    fake.Set("", "", "x.zip", Array.Empty<byte>(), apiStatus: 404, pageStatus: 404);
    log = Run(none);
    Check(log.Any(l => l.StartsWith("warn: Update check skipped")) && Stray(none).Length == 0, "no release at all: logs and goes on");
  }

  Console.WriteLine("9. The panel's new-pieces line");
  {
    var d = Path.Combine(Path.GetTempPath(), "dow4-armoury-notice-" + Guid.NewGuid().ToString("N")[..8]);
    games.Add(d);
    Directory.CreateDirectory(d);
    var latest = Path.Combine(d, "latest.txt");
    string? Notice(string? have, string? last)
    {
      foreach (var (f, v) in new[] { (Path.Combine(d, PackNotice.InstalledFile), have), (latest, last) })
      {
        if (v == null)
        {
          File.Delete(f);
        }
        else
        {
          File.WriteAllText(f, v);
        }
      }
      return PackNotice.Text(d, latest);
    }
    Check(Notice("0.4.1", "0.4.3") == "New pieces in 0.4.3", "0.4.1 installed, 0.4.3 latest: New pieces in 0.4.3");
    Check(Notice("0.4.1\r\n", "0.4.10") == "New pieces in 0.4.10", "compares versions, not text (0.4.10 > 0.4.1)");
    Check(Notice("0.4.3", "0.4.3") == null, "same: no line");
    Check(Notice("0.4.3", "0.4.1") == null, "installed newer than latest: no line");
    Check(Notice("0.4.1", null) == null, "no check yet: no line");
    Check(Notice(null, "0.4.3") == null, "pieces from before 0.4.2 (no packs-version.txt): no line");
    Check(Notice("junk", "0.4.3") == null && Notice("0.4.1", "junk") == null, "unreadable: no line");
  }

  if (args.Length == 3)
  {
    Console.WriteLine("10. The release zips with their notes");
    var codeZip = File.ReadAllBytes(args[0]);
    var notes = File.ReadAllText(args[1]);
    var version = Regex.Match(Path.GetFileName(args[0]), @"^DoW4-Armoury-code-(\d+\.\d+\.\d+)\.zip$").Groups[1].Value;
    Check(version != "", "code zip named DoW4-Armoury-code-<version>.zip");
    var packs = Regex.Match(notes, @"\bPacks:\s*v?(\d+\.\d+(?:\.\d+)?)");
    Check(packs.Success, "the notes carry a Packs line" + (packs.Success ? $" ({packs.Groups[1].Value})" : ""));

    using (var z = new ZipArchive(new MemoryStream(codeZip)))
    {
      var names = z.Entries.Select(e => e.FullName).Where(n => !n.EndsWith("/")).OrderBy(n => n).ToArray();
      Check(names.SequenceEqual(new[] { Patcher + "DoW4.Armoury.Updater.dll", Plugin + "DoW4.Armoury.dll" }),
        "the code zip holds the plugin DLL and the updater only: " + string.Join(", ", names));
    }
    var g = Game();
    games.Add(g);
    fake.Set("v" + version, notes, Path.GetFileName(args[0]), codeZip);
    var log = Run(g, installed: new Version(0, 4, 1));
    Check(log.Any(l => l.Contains($"Updated DoW4 Armoury 0.4.1 -> {version} (2 files")), "installs through the notes' SHA-256 line");
    Check(Untouched(g) && Stray(g, Plugin + "DoW4.Armoury.dll.old", Patcher + "DoW4.Armoury.Updater.dll.old").Length == 0, "nothing else written");
    Check(Read(g, "BepInEx/cache/" + PackNotice.LatestFile) == packs.Groups[1].Value, "notes the pack set");

    // The Nexus zip: the same code, the updater, and the pack set the notes name.
    using var nexus = ZipFile.OpenRead(args[2]);
    byte[] Entry(ZipArchive a, string name)
    {
      var e = a.GetEntry(name);
      if (e == null)
      {
        return Array.Empty<byte>();
      }
      using var s = e.Open();
      using var ms = new MemoryStream();
      s.CopyTo(ms);
      return ms.ToArray();
    }
    using var code = new ZipArchive(new MemoryStream(codeZip));
    Check(Entry(nexus, Plugin + "DoW4.Armoury.dll").Length > 0
      && Entry(nexus, Plugin + "DoW4.Armoury.dll").SequenceEqual(Entry(code, Plugin + "DoW4.Armoury.dll")), "the Nexus zip has the same plugin DLL");
    Check(Entry(nexus, Patcher + "DoW4.Armoury.Updater.dll").Length > 0
      && Entry(nexus, Patcher + "DoW4.Armoury.Updater.dll").SequenceEqual(Entry(code, Patcher + "DoW4.Armoury.Updater.dll")), "the Nexus zip has the updater");
    var inZip = Encoding.UTF8.GetString(Entry(nexus, Plugin + "parts/" + PackNotice.InstalledFile)).Trim();
    Check(inZip == packs.Groups[1].Value, $"the Nexus zip's parts/{PackNotice.InstalledFile} says {inZip}, the notes {packs.Groups[1].Value}");
    Check(nexus.Entries.All(e => e.FullName.StartsWith(Plugin) || e.FullName.StartsWith(Patcher)), "the Nexus zip holds only the mod's own folders");
  }
}
finally
{
  fake.Stop();
  foreach (var g in games)
  {
    try
    {
      Directory.Delete(g, true);
    }
    catch (IOException)
    {
    }
  }
}

Console.WriteLine(failed == 0 ? "all passed" : $"{failed} FAILED");
return failed == 0 ? 0 : 1;

/// <summary>Answers like GitHub: the latest-release API, the latest-release redirect, the release page and the download.</summary>
sealed class FakeGitHub
{
  readonly HttpListener _listener = new();
  public readonly string Base;
  public int Requests;
  public int Downloads;
  string _tag = "", _notes = "", _asset = "";
  byte[] _zip = Array.Empty<byte>();
  string? _digest;
  int _apiStatus = 200, _pageStatus = 200;

  public FakeGitHub()
  {
    var l = new TcpListener(IPAddress.Loopback, 0);
    l.Start();
    var port = ((IPEndPoint)l.LocalEndpoint).Port;
    l.Stop();
    Base = $"http://localhost:{port}";
    _listener.Prefixes.Add(Base + "/");
    _listener.Start();
    Task.Run(Serve);
  }

  public void Set(string tag, string notes, string asset, byte[] zip, string? digest = null, int apiStatus = 200, int pageStatus = 200)
  {
    (_tag, _notes, _asset, _zip, _digest, _apiStatus, _pageStatus) = (tag, notes, asset, zip, digest, apiStatus, pageStatus);
  }

  public void Stop() => _listener.Stop();

  async Task Serve()
  {
    while (_listener.IsListening)
    {
      HttpListenerContext c;
      try
      {
        c = await _listener.GetContextAsync();
      }
      catch (Exception)
      {
        return;
      }
      Interlocked.Increment(ref Requests);
      var path = c.Request.Url!.AbsolutePath;
      var repo = "/" + UpdateCheck.Repo;
      byte[] body = Array.Empty<byte>();
      var status = 200;
      if (path == "/repos" + repo + "/releases/latest")
      {
        status = _apiStatus;
        if (status == 200)
        {
          body = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object?>
          {
            ["tag_name"] = _tag,
            ["body"] = _notes,
            ["assets"] = new[]
            {
              new Dictionary<string, object?>
              {
                ["name"] = _asset,
                ["browser_download_url"] = $"{Base}{repo}/releases/download/{_tag}/{_asset}",
                ["digest"] = _digest,
              },
            },
          });
        }
      }
      else if (path == repo + "/releases/latest")
      {
        status = _pageStatus == 200 ? 302 : _pageStatus;
        if (status == 302)
        {
          c.Response.RedirectLocation = $"{Base}{repo}/releases/tag/{_tag}";
        }
      }
      else if (path == repo + "/releases/tag/" + _tag)
      {
        status = _pageStatus;
        body = Encoding.UTF8.GetBytes("<html><body><div class=\"markdown-body\">"
          + string.Concat(_notes.Split('\n').Select(l => "<p>" + WebUtility.HtmlEncode(l).Replace("`", "<code>") + "</p>\n"))
          + "</div></body></html>");
      }
      else if (path == repo + "/releases/download/" + _tag + "/" + _asset)
      {
        Interlocked.Increment(ref Downloads);
        body = _zip;
      }
      else
      {
        status = 404;
      }
      c.Response.StatusCode = status;
      c.Response.ContentLength64 = body.Length;
      await c.Response.OutputStream.WriteAsync(body);
      c.Response.Close();
    }
  }
}
