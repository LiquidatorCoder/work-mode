# Compiles Work mode into .\build. Needs no admin rights and no tools beyond .NET Framework 4, which is part of Windows.
param([string]$Version = '0.0.0', [string]$Out)
$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "The version must look like 1.2.3, not '$Version'" }
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { throw 'Work mode needs 64-bit Windows 10 or 11 with .NET Framework 4.' }
if (-not $Out) { $Out = "$PSScriptRoot\build" }; $null = New-Item -ItemType Directory -Force $out
[IO.File]::WriteAllText("$out\Version.cs", "using System.Reflection; [assembly: AssemblyTitle(`"Work mode`")] [assembly: AssemblyProduct(`"Work mode`")] [assembly: AssemblyVersion(`"$Version.0`")] [assembly: AssemblyInformationalVersion(`"$Version`")]")
& $csc /nologo /optimize+ /warnaserror+ /platform:x64 /highentropyva+ /target:winexe /r:System.Management.dll /r:Microsoft.CSharp.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "/win32icon:$PSScriptRoot\src\WorkMode.ico" "/out:$out\WorkMode.exe" "$PSScriptRoot\src\*.cs" "$out\Version.cs"
if ($LASTEXITCODE) { throw 'Compile failed' }
# The engine of Gaming mode runs with admin rights. Its version is a hash of what it is made of, so an update only asks for those rights when it changed.
$text = foreach ($f in 'src\Core.cs', 'src\Power.cs', 'engine\Engine.cs', 'engine\Saver.cs', 'gaming-mode.ps1', 'failsafe.ps1') { [IO.File]::ReadAllText("$PSScriptRoot\$f").Replace("`r", '') }
$sha = [Security.Cryptography.SHA256]::Create(); $hash = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes(-join $text))).Replace('-', '').Substring(0, 16).ToLower()
[IO.File]::WriteAllText("$out\EngineVersion.cs", "using System.Reflection; [assembly: AssemblyTitle(`"Work mode engine`")] [assembly: AssemblyProduct(`"Work mode`")] [assembly: AssemblyInformationalVersion(`"$hash`")]")
& $csc /nologo /optimize+ /warnaserror+ /platform:x64 /target:winexe /r:System.Management.dll /r:Microsoft.CSharp.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.ServiceProcess.dll "/out:$out\WorkModeEngine.exe" "$PSScriptRoot\src\Core.cs" "$PSScriptRoot\src\Power.cs" "$PSScriptRoot\engine\*.cs" "$out\EngineVersion.cs"
if ($LASTEXITCODE) { throw 'Compile failed' }
"Built $out\WorkMode.exe ($Version)"
