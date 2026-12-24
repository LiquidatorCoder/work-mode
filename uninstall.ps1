# Removes Work mode with its settings and opens the normal desktop. If Gaming mode was set up, it goes too. T3 Code, Linux and the emulator are not changed.
$dir = "$env:LOCALAPPDATA\WorkMode"; $exe = "$dir\WorkMode.exe"
$engine = "$env:ProgramFiles\WorkMode"
if ((Test-Path "$engine\engine.ini") -and (Get-Content "$engine\engine.ini") -contains "keep=$dir") {
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$dir\gaming-mode.ps1" -Remove
  if ($LASTEXITCODE) { Write-Warning 'Gaming mode was not removed, so Work mode was not removed either.'; exit 1 }
}
function Get-Running { Get-Process WorkMode -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } }
if (@(Get-Running).Count) {
  Start-Process $exe '--quit' -Wait
  for ($i = 0; $i -lt 80 -and @(Get-Running).Count; $i++) { Start-Sleep -Milliseconds 500 }
  Get-Running | Stop-Process -Force; Start-Sleep 1
  if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { Start-Process explorer.exe }
}
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if ("$((Get-ItemProperty $run -ErrorAction SilentlyContinue).WorkMode)".Trim('"') -eq $exe) { Remove-ItemProperty $run WorkMode }
Remove-ItemProperty $run WorkModeGaming -ErrorAction SilentlyContinue
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\WorkMode'
if ((Get-ItemProperty $key -ErrorAction SilentlyContinue).InstallLocation -eq $dir) { Remove-Item $key -Recurse }
Set-Location $env:TEMP
Remove-Item "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Work mode.lnk", $dir -Recurse -Force -ErrorAction SilentlyContinue
if (Test-Path $dir) { Write-Warning "Some files are still in use: $dir" } else { 'Work mode was removed.' }
