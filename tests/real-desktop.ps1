# Closes and reopens the real desktop. Does not touch Gaming mode or the emulator. A separate timer reopens the desktop after 100 s in any case.
$exe="$env:LOCALAPPDATA\WorkMode\WorkMode.exe"
Add-Type -Name D -Namespace W -MemberDefinition '[DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string c,IntPtr t); public static bool Desk(){ return FindWindow("Shell_TrayWnd",IntPtr.Zero)!=IntPtr.Zero; }'
function Wait-Desk($want,$s){ for($i=0;$i -lt $s*4;$i++){ if([W.D]::Desk() -eq $want){return $true}; Start-Sleep -Milliseconds 250 }; $false }
function Get-Shell { $n='explorer','StartMenuExperienceHost','SearchHost','ShellExperienceHost','TextInputHost'; $w=Get-CimInstance Win32_PerfRawData_PerfProc_Process; $x=$w|Where-Object{($_.Name -replace '#\d+$','') -in $n}; "$(($x|ForEach-Object Name) -join ',') = $([math]::Round(($x|Measure-Object WorkingSetPrivate -Sum).Sum/1MB)) MB; free $([math]::Round((Get-Counter '\Memory\Available MBytes').CounterSamples[0].CookedValue)) MB" }
$net=Start-Process powershell.exe -WindowStyle Hidden -PassThru -ArgumentList '-NoProfile -Command "Start-Sleep 100; Add-Type -Name D -Namespace W -MemberDefinition ''[DllImport(\"user32.dll\",CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string c,IntPtr t);''; if([W.D]::FindWindow(\"Shell_TrayWnd\",0) -eq 0){Start-Process explorer.exe}"'
"before: $(Get-Shell)"
Start-Process explorer.exe $exe   # started by the desktop, not by this script
"closed: $(Wait-Desk $false 15)"; Start-Sleep 8; "still closed: $(-not [W.D]::Desk())"; "work mode: $(Get-Shell)"
"dashboard processes: " + ((Get-Process WorkMode|ForEach-Object{"$([math]::Round($_.PrivateMemorySize64/1MB)) MB"}) -join ', ')
Add-Type -AssemblyName System.Drawing,System.Windows.Forms; Start-Sleep 3
$b=New-Object Drawing.Bitmap 1920,1080; $g=[Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0,0,0,0,$b.Size); $b.Save("$(Split-Path $PSScriptRoot)\shots\live.png")
Start-Process explorer.exe "/separate,`"$env:USERPROFILE`""; Start-Sleep 4
Add-Type -Name C -Namespace W -MemberDefinition '[DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string c,IntPtr t); [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,int m,IntPtr w,IntPtr l); public static bool Has(){ return FindWindow("CabinetWClass",IntPtr.Zero)!=IntPtr.Zero; } public static void Close(){ PostMessage(FindWindow("CabinetWClass",IntPtr.Zero),16,IntPtr.Zero,IntPtr.Zero); }'
"files window opened: $([W.C]::Has()), desktop stayed closed: $(-not [W.D]::Desk())"; [W.C]::Close(); Start-Sleep 1
$main=Get-CimInstance Win32_Process -Filter "Name='WorkMode.exe'"|Where-Object CommandLine -notlike '*--guard*'
Stop-Process -Id $main.ProcessId -Force; "crash simulated: desktop back = $(Wait-Desk $true 15)"; Start-Sleep 3
"after: $(Get-Shell)"; "gamepad icon app running: $([bool](Get-Process GamingMode -ErrorAction SilentlyContinue)); work mode left: $([bool](Get-Process WorkMode -ErrorAction SilentlyContinue))"
Stop-Process $net -ErrorAction SilentlyContinue; Get-Content "$env:LOCALAPPDATA\WorkMode\log.txt" -Tail 10
