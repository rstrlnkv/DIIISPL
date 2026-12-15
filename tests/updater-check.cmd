@echo off
rem Run the version and GitHub feed checks with synthetic data only.
setlocal
set NETDIR=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
if not exist "%NETDIR%\csc.exe" set NETDIR=%WINDIR%\Microsoft.NET\Framework\v4.0.30319
if not exist "%NETDIR%\csc.exe" (
  echo C# compiler of .NET Framework not found.
  exit /b 1
)

"%NETDIR%\csc.exe" /nologo /target:exe /codepage:65001 ^
  /out:"%~dp0updater-check.exe" ^
  /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll ^
  "%~dp0..\src\VersionText.cs" "%~dp0..\src\Updater.cs" "%~dp0..\src\ReleasePolicy.cs" "%~dp0..\src\UpdateSession.cs" "%~dp0..\src\MigrationStartup.cs" "%~dp0..\src\UpdateRecovery.cs" "%~dp0..\src\Native.cs" ^
  "%~dp0..\src\Settings.cs" "%~dp0..\src\Lang.cs" "%~dp0..\src\LangFile.cs" ^
  "%~dp0..\src\Text.cs" "%~dp0..\src\Changelog.cs" "%~dp0UpdaterCheck.cs"
if errorlevel 1 exit /b 1

"%~dp0updater-check.exe"
set RC=%ERRORLEVEL%
del "%~dp0updater-check.exe"
exit /b %RC%
