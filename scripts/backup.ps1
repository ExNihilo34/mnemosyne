# Puts a zip of the newest committed code in the backups folder, named with its version, and checks that the zip opens.
# The backups folder stays on this computer (Git ignores it). Needs Git for Windows.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$version = (git -C $root show HEAD:VERSION).Trim()
$folder = Join-Path $root 'backups'
New-Item -ItemType Directory -Force $folder | Out-Null
$zip = Join-Path $folder "Mnemosyne_v$version.zip"
if (Test-Path $zip) { Write-Host "$zip already exists. Raise the number in VERSION first."; exit 1 }
git -C $root archive --format=zip "--prefix=Mnemosyne_v$version/" "--output=$zip" HEAD
if ($LASTEXITCODE -ne 0) { Write-Host 'Git could not make the backup.'; exit 1 }

Add-Type -AssemblyName System.IO.Compression.FileSystem
$inside = [IO.Compression.ZipFile]::OpenRead($zip)
try {
  $buffer = New-Object byte[] 65536
  $files = 0
  foreach ($entry in $inside.Entries) {
    $stream = $entry.Open()
    try { while ($stream.Read($buffer, 0, $buffer.Length) -gt 0) { } } finally { $stream.Dispose() }
    if ($entry.Name) { $files++ }
  }
} finally { $inside.Dispose() }
$expected = @(git -C $root ls-tree -r --name-only HEAD).Count
if ($files -ne $expected) { Write-Host "The backup holds $files files but should hold $expected."; exit 1 }
Write-Host "Backup made and checked: $zip ($files files)"
