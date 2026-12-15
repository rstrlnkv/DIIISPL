@echo off
rem Internal unsigned compilation. The caller supplies verified Git metadata.
setlocal DisableDelayedExpansion
if not defined BUILD exit /b 1
if not defined SOURCE exit /b 1
if not "%CHANNEL%"=="dev" if not "%CHANNEL%"=="stable" exit /b 1
if not defined ROSLYN_DIR exit /b 1
rem The repository root is the parent of scripts\, written once and normalised.
for %%I in ("%~dp0..") do set ROOT=%%~fI
set NETDIR=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
if not exist "%NETDIR%\mscorlib.dll" set NETDIR=%WINDIR%\Microsoft.NET\Framework\v4.0.30319
if not exist "%NETDIR%\mscorlib.dll" (
  echo Framework reference assemblies not found.
  exit /b 1
)
set WPF=%NETDIR%\WPF

if "%CHANNEL%"=="dev" (
  set DEFINE=/define:DEV
  set TASKBAR="%ROOT%\src\ExplorerTap.cs" "%ROOT%\src\TaskbarSettings.cs" "%ROOT%\src\TaskbarWatcher.cs" "%ROOT%\src\TaskbarWindow.cs"
  set DEVSRC="%ROOT%\src\LicensesWindow.cs"
  rem Licence texts of the bundled third-party components, embedded in Dev only.
  for %%F in ("%ROOT%\LICENSE" "%ROOT%\licenses\detours.txt" "%ROOT%\licenses\wil.txt" "%ROOT%\licenses\cppwinrt.txt") do if not exist %%F (
    echo Build refused: licence file %%F is missing, the Dev build embeds it.
    exit /b 1
  )
  set DEVRES=/resource:"%ROOT%\LICENSE",licenses.gpl3 /resource:"%ROOT%\licenses\detours.txt",licenses.detours /resource:"%ROOT%\licenses\wil.txt",licenses.wil /resource:"%ROOT%\licenses\cppwinrt.txt",licenses.cppwinrt
  echo === Dev build: with taskbar ===
) else (
  set DEFINE=/define:STABLE
  set TASKBAR=
  set DEVSRC=
  set DEVRES=
  echo === Stable build: without taskbar ===
)

set META=%ROOT%\scripts\BuildMetadata.exe
"%ROSLYN_DIR%\csc.exe" /nologo /target:exe /deterministic+ /codepage:65001 /out:"%META%" /r:System.Web.Extensions.dll ^
  "%ROOT%\src\AssemblyInfo.cs" "%ROOT%\src\VersionText.cs" "%ROOT%\scripts\BuildMetadata.cs"
if not "%ERRORLEVEL%"=="0" exit /b 1
"%META%" "%CHANNEL%" "%BUILD%" "%SOURCE%" "%ROOT%\src\BuildInfo.g.cs"
if not "%ERRORLEVEL%"=="0" exit /b 1

"%ROSLYN_DIR%\csc.exe" /nologo /target:winexe /optimize+ /platform:anycpu /deterministic+ /codepage:65001 %DEFINE% ^
  /out:"%ROOT%\DIIISPL.exe" ^
  /win32icon:"%ROOT%\src\DIIISPL.ico" ^
  /resource:"%ROOT%\installer\inno\Migration.ps1",WindowsDelivery.Migration ^
  /resource:"%ROOT%\CHANGELOG.ru.md",changelog.ru /resource:"%ROOT%\CHANGELOG.md",changelog.en %DEVRES% ^
  /r:System.dll /r:System.Core.dll /r:System.Xml.dll ^
  /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll ^
  /r:"%NETDIR%\System.Xaml.dll" ^
  /r:"%WPF%\WindowsBase.dll" /r:"%WPF%\PresentationCore.dll" /r:"%WPF%\PresentationFramework.dll" ^
  "%ROOT%\src\AssemblyInfo.cs" "%ROOT%\src\BuildInfo.g.cs" "%ROOT%\src\Lang.cs" "%ROOT%\src\LangFile.cs" "%ROOT%\src\Text.cs" "%ROOT%\src\Native.cs" "%ROOT%\src\Edid.cs" "%ROOT%\src\Monitors.cs" "%ROOT%\src\Layout.cs" "%ROOT%\src\Applier.cs" "%ROOT%\src\AutoSwitch.cs" "%ROOT%\src\Changelog.cs" "%ROOT%\src\VersionText.cs" ^
  "%ROOT%\src\Store.cs" "%ROOT%\src\Settings.cs" "%ROOT%\src\ApplyGate.cs" "%ROOT%\src\Updater.cs" "%ROOT%\src\ReleasePolicy.cs" "%ROOT%\src\UpdateSession.cs" "%ROOT%\src\MigrationStartup.cs" "%ROOT%\src\UpdateRecovery.cs" "%ROOT%\src\Hotkey.cs" %TASKBAR% %DEVSRC% ^
  "%ROOT%\src\Cli.cs" "%ROOT%\src\Theme.cs" "%ROOT%\src\Fluent.cs" ^
  "%ROOT%\src\MonitorCanvas.cs" "%ROOT%\src\ConfirmDialog.cs" "%ROOT%\src\Ui.cs" "%ROOT%\src\ChangelogWindow.cs" "%ROOT%\src\AboutWindow.cs" "%ROOT%\src\MainWindow.cs" "%ROOT%\src\App.cs"

if not "%ERRORLEVEL%"=="0" exit /b 1
exit /b 0
