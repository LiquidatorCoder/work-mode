# Installs Work mode for this user. Run again to update.
#   irm https://github.com/LiquidatorCoder/work-mode/releases/latest/download/install.ps1 | iex
# Inside a copy of the source it builds and installs that copy instead of downloading.
& {
  param([string]$Source)
  $ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
  $release = 'https://github.com/LiquidatorCoder/work-mode/releases/latest/download'
  $dir = "$env:LOCALAPPDATA\WorkMode"; $exe = "$dir\WorkMode.exe"; $temp = $null
  if (-not [Environment]::Is64BitOperatingSystem -or [Environment]::OSVersion.Version.Major -lt 10) { throw 'Work mode needs 64-bit Windows 10 or 11.' }
  try {
    if ($Source -and (Test-Path "$Source\build.ps1")) {
      & "$Source\build.ps1"; $new = "$Source\build\WorkMode.exe"; $scripts = $Source
    } else {
      [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
      $temp = Join-Path ([IO.Path]::GetTempPath()) "WorkMode-$([guid]::NewGuid().ToString('N'))"; $null = New-Item -ItemType Directory $temp
      'Downloading Work mode...'
      Invoke-WebRequest "$release/WorkMode.zip" -OutFile "$temp\WorkMode.zip" -UseBasicParsing
      Invoke-WebRequest "$release/WorkMode.zip.sha256" -OutFile "$temp\WorkMode.zip.sha256" -UseBasicParsing
      $want = ((Get-Content "$temp\WorkMode.zip.sha256" -Raw).Trim() -split '\s+')[0]
      if ((Get-FileHash "$temp\WorkMode.zip" -Algorithm SHA256).Hash -ne $want) { throw 'The download is damaged. Nothing was installed. Please try again.' }
      Expand-Archive "$temp\WorkMode.zip" "$temp\files"; $new = "$temp\files\WorkMode.exe"; $scripts = "$temp\files"
    }

    # Only the installed copy is closed, never one that runs from another folder.
    $running = { @(Get-Process WorkMode -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }) }
    $wasOpen = @(& $running).Count -gt 0
    if ($wasOpen) {
      Start-Process $exe '--quit' -Wait
      for ($i = 0; $i -lt 80 -and @(& $running).Count; $i++) { Start-Sleep -Milliseconds 500 }
      if (@(& $running).Count) { throw 'Work mode is still open. Quit it from its icon in the taskbar, then run this again.' }
    }
    $null = New-Item -ItemType Directory -Force $dir
    Copy-Item -Force $new $exe; Copy-Item -Force "$(Split-Path $new)\WorkModeEngine.exe" $dir
    Copy-Item -Force "$scripts\uninstall.ps1", "$scripts\allow-emulator-task.ps1", "$scripts\gaming-mode.ps1", "$scripts\failsafe.ps1" $dir

    $l = (New-Object -ComObject WScript.Shell).CreateShortcut("$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Work mode.lnk")
    $l.TargetPath = $exe; $l.WorkingDirectory = $dir; $l.Description = 'A full-screen dashboard in place of the desktop'; $l.Save()
    $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\WorkMode'; $null = New-Item -Force $key
    $version = (Get-Item $exe).VersionInfo.ProductVersion
    $values = @{ DisplayName = 'Work mode'; DisplayVersion = $version; Publisher = 'LiquidatorCoder'; DisplayIcon = $exe; InstallLocation = $dir
      UninstallString = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$dir\uninstall.ps1`"" }
    foreach ($n in $values.Keys) { $null = New-ItemProperty $key $n -Value $values[$n] -PropertyType String }
    foreach ($n in 'NoModify', 'NoRepair') { $null = New-ItemProperty $key $n -Value 1 -PropertyType DWord }
    $null = New-ItemProperty $key EstimatedSize -Value ([int]((Get-Item $exe).Length / 1KB)) -PropertyType DWord

    # Only for people who start the emulator with their own scheduled task.
    if ((Test-Path "$dir\config.ini") -and (Select-String -Quiet '^\s*emulator_task\s*=\s*\S' "$dir\config.ini")) {
      powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$dir\allow-emulator-task.ps1"
    }
    # Gaming mode is only updated when it was set up from this folder before and has changed.
    $engine = "$env:ProgramFiles\WorkMode"
    if ((Test-Path "$engine\engine.ini") -and (Get-Content "$engine\engine.ini") -contains "keep=$dir" -and (Get-Item "$engine\WorkModeEngine.exe").VersionInfo.ProductVersion -ne (Get-Item "$dir\WorkModeEngine.exe").VersionInfo.ProductVersion) {
      powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$dir\gaming-mode.ps1"
      if ($LASTEXITCODE) { Write-Warning "Gaming mode still has its old version. To update it, run $dir\gaming-mode.ps1" }
    }
    "Work mode $version is installed. Open it from the Start menu."
    if ($wasOpen) { Start-Process explorer.exe $exe } # opened by the desktop, so it does not end together with this window
  } finally { if ($temp) { Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue } }
} $PSScriptRoot
