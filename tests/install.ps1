# Installs into a stand-in user folder, checks the result and removes it again. The entry in the Apps list is real, so this refuses to run where Work mode has one.
$ErrorActionPreference = 'Stop'; $p = Split-Path $PSScriptRoot; $root = "$PSScriptRoot\user"; $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\WorkMode'
if (Test-Path $key) { throw 'Work mode is installed here' }
if (Test-Path $root) { Remove-Item $root -Recurse -Force }
$null = New-Item -ItemType Directory -Force "$root\local", "$root\roaming\Microsoft\Windows\Start Menu\Programs"
$old = $env:LOCALAPPDATA, $env:APPDATA; $script:bad = 0; function Assert($t, $c) { if (-not $c) { $script:bad++ }; "$(if($c){'PASS'}else{'FAIL'}) $t" }
try {
  $env:LOCALAPPDATA = "$root\local"; $env:APPDATA = "$root\roaming"; $dir = "$root\local\WorkMode"; $lnk = "$root\roaming\Microsoft\Windows\Start Menu\Programs\Work mode.lnk"
  $others = @(Get-Process WorkMode -ErrorAction SilentlyContinue).Count
  & "$p\install.ps1"
  Assert 'files' (@('WorkMode.exe', 'WorkModeEngine.exe', 'uninstall.ps1', 'gaming-mode.ps1', 'failsafe.ps1' | Where-Object { -not (Test-Path "$dir\$_") }).Count -eq 0); Assert 'Start menu' (Test-Path $lnk)
  $k = Get-ItemProperty $key; Assert 'Apps entry' ($k.DisplayName -eq 'Work mode' -and $k.InstallLocation -eq $dir -and $k.DisplayVersion -eq '0.0.0')
  Set-Content "$dir\config.ini" 'hide = linux'; & "$p\install.ps1"; Assert 'an update keeps config.ini' ((Get-Content "$dir\config.ini") -eq 'hide = linux')
  # what Windows runs from its Apps list
  $file = $k.UninstallString -replace '^.*-File "(.*)"$', '$1'; powershell.exe -NoProfile -ExecutionPolicy Bypass -File $file
  Assert 'removed' (-not (Test-Path $dir) -and -not (Test-Path $lnk) -and -not (Test-Path $key))
  Assert 'copies in other folders keep running' (@(Get-Process WorkMode -ErrorAction SilentlyContinue).Count -eq $others)
} finally { $env:LOCALAPPDATA, $env:APPDATA = $old; if ((Get-ItemProperty $key -ErrorAction SilentlyContinue).InstallLocation -like "$root*") { Remove-Item $key -Recurse } }
exit $script:bad
