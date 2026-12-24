# Tests the switching logic with a stand-in state file. Stops nothing real and leaves the desktop open. Its window is placed beside the screen.
$ErrorActionPreference='Stop' # an error must not look like a pass
$p=Split-Path $PSScriptRoot; $d="$PSScriptRoot\sim"; if(Test-Path $d){Remove-Item $d -Recurse -Force}; $null=New-Item -ItemType Directory -Force $d
$script:n=0; function Set-Phase($ph,$ok=1,$msg='x'){ $script:n++; [IO.File]::WriteAllText("$d\state.txt","phase=$ph`r`nop=op$($script:n)`r`nsince=`r`nok=$ok`r`npid=0`r`ndisabled=`r`nmessage=$msg`r`nend=1`r`n") }
Add-Type -Name U -Namespace W -MemberDefinition ('[DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(IntPtr c,string t);[DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);[DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,int m,IntPtr w,IntPtr l);[DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int RegisterWindowMessage(string s); public static bool Enter(){ return PostMessage(FindWindow(IntPtr.Zero,"WorkModeTest'+$PID+'"),0x100,(IntPtr)13,IntPtr.Zero); } public static bool Shown(){ return IsWindowVisible(FindWindow(IntPtr.Zero,"WorkModeTest'+$PID+'")); } public static bool Send(string s){ return PostMessage(FindWindow(IntPtr.Zero,"WorkModeTest'+$PID+'"),RegisterWindowMessage(s),IntPtr.Zero,IntPtr.Zero); }')
$script:bad=0; function Assert($t,$c){ if(-not $c){$script:bad++}; "$(if($c){'PASS'}else{'FAIL'}) $t" }
Set-Phase off; $a=Start-Process "$p\build\WorkMode.exe" -ArgumentList "--test `"$d`" WorkModeTest$PID" -PassThru; Start-Sleep 4
$log={ Get-Content "$d\log.txt" -Raw }
Assert 'first run: welcome shown, nothing closed' ([W.U]::Shown() -and (& $log) -match 'welcome shown' -and (& $log) -notmatch 'pretend close')
$null=[W.U]::Enter(); Start-Sleep 3; Assert 'after Start: the desktop closes' ((& $log) -match 'pretend close' -and (Test-Path "$d\welcomed"))
Assert 'opens in work mode' ([W.U]::Shown())
$r=$a.TotalProcessorTime.TotalSeconds; Start-Sleep 10; $a.Refresh(); "work mode: cpu $([math]::Round(($a.TotalProcessorTime.TotalSeconds-$r)/10/[Environment]::ProcessorCount*100,2))%, $([math]::Round($a.PrivateMemorySize64/1MB)) MB"
Set-Phase turning_on; Start-Sleep 3; Assert 'gaming turning on: hidden' (-not [W.U]::Shown())
Set-Phase on; Start-Sleep 2; Assert 'gaming on: hidden' (-not [W.U]::Shown())
Assert 'message sent' ([W.U]::Send("WorkModeTest$PID.Show")); Start-Sleep 2; Assert 'cannot open while gaming is on' (-not [W.U]::Shown())
Assert 'nothing asked yet' (-not (Test-Path "$d\requests.txt")); $null=[W.U]::Send("WorkModeTest$PID.Tray"); Start-Sleep 2; Assert 'a click on the icon turns gaming off' ((Get-Content "$d\requests.txt" -Raw) -eq "gaming off`r`n"); Remove-Item "$d\requests.txt" -ErrorAction SilentlyContinue
$r=$a.TotalProcessorTime.TotalSeconds; Start-Sleep 5; $a.Refresh(); "gaming mode: cpu $([math]::Round(($a.TotalProcessorTime.TotalSeconds-$r)/5/[Environment]::ProcessorCount*100,2))%"
Set-Phase turning_off; Start-Sleep 3; Assert 'gaming turning off: dashboard back' ([W.U]::Shown())
Assert 'no rescue too early' (-not (Test-Path "$d\requests.txt")); Start-Sleep 11; Assert 'a cut-off switch is finished, once' ((Get-Content "$d\requests.txt" -Raw) -eq "gaming off`r`n")
Set-Phase off 0 'T3 did not start'; Start-Sleep 2; Assert 'problem message shown' ((Get-Content "$d\log.txt" -Raw) -match 'T3 did not start' -and [W.U]::Shown())
[IO.File]::WriteAllText("$d\state.txt",'garbage'); Start-Sleep 2; Assert 'survives a broken state file' (-not $a.HasExited)
Set-Phase off; $null=[W.U]::Send("WorkModeTest$PID.Quit"); Start-Sleep 2; Assert 'quits' $a.HasExited
Get-Content "$d\log.txt"; exit $script:bad
