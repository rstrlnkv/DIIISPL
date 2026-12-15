@echo off
rem Use only the pinned net472 toolset, including its response file and dependencies.
rem Keep the package in memory between verification and extraction.
setlocal DisableDelayedExpansion
set "ERRORLEVEL="
set "RECIPE=%~dp0compile-managed.cmd"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -Command ^
  "$ErrorActionPreference='Stop'; Add-Type -AssemblyName System.IO.Compression.FileSystem; Add-Type -AssemblyName System.IO.Compression;" ^
  "$url='https://api.nuget.org/v3-flatcontainer/microsoft.net.compilers.toolset/5.0.0/microsoft.net.compilers.toolset.5.0.0.nupkg';" ^
  "if ($env:DIIISPL_ROSLYN_PACKAGE) { $bytes=[IO.File]::ReadAllBytes($env:DIIISPL_ROSLYN_PACKAGE) } else { $bytes=(New-Object Net.WebClient).DownloadData($url) };" ^
  "$hash=[BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash($bytes)).Replace('-','');" ^
  "if ($hash -cne 'E3F0207E7A8CAF2CF79AD8F276EB20B2B880B3A7BB0E8AD27B4D3183D0A81627') { throw 'Roslyn package SHA-256 mismatch' };" ^
  "$zip=[IO.Compression.ZipArchive]::new([IO.MemoryStream]::new($bytes));" ^
  "$dir=Join-Path ([IO.Path]::GetTempPath()) ('diiispl-roslyn-'+[guid]::NewGuid().ToString('N'));" ^
  "$null=New-Item -ItemType Directory -Path $dir; $files=New-Object Collections.ArrayList;" ^
  "try {" ^
  "  foreach ($e in $zip.Entries) {" ^
  "    if ($e.FullName -cmatch '^tasks/net472/([A-Za-z0-9_.-]+[.](dll|exe|config|rsp))$') {" ^
  "      $file=Join-Path $dir $Matches[1]; [IO.Compression.ZipFileExtensions]::ExtractToFile($e,$file); [void]$files.Add($file)" ^
  "    }" ^
  "  };" ^
  "  $env:ROSLYN_DIR=$dir; & $env:RECIPE; if ($LASTEXITCODE -ne 0) { throw 'Managed compilation failed' }" ^
  "} finally {" ^
  "  $zip.Dispose(); foreach ($file in $files) { [IO.File]::Delete($file) }; [IO.Directory]::Delete($dir)" ^
  "}"
if not "%ERRORLEVEL%"=="0" exit /b 1
exit /b 0
