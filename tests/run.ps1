# Builds Work mode and runs every test that touches nothing real.
$ErrorActionPreference = 'Stop'; $p = Split-Path $PSScriptRoot; $failed = @()
& "$p\build.ps1"
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"; $src = Get-ChildItem "$p\src\*.cs" | ForEach-Object FullName
& "$p\build.ps1" 1.0.0 "$p\build\v1"; & "$p\build.ps1" 1.0.1 "$p\build\v2" # for UpdateTest
foreach ($t in 'ConfigTest', 'EmuTest', 'GuardTest', 'PaintTest', 'UpdateTest', 'OnTopTest') {
  & $csc /nologo /platform:x64 /main:$t /r:System.Management.dll /r:Microsoft.CSharp.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "/out:$p\build\$t.exe" $src "$p\tests\$t.cs"; if ($LASTEXITCODE) { throw "$t does not compile" }
}
& $csc /nologo /platform:x64 /main:EngineTest /r:System.Management.dll /r:Microsoft.CSharp.dll /r:System.ServiceProcess.dll "/out:$p\build\EngineTest.exe" "$p\src\Core.cs" "$p\src\Power.cs" "$p\src\Saving.cs" "$p\src\Gaming.cs" "$p\src\Config.cs" "$p\src\Look.cs" "$p\engine\Engine.cs" "$p\engine\Saver.cs" "$p\tests\EngineTest.cs"; if ($LASTEXITCODE) { throw 'EngineTest does not compile' }
# These mostly wait, so they run side by side. The install test builds again, so it comes last.
$runs = foreach ($t in 'ConfigTest', 'EmuTest', 'GuardTest', 'PaintTest', 'EngineTest', 'UpdateTest', 'switching') {
  $file, $arg = if ($t -eq 'switching') { 'powershell.exe', "-NoProfile -ExecutionPolicy Bypass -File `"$p\tests\switching.ps1`"" } else { "$p\build\$t.exe", "`"$p\tests\emu\$t`"" }
  $x = Start-Process $file $arg -NoNewWindow -PassThru -RedirectStandardOutput "$p\build\$t.log"; $null = $x.Handle; [pscustomobject]@{ Name = $t; Process = $x }
}
foreach ($x in $runs) { $x.Process.WaitForExit(); "--- $($x.Name)"; Get-Content "$p\build\$($x.Name).log"; if ($x.Process.ExitCode) { $failed += $x.Name } }
if (Test-Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\WorkMode') { '--- install: skipped, Work mode is installed here' }
else { '--- install'; powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$p\tests\install.ps1"; if ($LASTEXITCODE) { $failed += 'install' } }
if ($env:CI) { '--- OnTopTest'; & "$p\build\OnTopTest.exe"; if ($LASTEXITCODE) { $failed += 'OnTopTest' } }
else { '--- OnTopTest: skipped, it takes the keyboard. Run build\OnTopTest.exe yourself' }
if ($env:CI) { '--- gaming'; powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$p\tests\gaming.ps1"; if ($LASTEXITCODE) { $failed += 'gaming' } }
else { '--- gaming: skipped, it sets up the real scheduled tasks and runs only on the build server' }
if ($failed) { "FAILED: $($failed -join ', ')"; exit 1 }; 'All passed'
