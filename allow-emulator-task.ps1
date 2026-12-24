# Lets this user start and stop the scheduled task named by emulator_task in config.ini. Asks for admin rights once.
# Without it, Windows asks each time the emulator is turned on. install.ps1 runs this when that setting is there.
param([string]$Task, [string]$Sid)
$ErrorActionPreference = 'Stop'
function Get-Task { $s = New-Object -ComObject Schedule.Service; $s.Connect(); $s.GetFolder('\').GetTask($Task) }
try {
  if ($Sid) { # the part with admin rights
    if ($Sid -notmatch '^S-1-[\d-]+$') { throw 'Not a user id' }
    $t = Get-Task; $t.SetSecurityDescriptor("$($t.GetSecurityDescriptor(4))(A;;GRGX;;;$Sid)", 0); exit 0
  }
  $line = Get-Content "$PSScriptRoot\config.ini" | Where-Object { $_ -match '^\s*emulator_task\s*=\s*\S' } | Select-Object -Last 1
  if (-not $line) { 'emulator_task is not set in config.ini.'; exit 0 }
  $Task = ($line -split '=', 2)[1].Trim().Trim('"'); $me = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
  if ($Task -match '"') { throw 'The task name has a quote in it' }
  $rights = (Get-Task).GetSecurityDescriptor(4)
  if ($rights -like "*(A;;0x1200a9;;;$me)*" -or $rights -like "*(A;;GRGX;;;$me)*") { exit 0 }
  'Windows asks for admin rights once, so that you may start and stop your emulator task.'
  $p = Start-Process powershell.exe -Verb RunAs -Wait -PassThru -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Task `"$Task`" -Sid $me"
  if ($p.ExitCode) { throw 'Windows did not accept the change' }
} catch { if ($Sid) { exit 1 }; Write-Warning "The emulator permission was not set: $($_.Exception.Message)" }
exit 0
