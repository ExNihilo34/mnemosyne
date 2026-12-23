# Builds Mnemosyne from the code in this folder.
#   scripts\build.ps1            makes the app folder, which "Open Mnemosyne.cmd" starts
#   scripts\build.ps1 -Setup     makes dist\Mnemosyne-Setup-<version>.exe instead, the file to give to other people
# Everything it downloads stays in this folder (.packages).
param([switch]$Setup)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'

$sdk = if (Get-Command dotnet -ErrorAction SilentlyContinue) { dotnet --list-sdks | Where-Object { $_ -match '^1[1-9]\.' } }
if (-not $sdk) {
  Write-Host 'Building Mnemosyne needs the free .NET 11 SDK from Microsoft.'
  Write-Host 'Get it from https://dotnet.microsoft.com/download/dotnet/11.0 (choose SDK, Windows, x64), install it, then run this again.'
  exit 1
}

$version = (Get-Content (Join-Path $root 'VERSION') -Raw).Trim()
$kind = if ($Setup) { 'OneFile' } else { 'Folder' }
$fresh = Join-Path $root "out\$kind"
if (Test-Path $fresh) { Remove-Item $fresh -Recurse -Force }
Write-Host "Building Mnemosyne $version. This takes about a minute..."
dotnet publish (Join-Path $root 'src\Mnemosyne.App') "-p:PublishProfile=$kind" -o $fresh -v quiet
if ($LASTEXITCODE -ne 0) { Write-Host 'The build failed. The messages above say why.'; exit 1 }

if ($Setup) {
  $dist = Join-Path $root 'dist'
  New-Item -ItemType Directory -Force $dist | Out-Null
  $file = Join-Path $dist "Mnemosyne-Setup-$version.exe"
  Move-Item (Join-Path $fresh 'Mnemosyne.exe') $file -Force
  Remove-Item $fresh -Recurse -Force
  Write-Host "Ready: $file"
  exit 0
}

# Swap the new folder in as a whole, so a problem never leaves half a program.
$app = Join-Path $root 'app'
$before = Join-Path $root 'out\before'
if (Test-Path $before) { Remove-Item $before -Recurse -Force }
if (Test-Path $app) {
  try { Move-Item $app $before }
  catch {
    Write-Host 'Mnemosyne is open, so it could not be replaced. Close it and run this again.'
    exit 1
  }
}
Move-Item $fresh $app
if (Test-Path $before) { Remove-Item $before -Recurse -Force }
Write-Host "Ready: $(Join-Path $app 'Mnemosyne.exe')"
