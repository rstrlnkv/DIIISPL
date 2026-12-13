// DIIISPL — a monitor layout manager for Windows.
// Copyright (C) 2026 r.strlnkv
// Free software under the GNU General Public License v3 or later; see LICENSE.
//
// Program details: shown by the file properties, Task Manager and the list of
// installed programs. Without them Windows leaves the publisher column empty.

using System.Reflection;
using System.Runtime.InteropServices;

[assembly: AssemblyTitle("DIIISPL")]
[assembly: AssemblyDescription("Monitor layout manager")]
[assembly: AssemblyProduct("DIIISPL")]
[assembly: AssemblyCompany("Rostislav Strelnikov")]
[assembly: AssemblyCopyright("© 2026 Rostislav Strelnikov. GNU GPL v3 or later")]
[assembly: AssemblyVersion("0.4.0.0")]
[assembly: AssemblyFileVersion("0.4.0.0")]
// A local Stable build from a development tree must not inherit its Dev suffix.
#if STABLE
[assembly: AssemblyInformationalVersion(DIIISPL.BuildInfo.BaseVersion)]
#else
[assembly: AssemblyInformationalVersion("0.4.0-dev.1")]
#endif
[assembly: ComVisible(false)]
