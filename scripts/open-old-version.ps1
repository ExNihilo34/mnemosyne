# Opens version 1.1.0, the last one before the rebuild, from its backup in the backups folder.
# The first time it unpacks the backup into the "old" folder, which takes a minute or two and about 500 MB.
# Version 1 and version 2 keep their settings apart. Version 1 opens .mnem projects made by version 2 as well.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$old = Join-Path $root 'old\Mnemosyne_v1.1.0'
$program = Join-Path $old 'node_modules\electron\dist\electron.exe'
if (-not (Test-Path (Join-Path $old 'unpacked.txt'))) {
  $zip = Join-Path $root 'backups\Mnemosyne_v1.1.0_full-with-runtime.zip'
  if (-not (Test-Path $zip)) {
    Write-Host "The backup $zip is not on this computer, so version 1 can't be opened this way."
    Write-Host 'Its setup file is on https://github.com/ExNihilo34/mnemosyne/releases (v1.1.0).'
    exit 1
  }
  Write-Host 'Unpacking version 1.1.0. This takes a minute or two, only the first time...'
  if (Test-Path $old) { Remove-Item $old -Recurse -Force }
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  [IO.Compression.ZipFile]::ExtractToDirectory($zip, $old)
  Set-Content (Join-Path $old 'unpacked.txt') 'This folder is a copy of backups\Mnemosyne_v1.1.0_full-with-runtime.zip. You can delete it at any time.'
}
Start-Process $program "`"$old`""
Write-Host 'Mnemosyne 1.1.0 is opening.'
