# Builds the DoW4 Armoury release: dist\DoW4-Armoury-<version>.zip for Nexus Mods (BepInEx\plugins\DoW4.Armoury\... with
# the pieces, and the updater in BepInEx\patchers\DoW4.Armoury\), dist\DoW4-Armoury-code-<version>.zip for GitHub (the
# plugin DLL and the updater only: GitHub never gets pieces), their SHA-256 (<zip>.sha256), dist\packs-<version>.txt (the
# packs in it, by group) and dist\release-notes.md for the GitHub release and Nexus.
#
# 0.4.2: the updater (Updater\, a preloader patcher) installs the code zip of a newer GitHub release. The pieces come from
# Nexus Mods only: release.json "packs_version" names the release whose pieces this one ships; the notes carry it as
# "Packs: x.y.z" and the Nexus zip as parts\packs-version.txt, and the Armoury panel says when there are newer pieces.
# Change packs_version to this version whenever the shipped pieces change (checked against dist\DoW4-Armoury-<packs>.zip).
#
# Only the packs of release.json's "first_version" groups go in, sorted by the rule the plugin uses (part.json "group",
# else Panel.GroupOf's id rule). "dev_only" groups and the "removed_dec22" packs (release.local.json, the developer's
# own file, not in the public repo) never go in, and the release DLL doesn't embed that file.
# The build needs the BepInEx interop assemblies of an installed game, so releases are built on a PC, not in CI.
#
#   .\package.ps1                     version from Armoury.csproj (Plugin.cs must say the same), packs from the game
#   .\package.ps1 -Parts <folder>     packs from another folder (default: the game's BepInEx\plugins\DoW4.Armoury\parts)
#   .\package.ps1 -Notes changes.md   put a changelog above the release notes
#   .\package.ps1 -ListOnly           only list which packs would ship (no build, no zip)
param(
  [string]$Parts = "",
  [string]$GameDir = "C:\Program Files (x86)\Steam\steamapps\common\DawnOfWar4\DawnOfWar4",
  [string]$Notes = "",
  [switch]$ListOnly
)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$proj = Join-Path $root "Armoury.csproj"
$dist = Join-Path $root "dist"
if ($Parts -eq "") { $Parts = Join-Path $GameDir "BepInEx\plugins\DoW4.Armoury\parts" }
if (-not (Test-Path $Parts)) { throw "no packs folder at $Parts (pass -Parts)" }

