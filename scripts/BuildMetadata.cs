// DIIISPL — monitor layout manager for Windows.
// Copyright (C) 2026 r.strlnkv
// Free software under the GNU General Public License v3 or later; see LICENSE.

using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Web.Script.Serialization;

namespace DIIISPL
{
    // Compiled with the source version declarations, before the application.
    // Local builds keep the Git count. Only an externally resolved reservation
    // provides the number and revision for a distribution build.
    internal static class BuildMetadata
    {
        private static string Letters(long n)
        {
            string result = "";
            while (n > 0)
            {
                n--;
                result = (char)('A' + n % 26) + result;
                n /= 26;
            }
            return result;
        }

        internal static string Identifier(Version version, long number, long revision)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0}{1}{2:D2}{3}{4}{5}",
                version.Major, version.Minor < 100 ? "" : "M", version.Minor,
                Letters(version.Build + 1), number, Letters(revision).ToLowerInvariant());
        }

        internal static Reservation ReadReservation(string json, string channel, string full, string source, long count)
        {
            var plan = new JavaScriptSerializer().Deserialize<Reservation>(json);
            Version version = VersionText.MsiVersion(full);
            if (plan == null || version == null || plan.Status != "reserved" ||
                plan.Project != "diiispl" || plan.PlatformCheck != "msi" || plan.Family != VersionText.MsiFamily ||
                plan.Source != source || plan.Version != version.ToString() || plan.SourceVersion != plan.Version ||
                plan.GitCount != count || plan.BuildNumber < count || count < 1)
                throw new InvalidDataException("Reservation disagrees with source, family or build number.");

            if (!System.Text.RegularExpressions.Regex.IsMatch(source ?? "", @"\A[a-f0-9]{40}\z") ||
                plan.Iteration < 1 || (channel == "stable" && plan.Iteration != 1) ||
                String.IsNullOrEmpty(plan.Request) || plan.Request.Length > 100 ||
                !System.Text.RegularExpressions.Regex.IsMatch(plan.Request, @"\Abid1-" +
                    plan.Iteration.ToString(CultureInfo.InvariantCulture) + @"-[A-Za-z0-9._-]+\z"))
                throw new InvalidDataException("Reservation disagrees with source or iteration.");

            bool dev = channel == "dev";
            if ((!dev && channel != "stable") || plan.Channel != channel.ToUpperInvariant() ||
                (dev ? plan.Stage != "DEV" : plan.Stage != "STABLE" && plan.Stage != "RC") ||
                dev != full.Contains("-") || !plan.Revision.HasValue ||
                (dev ? plan.Revision <= 0 : plan.Revision != 0) ||
                plan.BuildIdentifier != Identifier(version, plan.BuildNumber, plan.Revision.Value))
                throw new InvalidDataException("Reservation disagrees with channel or build ID.");
            return plan;
        }

        private static int Main(string[] args)
        {
            try
            {
                var assembly = Assembly.GetExecutingAssembly();
                string full = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion;
                Version version = VersionText.MsiVersion(full);
                if (version == null || full.StartsWith("v") || full.Contains("+") || full.Contains("-beta.") ||
                    version.ToString() != assembly.GetName().Version.ToString(3) ||
                    version.ToString() != new Version(assembly.GetCustomAttribute<AssemblyFileVersionAttribute>().Version).ToString(3))
                    throw new InvalidDataException("Inconsistent or unsupported version in AssemblyInfo.cs.");

                string channel = args[0];
                long count = long.Parse(args[1], CultureInfo.InvariantCulture);
                long number = count;
                string id = "", source = "", request = "";
                string path = Environment.GetEnvironmentVariable("DIIISPL_BUILD_PLAN");
                if (!string.IsNullOrEmpty(path))
                {
                    var plan = ReadReservation(File.ReadAllText(path), channel, full, args[2], count);
                    number = plan.BuildNumber;
                    id = plan.BuildIdentifier;
                    source = plan.Source;
                    request = plan.Request;
                }

                File.WriteAllText(args[3], string.Format(CultureInfo.InvariantCulture,
                    "// Created by build.cmd. Do not edit.\r\nnamespace DIIISPL {{ internal static class BuildInfo {{\r\n" +
                    "    public const string BaseVersion = \"{0}\";\r\n    public const string Channel = \"{1}\";\r\n" +
                    "    public const string Number = \"{2}\";\r\n    public const string Identifier = \"{3}\";\r\n" +
                    "    public const string DistributionId = Identifier, DistributionChannel = \"{4}\";\r\n" +
                    "    public const string DistributionSource = \"{5}\", DistributionRequest = \"{6}\";\r\n}} }}\r\n",
                    version, channel, number, id, channel.ToUpperInvariant(), source, request));
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine("Build refused: " + ex.Message); return 1; }
        }

        internal sealed class Reservation
        {
            public string Status { get; set; }
            public string Project { get; set; }
            public string PlatformCheck { get; set; }
            public string Family { get; set; }
            public string Source { get; set; }
            public string SourceVersion { get; set; }
            public string Version { get; set; }
            public string Channel { get; set; }
            public string Stage { get; set; }
            public int Iteration { get; set; }
            public string Request { get; set; }
            public long GitCount { get; set; }
            public long BuildNumber { get; set; }
            public long? Revision { get; set; }
            public string BuildIdentifier { get; set; }
        }
    }
}
