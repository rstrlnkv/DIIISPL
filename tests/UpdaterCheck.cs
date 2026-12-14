// DIIISPL — monitor layout manager for Windows.
// Copyright (C) 2026 r.strlnkv
// Free software under the GNU General Public License v3 or later; see LICENSE.

// Check release selection, ordering and package metadata without downloading or installing.
// Run through tests\updater-check.cmd.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

namespace DIIISPL
{
    // No application settings or language files from a real user.
    internal static class Store
    {
        public static string DataDir { get { throw new InvalidOperationException(); } }
    }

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

        private const string AssetRoot = "https://github.com/rstrlnkv/DIIISPL/releases/download/";

        private static object Release(string tag, bool? early, string file, bool draft = false, string notes = null,
                                      string url = null)
        {
            return new { tag_name = tag, prerelease = early, draft = draft, name = "Unrelated title", body = notes,
                assets = new[] { new { name = file, browser_download_url = url ?? (AssetRoot + tag + "/" + file) } } };
        }

        private static void Offer(string feed, string current, string expected, params object[] releases)
        {
            string error;
            var result = Updater.SelectRelease(feed, current, VersionText.MsiVersion(current),
                page => new JavaScriptSerializer().Serialize(releases), out error);
            Check((result == null ? null : result.Tag) == expected,
                "Feed " + feed + " from " + current + " expected " + expected + ", got " +
                (result == null ? error : result.Tag));
        }

        private static void Feeds()
        {
            const string bridge = "v0.3.1-dev.1";
            const string dev = "DIIISPL-0.3.1-dev-x64.msi";
            const string stable = "DIIISPL-0.3.1-stable-x64.msi";
            object legacy = Release(bridge, true, dev);
            object finished = Release("v0.3.1", false, stable);
            object alpha = Release("v0.3.2-alpha.1", true, "DIIISPL-0.3.2-dev-x64.msi");
            Offer("dev", "0.3.0-dev.1", bridge, legacy);
            Offer("stable", "0.3.0-dev.1", null, legacy);
            Offer("dev", "0.3.1-dev.1", null, legacy, finished);
            Offer("dev", "0.3.0", "v0.3.2-alpha.1", legacy, alpha, finished);
            Offer("stable", "0.3.0", "v0.3.1", alpha, legacy, finished);
            Offer("dev", "0.3.0-dev.1", "v0.3.1", finished);
            Offer("stable", "0.3.1-beta.1", null, finished);
            Offer("stable", "0.3.0-beta.1", "v0.3.1", finished);
            Offer("dev", "0.3.0", null, Release("v0.3.1-beta.1", true, dev));
            Offer("dev", "0.3.0", bridge, null, "not a release", legacy,
                Release("v0.4.0", false, "DIIISPL-0.4.0-stable-x64.msi", true),
                Release("v0.5.0", false, dev), Release("v0.6.0-dev.1", false, stable));
            Offer("stable", "0.3.0", null, Release("v0.3.1", null, stable));
            Offer("dev", "0.3.0", null);

            const string next = "DIIISPL-0.3.2-stable-x64.msi";
            const string newer = AssetRoot + "v0.3.2/" + next;
            foreach (string broken in new[] { newer.Replace("/DIIISPL/", "/Other/"), newer.Replace("/v0.3.2/", "/v0.3.1/"),
                newer.Replace("-stable-", "-dev-"), newer.Replace("github.com", "example.invalid") })
                Offer("stable", "0.3.0", "v0.3.1", Release("v0.3.2", false, next, url: broken), finished);

            var mixed = new { tag_name = "v0.3.2", prerelease = false, draft = false, assets = new[] {
                new { name = next, browser_download_url = "https://example.invalid/" + next },
                new { name = next, browser_download_url = newer } } };
            string problem;
            var selected = Updater.SelectRelease("stable", "0.3.0", new Version(0, 3, 0),
                page => new JavaScriptSerializer().Serialize(new[] { mixed }), out problem);
            Check(selected != null && selected.FileUrl == newer && problem == null,
                "Invalid first route cannot hide a valid later asset");

            var first = new object[20];
            for (int i = 0; i < first.Length; i++) first[i] = alpha;
            string error;
            var found = Updater.SelectRelease("stable", "0.3.0", new Version(0, 3, 0),
                page => new JavaScriptSerializer().Serialize(page == 1 ? first : new[] { finished }), out error);
            Check(found != null && found.Tag == "v0.3.1" && error == null, "Stable on the next page");
        }

