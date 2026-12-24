# Removes Work mode with its settings and opens the normal desktop. Gaming mode, T3 Code and the emulator are not changed.
$dir = "$env:LOCALAPPDATA\WorkMode"; $exe = "$dir\WorkMode.exe"
function Get-Running { Get-Process WorkMode -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } }
if (@(Get-Running).Count) {
  Start-Process $exe '--quit' -Wait
  for ($i = 0; $i -lt 80 -and @(Get-Running).Count; $i++) { Start-Sleep -Milliseconds 500 }
  Get-Running | Stop-Process -Force; Start-Sleep 1
  if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { Start-Process explorer.exe }
}
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if ("$((Get-ItemProperty $run -ErrorAction SilentlyContinue).WorkMode)".Trim('"') -eq $exe) { Remove-ItemProperty $run WorkMode }
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\WorkMode'
if ((Get-ItemProperty $key -ErrorAction SilentlyContinue).InstallLocation -eq $dir) { Remove-Item $key -Recurse }
Set-Location $env:TEMP
Remove-Item "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Work mode.lnk", $dir -Recurse -Force -ErrorAction SilentlyContinue
if (Test-Path $dir) { Write-Warning "Some files are still in use: $dir" } else { 'Work mode was removed.' }
