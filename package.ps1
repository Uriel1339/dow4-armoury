# Builds the DoW4 Armoury release: dist\DoW4-Armoury-<version>.zip for Nexus Mods (BepInEx\plugins\DoW4.Armoury\... with
# the pieces), dist\DoW4-Armoury-code-<version>.zip for GitHub (the plugin DLL only: GitHub never gets pieces), their
# SHA-256 (<zip>.sha256), dist\packs-<version>.txt (the packs in it, by group) and dist\release-notes.md for the GitHub
# release and Nexus. 0.4.5: release.json "optional_files" groups go in optional zips of their own instead
# (dist\DoW4-Armoury-<Name>-<its version>.zip, an optional file on Nexus Mods), and the shipped part.json copies lose the
# study packs' "LOCAL USE ONLY" notes.
#
# 0.4.3: no auto-updater (Nexus Mods allows no files that connect to the internet unless the mod needs them). Installs of
# 0.4.2 still have one: it fetches the next GitHub release's code zip once through the notes' SHA-256 line, then the
# plugin retires it (RetireUpdater.cs). Keep that line and the code zip. release.json "packs_version" names the release
# whose pieces this one ships (plain data: the Nexus zip carries it as parts\packs-version.txt); change it to this
# version whenever the main zip's pieces change (checked against dist\DoW4-Armoury-<packs>.zip). An optional file has a
# version of its own (Dec 26, "optional_files" version): older than this release, it is the uploaded file and isn't
# rebuilt, and its packs must still be the ones in dist\DoW4-Armoury-<Name>-<its version>.zip.
#
# Only the packs of release.json's "first_version" groups go in, sorted by the rule the plugin uses (part.json "group",
# else Panel.GroupOf's id rule). release.json "hidden" packs (held back, 0.4.3; the panel hides them where they are
# installed), "dev_only" groups and the "removed_dec22" packs (release.local.json, the developer's own file, not in the
# public repo) never go in, and the release DLL doesn't embed release.local.json.
# A pack with "turn_of" in its part.json (Dec 26: the SM2 Deathwatch pads for the right shoulder) is that part.json alone:
# the plugin turns the named pack's own mesh. It ships in the main zip whatever its group, so the optional file stays as
# uploaded, and it isn't part of the pack set (packs_version stays). The plugin lists it only where the named pack is.
# The build needs the BepInEx interop assemblies of an installed game, so releases are built on a PC, not in CI.
#
#   .\package.ps1                     version from Armoury.csproj (Plugin.cs must say the same), packs from the game
#   .\package.ps1 -Parts <folder>     packs from another folder (default: the game's BepInEx\plugins\DoW4.Armoury\parts)
#   .\package.ps1 -Notes changes.md   put a changelog above the release notes
#   .\package.ps1 -ListOnly           only list which packs would ship (no build, no zip)
#   .\package.ps1 -Out <folder>       everything written there instead of dist (a trial run; dist is only read)
#   .\package.ps1 -UpdateFor 0.5.10   also dist\DoW4-Armoury-Update-<version>.zip, the small Update for that main file (0.6.0,
#                                     PackFolders.cs): the new plugin and only the pieces that are new or changed since, in
#                                     BepInEx\plugins\DoW4.Armoury.Update. Main file + Update = the full zip (checked below).
param(
  [string]$Parts = "",
  [string]$GameDir = "C:\Program Files (x86)\Steam\steamapps\common\DawnOfWar4\DawnOfWar4",
  [string]$Notes = "",
  [string]$Out = "",
  [string]$UpdateFor = "",
  [switch]$ListOnly
)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$proj = Join-Path $root "Armoury.csproj"
$released = Join-Path $root "dist"
$dist = if ($Out -ne "") { [IO.Path]::GetFullPath([IO.Path]::Combine((Get-Location).Path, $Out)) } else { $released }
if ($Parts -eq "") { $Parts = Join-Path $GameDir "BepInEx\plugins\DoW4.Armoury\parts" }
if (-not (Test-Path $Parts)) { throw "no packs folder at $Parts (pass -Parts)" }

