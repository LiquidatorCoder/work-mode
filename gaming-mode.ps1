# Sets up Gaming mode: the part of Work mode that stops the coding tools for a game and starts them again. Asks for admin rights once.
# Run it again after changing config.ini. It switches nothing. "-Remove" takes it away and starts the tools again if they are stopped.
param([switch]$Remove, [switch]$Elevated, [string]$User, [string]$From)
$ErrorActionPreference = 'Stop'
$dir = "$env:ProgramFiles\WorkMode"; $engine = "$dir\WorkModeEngine.exe"; $state = "$dir\data\state.txt"; $folder = '\WorkMode\'
$me = [Security.Principal.WindowsIdentity]::GetCurrent()
$admin = ([Security.Principal.WindowsPrincipal]$me).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

if (-not $Elevated) {
  $code = 1; $work = Join-Path ([IO.Path]::GetTempPath()) "WorkMode-$([guid]::NewGuid().ToString('N'))"; $null = New-Item -ItemType Directory $work
  try {
    $more = '-Remove'
    if (-not $Remove) {
      # Beside this file when Work mode is installed, in "build" inside the source.
      $bin = @($PSScriptRoot, "$PSScriptRoot\build" | Where-Object { (Test-Path "$_\WorkMode.exe") -and (Test-Path "$_\WorkModeEngine.exe") })[0]
      if (-not $bin) { throw 'WorkModeEngine.exe is missing. Run build.ps1 or install.ps1 first.' }
      Copy-Item "$bin\WorkModeEngine.exe", "$PSScriptRoot\failsafe.ps1" $work
      Start-Process "$bin\WorkMode.exe" "--engine-config `"$work\engine.ini`"" -Wait # looks up what this PC has, as this user
      if (-not (Test-Path "$work\engine.ini")) { throw 'The settings could not be written.' }
      $more = ''
    }
    $list = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Elevated -User $($me.User.Value) -From `"$work`" $more"
    if ($admin) { $p = Start-Process powershell.exe -WindowStyle Hidden -Wait -PassThru -ArgumentList $list }
    else { 'Windows asks for admin rights once.'; $p = Start-Process powershell.exe -Verb RunAs -WindowStyle Hidden -Wait -PassThru -ArgumentList $list }
    Get-Content "$work\setup.log" -ErrorAction SilentlyContinue; $code = $p.ExitCode
  } catch { Write-Warning "Gaming mode: $($_.Exception.Message)" }
  finally { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
  exit $code
}

# ---------------------------------------------------------------- the part with admin rights

$env:PSModulePath = "$PSHOME\Modules" # never load modules from the user's own folders
function Write-Line($t) { $t | Out-File -Append -Encoding utf8 "$From\setup.log" }
function Get-Phase {
  if (-not (Test-Path $state)) { return 'off' }
  foreach ($f in $state, "$state.bak") {
    $t = Get-Content $f -Raw -ErrorAction SilentlyContinue
    if ($t -match '(?m)^end=' -and $t -match '(?m)^phase=(off|on|turning_on|turning_off)\s*$') { return $Matches[1] }
  }
  'damaged'
}
function Get-Tasks { (Get-Content "$dir\engine.ini") | Where-Object { $_ -match '^\w+_task=\s*(\S.*)$' } | ForEach-Object { $Matches[1].Trim() } }
try {
  if (-not $admin) { throw 'There are no admin rights.' }
  if ($me.User.Value -ne $User) { throw 'Approve this with your own account. It must be an administrator.' }
  Set-Location "$env:SystemRoot"
  for ($i = 0; (Get-Process WorkModeEngine -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $engine }) -and $i -lt 200; $i++) { Start-Sleep 1 } # a running switch finishes first
  $svc = New-Object -ComObject Schedule.Service; $svc.Connect()

  if ($Remove) {
    if ((Get-Phase) -ne 'off' -and (Test-Path $engine)) {
      $p = Start-Process $engine off -Wait -PassThru; if ($p.ExitCode) { Write-Line "Starting your tools reported a problem (exit $($p.ExitCode))." }
      $phase = Get-Phase
      if ($phase -eq 'damaged') { foreach ($t in Get-Tasks) { try { $x = $svc.GetFolder('\').GetTask($t) } catch { continue }; try { $x.Enabled = $true } catch { throw "This task could not be turned on again: $t. Nothing was removed." } } }
      elseif ($phase -ne 'off') { throw 'Gaming mode could not be turned off. Nothing was removed.' }
    }
    $left = if (Test-Path $state) { Get-Content $state | Where-Object { $_ -match '^disabled=\s*\S' } | ForEach-Object { ($_ -split '=', 2)[1].Trim() } }
    if ($left -and (Get-Phase) -eq 'off') { throw "These tasks could not be turned on again: $left. Nothing was removed." }
    # The graphics card, the services and the power plan go back to how they were.
    try { $svc.GetFolder('\WorkMode').DeleteTask('Save', 0) } catch { } # Work mode may still be open and must not start it again
    if ((Test-Path "$dir\data\power.txt") -and (Test-Path $engine)) { $p = Start-Process $engine full -Wait -PassThru; if ($p.ExitCode) { throw 'The graphics card or Windows Defender could not be put back. Restart the PC and try again. Nothing was removed.' } }
    Get-ScheduledTask -TaskPath $folder -ErrorAction SilentlyContinue | Unregister-ScheduledTask -Confirm:$false
    try { $svc.GetFolder('\').DeleteFolder('WorkMode', 0) } catch { }
    if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
    Write-Line 'Gaming mode was removed.'; exit 0
  }

  $phase = Get-Phase
  if ($phase -eq 'damaged') { throw 'The state file is damaged. Right-click the Work mode icon next to the clock and choose Repair, then run this again.' }
  if ($phase -ne 'off') { throw 'Turn Gaming mode off first, then run this again.' }

  # Normal programs can only read in Program Files, so they cannot change what runs with admin rights.
  $null = New-Item -ItemType Directory -Force $dir, "$dir\data"
  Copy-Item -Force "$From\WorkModeEngine.exe", "$From\failsafe.ps1", "$From\engine.ini" $dir
  $pause = (Get-Content "$dir\engine.ini") -contains 'defender_pause=1'
  # The setting was taken out while Defender is paused: turn it on before the task that watches over it goes.
  if (-not $pause -and (Test-Path "$dir\data\power.txt")) { $p = Start-Process $engine watch -Wait -PassThru; if ($p.ExitCode) { throw 'Windows Defender could not be turned on again. Turn on real-time protection in Windows Security, then run this again.' } }

  $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Minutes 10) -Priority 4
  $who = New-ScheduledTaskPrincipal -UserId $me.Name -LogonType S4U -RunLevel Highest
  $tasks = @{ Failsafe = New-ScheduledTaskAction -Execute "$PSHOME\powershell.exe" -Argument "-NoProfile -ExecutionPolicy Bypass -File `"$dir\failsafe.ps1`"" }
  foreach ($n in 'On', 'Off', 'Save', 'Full', 'Check') { $tasks[$n] = New-ScheduledTaskAction -Execute $engine -Argument $n.ToLower() }
  if ($pause) { $tasks['Watch'] = New-ScheduledTaskAction -Execute $engine -Argument 'watch' } else { try { $svc.GetFolder('\WorkMode').DeleteTask('Watch', 0) } catch { } }
  foreach ($n in $tasks.Keys) {
    # Turns Defender on again when Work mode did not get to it: after a crash, a forced sign-out or a restart.
    $when = if ($n -eq 'Watch') { @{ Trigger = @((New-ScheduledTaskTrigger -AtStartup), (New-ScheduledTaskTrigger -Once -At (Get-Date) -RepetitionInterval (New-TimeSpan -Minutes 5))) } } else { @{} }
    $null = Register-ScheduledTask -Force -TaskPath $folder -TaskName $n -Action $tasks[$n] -Principal $who -Settings $settings @when
    # This user may start the task without being asked, but not change it.
    $svc.GetFolder('\WorkMode').GetTask($n).SetSecurityDescriptor("O:BAG:BAD:P(A;;FA;;;BA)(A;;FA;;;SY)(A;;GRGX;;;$User)", 0)
  }
  Write-Line 'Gaming mode is set up. It stops:'
  $stops = @(Get-Content "$dir\engine.ini" | Where-Object { $_ -match '^(t3_task|linux_distro|emulator_folder)=.' } | ForEach-Object { "  $($_ -replace '^t3_task=', 'T3 Code, task ' -replace '^linux_distro=', 'Linux, ' -replace '^emulator_folder=', 'Android emulator, ')" })
  if ($stops) { $stops | ForEach-Object { Write-Line $_ } } else { Write-Line '  nothing. No tools were found that it could stop.' }
  $skip = @(Get-Content "$dir\engine.ini" | Where-Object { $_ -match '^defender_skip=.' } | ForEach-Object { ($_ -split '=', 2)[1] -split ';' })
  if ($skip) { Write-Line 'While Work mode or Gaming mode is on, Windows Defender does not scan:'; $skip | ForEach-Object { Write-Line "  $_" } }
  if ($pause) {
    Write-Line 'While Work mode is on, Windows Defender does not scan new files anywhere on this PC (defender_pause).'
    if ((Get-MpComputerStatus -ErrorAction SilentlyContinue).IsTamperProtected) { Write-Line 'Not yet: Tamper Protection is on. Only you can turn it off, in Windows Security.' }
  }
  exit 0
} catch { Write-Line "Gaming mode: $($_.Exception.Message)"; exit 1 }