# Version: the csproj and the plugin's attribute must agree (the log and BepInEx show Plugin.Version).
$version = ([xml](Get-Content $proj -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$pluginCs = Get-Content (Join-Path $root "Plugin.cs") -Raw
$m = [regex]::Match($pluginCs, 'const string Version = "([^"]+)"')
if (-not $m.Success) { throw "no Version constant in Plugin.cs" }
if ($m.Groups[1].Value -ne $version) { throw "Plugin.cs says $($m.Groups[1].Value), Armoury.csproj says $version" }
# The updater carries the same version: BepInEx logs its attribute.
$updaterProj = Join-Path $root "Updater\Armoury.Updater.csproj"
$updaterVersion = ([xml](Get-Content $updaterProj -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$updaterAttr = [regex]::Match((Get-Content (Join-Path $root "Updater\Updater.cs") -Raw), 'PatcherPluginInfo\([^)]*"([0-9.]+)"\)')
if ($updaterVersion -ne $version -or $updaterAttr.Groups[1].Value -ne $version) {
  throw "the updater says $updaterVersion / $($updaterAttr.Groups[1].Value), Armoury.csproj says $version"
}

# The public build: the dev bridge stays off unless a player turns it on by hand, and no dev files ship.
if ($pluginCs -notmatch 'c\.Bind\("Dev", "Bridge", false,') { throw "Plugin.cs: the dev bridge must default to off ([Dev] Bridge = false)" }

$release = Get-Content (Join-Path $root "release.json") -Raw | ConvertFrom-Json
$localPath = Join-Path $root "release.local.json"
$local = if (Test-Path $localPath) { Get-Content $localPath -Raw | ConvertFrom-Json } else { $null }
$first = @($release.first_version)
$devOnly = @(@($release.dev_only) + @($local.dev_only) | Where-Object { $_ })
$removed = @(@($release.removed_dec22) + @($local.removed_dec22) | Where-Object { $_ })
if ($first.Count -eq 0) { throw "release.json lists no first_version groups" }
$packsVersion = [string]$release.packs_version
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

# What a pack folder may hold (Pack.cs reads part.json, LOD0-5.glb and the maps); anything else stays home.
$packFile = '^(part\.json|LOD[0-5]\.glb|(materials|normal|ao|curvature|albedo)\.png)$'
$ship = @()
$left = @{}
foreach ($dir in Get-ChildItem $Parts -Directory | Sort-Object Name) {
  $id = $dir.Name
  $pj = Join-Path $dir.FullName "part.json"
  if (-not (Test-Path $pj)) { continue }  # the plugin lists only folders with a part.json
  $json = Get-Content $pj -Raw | ConvertFrom-Json
  $group = Get-GroupOf $id $json
  if ($removed -contains $id) { $left[$group] += 1; continue }
  if ($first -notcontains $group) { $left[$group] += 1; continue }
  if ($json.id -and $json.id -ne $id) { Write-Warning "$id`: part.json id is $($json.id); the panel uses the folder name" }
  $files = @(Get-ChildItem $dir.FullName -File | Where-Object { $_.Name -match $packFile } | Sort-Object Name)
  $other = @(Get-ChildItem $dir.FullName | Where-Object { $_.Name -notmatch $packFile })
  if ($other.Count -gt 0) { Write-Warning "$id`: not shipped: $(($other | ForEach-Object Name) -join ', ')" }
  if (-not ($files | Where-Object Name -eq "LOD0.glb")) { throw "$id has no LOD0.glb" }
  $ship += [pscustomobject]@{ Id = $id; Group = $group; Dir = $dir.FullName; Files = $files; Bytes = ($files | Measure-Object Length -Sum).Sum }
}

# Per group, in the panel's order. DoW4 Pauldrons are read from the player's own game while it runs: no pack files.
$lines = @()
foreach ($g in $first) {
  $p = @($ship | Where-Object Group -eq $g)
  $note = ""
  if ($g -eq "DoW4 Pauldrons" -and $p.Count -eq 0) { $note = " (built in: read from the player's own game, no files)" }
  $lines += "{0}: {1} packs, {2:N1} MB{3}" -f $g, $p.Count, (($p | Measure-Object Bytes -Sum).Sum / 1MB), $note
  foreach ($x in $p) { $lines += "  $($x.Id)" }
}
$total = ($ship | Measure-Object Bytes -Sum).Sum
$summary = "{0} packs, {1:N1} MB unpacked (pack set {3}); left out: {2}" -f $ship.Count, ($total / 1MB), ((($left.Keys | Sort-Object) | ForEach-Object { "$_ $($left[$_])" }) -join ", "), $packsVersion
if ($ListOnly) {
  $lines | Out-Host
  Write-Host $summary
  return
}

New-Item -ItemType Directory -Force $dist | Out-Null
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$base = "BepInEx/plugins/DoW4.Armoury"
$patcherBase = "BepInEx/patchers/DoW4.Armoury"

# Pieces unchanged since packs_version: the same files as that release's zip, when it is here. Players whose pieces
# are older than packs_version see the panel's new-pieces line; a change without a new packs_version would go unseen.
if ($packsVersion -ne $version) {
  $prevZip = Join-Path $dist "DoW4-Armoury-$packsVersion.zip"
  if (-not (Test-Path $prevZip)) {
    Write-Warning "no $prevZip to check the pieces against: they must be the ones $packsVersion shipped (else set packs_version to $version)"
  }
  else {
    $sha = [Security.Cryptography.SHA256]::Create()
    $prev = @{}
    $pz = [IO.Compression.ZipFile]::OpenRead($prevZip)
    try {
      foreach ($e in $pz.Entries) {
        if (-not $e.FullName.StartsWith("$base/parts/") -or $e.FullName.EndsWith("/") -or $e.FullName -eq "$base/parts/packs-version.txt") { continue }
        $s = $e.Open()
        try { $prev[$e.FullName.Substring("$base/parts/".Length)] = [BitConverter]::ToString($sha.ComputeHash($s)).Replace("-", "") } finally { $s.Dispose() }
      }
    }
    finally {
      $pz.Dispose()
    }
    $now = @{}
    foreach ($p in $ship) { foreach ($f in $p.Files) { $now["$($p.Id)/$($f.Name)"] = (Get-FileHash $f.FullName -Algorithm SHA256).Hash } }
    $diff = @(@($prev.Keys) + @($now.Keys) | Sort-Object -Unique | Where-Object { $prev[$_] -ne $now[$_] })
    if ($diff.Count -gt 0) {
      throw "the pieces differ from ${packsVersion}'s zip ($($diff.Count) files, e.g. $($diff[0])): set packs_version in release.json to $version"
    }
    Write-Host "pieces: the same $($now.Count) files as $packsVersion"
  }
}

$build = Join-Path $dist "build"
Remove-Item $build -Recurse -Force -ErrorAction SilentlyContinue
# Release build into dist\build (bin\Release and the game's plugin folder stay as they are). No debug information: the
# DLL then carries no path of this PC (a PDB path names the user folder).
dotnet build $proj -c Release -p:SkipCopyToGame=true -p:PublicBuild=true -p:GameDir="$GameDir" -p:DebugType=none -p:DebugSymbols=false `
  -p:OutDir="$build\bin/" -p:IntermediateOutputPath="$build\obj/" | Out-Host
if ($LASTEXITCODE -ne 0) { throw "build failed" }
$dll = Join-Path $build "bin\DoW4.Armoury.dll"
if (-not (Test-Path $dll)) { throw "no DLL at $dll" }

# The updater (same build options). A release build has GitHub's address built in as one constant; only the tests' build
# (UPDATER_TEST) can change it.
dotnet build $updaterProj -c Release -p:SkipCopyToGame=true -p:GameDir="$GameDir" -p:DebugType=none -p:DebugSymbols=false `
  -p:OutDir="$build\updater/" | Out-Host
if ($LASTEXITCODE -ne 0) { throw "updater build failed" }
$updaterDll = Join-Path $build "updater\DoW4.Armoury.Updater.dll"
if (-not (Test-Path $updaterDll)) { throw "no updater DLL at $updaterDll" }

# Nothing of this PC in the DLLs: user folders, the Windows user name (ASCII or UTF-16, at odd or even offsets).
$userName = $env:USERNAME
foreach ($file in @($dll, $updaterDll)) {
  $bytes = [IO.File]::ReadAllBytes($file)
  $ascii = [Text.Encoding]::ASCII.GetString($bytes)
  $utf16 = [Text.Encoding]::Unicode.GetString($bytes) + [Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1)
  foreach ($s in @("\Users\", "/Users/", "OneDrive", "dow4-mods", $userName)) {
    if ($s -and ($ascii.Contains($s) -or $utf16.Contains($s))) { throw "$(Split-Path $file -Leaf) contains '$s'" }
  }
  if ($file -eq $updaterDll -and -not $utf16.Contains("https://api.github.com/repos/Uriel1339/dow4-armoury/releases/latest")) {
    throw "the updater DLL has no fixed GitHub address (built with UPDATER_TEST?)"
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

# README.txt and CREDITS.txt with this version's groups.
$groupText = ($first | ForEach-Object {
    $g = $_; $n = @($ship | Where-Object Group -eq $g).Count
    if ($g -eq "DoW4 Pauldrons" -and $n -eq 0) { "- $g (read from your own game while it runs)" } else { "- $g ($n)" }
  }) -join "`r`n"
$readme = (Get-Content (Join-Path $root "package\README.txt") -Raw).Replace("{{VERSION}}", $version).Replace("{{GROUPS}}", $groupText)
$credits = (Get-Content (Join-Path $root "package\CREDITS.txt") -Raw).Replace("{{VERSION}}", $version)
$readmePath = Join-Path $build "README.txt"
$creditsPath = Join-Path $build "CREDITS.txt"
[IO.File]::WriteAllText($readmePath, $readme.Replace("`r`n", "`n").Replace("`n", "`r`n"))
[IO.File]::WriteAllText($creditsPath, $credits.Replace("`r`n", "`n").Replace("`n", "`r`n"))
$packsPath = Join-Path $build "packs-version.txt"
[IO.File]::WriteAllText($packsPath, $packsVersion)

# The zip, written entry by entry: forward slashes on every PowerShell, the plugin files first, packs sorted.
$zip = Join-Path $dist "DoW4-Armoury-$version.zip"
Remove-Item $zip -Force -ErrorAction SilentlyContinue
$archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
try {
  $add = {
    param($path, $name)
    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $path, $name, [IO.Compression.CompressionLevel]::Optimal)
  }
  & $add $dll "$base/DoW4.Armoury.dll"
  & $add $readmePath "$base/README.txt"
  & $add $creditsPath "$base/CREDITS.txt"
  & $add $updaterDll "$patcherBase/DoW4.Armoury.Updater.dll"
  & $add $packsPath "$base/parts/packs-version.txt"
  foreach ($p in $ship) {
    foreach ($f in $p.Files) { & $add $f.FullName "$base/parts/$($p.Id)/$($f.Name)" }
  }
}
finally {
  $archive.Dispose()
}

# The code zip for the GitHub release (the updater installs it): the plugin DLL and the updater, nothing else.
$codeZip = Join-Path $dist "DoW4-Armoury-code-$version.zip"
Remove-Item $codeZip -Force -ErrorAction SilentlyContinue
$archive = [IO.Compression.ZipFile]::Open($codeZip, [IO.Compression.ZipArchiveMode]::Create)
try {
  & $add $dll "$base/DoW4.Armoury.dll"
  & $add $updaterDll "$patcherBase/DoW4.Armoury.Updater.dll"
}
finally {
  $archive.Dispose()
}
$check = [IO.Compression.ZipFile]::OpenRead($codeZip)
try { $codeEntries = @($check.Entries | ForEach-Object FullName) } finally { $check.Dispose() }
if (($codeEntries | Sort-Object) -join "|" -ne "$patcherBase/DoW4.Armoury.Updater.dll|$base/DoW4.Armoury.dll") {
  throw "the code zip holds more than the two DLLs: $($codeEntries -join ', ')"
}

$zipHash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
$dllHash = (Get-FileHash $dll -Algorithm SHA256).Hash.ToLower()
$zipName = Split-Path $zip -Leaf
Set-Content (Join-Path $dist "$zipName.sha256") "$zipHash  $zipName"
$codeHash = (Get-FileHash $codeZip -Algorithm SHA256).Hash.ToLower()
$codeName = Split-Path $codeZip -Leaf
Set-Content (Join-Path $dist "$codeName.sha256") "$codeHash  $codeName"
$updaterHash = (Get-FileHash $updaterDll -Algorithm SHA256).Hash.ToLower()
Set-Content (Join-Path $dist "packs-$version.txt") (@("DoW4 Armoury ${version}: $summary", "") + $lines)

$body = ""
if ($Notes -ne "") { $body = (Get-Content $Notes -Raw).Trim() + "`n`n" }
$groupList = ($first | ForEach-Object {
    $g = $_; $n = @($ship | Where-Object Group -eq $g).Count
    if ($g -eq "DoW4 Pauldrons" -and $n -eq 0) { "- $g (read from your own game while it runs)" } else { "- $g ($n)" }
  }) -join "`n"
$body += @"
DoW4 Armoury $version adds pieces to the units in Dawn of War IV's Army Painter. The pieces take the paint of the scheme on show. They show in the Army Painter (and DoW4 Painter's Studio screenshots). Battle support is coming soon; for now battles show the stock models. Groups in this version:

$groupList

**Requirements:** the [BepInEx Pack for Dawn of War IV](https://www.nexusmods.com/warhammer40000dawnofwariv/mods/2). [DoW4 Painter](https://dow4painter.com/in-game/) is optional: with it, the pieces travel with your scheme codes.

**Download:** the mod with its pieces is on [Nexus Mods](https://www.nexusmods.com/warhammer40000dawnofwariv/mods/121). ``$codeName`` on GitHub holds the code only, for the auto-updater.

**Install:** extract the Nexus Mods zip into the folder that contains ``DawnOfWar4.exe``. Updating: extract over the old version (your picks stay in ``BepInEx\config\DoW4.Armoury``).

**Auto-update (0.4.2 and later):** before the game starts, the mod checks GitHub at most every 6 hours and installs newer code, checked against the SHA-256 below. It only replaces ``DoW4.Armoury.dll`` in ``BepInEx\plugins\DoW4.Armoury`` and the updater in ``BepInEx\patchers\DoW4.Armoury``; your pieces, picks and settings stay. New pieces come from Nexus Mods: the Armoury panel says when there are some. To turn it off, set ``AutoUpdate = false`` in ``BepInEx\config\com.dow4painter.armoury.updater.cfg``.

Packs: $packsVersion (the pieces this version goes with, in the Nexus Mods download)

**SHA-256**
- ``$zipName``: ``$zipHash``
- ``$codeName``: ``$codeHash``
- ``BepInEx/plugins/DoW4.Armoury/DoW4.Armoury.dll``: ``$dllHash``
- ``BepInEx/patchers/DoW4.Armoury/DoW4.Armoury.Updater.dll``: ``$updaterHash``

Check a download in PowerShell with ``Get-FileHash <file>``.
"@
$body | Set-Content (Join-Path $dist "release-notes.md")

# The updater's tests (a fake GitHub on localhost: newer code installs, same version and wrong SHA-256 install nothing,
# the code zip writes nothing outside the plugin DLL and the updater's folder), the last ones with these zips and notes.
dotnet run --project (Join-Path $root "Updater\Tests") -- $codeZip (Join-Path $dist "release-notes.md") $zip | Out-Host
if ($LASTEXITCODE -ne 0) { throw "the updater's tests failed: don't publish these zips" }

Write-Host "zip:    $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB, Nexus Mods)"
Write-Host "code:   $codeZip ($([math]::Round((Get-Item $codeZip).Length / 1KB)) KB, GitHub)"
Write-Host "sha256 zip $zipHash"
Write-Host "sha256 code $codeHash"
Write-Host "sha256 dll $dllHash"
Write-Host "sha256 updater $updaterHash"
Write-Host $summary
Write-Host "notes:  $(Join-Path $dist 'release-notes.md')"
