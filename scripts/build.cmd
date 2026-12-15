@echo off
rem Build the program.
rem
rem   scripts\build.cmd        stable build
rem   scripts\build.cmd dev    Dev channel build, with taskbar settings
rem
rem Channels are separate builds, not a switch inside one: the stable build
rem has no taskbar code at all, so nothing is loaded into Explorer and the
rem styling library is not put in the package. A setting that is not in the
rem build cannot be turned on by accident.
setlocal
rem The repository root is the parent of scripts\, written once and normalised.
for %%I in ("%~dp0..") do set ROOT=%%~fI
set "CHANNEL=%~1"
setlocal EnableDelayedExpansion
if not defined CHANNEL set "CHANNEL=!DIIISPL_CHANNEL!"
if not defined CHANNEL set "CHANNEL=stable"
if /i "!CHANNEL!"=="dev" (set "CHANNEL=dev") else if /i "!CHANNEL!"=="stable" (set "CHANNEL=stable") else (
  echo Build refused: the channel must be dev or stable.
  exit /b 1
)
endlocal & set "CHANNEL=%CHANNEL%"
rem The Git count is the local number and a lower bound for a reserved build.
rem The number must be exact, so every case
rem where git cannot count this project's own full history stops the build here,
rem before BuildInfo.g.cs is written or anything is compiled. There is no fallback number.
if defined GIT_DIR (
  echo Build refused: GIT_DIR is set, git would count another repository.
  exit /b 1
)
if defined GIT_WORK_TREE (
  echo Build refused: GIT_WORK_TREE is set, git would count another repository.
  exit /b 1
)
where git >nul 2>&1 || (
  echo Build refused: git is not installed or not in PATH, the build number cannot be counted.
  exit /b 1
)
set GITC=git -C "%ROOT%"
set INSIDE=
for /f "delims=" %%I in ('%GITC% rev-parse --is-inside-work-tree 2^>nul') do set INSIDE=%%I
if not "%INSIDE%"=="true" (
  echo Build refused: this folder is not in a git repository, the build number cannot be counted.
  exit /b 1
)
rem The prefix of the repository root, the parent of scripts\, is empty only when it is
rem git's top level; it needs no path normalisation (C:/x vs C:\x, letter case).
set PREFIX=
for /f "delims=" %%I in ('%GITC% rev-parse --show-prefix 2^>nul') do set PREFIX=%%I
if defined PREFIX (
  echo Build refused: git's top level is not the repository root, the parent of scripts\, it would count another repository.
  exit /b 1
)
set SHALLOW=
for /f "delims=" %%I in ('%GITC% rev-parse --is-shallow-repository 2^>nul') do set SHALLOW=%%I
if not "%SHALLOW%"=="false" (
  echo Build refused: the repository is shallow or its depth is unknown, fetch the full history.
  exit /b 1
)
set REPLACED=
for /f "delims=" %%I in ('%GITC% for-each-ref refs/replace 2^>nul') do set REPLACED=1
if defined REPLACED (
  echo Build refused: replace refs exist, git would count a rewritten history.
  exit /b 1
)
rem The grafts path git prints is relative to the folder it ran in, or absolute.
set GRAFTS=
for /f "delims=" %%I in ('%GITC% rev-parse --git-path info/grafts 2^>nul') do set GRAFTS=%%I
pushd "%ROOT%"
if defined GRAFTS if exist "%GRAFTS%" (
  popd
  echo Build refused: a grafts file exists, git would count a rewritten history.
  exit /b 1
)
popd
set BUILD=
for /f "delims=" %%I in ('%GITC% rev-list --count HEAD 2^>nul') do set BUILD=%%I
echo %BUILD%| findstr /r /x "[0-9][0-9]*" >nul || (
  echo Build refused: git rev-list --count HEAD did not give a number, the repository has no commits.
  exit /b 1
)
set SOURCE=
for /f "delims=" %%I in ('%GITC% rev-parse --verify HEAD 2^>nul') do set SOURCE=%%I
if not defined SOURCE exit /b 1
if not defined DIIISPL_BUILD_PLAN goto metadata
rem A branch alone never selects a distribution channel. A detached checkout
rem must match the exact commit in the reservation too.
rem Git emits LF on a pipe. Read a complete line before comparing the ref.
setlocal DisableDelayedExpansion
set "BUILDREF="
for /f "delims=" %%I in ('%GITC% rev-parse --symbolic-full-name HEAD 2^>nul') do set "BUILDREF=%%I"
setlocal EnableDelayedExpansion
if not "!BUILDREF!"=="HEAD" if not "!BUILDREF!"=="refs/heads/%CHANNEL%" (
  echo Build refused: branch does not match the reserved channel.
  exit /b 1
)
endlocal
endlocal
%GITC% diff --quiet "%SOURCE%" --
if errorlevel 1 (
  echo Build refused: the reserved source has local changes.
  exit /b 1
)
:metadata
call "%ROOT%\scripts\roslyn.cmd" || exit /b 1

rem The channel is recorded next to the program, and only after a successful compile.
rem The package is built from the finished exe and used to take it on trust that
rem both share a channel: build.cmd dev, then out of habit build-msi.cmd with no
rem argument, and a "stable" package came out with a Dev program. Writing the
rem marker before compiling is no good either: a failed build would leave "dev"
rem next to a stable exe, and the check would pass a wrong pair.
> "%ROOT%\.channel" echo %CHANNEL%

call "%ROOT%\installer\sign.cmd" "%ROOT%\DIIISPL.exe" || exit /b 1

echo Done: %ROOT%\DIIISPL.exe
