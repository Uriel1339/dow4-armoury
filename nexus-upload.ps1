# Sends dist\DoW4-Armoury-<version>.zip to Nexus Mods through the v3 API, the same steps as the official
# Nexus-Mods/upload-action: multipart upload, finalise, wait until available, then the file.
#
#   .\nexus-upload.ps1 -ModId <id> -FileId <id>    a new version of the main file (the old version is archived)
#   .\nexus-upload.ps1 -ModId <id> -FileId new     the first main file on a new mod page (prints its file id)
#   .\nexus-upload.ps1 -ModId <id> -FileId new -Category optional -Zip <zip> -Name <name> -Description <text>
#                                                  0.4.5: a new optional file (prints its file id); later, with that
#                                                  -FileId, a new version of it (the old one archived)
#
# ModId: the mod's API id, or the number in the mod page's URL (.../warhammer40000dawnofwariv/mods/<n>), which is looked
# up. FileId: the main file's id (mod page > Files > "Advanced"; not the short unique id), once the first file exists.
# The API key is read from the NEXUSMODS_API_KEY line of an .env file (default: dow4painter.com\.env next to dow4-mods)
# and never printed. -DryRun checks the inputs and the key's presence without sending anything.
# -Category main (default) sets the mod page's version and adds the changelog (from dist\release-notes.md unless
# -Changelog is given). -Category optional does neither (a changelog only with -Changelog) and needs -Zip, -Name and
# -Description. -Name and -Description default to the main file's. Nexus takes 255 characters of description at most.
param(
  [Parameter(Mandatory = $true)][string]$ModId,
  [Parameter(Mandatory = $true)][string]$FileId,
  [string]$Version = "",
  [string]$Zip = "",
  [string]$Changelog = "",
  [string]$Name = "",
  [ValidateSet("main", "optional")][string]$Category = "main",
  [string]$Description = "",
  [string]$EnvFile = (Join-Path $PSScriptRoot "..\..\dow4painter.com\.env"),
  [string]$Game = "warhammer40000dawnofwariv",
  [switch]$DryRun
)
$ErrorActionPreference = "Stop"
$api = "https://api.nexusmods.com/v3"

