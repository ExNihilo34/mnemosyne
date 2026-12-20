# Mnemosyne - run this copy of the code from a shortcut.
# Puts a "Mnemosyne" shortcut on the desktop and in the Start menu that opens
# the code in this folder, with no terminal window. Run "npm install" first.
# Run it again any time; it just replaces the shortcuts.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$electron = Join-Path $root 'node_modules\electron\dist\electron.exe'
if (-not (Test-Path $electron)) {
  Write-Host 'Run "npm install" in this folder first, then run this script again.'
  exit 1
}

# Windows shortcuts need an .ico file, so wrap the PNG icon in one (kept in
# node_modules, which Git ignores).
$png = [IO.File]::ReadAllBytes((Join-Path $root 'src\icon.png'))
$ico = Join-Path $root 'node_modules\.mnemosyne-icon.ico'
$out = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter($out)
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]1)   # icon file with one picture
$w.Write([byte]0); $w.Write([byte]0); $w.Write([byte]0); $w.Write([byte]0)   # 256 x 256, no palette
$w.Write([uint16]1); $w.Write([uint16]32)                        # 32-bit color
$w.Write([uint32]$png.Length); $w.Write([uint32]22)              # size, and where the picture starts
$w.Write($png)
[IO.File]::WriteAllBytes($ico, $out.ToArray())

$shell = New-Object -ComObject WScript.Shell
$places = @([Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('Programs'))
foreach ($place in $places) {
  $link = $shell.CreateShortcut((Join-Path $place 'Mnemosyne.lnk'))
  $link.TargetPath = $electron
  $link.Arguments = '"' + $root + '"'
  $link.WorkingDirectory = $root
  $link.IconLocation = $ico
  $link.Description = 'Mnemosyne image editor'
  $link.Save()
}
Write-Host "Shortcuts made on the desktop and in the Start menu. They open the code in $root"
