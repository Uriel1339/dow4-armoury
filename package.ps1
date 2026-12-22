# Builds the DoW4 Armoury release: dist\DoW4-Armoury-<version>.zip (BepInEx\plugins\DoW4.Armoury\...), its SHA-256
# (dist\DoW4-Armoury-<version>.zip.sha256), dist\packs-<version>.txt (the packs in it, by group) and
# dist\release-notes.md for the GitHub release and Nexus.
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

# The public build: the dev bridge stays off unless a player turns it on by hand, and no dev files ship.
if ($pluginCs -notmatch 'c\.Bind\("Dev", "Bridge", false,') { throw "Plugin.cs: the dev bridge must default to off ([Dev] Bridge = false)" }

$release = Get-Content (Join-Path $root "release.json") -Raw | ConvertFrom-Json
$localPath = Join-Path $root "release.local.json"
$local = if (Test-Path $localPath) { Get-Content $localPath -Raw | ConvertFrom-Json } else { $null }
$first = @($release.first_version)
$devOnly = @(@($release.dev_only) + @($local.dev_only) | Where-Object { $_ })
$removed = @(@($release.removed_dec22) + @($local.removed_dec22) | Where-Object { $_ })
if ($first.Count -eq 0) { throw "release.json lists no first_version groups" }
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
$summary = "{0} packs, {1:N1} MB unpacked; left out: {2}" -f $ship.Count, ($total / 1MB), ((($left.Keys | Sort-Object) | ForEach-Object { "$_ $($left[$_])" }) -join ", ")
if ($ListOnly) {
  $lines | Out-Host
  Write-Host $summary
  return
}

New-Item -ItemType Directory -Force $dist | Out-Null
$build = Join-Path $dist "build"
Remove-Item $build -Recurse -Force -ErrorAction SilentlyContinue
# Release build into dist\build (bin\Release and the game's plugin folder stay as they are). No debug information: the
# DLL then carries no path of this PC (a PDB path names the user folder).
dotnet build $proj -c Release -p:SkipCopyToGame=true -p:PublicBuild=true -p:GameDir="$GameDir" -p:DebugType=none -p:DebugSymbols=false `
  -p:OutDir="$build\bin/" -p:IntermediateOutputPath="$build\obj/" | Out-Host
if ($LASTEXITCODE -ne 0) { throw "build failed" }
$dll = Join-Path $build "bin\DoW4.Armoury.dll"
if (-not (Test-Path $dll)) { throw "no DLL at $dll" }

# Nothing of this PC in the DLL: user folders, the Windows user name (ASCII or UTF-16).
$bytes = [IO.File]::ReadAllBytes($dll)
$ascii = [Text.Encoding]::ASCII.GetString($bytes)
$utf16 = [Text.Encoding]::Unicode.GetString($bytes)
$userName = $env:USERNAME
foreach ($s in @("\Users\", "/Users/", "OneDrive", "dow4-mods", $userName)) {
  if ($s -and ($ascii.Contains($s) -or $utf16.Contains($s))) { throw "the DLL contains '$s'" }
}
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

# The zip, written entry by entry: forward slashes on every PowerShell, the plugin files first, packs sorted.
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zip = Join-Path $dist "DoW4-Armoury-$version.zip"
Remove-Item $zip -Force -ErrorAction SilentlyContinue
$base = "BepInEx/plugins/DoW4.Armoury"
$archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
try {
  $add = {
    param($path, $name)
    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $path, $name, [IO.Compression.CompressionLevel]::Optimal)
  }
  & $add $dll "$base/DoW4.Armoury.dll"
  & $add $readmePath "$base/README.txt"
  & $add $creditsPath "$base/CREDITS.txt"
  foreach ($p in $ship) {
    foreach ($f in $p.Files) { & $add $f.FullName "$base/parts/$($p.Id)/$($f.Name)" }
  }
}
finally {
  $archive.Dispose()
}

$zipHash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
$dllHash = (Get-FileHash $dll -Algorithm SHA256).Hash.ToLower()
$zipName = Split-Path $zip -Leaf
Set-Content (Join-Path $dist "$zipName.sha256") "$zipHash  $zipName"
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

**Install:** extract the zip into the folder that contains ``DawnOfWar4.exe``. Updating: extract over the old version (your picks stay in ``BepInEx\config\DoW4.Armoury``).

**SHA-256**
- ``$zipName``: ``$zipHash``
- ``BepInEx/plugins/DoW4.Armoury/DoW4.Armoury.dll``: ``$dllHash``

Check a download in PowerShell with ``Get-FileHash <file>``.
"@
$body | Set-Content (Join-Path $dist "release-notes.md")
Write-Host "zip:    $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"
Write-Host "sha256 zip $zipHash"
Write-Host "sha256 dll $dllHash"
Write-Host $summary
Write-Host "notes:  $(Join-Path $dist 'release-notes.md')"
