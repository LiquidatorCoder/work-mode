# Sets up Gaming mode for real, with a stand-in for the emulator, turns it on and off through its tasks and removes it. Only for the build server.
$ErrorActionPreference = 'Stop'; $p = Split-Path $PSScriptRoot; $dir = "$env:ProgramFiles\WorkMode"; $home_ = "$env:LOCALAPPDATA\WorkMode"
if (-not $env:CI) { throw 'This changes the real scheduled tasks' }
$script:bad = 0; function Assert($t, $c) { if (-not $c) { $script:bad++ }; "$(if($c){'PASS'}else{'FAIL'}) $t" }
function Wait-For($what) { for ($i = 0; $i -lt 120; $i++) { if (& $what) { return $true }; Start-Sleep -Milliseconds 500 }; $false }
function Get-State($line) { try { [IO.File]::ReadAllText("$dir\data\state.txt") -match "(?m)^$line\s*$" } catch { $false } } # not written yet, or being replaced
function Invoke-Setup { powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$p\gaming-mode.ps1" @args | Out-Host; $LASTEXITCODE }
$emu = "$env:TEMP\wm-emulator"; $null = New-Item -ItemType Directory -Force $emu, $home_; Copy-Item "$env:WINDIR\System32\PING.EXE" "$emu\adb.exe"
[IO.File]::WriteAllText("$home_\config.ini", "emulator_folder = $emu`r`nemulator_task = \WMTest-emu`r`ndefender_skip = $emu`r`ndefender_pause = on`r`n")
$skips = { (Get-MpPreference).ExclusionPath -contains ((Get-Content "$dir\engine.ini") -match '^defender_skip=' -replace '^defender_skip=')[0] } # $emu can be a short path (RUNNER~1)
$null = Register-ScheduledTask -Force -TaskName 'WMTest-emu' -Action (New-ScheduledTaskAction -Execute "$emu\adb.exe" -Argument '-n 9999 127.0.0.1')
$dummy = { @(Get-Process adb -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$emu\adb.exe" }).Count }
try {
  Assert 'set up' ((Invoke-Setup) -eq 0)
  # Pausing Defender: its own task, only while the setting is there.
  $w = Get-ScheduledTask -TaskPath '\WorkMode\' -TaskName Watch -ErrorAction SilentlyContinue; Assert 'Defender is watched' ($w -and @($w.Triggers).Count -eq 2 -and (Get-Content "$dir\engine.ini") -contains 'defender_pause=1')
  "Defender before: $((Get-MpComputerStatus -ErrorAction SilentlyContinue | Select-Object RealTimeProtectionEnabled, IsTamperProtected | Out-String).Trim())"
  Start-ScheduledTask -TaskPath '\WorkMode\' -TaskName Save; Assert 'pausing Defender: done, or the reason is known' (Wait-For { try { $t = [IO.File]::ReadAllText("$dir\data\power.txt"); $t -match '(?m)^note=\w' -and $t -match '(?m)^(paused=1|pause_note=\w)' } catch { $false } })
  Start-ScheduledTask -TaskPath '\WorkMode\' -TaskName Watch; Start-Sleep 2; Assert 'watch: Work mode does not run, so nothing stays paused' (Wait-For { try { [IO.File]::ReadAllText("$dir\data\power.txt") -match '(?m)^paused=0' } catch { $false } })
  Start-ScheduledTask -TaskPath '\WorkMode\' -TaskName Full; $null = Wait-For { -not (Test-Path "$dir\data\power.txt") }
  [IO.File]::WriteAllText("$home_\config.ini", "emulator_folder = $emu`r`nemulator_task = \WMTest-emu`r`ndefender_skip = $emu`r`n"); Assert 'set up again without it' ((Invoke-Setup) -eq 0)
  $names = @(Get-ScheduledTask -TaskPath '\WorkMode\' | ForEach-Object TaskName | Sort-Object) -join ' '; Assert "tasks: $names" ($names -eq 'Check Failsafe Full Off On Save')
  Get-Content "$dir\engine.ini"; Assert 'the engine knows the emulator' ((Get-Content "$dir\engine.ini") -contains 'emulator_task=\WMTest-emu')
  Start-ScheduledTask -TaskPath '\WorkMode\' -TaskName Check; Assert 'dry run' (Wait-For { Test-Path "$dir\data\check.txt" })
  # Saving power. The build server has no ASUS firmware, so this is the power plan and the services.
  $plan = { (powercfg /getactivescheme) -match '([0-9a-f-]{36})' | Out-Null; $Matches[1] }; $before = & $plan; $mine = '5b1f6d0e-3c52-4a6b-9d0a-776f726b6d64'
  function Test-Power($line) { try { [IO.File]::ReadAllText("$dir\data\power.txt") -match "(?m)^$line" } catch { $false } }
  Start-ScheduledTask -TaskPath '\WorkMode\' -TaskName Save; Assert 'saving power uses its own plan' (Wait-For { (Test-Power 'note=\w') -and (& $plan) -eq $mine })
  Assert 'Defender skips the folder' (& $skips)
  Start-ScheduledTask -TaskPath '\WorkMode\' -TaskName Full; Assert 'full power brings the old plan back' (Wait-For { -not (Test-Path "$dir\data\power.txt") -and (& $plan) -eq $before })
  Assert 'Defender scans the folder again' (-not (& $skips))
  Assert 'and removes its own' (-not ((powercfg /list) -match $mine)); Start-ScheduledTask -TaskPath '\WorkMode\' -TaskName Save; $null = Wait-For { Test-Power 'note=\w' }

  Start-ScheduledTask -TaskName 'WMTest-emu'; Assert 'stand-in runs' (Wait-For { (& $dummy) -eq 1 })
  Start-ScheduledTask -TaskPath '\WorkMode\' -TaskName On; Assert 'on' (Wait-For { Get-State 'phase=on' })
  Assert 'Defender still skips it in Gaming mode' (& $skips)
  Assert 'Gaming mode has full power' ((Test-Power 'mode=game') -and (& $plan) -ne $mine)
  Start-Sleep 2; $x = Get-ScheduledTask -TaskName 'WMTest-emu'; "programs: $(& $dummy), task: $($x.State), enabled: $($x.Settings.Enabled)"; Get-CimInstance Win32_Process -Filter "Name='adb.exe'" | Format-List ProcessId, ParentProcessId, CreationDate, ExecutablePath, CommandLine, ThreadCount
  Assert 'the stand-in was stopped' ((& $dummy) -eq 0); Assert 'and stays off' ((Get-ScheduledTask -TaskName 'WMTest-emu').State -eq 'Disabled')
  Assert 'no new setup while it is on' ((Invoke-Setup) -ne 0)
  Start-ScheduledTask -TaskPath '\WorkMode\' -TaskName Off; Assert 'off' (Wait-For { Get-State 'phase=off' }); Assert 'its task is on again' ((Get-ScheduledTask -TaskName 'WMTest-emu').State -eq 'Ready')

  Start-ScheduledTask -TaskPath '\WorkMode\' -TaskName On; $null = Wait-For { Get-State 'phase=on' }
  foreach ($f in 'state.txt', 'state.txt.bak') { [IO.File]::WriteAllText("$dir\data\$f", 'garbage') }
  Start-ScheduledTask -TaskPath '\WorkMode\' -TaskName Failsafe
  Assert 'repair after a damaged state file' (Wait-For { (Test-Path "$dir\data\state.txt.damaged") -and (Get-ScheduledTask -TaskName 'WMTest-emu').State -eq 'Ready' }); Start-Sleep 2
  Remove-Item "$dir\data\state.txt.bak" -ErrorAction SilentlyContinue

  Start-ScheduledTask -TaskPath '\WorkMode\' -TaskName On; $null = Wait-For { Get-State 'phase=on' }
  $own = ((Get-Content "$dir\engine.ini") -match '^defender_skip=' -replace '^defender_skip=')[0]
  Assert 'removed while on' ((Invoke-Setup -Remove) -eq 0); Assert 'Defender scans the folder after that' ((Get-MpPreference).ExclusionPath -notcontains $own); Assert 'its task is on again after that' ((Get-ScheduledTask -TaskName 'WMTest-emu').State -eq 'Ready')
  Assert 'the old plan is back' ((& $plan) -eq $before -and -not ((powercfg /list) -match $mine))
  Assert 'nothing is left' (-not (Test-Path $dir) -and -not (Get-ScheduledTask -TaskPath '\WorkMode\' -ErrorAction SilentlyContinue))
} finally {
  foreach ($f in 'log.txt', 'failsafe.log') { if (Test-Path "$dir\data\$f") { "--- $f"; Get-Content "$dir\data\$f" } }
  Get-Process adb -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$emu\adb.exe" } | Stop-Process -Force; Unregister-ScheduledTask -TaskName 'WMTest-emu' -Confirm:$false
}
exit $script:bad