# Version: the csproj and the plugin's attribute must agree (the log and BepInEx show Plugin.Version).
$version = ([xml](Get-Content $proj -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$pluginCs = Get-Content (Join-Path $root "Plugin.cs") -Raw
$m = [regex]::Match($pluginCs, 'const string Version = "([^"]+)"')
if (-not $m.Success) { throw "no Version constant in Plugin.cs" }
if ($m.Groups[1].Value -ne $version) { throw "Plugin.cs says $($m.Groups[1].Value), Armoury.csproj says $version" }

# The public build: the dev bridge stays off unless a player turns it on by hand, and no dev files ship.
if ($pluginCs -notmatch 'c\.Bind\("Dev", "Bridge", false,') { throw "Plugin.cs: the dev bridge must default to off ([Dev] Bridge = false)" }

$release = Get-Content (Join-Path $root "release.json") -Raw | ConvertFrom-Json
$localPath = Join-Path $root "release.local.json"
$local = if (Test-Path $localPath) { Get-Content $localPath -Raw | ConvertFrom-Json } else { $null }
$first = @($release.first_version)
$devOnly = @(@($release.dev_only) + @($local.dev_only) | Where-Object { $_ })
$removed = @(@($release.removed_dec22) + @($local.removed_dec22) | Where-Object { $_ })
$hidden = @(@($release.hidden) | Where-Object { $_ })
# 0.4.5: public groups the panel heads "(Experimental)" (paint zones not finished on every piece); the README and notes say so too.
$experimental = @(@($release.experimental) | Where-Object { $_ })
if ($first.Count -eq 0) { throw "release.json lists no first_version groups" }
# 0.4.5: release.json "optional_files": first_version groups that ship as an optional Nexus Mods file of their own (group
# -> zip name before -<version>.zip). The main zip leaves them out. Each optional zip holds its packs only, in the same
# BepInEx/plugins/DoW4.Armoury/parts layout, plus its own parts/packs-version-<name>.txt: no DLL, no README, no
# parts/packs-version.txt, so it extracts on top of the main zip and overwrites nothing of it.
$optional = [ordered]@{}
$optVersion = @{}
if ($release.optional_files) {
  foreach ($o in $release.optional_files.PSObject.Properties) {
    $z = [string]$o.Value.zip
    if ($z -notmatch '^DoW4-Armoury-[A-Za-z0-9][A-Za-z0-9-]*$' -or $z -match '^DoW4-Armoury-code') { throw "release.json optional_files: $($o.Name) needs a zip name like DoW4-Armoury-<Name> (not -code)" }
    if ($first -notcontains $o.Name) { throw "release.json optional_files: $($o.Name) is not a first_version group" }
    if (@($optional.Values) -contains $z) { throw "release.json optional_files: two groups share the zip $z" }
    $v = [string]$o.Value.version
    if ($v -notmatch '^\d+\.\d+\.\d+$') { throw "release.json optional_files: $($o.Name) needs a version (x.y.z)" }
    if ([version]$v -gt [version]$version) { throw "release.json optional_files: $($o.Name) $v is newer than $version" }
    $optional[$o.Name] = $z
    $optVersion[$o.Name] = $v
  }
}
# The optional zip's name for a group ("" when the group ships in the main zip).
# It carries the file's own version (Dec 26): with no pad changed, the uploaded file stays the current one.
$packsVersion = [string]$release.packs_version
function Get-OptionalZip([string]$group) { if ($optional.Contains($group)) { "$($optional[$group])-$($optVersion[$group]).zip" } else { "" } }
if ($packsVersion -notmatch '^\d+\.\d+\.\d+$') { throw "release.json has no packs_version (x.y.z)" }
if ([version]$packsVersion -gt [version]$version) { throw "release.json packs_version $packsVersion is newer than $version" }
$both = @($first | Where-Object { $devOnly -contains $_ })
if ($both.Count -gt 0) { throw "release.json lists these groups as first_version and dev_only: $($both -join ', ')" }

# Panel.GroupOf: part.json "group" when it is a non-empty string, else by the folder name (the plugin's piece id).
function Get-GroupOf([string]$id, $json) {
  $g = $json.PSObject.Properties["group"]
  if ($g -and $g.Value -is [string] -and $g.Value -ne "") { return $g.Value }
  if ($id.StartsWith("emblem-sculpted")) { return "Sculpted emblems" }
  if ($id.StartsWith("emblem")) { return "Emblems" }
  if ($id.StartsWith("wax-seal") -or $id.StartsWith("purity-seal")) { return "Purity Seals" }
  if ($id.StartsWith("weapon")) { return "Weapon charms" }
  if ($id.StartsWith("helmet")) { return "DoW4 Helmets" }
  if ($id.StartsWith("pauldron") -or $id.StartsWith("shoulder")) { return "Shoulders" }
  if ($id.StartsWith("chest")) { return "Chest" }
  if ($id.StartsWith("back")) { return "Back" }
  if ($id.StartsWith("belt")) { return "Belt" }
  return "Other"
}

# What a pack folder may hold (Pack.cs reads part.json, LOD0.glb and the maps; BattleKinds reads the lower levels for
# units further from the camera in battle, the next finer level standing in where one is missing); anything else stays
# home. Andreas Dec 23: LOD0 for the Painter, LOD3 and LOD5 for battles (about 95 MB more unpacked instead of 434 MB
# for LOD1-5): battle zoom uses LOD3, far units LOD5; LOD1-2 fall back to LOD0, LOD4 to LOD3. Main and optional zips.
$packFile = '^(part\.json|LOD[035]\.glb|(materials|normal|ao|curvature|albedo)\.png)$'
$ship = @()
$left = @{}
foreach ($dir in Get-ChildItem $Parts -Directory | Sort-Object Name) {
  $id = $dir.Name
  $pj = Join-Path $dir.FullName "part.json"
  if (-not (Test-Path $pj)) { continue }  # the plugin lists only folders with a part.json
  $json = Get-Content $pj -Raw | ConvertFrom-Json
  $group = Get-GroupOf $id $json
  if ($removed -contains $id) { $left[$group] += 1; continue }
  if ($hidden -contains $id) { $left["hidden"] += 1; continue }
  if ($first -notcontains $group) { $left[$group] += 1; continue }
  if ($json.id -and $json.id -ne $id) { Write-Warning "$id`: part.json id is $($json.id); the panel uses the folder name" }
  $files = @(Get-ChildItem $dir.FullName -File | Where-Object { $_.Name -match $packFile } | Sort-Object Name)
  $other = @(Get-ChildItem $dir.FullName | Where-Object { $_.Name -notmatch $packFile -and $_.Name -notmatch '^LOD[124]\.glb$' })
  if ($other.Count -gt 0) { Write-Warning "$id`: not shipped: $(($other | ForEach-Object Name) -join ', ')" }
  $turnOf = [string]$json.turn_of
  if ($turnOf -ne "" -and $files.Count -ne 1) { throw "$id turns ${turnOf}: it must hold a part.json alone" }
  if ($turnOf -eq "" -and -not ($files | Where-Object Name -eq "LOD0.glb")) { throw "$id has no LOD0.glb" }
  $ship += [pscustomobject]@{ Id = $id; Group = $group; Dir = $dir.FullName; Files = $files; Bytes = ($files | Measure-Object Length -Sum).Sum; TurnOf = $turnOf }
}
# Turned packs: the pack each one turns must ship too, with its mesh, in the same group (the same optional file).
$turned = @($ship | Where-Object TurnOf)
$turnedIds = @($turned | ForEach-Object Id)
foreach ($p in $turned) {
  if (-not ($ship | Where-Object { $_.Id -eq $p.TurnOf -and -not $_.TurnOf -and $_.Group -eq $p.Group })) { throw "$($p.Id) turns $($p.TurnOf), which doesn't ship in $($p.Group)" }
}
# A pack that goes in its group's optional file.
function Test-Optional($p) { $optional.Contains($p.Group) -and -not $p.TurnOf }

# Groups the plugin reads from the player's own game while it runs: no pack files, their pieces counted in its source
# (a left and a right pauldron per hero; Buzzsnap's pieces).
$builtIn = @{}
$heroes = [regex]::Match((Get-Content (Join-Path $root "GameParts.cs") -Raw), '(?s)Hero\[\] Heroes =\s*\{(.*?)\};').Groups[1].Value
$builtIn["DoW4 Pauldrons"] = 2 * [regex]::Matches($heroes, 'new\("').Count
$builtIn["DoW4 Ork Parts"] = [regex]::Matches((Get-Content (Join-Path $root "GameParts.Orks.cs") -Raw), 'new\("buzzsnap-').Count
foreach ($g in @($builtIn.Keys)) {
  if ($builtIn[$g] -eq 0) { throw "no $g pieces found in the plugin's source" }
  if ($ship | Where-Object Group -eq $g) { throw "$g is read from the player's game: no pack of that group may ship ($(($ship | Where-Object Group -eq $g)[0].Id))" }
}

# Per group, in the panel's order.
$lines = @()
foreach ($g in $first) {
  $p = @($ship | Where-Object { $_.Group -eq $g -and -not $_.TurnOf })
  $note = ""
  if ($builtIn.ContainsKey($g)) { $note = " (built in: $($builtIn[$g]) pieces read from the player's own game, no files)" }
  if ($optional.Contains($g)) { $note = " (optional file $(Get-OptionalZip $g), not in the main zip)" }
  $lines += "{0}: {1} packs, {2:N1} MB{3}" -f $g, $p.Count, (($p | Measure-Object Bytes -Sum).Sum / 1MB), $note
  foreach ($x in $p) { $lines += "  $($x.Id)" }
  foreach ($x in $turned | Where-Object Group -eq $g) { $lines += "  $($x.Id) (main zip: part.json alone, turns $($x.TurnOf))" }
}
$mainShip = @($ship | Where-Object { -not (Test-Optional $_) })
$total = ($mainShip | Measure-Object Bytes -Sum).Sum
$summary = "main zip {0} packs, {1:N1} MB unpacked (pack set {3}); left out: {2}" -f $mainShip.Count, ($total / 1MB), ((($left.Keys | Sort-Object) | ForEach-Object { "$_ $($left[$_])" }) -join ", "), $packsVersion
foreach ($g in $optional.Keys) {
  $p = @($ship | Where-Object { $_.Group -eq $g -and -not $_.TurnOf })
  $summary += "; optional file {0}: {1} packs, {2:N1} MB unpacked" -f (Get-OptionalZip $g), $p.Count, (($p | Measure-Object Bytes -Sum).Sum / 1MB)
}
if ($ListOnly) {
  $lines | Out-Host
  Write-Host $summary
  return
}

New-Item -ItemType Directory -Force $dist | Out-Null
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$base = "BepInEx/plugins/DoW4.Armoury"

# 0.4.5 (Dec 23: cleared to ship): the study packs' part.json notes say "LOCAL USE ONLY." and "Never publish, share or
# ship this pack." The shipped copies lose both sentences; the packs on this PC keep their notes. The rest of the text
# stays as it is (UTF-8), and it must still read as JSON.
$markers = @("LOCAL USE ONLY. ", " Never publish, share or ship this pack.", "LOCAL USE ONLY.", "Never publish, share or ship this pack.")
$markerCheck = 'LOCAL USE ONLY|Never publish'
$utf8 = New-Object Text.UTF8Encoding $false
function Get-ShippedBytes([IO.FileInfo]$file) {
  if ($file.Name -ne "part.json") { return [IO.File]::ReadAllBytes($file.FullName) }
  $text = [IO.File]::ReadAllText($file.FullName)
  foreach ($m in $markers) { $text = $text.Replace($m, "") }
  if ($text -match $markerCheck) { throw "$($file.Directory.Name)/part.json: '$($Matches[0])' is left after taking the markers out" }
  try { $null = $text | ConvertFrom-Json } catch { throw "$($file.Directory.Name)/part.json doesn't read as JSON after taking the markers out: $_" }
  return $utf8.GetBytes($text)
}

# Pieces unchanged since their version: the same files as that release's zip, the main zip's against packs_version's, each
# optional file's against its own (a change without a new version would leave parts\packs-version*.txt wrong). Turned
# packs aren't compared: they are settings for the plugin, and come with every main zip.
function Get-Differences([string]$path, $packs) {
  $sha = [Security.Cryptography.SHA256]::Create()
  $prev = @{}
  $pz = [IO.Compression.ZipFile]::OpenRead($path)
  try {
    foreach ($e in $pz.Entries) {
      if (-not $e.FullName.StartsWith("$base/parts/") -or $e.FullName.EndsWith("/") -or $e.FullName -match '/parts/packs-version(-[^/]+)?\.txt$') { continue }
      if ($turnedIds -contains $e.FullName.Substring("$base/parts/".Length).Split("/")[0]) { continue }
      $s = $e.Open()
      try { $prev[$e.FullName.Substring("$base/parts/".Length)] = [BitConverter]::ToString($sha.ComputeHash($s)).Replace("-", "") } finally { $s.Dispose() }
    }
  }
  finally {
    $pz.Dispose()
  }
  $now = @{}
  foreach ($p in $packs | Where-Object { -not $_.TurnOf }) { foreach ($f in $p.Files) { $now["$($p.Id)/$($f.Name)"] = [BitConverter]::ToString($sha.ComputeHash((Get-ShippedBytes $f))).Replace("-", "") } }
  return @(@($prev.Keys) + @($now.Keys) | Sort-Object -Unique | Where-Object { $prev[$_] -ne $now[$_] })
}
if ($packsVersion -ne $version) {
  $prevZip = Join-Path $released "DoW4-Armoury-$packsVersion.zip"
  if (-not (Test-Path $prevZip)) {
    Write-Warning "no $prevZip to check the pieces against: they must be the ones $packsVersion shipped (else set packs_version to $version)"
  }
  else {
    $diff = @(Get-Differences $prevZip $mainShip)
    if ($diff.Count -gt 0) {
      throw "the pieces differ from ${packsVersion}'s zip ($($diff.Count) files, e.g. $($diff[0])): set packs_version in release.json to $version"
    }
    Write-Host "pieces: the same as $packsVersion"
  }
}
foreach ($g in $optional.Keys) {
  if ($optVersion[$g] -eq $version) { continue }
  $kept = Join-Path $released (Get-OptionalZip $g)
  if (-not (Test-Path $kept)) { throw "no ${kept}: put the uploaded file there, or set $g's version in release.json to $version to build a new one" }
  $diff = @(Get-Differences $kept @($ship | Where-Object Group -eq $g))
  if ($diff.Count -gt 0) {
    throw "$g differs from $(Get-OptionalZip $g) ($($diff.Count) files, e.g. $($diff[0])): set its version in release.json's optional_files to $version"
  }
  Write-Host "${g}: the same as $(Get-OptionalZip $g), which stays the current file"
}

$build = Join-Path $dist "build"
Remove-Item $build -Recurse -Force -ErrorAction SilentlyContinue
# Release build into dist\build (bin\Release and the game's plugin folder stay as they are). No debug information: the
# DLL then carries no path of this PC (a PDB path names the user folder).
dotnet build $proj -c Release -p:SkipCopyToGame=true -p:PublicBuild=true -p:GameDir="$GameDir" -p:DebugType=none -p:DebugSymbols=false --no-incremental `
  -p:OutDir="$build\bin/" -p:IntermediateOutputPath="$build\obj/" | Out-Host
if ($LASTEXITCODE -ne 0) { throw "build failed" }
$dll = Join-Path $build "bin\DoW4.Armoury.dll"
if (-not (Test-Path $dll)) { throw "no DLL at $dll" }

# Nothing of this PC in the DLL: user folders, the Windows user name (ASCII or UTF-16, at odd or even offsets). And no
# update check: no GitHub address, no Nexus Mods page to open (0.4.3: nothing connects to the internet).
$userName = $env:USERNAME
foreach ($file in @($dll)) {
  $bytes = [IO.File]::ReadAllBytes($file)
  $ascii = [Text.Encoding]::ASCII.GetString($bytes)
  $utf16 = [Text.Encoding]::Unicode.GetString($bytes) + [Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1)
  foreach ($s in @("\Users\", "/Users/", "OneDrive", "dow4-mods", $userName, ($userName -split ' ')[0], "api.github.com", "releases/latest", "nexusmods.com")) {
    if ($s -and ($ascii.Contains($s) -or $utf16.Contains($s))) { throw "$(Split-Path $file -Leaf) contains '$s'" }
  }
}
$bytes = [IO.File]::ReadAllBytes($dll)
$ascii = [Text.Encoding]::ASCII.GetString($bytes)
# release.json is embedded (the panel orders the groups by it).
if (-not $ascii.Contains("DoW4.Armoury.release.json")) { throw "release.json is not embedded in the DLL" }
# The developer's own groups stay out of release DLLs (the resource name and the file's keys, as UTF-8).
if ($ascii.Contains("DoW4.Armoury.release.local.json") -or $ascii.Contains('"dev_only"') -or $ascii.Contains('"removed_dec22"')) {
  throw "the DLL embeds the developer's groups (release.local.json)"
}

# A group's line in README.txt and the release notes: its pack count, (Experimental), and its optional file.
function Get-GroupLine([string]$g) {
  $n = @($ship | Where-Object { $_.Group -eq $g -and -not $_.TurnOf }).Count
  $t = @($turned | Where-Object Group -eq $g).Count
  if ($builtIn.ContainsKey($g)) { return "- $g ($($builtIn[$g]), read from your own game while it runs)" }
  $name = if ($experimental -contains $g) { "$g (Experimental)" } else { $g }
  $more = if ($t -gt 0) { "; the main file adds $t turned for the other shoulder" } else { "" }
  if ($optional.Contains($g)) { return "- $name ($n): optional file $(Get-OptionalZip $g), a separate download$more" }
  return "- $name ($($n + $t))"
}

# README.txt and CREDITS.txt with this version's groups.
$groupText = ($first | ForEach-Object { Get-GroupLine $_ }) -join "`r`n"
$readme = (Get-Content (Join-Path $root "package\README.txt") -Raw).Replace("{{VERSION}}", $version).Replace("{{MAIN}}", $(if ($UpdateFor) { $UpdateFor } else { $version })).Replace("{{PADS}}", [string]$optVersion["SM2 Pauldrons"]).Replace("{{GROUPS}}", $groupText)
$credits = (Get-Content (Join-Path $root "package\CREDITS.txt") -Raw).Replace("{{VERSION}}", $version)
if ($readme -match '\{\{') { throw "package\README.txt has a field package.ps1 doesn't fill" }
$readmePath = Join-Path $build "README.txt"
$creditsPath = Join-Path $build "CREDITS.txt"
[IO.File]::WriteAllText($readmePath, $readme.Replace("`r`n", "`n").Replace("`n", "`r`n"))
[IO.File]::WriteAllText($creditsPath, $credits.Replace("`r`n", "`n").Replace("`n", "`r`n"))
$packsPath = Join-Path $build "packs-version.txt"
[IO.File]::WriteAllText($packsPath, $packsVersion)

# The zips, written entry by entry: forward slashes on every PowerShell, the plugin files first, packs sorted. $add and
# $addPack write into the zip open as $archive; a pack's part.json goes in without the markers (Get-ShippedBytes).
$add = {
  param($path, $name)
  [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $path, $name, [IO.Compression.CompressionLevel]::Optimal)
}
$addPack = {
  param($p)
  foreach ($f in $p.Files) {
    $name = "$base/parts/$($p.Id)/$($f.Name)"
    if ($f.Name -ne "part.json") { & $add $f.FullName $name; continue }
    $e = $archive.CreateEntry($name, [IO.Compression.CompressionLevel]::Optimal)
    $e.LastWriteTime = $f.LastWriteTime
    $bytes = Get-ShippedBytes $f
    $s = $e.Open()
    try { $s.Write($bytes, 0, $bytes.Length) } finally { $s.Dispose() }
  }
}
$zip = Join-Path $dist "DoW4-Armoury-$version.zip"
Remove-Item $zip -Force -ErrorAction SilentlyContinue
$archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
try {
  & $add $dll "$base/DoW4.Armoury.dll"
  & $add $readmePath "$base/README.txt"
  & $add $creditsPath "$base/CREDITS.txt"
  & $add $packsPath "$base/parts/packs-version.txt"
  foreach ($p in $mainShip) { & $addPack $p }
}
finally {
  $archive.Dispose()
}

# The optional files: a group's packs and its own version file, nothing the main zip holds.
$optZips = @()
foreach ($g in $optional.Keys) {
  $packs = @($ship | Where-Object { $_.Group -eq $g -and -not $_.TurnOf })
  if ($packs.Count -eq 0) { throw "optional file $(Get-OptionalZip $g): no $g packs in $Parts" }
  $tag = $optional[$g].Substring("DoW4-Armoury-".Length)
  $verName = "$base/parts/packs-version-$tag.txt"
  if ($optVersion[$g] -ne $version) {
    # Its pieces were compared with this release's above: the uploaded file stays as it is.
    $oz = Join-Path $released (Get-OptionalZip $g)
    $optZips += [pscustomobject]@{ Group = $g; Path = $oz; Name = (Split-Path $oz -Leaf); Packs = $packs; Version = $verName; Hash = ""; Kept = $true }
    continue
  }
  $verPath = Join-Path $build "packs-version-$tag.txt"
  [IO.File]::WriteAllText($verPath, $optVersion[$g])
  $oz = Join-Path $dist (Get-OptionalZip $g)
  Remove-Item $oz -Force -ErrorAction SilentlyContinue
  $archive = [IO.Compression.ZipFile]::Open($oz, [IO.Compression.ZipArchiveMode]::Create)
  try {
    & $add $verPath $verName
    foreach ($p in $packs) { & $addPack $p }
  }
  finally {
    $archive.Dispose()
  }
  $optZips += [pscustomobject]@{ Group = $g; Path = $oz; Name = (Split-Path $oz -Leaf); Packs = $packs; Version = $verName; Hash = ""; Kept = $false }
}

# The code zip for the GitHub release: the plugin DLL, nothing else (installs of 0.4.2 fetch it once with their old updater).
$codeZip = Join-Path $dist "DoW4-Armoury-code-$version.zip"
Remove-Item $codeZip -Force -ErrorAction SilentlyContinue
$archive = [IO.Compression.ZipFile]::Open($codeZip, [IO.Compression.ZipArchiveMode]::Create)
try {
  & $add $dll "$base/DoW4.Armoury.dll"
}
finally {
  $archive.Dispose()
}
$check = [IO.Compression.ZipFile]::OpenRead($codeZip)
try { $codeEntries = @($check.Entries | ForEach-Object FullName) } finally { $check.Dispose() }
if (($codeEntries | Sort-Object) -join "|" -ne "$base/DoW4.Armoury.dll") {
  throw "the code zip holds more than the DLL: $($codeEntries -join ', ')"
}

# Every entry's name, and no marker left in a text entry (part.json, README, version files).
function Read-ZipCheck([string]$path) {
  $z = [IO.Compression.ZipFile]::OpenRead($path)
  try {
    foreach ($e in $z.Entries) {
      if ($e.FullName -notmatch '\.(json|txt)$') { continue }
      $r = New-Object IO.StreamReader($e.Open())
      try { $text = $r.ReadToEnd() } finally { $r.Dispose() }
      if ($text -match $markerCheck) { throw "$(Split-Path $path -Leaf): $($e.FullName) still says '$($Matches[0])'" }
    }
    return @($z.Entries | ForEach-Object FullName)
  }
  finally {
    $z.Dispose()
  }
}
$packOf = { param($entry) if ($entry -match "^$([regex]::Escape($base))/parts/([^/]+)/") { $Matches[1] } else { "" } }
# The Nexus zip: the plugin's folder only (no patchers: no updater), no held-back pack, no optional file's pack.
$zipEntries = Read-ZipCheck $zip
$outside = @($zipEntries | Where-Object { -not $_.StartsWith("$base/") })
if ($outside.Count -gt 0) { throw "the zip holds files outside ${base}: $($outside -join ', ')" }
$held = @($zipEntries | Where-Object { $hidden -contains (& $packOf $_) })
if ($held.Count -gt 0) { throw "the zip holds hidden packs: $($held[0])" }
$optIds = @($ship | Where-Object { Test-Optional $_ } | ForEach-Object Id)
$inMain = @($zipEntries | Where-Object { $optIds -contains (& $packOf $_) })
if ($inMain.Count -gt 0) { throw "the main zip holds an optional file's pack: $($inMain[0])" }
# Every pack in it is one listed to ship (no developer's group), and the turned ones are there as a part.json alone.
$strange = @($zipEntries | ForEach-Object { & $packOf $_ } | Where-Object { $_ -and @($mainShip | ForEach-Object Id) -notcontains $_ } | Sort-Object -Unique)
if ($strange.Count -gt 0) { throw "the main zip holds packs that don't ship: $($strange -join ', ')" }
foreach ($id in $turnedIds) {
  $e = @($zipEntries | Where-Object { (& $packOf $_) -eq $id })
  if ($e.Count -ne 1 -or $e[0] -ne "$base/parts/$id/part.json") { throw "the main zip must hold $id/part.json alone: $($e -join ', ')" }
}
# The optional zips: their group's packs and their version file, under parts only, nothing the main zip holds.
$mainSet = [Collections.Generic.HashSet[string]]::new([string[]]$zipEntries, [StringComparer]::OrdinalIgnoreCase)
foreach ($o in $optZips) {
  $entries = Read-ZipCheck $o.Path
  $ids = @($o.Packs | ForEach-Object Id)
  $bad = @($entries | Where-Object { $_ -ne $o.Version -and $ids -notcontains (& $packOf $_) })
  if ($bad.Count -gt 0) { throw "$($o.Name) holds more than its $($o.Group) packs: $($bad[0])" }
  $both = @($entries | Where-Object { $mainSet.Contains($_) })
  if ($both.Count -gt 0) { throw "$($o.Name) would overwrite the main zip's $($both[0])" }
  $o.Hash = (Get-FileHash $o.Path -Algorithm SHA256).Hash.ToLower()
  if (-not $o.Kept) { Set-Content (Join-Path $dist "$($o.Name).sha256") "$($o.Hash)  $($o.Name)" }
}

$zipHash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
$dllHash = (Get-FileHash $dll -Algorithm SHA256).Hash.ToLower()
$zipName = Split-Path $zip -Leaf
Set-Content (Join-Path $dist "$zipName.sha256") "$zipHash  $zipName"
$codeHash = (Get-FileHash $codeZip -Algorithm SHA256).Hash.ToLower()
$codeName = Split-Path $codeZip -Leaf
Set-Content (Join-Path $dist "$codeName.sha256") "$codeHash  $codeName"
Set-Content (Join-Path $dist "packs-$version.txt") (@("DoW4 Armoury ${version}: $summary", "") + $lines)

# 0.6.0 (Andreas, Dec 31): the small Update beside a main file that stays on Nexus Mods. A piece goes in whole when one of its
# files is new or changed, because the plugin takes a piece from one folder only.
$updZip = ""
if ($UpdateFor -ne "") {
  $mainFile = Join-Path $released "DoW4-Armoury-$UpdateFor.zip"
  if (-not (Test-Path $mainFile)) { throw "no ${mainFile}: put the uploaded main file there" }
  if ([version]$UpdateFor -ge [version]$version) { throw "the main file $UpdateFor isn't older than $version" }
  $sha = [Security.Cryptography.SHA256]::Create()
  function Read-Hashes([string]$path, [string]$root) {
    $h = @{}
    $z = [IO.Compression.ZipFile]::OpenRead($path)
    try {
      foreach ($e in $z.Entries) {
        if (-not $e.FullName.StartsWith("$root/parts/") -or $e.FullName -match '/parts/[^/]+\.txt$') { continue }
        $s = $e.Open()
        try { $h[$e.FullName.Substring("$root/parts/".Length)] = [BitConverter]::ToString($sha.ComputeHash($s)) } finally { $s.Dispose() }
      }
    }
    finally { $z.Dispose() }
    return $h
  }
  $was = Read-Hashes $mainFile $base
  $full = Read-Hashes $zip $base
  $gone = @($was.Keys | Where-Object { -not $full.ContainsKey($_) })
  if ($gone.Count -gt 0) { throw "the main file $UpdateFor has files this version doesn't ($($gone[0])): an Update can't take pieces away, build a new main file" }
  $newIds = @($full.Keys | Where-Object { $was[$_] -ne $full[$_] } | ForEach-Object { $_.Split("/")[0] } | Sort-Object -Unique)
  $mz = [IO.Compression.ZipFile]::OpenRead($mainFile)
  try {
    $r = New-Object IO.StreamReader(($mz.Entries | Where-Object FullName -eq "$base/parts/packs-version.txt").Open())
    try { $mainSetVersion = $r.ReadToEnd().Trim() } finally { $r.Dispose() }
  }
  finally { $mz.Dispose() }
  $forPath = Join-Path $build "update-for.txt"
  [IO.File]::WriteAllText($forPath, "$UpdateFor`r`n$mainSetVersion`r`n")
  $upd = "$base.Update"
  $updZip = Join-Path $dist "DoW4-Armoury-Update-$version.zip"
  Remove-Item $updZip -Force -ErrorAction SilentlyContinue
  $full_base = $base
  $archive = [IO.Compression.ZipFile]::Open($updZip, [IO.Compression.ZipArchiveMode]::Create)
  try {
    $base = $upd
    & $add $dll "$upd/DoW4.Armoury.dll"
    & $add $readmePath "$upd/README.txt"
    & $add $creditsPath "$upd/CREDITS.txt"
    & $add $forPath "$upd/parts/update-for.txt"
    & $add $packsPath "$upd/parts/packs-version.txt"
    foreach ($p in $mainShip | Where-Object { $newIds -contains $_.Id }) { & $addPack $p }
  }
  finally {
    $archive.Dispose()
    $base = $full_base
  }
  # Main file + Update, piece by piece, must be the full zip.
  $null = Read-ZipCheck $updZip
  $new = Read-Hashes $updZip $upd
  $newPieces = @($new.Keys | ForEach-Object { $_.Split("/")[0] } | Sort-Object -Unique)
  $both = @{}
  foreach ($k in $was.Keys) { if ($newPieces -notcontains $k.Split("/")[0]) { $both[$k] = $was[$k] } }
  foreach ($k in $new.Keys) { $both[$k] = $new[$k] }
  $off = @(@($both.Keys) + @($full.Keys) | Sort-Object -Unique | Where-Object { $both[$_] -ne $full[$_] })
  if ($off.Count -gt 0) { throw "main file $UpdateFor + Update isn't the full ${version}: $($off.Count) files, e.g. $($off[0])" }
  $updHash = (Get-FileHash $updZip -Algorithm SHA256).Hash.ToLower()
  Set-Content (Join-Path $dist "$(Split-Path $updZip -Leaf).sha256") "$updHash  $(Split-Path $updZip -Leaf)"
  Write-Host "update: $updZip ($([math]::Round((Get-Item $updZip).Length / 1MB, 1)) MB, for the main file $UpdateFor; $($newPieces.Count) pieces: $($newPieces -join ', '))"
}

$body = ""
if ($Notes -ne "") { $body = (Get-Content $Notes -Raw).Trim() + "`n`n" }
$groupList = ($first | ForEach-Object { Get-GroupLine $_ }) -join "`n"
$optionalText = ($optZips | ForEach-Object {
    $label = if ($experimental -contains $_.Group) { "$($_.Group) (Experimental)" } else { $_.Group }
    "`n`n**Optional file:** $label is a separate download on the same Nexus Mods page (``$($_.Name)``, $($_.Packs.Count) pieces). It needs DoW4 Armoury $($optVersion[$_.Group]) or later: extract it into the same folder after the main file. Without it, the panel shows the group's heading and says it isn't installed.$(if ($_.Kept) { " The file hasn't changed since $($optVersion[$_.Group]): if you have it, there is nothing to download again." })"
  }) -join ""
$optionalSha = ($optZips | ForEach-Object { "`n- ``$($_.Name)``: ``$($_.Hash)``" }) -join ""
$body += @"
DoW4 Armoury $version adds pieces to the units in Dawn of War IV's Army Painter. The pieces take the paint of the scheme on show. They show in the Army Painter, in DoW4 Painter's Studio screenshots and in single-player battles. Groups in this version:

$groupList

**Requirements:** the [BepInEx Pack for Dawn of War IV](https://www.nexusmods.com/warhammer40000dawnofwariv/mods/2). [DoW4 Painter](https://dow4painter.com/in-game/) is optional: with it, the pieces travel with your scheme codes.

**Download:** the mod with its pieces is on [Nexus Mods](https://www.nexusmods.com/warhammer40000dawnofwariv/mods/121). ``$codeName`` on GitHub holds the code only (no pieces).$optionalText

**Install:** extract the Nexus Mods zip into the folder that contains ``DawnOfWar4.exe``. Updating: extract over the old version (your picks stay in ``BepInEx\config\DoW4.Armoury``).

**Updates:** from Nexus Mods, by hand. $version has no auto-updater: at its first start it switches off and deletes the one 0.4.2 came with (``BepInEx\patchers\DoW4.Armoury``). Pieces in this download: pack set $packsVersion (``parts\packs-version.txt``).

**SHA-256**
- ``$zipName``: ``$zipHash``$optionalSha
- ``$codeName``: ``$codeHash``
- ``BepInEx/plugins/DoW4.Armoury/DoW4.Armoury.dll``: ``$dllHash``

Check a download in PowerShell with ``Get-FileHash <file>``.
"@
if ($updZip -ne "") {
  # Nexus Mods keeps the main file; this version comes as the Update.
  $updName = Split-Path $updZip -Leaf
  $body = $body.Replace("- ``$zipName``: ``$zipHash``", "- ``$updName``: ``$updHash``").Replace("``BepInEx/plugins/DoW4.Armoury/DoW4.Armoury.dll``", "``DoW4.Armoury.dll``")
  $body = $body.Replace("**Install:** extract the Nexus Mods zip into", "**Two files:** new here: the main file DoW4 Armoury $UpdateFor, then DoW4 Armoury Update $version. Already on ${UpdateFor}: only the Update. Older: both.`n`n**Install:** extract them into")
}
$body | Set-Content (Join-Path $dist "release-notes.md")

Write-Host "zip:    $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB, Nexus Mods main file)"
foreach ($o in $optZips) { Write-Host "option: $($o.Path) ($([math]::Round((Get-Item $o.Path).Length / 1MB, 1)) MB, Nexus Mods optional file$(if ($o.Kept) { ', unchanged: already uploaded' }))" }
Write-Host "code:   $codeZip ($([math]::Round((Get-Item $codeZip).Length / 1KB)) KB, GitHub)"
Write-Host "sha256 zip $zipHash"
foreach ($o in $optZips) { Write-Host "sha256 $($o.Name) $($o.Hash)" }
Write-Host "sha256 code $codeHash"
Write-Host "sha256 dll $dllHash"
Write-Host $summary
Write-Host "notes:  $(Join-Path $dist 'release-notes.md')"
