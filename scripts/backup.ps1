# Makes a backup zip in the backups folder, with a list of every file (size and SHA-256), and proves it by unpacking it again.
# The backups folder stays on this computer (Git ignores it). An existing backup is never replaced. Needs Git for Windows.
#   .\scripts\backup.ps1                      the newest committed code: Mnemosyne-v<version>-source.zip
#   .\scripts\backup.ps1 -From <commit>       the code of an older commit
#   .\scripts\backup.ps1 -Program <folder>    a built program:           Mnemosyne-v<version>-app.zip
param([string]$Program, [string]$Version, [string]$From = 'HEAD')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = Split-Path -Parent $PSScriptRoot
if (-not $Version) { $Version = (git -C $root show "${From}:VERSION").Trim() }
$folder = Join-Path $root 'backups'
New-Item -ItemType Directory -Force $folder | Out-Null
$name = "Mnemosyne-v$Version-" + $(if ($Program) { 'app' } else { 'source' })
$zip = Join-Path $folder "$name.zip"
$list = Join-Path $folder "$name.manifest.json"
if ((Test-Path $zip) -or (Test-Path $list)) { Write-Host "$name already exists and is never replaced. Raise the number in VERSION first."; exit 1 }

function Get-FileList([string]$of) {
  $base = (Resolve-Path -LiteralPath $of).Path.TrimEnd('\') + '\'
  Get-ChildItem -LiteralPath $of -Recurse -File -Force | Sort-Object FullName | ForEach-Object {
    [pscustomobject]@{ path = $_.FullName.Substring($base.Length).Replace('\', '/'); size = $_.Length; sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
  }
}

$test = Join-Path $root "out\restore-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory $test | Out-Null
try {
  $commit = $null
  if ($Program) {
    $before = @(Get-FileList $Program)
    [IO.Compression.ZipFile]::CreateFromDirectory((Resolve-Path -LiteralPath $Program).Path, $zip, 'Optimal', $false)
  } else {
    $commit = (git -C $root rev-parse $From).Trim()
    git -C $root -c core.autocrlf=false archive --format=zip "--output=$zip" $From
    if ($LASTEXITCODE -ne 0) { throw 'Git could not make the backup.' }
  }
  [IO.Compression.ZipFile]::ExtractToDirectory($zip, $test)
  $after = @(Get-FileList $test)
  if ($Program) {
    $wrong = @(Compare-Object $before $after -Property path, size, sha256)
  } else {
    # Every restored file must be what Git holds for this commit (--path: with the line endings .gitattributes asks for).
    $want = @(git -C $root -c core.quotepath=false ls-tree -r $From | ForEach-Object { $p = $_ -split "`t", 2; "$(($p[0] -split ' ')[2]) $($p[1])" })
    $have = @($after | ForEach-Object { "$(git -C $root hash-object "--path=$($_.path)" (Join-Path $test $_.path)) $($_.path)" })
    $wrong = @(Compare-Object $want $have)
  }
  if ($wrong.Count) { throw "The unpacked backup differs in $($wrong.Count) places." }
  [ordered]@{
    name = $name; version = $Version; kind = $(if ($Program) { 'built program' } else { 'source code' }); commit = $commit
    zip_sha256 = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant(); restore_checked = (Get-Date).ToString('o'); files = $after
  } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $list -Encoding utf8
  Write-Host "Backup made, unpacked again and compared: $zip ($($after.Count) files)"
} catch {
  # A backup that failed its check must not look like a good one.
  if (Test-Path $zip) { Remove-Item -LiteralPath $zip }
  Write-Host "No backup was made: $_"
  exit 1
} finally {
  Remove-Item -LiteralPath $test -Recurse -Force
}
