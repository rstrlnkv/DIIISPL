// DIIISPL — monitor layout manager for Windows.
// Copyright (C) 2026 r.strlnkv
// Free software under the GNU General Public License v3 or later; see LICENSE.

// Checks the version text logic of the updater (VersionText.cs): Parse, IsNewer and Display.
// Run through tests\updater-check.cmd.

using System;
using System.Collections.Generic;

namespace DIIISPL
{
    internal static class UpdaterCheck
    {
        private static readonly List<string> Failures = new List<string>();

        private static void Check(bool ok, string what)
        {
            if (!ok) Failures.Add(what);
        }

        private static void Parses(string text, string expected)
        {
            Version v = VersionText.Parse(text);
            string got = v == null ? "null" : v.ToString();
            Check(got == expected, "Parse(" + (text ?? "null") + ") = " + got + ", expected " + expected);
        }

        private static void Newer(string a, string b, bool expected)
        {
            bool got = VersionText.IsNewer(a, b);
            Check(got == expected, "IsNewer(" + a + ", " + b + ") = " + got + ", expected " + expected);
        }

        private static void Shows(string raw, string expected)
        {
            string got = VersionText.Display(raw);
            Check(got == expected, "Display(" + (raw ?? "null") + ") = " + (got ?? "null") + ", expected " + (expected ?? "null"));
        }

        private static int Main()
        {
            Parses("v0.2.4", "0.2.4.0");
            Parses("V0.2.4", "0.2.4.0");
            Parses("0.2.4-dev.1", "0.2.4.0");
            Parses("0.2.4+abc", "0.2.4.0");
            Parses("1.2.3.4", "1.2.3.4");
            Parses("1.2.3.4.5", "1.2.3.4");
            Parses("1.2", "1.2.0.0");
            Parses("latest", "null");
            Parses("garbage", "null");
            Parses("", "null");
            // A leading minus must not reach new Version (it would throw).
            Parses("-1.0", "null");
            Parses("v-1", "null");
            Parses("1.-2", "1.0.0.0");
            Parses(null, "null");

            Newer("0.2.5", "0.2.4", true);
            Newer("0.2.4", "0.2.5", false);
            Newer("0.2.4", "0.2.4", false);
            Newer("1.0.0", "0.9.9", true);
            // Dev builds of one x.y.z are ordered by N: 0.2.4-dev.1 did not see 0.2.4-dev.2.
            Newer("0.2.4-dev.2", "0.2.4-dev.1", true);
            Newer("0.2.4-dev.1", "0.2.4-dev.2", false);
            Newer("v0.2.4-dev.2", "0.2.4-dev.2", false);
            Newer("0.2.4-dev.10", "0.2.4-dev.9", true);
            // The running build's ProductVersion may carry +build metadata.
            Newer("v0.2.4-dev.2", "0.2.4-dev.1+abc123", true);
            Newer("v0.2.4-dev.1", "0.2.4-dev.1+abc123", false);
            // As in semver, a release is newer than the dev builds of its own number.
            Newer("v0.2.4", "0.2.4-dev.1", true);
            Newer("0.2.4-dev.9", "0.2.4", false);
            Newer("0.2.5-dev.1", "0.2.4", true);
            Newer("0.2.4-dev.9", "0.2.5-dev.1", false);
            // A tag without numbers is never an update.
            Newer("latest", "0.2.4", false);

            Newer("v0.3.1-alpha.10", "0.3.1-dev.9", true);
            Newer("v0.3.1-alpha.9", "0.3.1-dev.9", false);
            Newer("v0.3.1-beta.0", "0.3.1-alpha.99999999999999999999", true);
            Newer("v0.3.1", "0.3.1-beta.2", true);
            Newer("v0.3.1+build.2", "0.3.1+build.1", false);
            Newer("v0.3.1-alpha.01", "0.3.0", false);
            Newer("v00.3.1", "0.3.0", false);
            Newer("v0.3.1-rc.1", "0.3.0", false);
            Newer("v0.3.1+bad_metadata", "0.3.0", false);
            Newer("v0.3.1.0", "0.3.0", false);

            string stable = "DIIISPL-0.3.1-stable-x64.msi";
            string dev = "DIIISPL-0.3.1-dev-x64.msi";
            Check(VersionText.InstallerName("v0.3.1", false) == stable, "Stable package");
            Check(VersionText.InstallerName("v0.3.1-dev.1", true) == dev, "Legacy Dev package");
            Check(VersionText.InstallerName("v0.3.1-alpha.1", true) == dev, "Alpha package");
            Check(VersionText.InstallerName("v0.3.1-beta.1", true) == dev, "Beta package");
            Check(VersionText.InstallerName("v0.3.1-beta.1", false) == null, "Mislabeled Beta");
            Check(VersionText.InstallerName("v0.3.1", true) == null, "Mislabeled Stable");
            Check(VersionText.InstallerName("0.3.1", false) == null, "Release tag requires v");
            Check(!VersionText.MatchesInstaller(stable, dev, "https://example.invalid/DIIISPL-0.3.1-stable-x64.msi"), "Skip wrong channel MSI");
            Check(!VersionText.MatchesInstaller(stable, "DIIISPL-0.3.0-stable-x64.msi", "https://example.invalid/DIIISPL-0.3.1-stable-x64.msi"), "Skip wrong version MSI");
            Check(!VersionText.MatchesInstaller(stable, null, null), "Skip absent MSI");
            Check(!VersionText.MatchesInstaller(stable, stable, ""), "Skip absent URL");
            Check(!VersionText.MatchesInstaller(stable, stable, " "), "Skip blank URL");
            Check(!VersionText.MatchesInstaller(stable, stable, "/releases/package.msi"), "Skip relative URL");
            Check(!VersionText.MatchesInstaller(stable, stable, "http://example.invalid/package.msi"), "Skip HTTP URL");
            Check(VersionText.MatchesInstaller(stable, stable, "https://example.invalid/DIIISPL-0.3.1-stable-x64.msi"), "Accept matching MSI");

            Shows("0.2.4-dev.1+abc123", "0.2.4-dev.1");
            Shows("  0.2.4  ", "0.2.4");
            Shows("0.2.4", "0.2.4");
            Shows("+abc", null);
            Shows("", null);
            Shows(null, null);

            if (Failures.Count == 0) { Console.WriteLine("OK"); return 0; }
            foreach (string f in Failures) Console.WriteLine("FAIL: " + f);
            return 1;
        }
    }
}