        private static void Changes()
        {
            const string heading = "## What's new\n### Fixed\n";
            var old = Release("v0.3.1-dev.1", true, "DIIISPL-0.3.1-dev-x64.msi",
                notes: heading + "<!-- change-id: known -->\n- Previous");
            var newer = Release("v0.4.0-dev.1", true, "DIIISPL-0.4.0-dev-x64.msi",
                notes: heading + "<!-- change-id: shared -->\n- Old phrasing\n- Earlier fix");
            var latest = Release("v0.4.1-dev.1", true, "DIIISPL-0.4.1-dev-x64.msi",
                notes: heading + "<!-- change-id: known -->\n- New phrasing of previous\n" +
                    "<!-- change-id: shared -->\n- Latest fix");
            var invalid = Release("v0.5.0-dev.1", true, "wrong.msi", notes: heading + "- Unrelated");
            var stable = Release("v0.4.2", false, "DIIISPL-0.4.2-stable-x64.msi", notes: heading + "- Stable");
            string error;
            int more;
            var serializer = new JavaScriptSerializer();
            var candidates = new[] { newer, old, latest, newer, invalid };
            Updater.Release result;
            foreach (string installed in new[] { "0.3.1-dev.1+local", "v0.3.1-dev.1+local" })
            {
                result = Updater.SelectRelease("dev", installed, new Version(0, 3, 1),
                    page => serializer.Serialize(candidates), out error);
                Check(result != null && result.Tag == "v0.4.1-dev.1" &&
                    string.Join("|", Changelog.HighlightsSince(result.InstalledNotes, result.RecentNotes, "What's new", 0, out more))
                    == "FIX · Latest fix|FIX · Earlier fix", "Aggregate only eligible changes from " + installed);
            }
            foreach (string feed in new[] { "dev", "stable" })
            {
                result = Updater.SelectRelease(feed, "0.3.1-dev.1", new Version(0, 3, 1),
                    page => serializer.Serialize(new[] { old, newer, latest, stable, invalid }), out error);
                Check(result != null && result.Tag == "v0.4.2" &&
                    string.Join("|", Changelog.HighlightsSince(result.InstalledNotes, result.RecentNotes, "What's new", 0, out more))
                    == "FIX · Stable", "A Stable target never advertises Dev-only changes");
            }
        }

