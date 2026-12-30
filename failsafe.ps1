# "Repair" in the menu of the Work mode icon. Runs with admin rights as the task \WorkMode\Failsafe.
# First the normal way; then it makes sure by itself, without the engine, that the tools are on again.
$env:PSModulePath = "$PSHOME\Modules" # this runs with admin rights: never load modules from the user's own folders
$dir = $PSScriptRoot
function Write-Line($t) { "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $t" | Out-File -Append -Encoding utf8 "$dir\data\failsafe.log" }
Write-Line 'repair started'
try {
  $p = Start-Process "$dir\WorkModeEngine.exe" -ArgumentList off -PassThru
  $null = $p.Handle
  if ($p.WaitForExit(240000)) { Write-Line "engine off: exit $($p.ExitCode)" } else { Write-Line 'engine off: timeout'; $p.Kill() }
} catch { Write-Line "engine off failed: $_" }
# Windows Defender scans new files again, whatever the engine did.
if ((Select-String -Quiet -Path "$dir\data\power.txt", "$dir\data\power.txt.bak" -Pattern '^paused=1' -ErrorAction SilentlyContinue) -or (Select-String -Quiet -Path "$dir\engine.ini" -Pattern '^defender_pause=1')) {
  try { Set-MpPreference -DisableRealtimeMonitoring $false -ErrorAction Stop; Write-Line 'Windows Defender scans new files' } catch { Write-Line "Windows Defender could not be turned on: $_" }
}
$ok = $true
foreach ($line in Get-Content "$dir\engine.ini") {
  if ($line -notmatch '^(\w+)_task=\s*(\S.*)$') { continue }
  $kind = $Matches[1]; $full = '\' + $Matches[2].Trim().TrimStart('\'); $name = Split-Path $full -Leaf; $path = $full.Substring(0, $full.Length - $name.Length)
  try {
    $x = Get-ScheduledTask -TaskPath $path -TaskName $name -ErrorAction Stop
    if ($x.State -eq 'Disabled') { $null = $x | Enable-ScheduledTask -ErrorAction Stop; Write-Line "enabled $full (the engine had not)" }
    if ($kind -ne 'emulator' -and (Get-ScheduledTask -TaskPath $path -TaskName $name).State -ne 'Running') { Start-ScheduledTask -TaskPath $path -TaskName $name -ErrorAction Stop; Write-Line "started $full" }
    Write-Line "$full is $((Get-ScheduledTask -TaskPath $path -TaskName $name).State)"
  } catch { $ok = $false; Write-Line "$full failed: $_" }
}
# A state file that cannot be read stops every later switch. All tasks are on again now, so start with a new one.
$state = "$dir\data\state.txt"
function Test-State($f) { (Test-Path $f) -and (Select-String -Quiet -Path $f -Pattern '^end=') -and (Select-String -Quiet -Path $f -Pattern '^phase=(off|on|turning_on|turning_off)\s*$') }
if ($ok -and (Test-Path $state) -and -not (Test-State $state) -and -not (Test-State "$state.bak")) {
  try { Move-Item -Force $state "$state.damaged" -ErrorAction Stop; Write-Line 'the damaged state file was put aside' } catch { Write-Line "could not put the state file aside: $_" }
}
Write-Line 'repair done'