if ($Version -eq "") {
  $Version = ([xml](Get-Content (Join-Path $PSScriptRoot "Armoury.csproj") -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
}
if ($Category -eq "optional") {
  # An optional file has no default zip, name or description: they would be the main file's.
  if ($Zip -eq "" -or $Name -eq "" -or $Description -eq "") { throw "-Category optional needs -Zip, -Name and -Description" }
}
if ($Name -eq "") { $Name = "DoW4 Armoury" }
if ($Description -eq "") { $Description = "Pieces for the Army Painter's units. Extract into the folder with DawnOfWar4.exe. Requires the BepInEx Pack for Dawn of War IV." }
if ($Description.Length -gt 255) { throw "the description has $($Description.Length) characters; Nexus takes 255 at most" }
if ($Zip -eq "") { $Zip = Join-Path $PSScriptRoot "dist\DoW4-Armoury-$Version.zip" }
if (-not (Test-Path $Zip)) { throw "no zip at $Zip (run .\package.ps1 first)" }
# .NET file calls resolve relative paths against the process folder, not PowerShell's location (0.4.5 optional upload).
$Zip = (Resolve-Path $Zip).Path
$size = (Get-Item $Zip).Length
$hashFile = "$Zip.sha256"
if (Test-Path $hashFile) {
  $want = ((Get-Content $hashFile -Raw).Trim() -split '\s+')[0]
  $have = (Get-FileHash $Zip -Algorithm SHA256).Hash.ToLower()
  if ($want -ne $have) { throw "the zip's SHA-256 is not the one package.ps1 wrote ($hashFile)" }
}
if ($Changelog -eq "" -and $Category -eq "main") {
  # The release notes above the requirements block, without Markdown bold (as the Painter's workflow sends them).
  $notes = Join-Path $PSScriptRoot "dist\release-notes.md"
  if (Test-Path $notes) {
    $text = Get-Content $notes -Raw
    $cut = $text.IndexOf("**Requirements:**")
    if ($cut -ge 0) { $text = $text.Substring(0, $cut) }
    $Changelog = ($text -replace '\*\*', '').Trim()
  }
}

# The key, by its name only; the value stays in this variable and goes out in the apikey header alone.
if (-not (Test-Path $EnvFile)) { throw "no .env at $EnvFile" }
$line = Get-Content $EnvFile | Where-Object { $_ -match '^\s*NEXUSMODS_API_KEY\s*=' } | Select-Object -First 1
if (-not $line) { throw "no NEXUSMODS_API_KEY line in $EnvFile" }
$key = ($line -replace '^\s*NEXUSMODS_API_KEY\s*=\s*', '').Trim().Trim('"').Trim("'")
if ($key -eq "") { throw "NEXUSMODS_API_KEY is empty in $EnvFile" }
$headers = @{ apikey = $key; "User-Agent" = "DoW4-Armoury-upload" }

Write-Host "zip: $Zip ($([math]::Round($size / 1MB, 1)) MB), version $Version, mod $ModId, file $FileId, $Category file `"$Name`""
Write-Host "description: $Description"
Write-Host "changelog: $(if ($Changelog -ne '') { "$($Changelog.Length) characters" } else { 'none' })"
if ($DryRun) { Write-Host "dry run: key found, nothing sent"; return }

function Invoke-Nexus([string]$method, [string]$path, $body = $null) {
  $req = @{ Method = $method; Uri = "$api$path"; Headers = $headers; ContentType = "application/json" }
  if ($null -ne $body) { $req.Body = ($body | ConvertTo-Json -Depth 5) }
  return Invoke-RestMethod @req
}

# A page number (short) becomes the mod's API id.
if ($ModId -match '^\d{1,7}$') {
  $ModId = (Invoke-Nexus GET "/games/$Game/mods/$ModId").data.id
  Write-Host "mod API id: $ModId"
}

# 1. Multipart upload: one presigned URL per part.
$up = (Invoke-Nexus POST "/uploads/multipart" @{ filename = (Split-Path $Zip -Leaf); size_bytes = "$size" }).data
$partSize = [long]$up.part_size_bytes
$urls = @($up.part_presigned_urls)
Write-Host "upload $($up.id): $($urls.Count) parts of $partSize bytes"
$etags = @()
$stream = [IO.File]::OpenRead($Zip)
try {
  for ($i = 0; $i -lt $urls.Count; $i++) {
    $buffer = New-Object byte[] ([math]::Min($partSize, $size - $i * $partSize))
    $stream.Position = $i * $partSize
    $read = 0
    while ($read -lt $buffer.Length) { $read += $stream.Read($buffer, $read, $buffer.Length - $read) }
    $r = Invoke-WebRequest -Method PUT -Uri $urls[$i] -Body $buffer -ContentType "application/octet-stream" -UseBasicParsing
    $etag = [string]($r.Headers["ETag"] | Select-Object -First 1)
    if ($etag -eq "") { throw "no ETag for part $($i + 1)" }
    $etags += $etag.Trim('"')
    Write-Host "part $($i + 1)/$($urls.Count) sent"
  }
}
finally {
  $stream.Dispose()
}

# 2. Complete the multipart upload (S3 XML), finalise, and wait until Nexus has processed it.
$xml = "<CompleteMultipartUpload>" + (($etags | ForEach-Object -Begin { $n = 0 } -Process { $n++; "<Part><PartNumber>$n</PartNumber><ETag>$_</ETag></Part>" }) -join "") + "</CompleteMultipartUpload>"
Invoke-WebRequest -Method POST -Uri $up.complete_presigned_url -Body $xml -ContentType "application/xml" -UseBasicParsing | Out-Null
Invoke-Nexus POST "/uploads/$($up.id)/finalise" | Out-Null
$state = ""
for ($t = 0; $t -lt 60 -and $state -ne "available"; $t++) {
  Start-Sleep -Seconds ([math]::Min(2 * [math]::Pow(1.5, $t), 30))
  $state = (Invoke-Nexus GET "/uploads/$($up.id)").data.state
  Write-Host "upload state: $state"
}
if ($state -ne "available") { throw "upload $($up.id) not available after waiting" }

# 3. The file: a new version of a file, or a new file. Only the main file sets the mod page's version.
$file = @{
  upload_id = $up.id
  name = $Name
  version = $Version
  description = $Description
  file_category = $Category
  update_mod_version = ($Category -eq "main")
}
if ($FileId -eq "new") {
  $file.mod_id = $ModId
  $file.primary_mod_manager_download = $false
  $file.allow_mod_manager_download = $true
  $file.show_requirements_pop_up = $true
  $made = (Invoke-Nexus POST "/mod-files" $file).data
  Write-Host "$Category file created: id $($made.id) (game-scoped $($made.game_scoped_id)); pass -FileId $($made.id) next time"
}
else {
  $file.archive_existing_file = $true
  $made = (Invoke-Nexus POST "/mod-files/$FileId/versions" $file).data
  Write-Host "file ${FileId}: version $Version created ($($made.version.id))"
}

# 4. The changelog for this version.
if ($Changelog -ne "") {
  Invoke-Nexus POST "/mods/$ModId/changelogs" @{ version = $Version; changelog = $Changelog } | Out-Null
  Write-Host "changelog added"
}
