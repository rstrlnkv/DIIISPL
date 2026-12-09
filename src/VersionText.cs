// DIIISPL — a monitor layout manager for Windows.
// Copyright (C) 2026 r.strlnkv
// Free software under the GNU General Public License v3 or later; see LICENSE.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DIIISPL
{
    /// <summary>
    /// The pure text logic of the updater's versions: no WPF, no network, so
    /// tests\updater-check.cmd compiles this file alone.
    /// </summary>
    internal static class VersionText
    {
        /// <summary>"v1.0.1", "1.0.1", "1.0.1-beta.2" — we take the numbers, discard the rest.</summary>
        public static Version Parse(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string s = text.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s.Substring(1);
            int cut = s.IndexOfAny(new char[] { '-', '+', ' ' });
            if (cut >= 0) s = s.Substring(0, cut);

            string[] parts = s.Split('.');
            var numbers = new List<int>();
            foreach (string p in parts)
            {
                int n;
                if (!int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out n)) break;
                numbers.Add(n);
            }
            // Whether there are numbers must be asked before padding with zeros, not after:
            // the line used to add four zeros first, and the answer was always
            // "yes". A label like "latest" became version 0.0.0.0 — that is, a
            // release to be compared with ours, not garbage.
            if (numbers.Count == 0) return null;
            while (numbers.Count < 4) numbers.Add(0);
            return new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
        }

        private const string Numeric = @"(?:0|[1-9][0-9]*)";
        private static readonly Regex SupportedVersion = new Regex(
            @"\Av?(?<base>" + Numeric + @"\." + Numeric + @"\." + Numeric +
            @")(?:-(?<kind>dev|alpha|beta)\.(?<sequence>" + Numeric +
            @"))?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?\z",
            RegexOptions.CultureInvariant);

        public static bool IsNewer(string candidate, string current)
        {
            Match a = SupportedVersion.Match(candidate ?? "");
            if (!a.Success) return false;
            Match b = SupportedVersion.Match(current ?? "");
            if (!b.Success) return true;

            string[] left = a.Groups["base"].Value.Split('.');
            string[] right = b.Groups["base"].Value.Split('.');
            for (int i = 0; i < left.Length; i++)
            {
                int comparison = CompareNumeric(left[i], right[i]);
                if (comparison != 0) return comparison > 0;
            }

            int channelOrder = PreRank(a).CompareTo(PreRank(b));
            if (channelOrder != 0) return channelOrder > 0;
            return CompareNumeric(a.Groups["sequence"].Value, b.Groups["sequence"].Value) > 0;
        }

        private static int CompareNumeric(string a, string b)
        {
            int lengthOrder = a.Length.CompareTo(b.Length);
            return lengthOrder == 0 ? string.CompareOrdinal(a, b) : lengthOrder;
        }

        private static int PreRank(Match version)
        {
            string kind = version.Groups["kind"].Value;
            // Historical dev.N is the same development tier as alpha.N.
            if (kind.Length == 0) return 2;
            return kind == "beta" ? 1 : 0;
        }

        public static string InstallerName(string tag, bool prerelease)
        {
            if (tag == null || !tag.StartsWith("v", StringComparison.Ordinal)) return null;
            Match version = SupportedVersion.Match(tag);
            if (!version.Success || version.Groups["kind"].Success != prerelease) return null;
            // The deployed installer has only Stable and Dev variants.
            return "DIIISPL-" + version.Groups["base"].Value + "-" +
                (prerelease ? "dev" : "stable") + "-x64.msi";
        }

        public static bool MatchesInstaller(string expectedName, string name, string url)
        {
            Uri download;
            return expectedName != null && string.Equals(name, expectedName, StringComparison.OrdinalIgnoreCase) &&
                TryHttpsDownload(url, out download);
        }

        public static bool TryHttpsDownload(string text, out Uri url)
        {
            return Uri.TryCreate(text, UriKind.Absolute, out url) && url.Scheme == Uri.UriSchemeHttps;
        }

        /// <summary>
        /// A ProductVersion for display: the "+build" metadata cut off, trimmed. Null when
        /// nothing is left, so the caller falls back to another text.
        /// </summary>
        public static string Display(string productVersion)
        {
            if (productVersion == null) return null;
            string v = productVersion.Split('+')[0].Trim();
            return v.Length == 0 ? null : v;
        }
    }
}
