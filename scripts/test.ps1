# Runs the automatic tests.
#   scripts\test.ps1            the quick ones (a few seconds)
#   scripts\test.ps1 -Window    also the ones that use the real program (about two minutes). They run on a hidden desktop
#                               with a mouse, keyboard and clipboard of their own, so you can go on using the computer.
#   scripts\test.ps1 -Window -Program app\Mnemosyne.exe     the same, with this copy of the program
#   scripts\test.ps1 -Window -Size 3440x1400               the same, with a window of this size
#   scripts\test.ps1 -Window -Pictures <folder>             also saves pictures of the windows there
#   scripts\test.ps1 -Window -Only Files,Work              only these groups (names below), after a small change
param([switch]$Window, [string]$Program, [string]$Pictures, [string]$Size, [string[]]$Only)
$root = Split-Path -Parent $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
dotnet test (Join-Path $root 'tests\Mnemosyne.Tests') -c Release
$code = $LASTEXITCODE
if (-not $Window) { exit $code }

$project = Join-Path $root 'tests\Mnemosyne.UiTests'
dotnet build $project -c Release -v quiet
if ($LASTEXITCODE -ne 0) { exit 1 }
$out = Join-Path $root 'out\tests'
New-Item -ItemType Directory -Force $out | Out-Null
$hidden = Join-Path $out 'hidden.exe'
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" -nologo "-out:$hidden" (Join-Path $PSScriptRoot 'hidden.cs')
if ($LASTEXITCODE -ne 0) { exit 1 }

$env:MNEMOSYNE_UI_TESTS = '1'
$env:MNEMOSYNE_HIDDEN = '1'
$env:MNEMOSYNE_EXE = if ($Program) { (Resolve-Path $Program).Path } else { $null }
$env:MNEMOSYNE_TEST_SIZE = $Size
$env:MNEMOSYNE_SHOTS = if ($Pictures) { $Pictures } else { Join-Path $out 'pictures' }

# Groups that run side by side, each on a desktop of its own. "The rest" catches every test that no other group names.
$groups = [ordered]@{
  Tools1 = 'FullyQualifiedName~ToolTests.Painting|FullyQualifiedName~ToolTests.Fill'
  Tools2 = 'FullyQualifiedName~ToolTests&FullyQualifiedName!~ToolTests.Painting&FullyQualifiedName!~ToolTests.Fill'
  Menus1 = 'FullyQualifiedName~MenuTests.Commands'
  Menus2 = 'FullyQualifiedName~MenuTests.Layers_panel|FullyQualifiedName~MenuTests.Sizes'
  Adjust1 = 'FullyQualifiedName~AdjustTests.Every'
  Adjust2 = 'FullyQualifiedName~AdjustTests&FullyQualifiedName!~AdjustTests.Every'
  Menus3 = 'FullyQualifiedName~MenuTests&FullyQualifiedName!~MenuTests.Commands&FullyQualifiedName!~MenuTests.Layers_panel&FullyQualifiedName!~MenuTests.Sizes'
  Files  = 'FullyQualifiedName~UiTests.FileTests|FullyQualifiedName~ClosingTests.Dropped|FullyQualifiedName~ClosingTests.When'
  Slow   = 'FullyQualifiedName~ClosingTests.Closing|FullyQualifiedName~ClosingTests.Killed|FullyQualifiedName~QuickInput'
  Work   = 'FullyQualifiedName~CropTests|FullyQualifiedName~UiTests.MaskTests|FullyQualifiedName~UiTests.TransformTests'
  Move   = 'FullyQualifiedName~UiTests.MoveTests|FullyQualifiedName~UiTests.ExportTests|FullyQualifiedName~UiTests.ViewTests|FullyQualifiedName~UiTests.SearchTests|FullyQualifiedName~UiTests.RetouchTests|FullyQualifiedName~UiTests.SizeTests|FullyQualifiedName~UiTests.ClippingTests|FullyQualifiedName~UiTests.SelectionBarTests|FullyQualifiedName~UiTests.RulerTests|FullyQualifiedName~UiTests.KeyboardTests'
  Rest   = 'FullyQualifiedName!~BigPicture&FullyQualifiedName!~UiTests.MoveTests&FullyQualifiedName!~UiTests.ExportTests&FullyQualifiedName!~UiTests.ViewTests&FullyQualifiedName!~UiTests.SearchTests&FullyQualifiedName!~UiTests.RetouchTests&FullyQualifiedName!~UiTests.SizeTests&FullyQualifiedName!~UiTests.ClippingTests&FullyQualifiedName!~UiTests.SelectionBarTests&FullyQualifiedName!~UiTests.RulerTests&FullyQualifiedName!~UiTests.KeyboardTests&FullyQualifiedName!~ToolTests&FullyQualifiedName!~MenuTests&FullyQualifiedName!~AdjustTests&FullyQualifiedName!~CropTests&FullyQualifiedName!~UiTests.MaskTests&FullyQualifiedName!~UiTests.TransformTests&FullyQualifiedName!~UiTests.FileTests&FullyQualifiedName!~ClosingTests&FullyQualifiedName!~QuickInput'
  Speed  = 'FullyQualifiedName~BigPicture'
}
if ($Only) { $groups.Keys.Where({ $_ -notin $Only }) | ForEach-Object { $groups.Remove($_) } }
$started = @()
$running = foreach ($name in $groups.Keys) {
  $log = Join-Path $out "$name.log"
  $words = @("MnemosyneTests$name", 'dotnet', 'test', "`"$project`"", '-c', 'Release', '--no-build', '--filter', "`"$($groups[$name])`"", '--logger', '"console;verbosity=normal"')
  # The one that measures time runs alone, when the others are done.
  if ($name -eq 'Speed') { foreach ($r in $started) { $null = $r.Process.WaitForExit(300000) } }
  $one = [pscustomobject]@{ Name = $name; Log = $log; Process = Start-Process $hidden $words -PassThru -NoNewWindow -RedirectStandardOutput $log -RedirectStandardError "$log.errors" }
  $null = $one.Process.Handle # keeps the exit code readable
  $started += $one
  $one
}
foreach ($r in $running) {
  if (-not $r.Process.WaitForExit(300000)) { Stop-Process -Id $r.Process.Id; Write-Host "$($r.Name) took longer than five minutes and was stopped." }
  Get-Content $r.Log | Where-Object { $_ -match '^\s+(Passed|Failed|Skipped) Mnemosyne' }
  if ($r.Process.ExitCode -ne 0) {
    $code = 1
    Write-Host "Something failed in the group $($r.Name). The whole story: $($r.Log)"
  }
}
if ($code -eq 0) { Write-Host 'Everything passed.' }
exit $code