        // Two small tables only, without an installation sequence or any payload.
        private static void PackageIdentity(bool dev, string family)
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".testdb");
            try
            {
                dynamic installer = Activator.CreateInstance(Type.GetTypeFromProgID("WindowsInstaller.Installer", true));
                dynamic db = installer.OpenDatabase(path, 3);
                foreach (string sql in new[] {
                    "CREATE TABLE Property (Property CHAR(72) NOT NULL, Value CHAR(72) PRIMARY KEY Property)",
                    "INSERT INTO Property (Property, Value) VALUES ('UpgradeCode', '{" + family + "}')",
                    "INSERT INTO Property (Property, Value) VALUES ('ProductVersion', '0.3.1')",
                    "CREATE TABLE File (File CHAR(72) NOT NULL PRIMARY KEY File)",
                    "INSERT INTO File (File) VALUES ('DIIISPL.exe')",
                    dev ? "INSERT INTO File (File) VALUES ('DIIISPL.ExplorerTAP.dll')" : null })
                {
                    if (sql == null) continue;
                    dynamic view = db.OpenView(sql);
                    view.Execute();
                    view.Close();
                    Marshal.ReleaseComObject(view);
                }
                db.Commit();
                Marshal.ReleaseComObject(db);
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var release = new Updater.Release { Tag = "v0.3.1-dev.1", Early = true };
                    bool related = family == VersionText.MsiFamily;
                    Check(Updater.MatchesPackage(path, release) == (related && dev), "Dev package identity with read lock");
                    release.Tag = "v0.3.2-dev.1";
                    Check(!Updater.MatchesPackage(path, release), "Reject renamed older package");
                    release.Tag = "v0.3.1";
                    release.Early = false;
                    Check(Updater.MatchesPackage(path, release) == (related && !dev), "Stable package identity with read lock");
                }
            }
            finally { File.Delete(path); }
        }

        private static int Main()
        {
            Check(Settings.AutoCheck && !Settings.AutoDownload, "Notification-only default");
            Version before = new Version(0, 4, 0), after = new Version(0, 4, 1);
            Check(UpdateRecovery.NeedsRetry(before, before, after, false, true), "Interrupted before registration");
            Check(UpdateRecovery.NeedsRetry(after, before, after, false, true), "Partial target");
            Check(!UpdateRecovery.NeedsRetry(before, before, after, true, true), "Intact rollback");
            Check(!UpdateRecovery.NeedsRetry(after, before, after, true, true), "Intact target");
            Check(!UpdateRecovery.NeedsRetry(null, before, after, false, true), "Uninstalled");
            Check(!UpdateRecovery.NeedsRetry(new Version(0, 5, 0), before, after, false, true), "Never downgrade");
            Check(!UpdateRecovery.NeedsRetry(before, before, after, false, false), "Moved installation");
            Feeds();
            Changes();
            PackageIdentity(true, VersionText.MsiFamily);
            PackageIdentity(false, VersionText.MsiFamily);
            PackageIdentity(false, Guid.Empty.ToString());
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
            Newer("v0.3.1-beta.1", "0.3.1-alpha.99999999999999999999", true);
            Newer("v0.3.1-beta.10", "0.3.1-beta.9", true);
            Newer("v0.3.1", "0.3.1-beta.2", true);
            Newer("v0.3.1-dev.1", "0.3.0-dev.1", true);
            Newer("v0.3.1-dev.1", "0.3.1-dev.1", false);
            Newer("v0.3.1-beta.0", "0.3.0", false);
            Newer("v0.3.1-alpha.0", "0.3.0", false);
            Newer("v0.3.1-dev.0", "0.3.0", false);
            Newer("v0.3.1", "unknown", false);
            Newer("v0.3.1+build.2", "0.3.1+build.1", false);
            Newer("v0.3.1-alpha.01", "0.3.0", false);
            Newer("v00.3.1", "0.3.0", false);
            Newer("v0.3.1-rc.1", "0.3.0", false);
            Newer("v0.3.1+bad_metadata", "0.3.0", false);
            Newer("v0.3.1.0", "0.3.0", false);

            var installed = new Version(0, 3, 1);
            Check(VersionText.CanUpgrade("v0.3.1-dev.1", "0.3.0-dev.1", new Version(0, 3, 0)), "Dev bridge");
            Check(!VersionText.CanUpgrade("v0.3.1-dev.2", "0.3.1-dev.1", installed), "N cannot advance MSI");
            Check(!VersionText.CanUpgrade("v0.3.1", "0.3.1-beta.2", installed), "Beta to Stable needs a higher MSI");
            Check(VersionText.CanUpgrade("v0.3.2", "0.3.1-beta.2", installed), "Higher Stable MSI");
            Check(!VersionText.CanUpgrade("v0.3.2", "0.3.1-dev.1", new Version(0, 3, 3)), "Newer installed MSI");
            Check(!VersionText.CanUpgrade("v0.3.2", "0.3.3-dev.1", installed), "Lower base despite higher MSI");
            Check(!VersionText.CanUpgrade("v0.3.2", "0.3.1-dev.1", null), "Unknown installed MSI");

            string stable = "DIIISPL-0.3.1-stable-x64.msi";
            string dev = "DIIISPL-0.3.1-dev-x64.msi";
            Check(VersionText.InstallerName("v0.3.1", false) == stable, "Stable package");
            Check(VersionText.InstallerName("v0.3.1-dev.1", true) == dev, "Legacy Dev package");
            Check(VersionText.InstallerName("v0.3.1-alpha.1", true) == dev, "Alpha package");
            Check(VersionText.InstallerName("v0.3.1-beta.1", true) == dev, "Beta package");
            Check(VersionText.InstallerName("v0.3.1-beta.1", false) == null, "Mislabeled Beta");
            Check(VersionText.InstallerName("v0.3.1", true) == null, "Mislabeled Stable");
            Check(VersionText.InstallerName("0.3.1", false) == null, "Release tag requires v");
            Check(VersionText.InstallerName("v0.3.1+build.2", false) == null, "Metadata is not a release tag");
            Check(VersionText.InstallerName("v255.255.65535", false) != null, "Largest MSI version");
            foreach (string tag in new[] { "v256.0.0", "v0.256.0", "v0.0.65536", "v999999999999999.0.0" })
                Check(VersionText.InstallerName(tag, false) == null, "Out-of-range MSI " + tag);
            Check(!VersionText.MatchesInstaller(stable, dev, AssetRoot + "v0.3.1/" + stable), "Skip wrong channel MSI");
            Check(!VersionText.MatchesInstaller(stable, "DIIISPL-0.3.0-stable-x64.msi", AssetRoot + "v0.3.1/" + stable), "Skip wrong version MSI");
            Check(!VersionText.MatchesInstaller(stable, null, null), "Skip absent MSI");
            Check(!VersionText.MatchesInstaller(stable, stable, ""), "Skip absent URL");
            Check(!VersionText.MatchesInstaller(stable, stable, " "), "Skip blank URL");
            Check(!VersionText.MatchesInstaller(stable, stable, "/releases/package.msi"), "Skip relative URL");
            Check(!VersionText.MatchesInstaller(stable, stable, "http://example.invalid/package.msi"), "Skip HTTP URL");
            Check(VersionText.MatchesInstaller(stable, stable, AssetRoot + "v0.3.1/" + stable), "Accept matching MSI");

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
