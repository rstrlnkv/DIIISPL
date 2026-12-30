# How DIIISPL works and how to build it

Everything you need if you rebuild the program or want to understand why it behaves the way
it does. What a user needs is in [README.md](README.md) and [MANUAL.md](MANUAL.md).

- [How a layout is applied](#how-a-layout-is-applied)
- [The taskbar from the inside](#the-taskbar-from-the-inside)
- [What was verified](#what-was-verified)
- [Building](#building)
- [Installer and signing](#installer-and-signing)
- [Release](#release)

## How a layout is applied

First the program checks whether this layout is already in place: whether the set of monitors,
resolutions, refresh rates, rotations, duplication, primary monitor and relative positions all
match. If everything matches, the displays are not touched at all. This is not an optimisation
but a necessity: every `SetDisplayConfig` call renegotiates the output, the screen blinks, and
on an HDR monitor there is also a visible jump in brightness. Pressing the hotkey of a profile
that is already applied must be harmless.

If the layout differs, the program does not ask Windows to "recall the saved configuration".
It builds the CCD path and mode arrays itself (`DISPLAYCONFIG_PATH_INFO` /
`DISPLAYCONFIG_MODE_INFO`) and passes them to `SetDisplayConfig`:

1. It finds the current outputs for the profile's monitors by EDID.
2. It hands out source ids to groups: one group = one desktop, duplication = several outputs
   on one source id.
3. It builds source modes with coordinates and normalises the positions so that the primary
   monitor sits at (0,0), as Windows requires.
4. It applies strictly, without the flag that lets Windows silently rewrite the request. If
   the strict attempt is rejected, the requirements are relaxed step by step (mode
   enumeration, then the refresh rate left to the driver).
5. It checks the result against the request: whether everything came on, in the right modes,
   whether duplication formed. If something is missing, it retries and, if needed, wakes the
   outputs with the standard topology.
6. After the layout changes, it sets HDR.

**About duplication.** An output that is part of a duplicate gets a different `target id` from
the driver: the Q80A TV gets `16781568` instead of the usual `4352`. A pair of "ordinary"
identifiers does not exist at all, so a hand-built configuration loses the second screen even
though `SetDisplayConfig` reports success. The program accounts for this: if the duplicate is
not built yet, Windows builds it first, and the exact layout is laid over it afterwards, using
the identifiers that are valid in duplication.

## The taskbar from the inside

From the outside the Windows 11 taskbar cannot be styled: its background is drawn by its own
XAML tree, and the old accent policy (`SetWindowCompositionAttribute`) does not reach it. This
was verified by measurement: the colour of the bar does not change in any mode, although the
call returns success, and this holds even if the effect is applied to all ten child windows of
the taskbar, including `Windows.UI.Composition.DesktopWindowContentBridge`.

So DIIISPL carries over the **ExplorerTAP** component from
[TranslucentTB](https://github.com/TranslucentTB/TranslucentTB) (© Charles Milette
and contributors, GPLv3): a small library, `DIIISPL.ExplorerTAP.dll`, is loaded into Explorer,
reaches the taskbar tree from inside and publishes a COM styling service, and DIIISPL calls its
methods. No separate program is needed: it is one process.

The library exists only in Dev builds, both in the program and in the package. The Stable
build has none of it: no settings screen, no taskbar code, no library, and nothing is loaded
into Explorer.

When the profile changes, the connection to the service and the memory of what was applied are
reset: the taskbars are recreated, the old windows are gone, and everything remembered about
them becomes false.

### What Windows 11 throws at you along the way

Three things that are easy to get wrong and that are handled here (each one broke things
silently, with no error in the log):

- **The taskbar cannot be found by enumerating windows.** While Start, search or task view is
  open, shell windows are created and destroyed quickly, `EnumWindows` breaks off halfway, and
  the taskbar does not make it into the list at all, in exactly the states the whole thing was
  built for. So taskbars are looked up by class directly, with `FindWindowEx`.
- **Start cannot be recognised by the focused window.** On current builds it hands focus to the
  `SearchHost` window, so by focus Start and search are indistinguishable. An open Start is a
  visible `StartMenuExperienceHost` window across the full width of the screen; search on its
  own is a `SearchHost` window with no Start above it.
- **Task view is not a `CoreWindow`.** It is an Explorer window of class
  `XamlExplorerHostIslandWindow`.

To see what the program sees right now and which look follows from it:

```bash
DIIISPL.exe /taskbar-state "Movies"
```

## What was verified

The repository holds an automatic test of 30 schemes that builds a configuration, applies it
and compares the actual state of the displays with the requested one, including positions,
refresh rates, rotations, the composition of duplication groups and HDR. The last run on a
"two monitors + TV" setup: **30 of 30**. The report itself stays on the machine where the run
took place, `tests\selftest-log.txt`; it is not committed to the repository.

What is covered: each screen on its own; all pairs extended and all pairs duplicated; three
extended, a duplicated pair with a third alongside in all combinations, all three duplicated;
vertical stack, corner, a screen to the left of the primary (negative coordinates), primary in
the middle; reduced resolution, mixed refresh rates, rotation by 90° and 270°; each screen as
the primary; HDR on and off, HDR on three screens at once and HDR refused in a duplicate;
re-applying the same profile and a profile that refers to a monitor that is not connected.

The taskbar was verified differently, by sampling colours from the screen: each look was
applied and a pixel of the taskbar itself was measured, and each state was reproduced for real
(a window, maximised, Start, search, task view) and painted its own colour. Six states of seven
matched; the seventh, battery saver, cannot be reproduced on a desktop machine, which has no
battery.

## Building

To build Stable locally:

```
scripts\build.cmd stable
```

Use a full Git checkout on Windows 11 with .NET Framework 4.8. The build obtains
Roslyn 5.0.0 from NuGet through `scripts\roslyn.cmd` and verifies the package SHA-256.
For an offline compiler source, set `DIIISPL_ROSLYN_PACKAGE` to a local copy of that
same package. The build checks its digest too.

Both `scripts/build.cmd` and `installer/build-msi.cmd` use the first argument as the
channel. With no argument or an empty one, they use `DIIISPL_CHANNEL`. If that variable
is also unset or empty, they default to Stable. Both scripts reject any channel other
than `stable` or `dev` (case-insensitive).

To include taskbar settings and the `/taskbar` commands, build Dev:

```
scripts\build.cmd dev
```

The taskbar styling library is built separately. It is not in the repository (binaries are not
committed), so after cloning build it once (or take the ready one from a release); there is no
need to rebuild it during later work:

```
native\build-native.cmd
```

This one does need Visual Studio Build Tools with the "Desktop development with C++" workload
and the Windows SDK; the rest, the NuGet packages and vcpkg dependencies (detours, wil), the
script fetches itself. It puts intermediate files in `%TEMP%\diiispl-native`: the C++/WinRT
headers easily overstep the 260-character path limit when built in place.

The program icon is in the repository ready-made (`src/DIIISPL.ico`, nine sizes from 16 to
256), but it was not drawn in an editor: it is built by code, so it can be adjusted without
opening a graphics editor and without guessing what it was made with.

The large sizes are done in the Fluent style: layers with a soft shadow, a diagonal gradient,
a highlight along the top edge and a muted glare, with one light for the whole mark, falling
from the top left. The small ones are drawn differently, as a flat silhouette: at 16 pixels
the shadow and glare turn into mud. Windows itself does the same: its icons have separate
artwork for small sizes rather than a scaled-down large one.

```
tools\make-icon.cmd
```

The script can be given a path to a PNG, and then it also lays out a sheet with all sizes on
light and dark backgrounds, including the small ones close up.

The automatic test is separate:

```
tests\run-tests.cmd
```

It really switches the monitors about forty times, takes roughly five minutes and writes a
report to `tests\selftest-log.txt`. Before starting it asks for consent: type the answer it
prompts for ("да", Russian for "yes") or pass `--yes` straight away. The schemes are designed
for the author's three specific monitors: without them the run refuses to start. Individual
checks go by number: `run-tests.cmd 21 26`.

Sources: `src/Native.cs` (WinAPI), `src/Edid.cs` (EDID parsing), `src/Monitors.cs` (monitor
identification and modes), `src/Layout.cs` (profile), `src/Applier.cs` (configuration building
and HDR), `src/AutoSwitch.cs` (profile choice by the set of screens), `src/Store.cs` (files),
`src/Hotkey.cs` (shortcuts), `src/Theme.cs` + `src/Fluent.cs` (styling), `src/MonitorCanvas.cs`
(canvas), `src/MainWindow.cs` (window), `src/ConfirmDialog.cs` (questions), `src/App.cs` (tray,
hotkeys, autostart, watching the set of screens), `src/Cli.cs` (command line).

Taskbar: `src/TaskbarSettings.cs` (states and looks in the profile), `src/TaskbarWatcher.cs`
(what happens on the screens and which look follows from it), `src/TaskbarWindow.cs` (settings
screen), `src/ExplorerTap.cs` (calls to the styling service), `native/` (the library itself,
C++).

Shared by the windows: `src/Ui.cs`, the cards, settings rows and headings the screens are made
of, so that they look alike by design and not by coincidence; `src/AboutWindow.cs`, "About".

Icon: `tools/MakeIcon.cs` draws it and writes the `.ico`. The ready `src/DIIISPL.ico` is in the
program as a single copy, a Win32 resource; Explorer, the taskbar and Alt+Tab show it, and the
tray icon is taken from the same place, with the required size specified.

## Installer and signing

Choose the command that matches the application you just built.

| Channel | Package command |
| --- | --- |
| Stable | `installer\build-msi.cmd stable` |
| Dev | `installer\build-msi.cmd dev` |

The script fetches the WiX toolset itself; it does not have to be installed on the system. Of
the ready-made files it needs `DIIISPL.exe` built for **the same channel**, otherwise the
package build refuses to run. The Dev package also needs `DIIISPL.ExplorerTAP.dll`, that is,
`native\build-native.cmd`.

The installer windows use their own images instead of the standard ones from the WiX set: the
banner at the top and the dark side panel of the welcome page are drawn by code
(`installer\MakeArt.cs`) in the same colours as the program icon, and the window font is
Segoe UI instead of Tahoma. The mark on the banner is pushed to the right edge not for looks:
the installer stretches the description under the title almost up to it, and a larger mark
ended up right on top of the text.

### Signing

The installer build stages copies of the application and, for Dev, the styling library
in `installer/obj/stage` so signing can leave the original binaries in place.
[sign.cmd](installer/sign.cmd) can skip signing when no certificate is selected
or the Windows SDK signing tool is unavailable. It requests a timestamp when
it signs. A successful build alone does not establish that the package is signed.

## Release

### Tag validation

On a push of a tag matching `v*`, [release.yml](.github/workflows/release.yml) checks out
the tagged source and runs [validate-release-tag.ps1](scripts/validate-release-tag.ps1)
with read-only repository permissions. It does not build, sign, upload or publish anything.

The validator accepts `vX.Y.Z` for Stable and either `vX.Y.Z-dev.N` or `vX.Y.Z-alpha.N`
for Dev. It rejects Beta tags. Numeric components have no leading zeros, and `N` starts
at 1. Acceptance by the validator alone does not establish compatibility with installed
updaters.

- The validator reads [AssemblyInfo.cs](src/AssemblyInfo.cs) as text without evaluating
  preprocessor directives. It expects exactly one string literal for each version
  attribute. `AssemblyVersion` and `AssemblyFileVersion` must each have four numeric
  components starting with `X.Y.Z`.
- For `AssemblyInformationalVersion`, the validator matches the literal in the `#else`
  branch against the full tag without the leading `v`, including any suffix. At compile
  time, the `STABLE` branch uses the expression `DIIISPL.BuildInfo.BaseVersion`, which
  does not count as a second literal.
- In [CHANGELOG.md](CHANGELOG.md) and [CHANGELOG.ru.md](CHANGELOG.ru.md), the first two
  level-two headings must be `## [Unreleased]` and `## [version] - YYYY-MM-DD`.
  Use the informational version and a valid calendar date.

### Build numbers and MSI versions

[scripts/build.cmd](scripts/build.cmd) reads the source commit and its full history.
It rejects a shallow clone, a different repository root, `GIT_DIR`, `GIT_WORK_TREE`,
replacement refs and grafts. There is no fallback when Git cannot count the history.

- **Local builds** use `git rev-list --count HEAD` as the build number when
  `DIIISPL_BUILD_PLAN` is unset.
- **Distribution builds** use `DIIISPL_BUILD_PLAN` to locate a reserved build plan
  in JSON format. The build requires a detached HEAD or the matching channel branch
  and checks tracked files against HEAD. [BuildMetadata.cs](scripts/BuildMetadata.cs)
  checks the reservation against the source commit, Git count, channel, version and
  MSI family. It verifies the build ID and rejects a reserved number below the Git count.

Both paths generate `src/BuildInfo.g.cs` before compiling the application.
[build-msi.cmd](installer/build-msi.cmd) uses only `X.Y.Z` for MSI `ProductVersion`,
with component limits of 255, 255 and 65535. If supplied, `DIIISPL_VERSION` must match
the numeric version in the source and executable. Neither the build number nor a
prerelease suffix advances the MSI version.

### Dev licence resources

[scripts/compile-managed.cmd](scripts/compile-managed.cmd) checks the licence files and
sets `DEVRES` for Dev only. Stable omits the licence resources and the Licences window.
For a new bundled Dev component, update [NOTICE.md](NOTICE.md), add its licence text
to `licenses/`, include it in both the file check and `DEVRES`, and add a card in
[LicensesWindow.cs](src/LicensesWindow.cs).
