// DIIISPL — a monitor layout manager for Windows.
// Copyright (C) 2026 r.strlnkv
// Free software under the GNU General Public License v3 or later; see LICENSE.

using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace DIIISPL
{
    // Windows Installer can lose both versions if power fails between removal
    // and commit. Keep a second copy of the validated input outside INSTALLFOLDER.
    internal static class UpdateRecovery
    {
        private const string Once = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";
        private const string Prefix = "DIIISPL.Update.";
        internal const string Switch = "/resume-update";
        private static string Root
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DIIISPL", "Recovery"); }
        }

        private static string Hash(Stream stream)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }

        private static void Copy(string source, string destination)
        {
            using (var input = File.OpenRead(source))
            using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                input.CopyTo(output);
                output.Flush(true);
            }
        }

        private static string Folder()
        {
            using (var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var app = machine.OpenSubKey(@"SOFTWARE\DIIISPL"))
            {
                string folder = app == null ? null : app.GetValue("InstallFolder") as string;
                return String.IsNullOrEmpty(folder) ? null : Path.GetFullPath(folder).TrimEnd('\\');
            }
        }

        private static Version Registered()
        {
            dynamic msi = Activator.CreateInstance(Type.GetTypeFromProgID("WindowsInstaller.Installer", true));
            Version result = null;
            foreach (string product in msi.RelatedProducts["{" + VersionText.MsiFamily + "}"])
            {
                if (result != null) throw new InvalidDataException("Multiple installed products.");
                string version = msi.ProductInfo[product, "VersionString"];
                result = VersionText.MsiVersion(version);
                if (result == null || version != result.ToString()) throw new InvalidDataException("Unrecognized product.");
            }
            return result;
        }

        private static void Validate(string path, Updater.Release release)
        {
            if (VersionText.InstallerName(release.Tag, release.Early) == null ||
                Updater.SignatureProblem(path) != null || !Updater.MatchesPackage(path, release))
                throw new InvalidDataException("Invalid update package.");
        }

        // A canceled update must leave even a locally built installation alone.
        private static string Snapshot(string folder)
        {
            string result = "";
            foreach (var name in new[] { "DIIISPL.exe", "DIIISPL.ExplorerTAP.dll", "LICENSE.txt", "README.md", "MANUAL.md" })
            {
                string path = Path.Combine(folder, name);
                if (!File.Exists(path)) result += "-";
                else using (var input = File.OpenRead(path)) result += Hash(input);
            }
            return result;
        }

        // A running Windows executable cannot remove itself. Only retire a signed
        // helper left alone after Clear, never a pending transaction or a link.
        private static void RetireHelpers()
        {
            if (!Directory.Exists(Root)) return;
            try
            {
                if ((File.GetAttributes(Root) & FileAttributes.ReparsePoint) != 0) return;
                foreach (string dir in Directory.GetDirectories(Root))
                {
                    Guid id;
                    if (!Guid.TryParseExact(Path.GetFileName(dir), "N", out id) ||
                        (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) continue;
                    string path = Path.Combine(dir, "Restore.exe");
                    if (!File.Exists(path) || Directory.GetFileSystemEntries(dir).Length != 1 ||
                        (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 ||
                        Updater.SignatureProblem(path) != null) continue;
                    File.Delete(path);
                    Directory.Delete(dir, false);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // A standalone installation has no MSI registration to recover.
        internal static string Arm(string path, Updater.Release release)
        {
            string folder = Folder();
            Version old = Registered();
            if (old == null && folder == null) return null;
            Version next = VersionText.MsiVersion(release.Tag);
            if (folder == null || old == null || next == null || next <= old)
                throw new InvalidDataException("Installation changed.");

            string id = Guid.NewGuid().ToString("N");
            string dir = Path.Combine(Root, id);
            string helper = Path.Combine(dir, "Restore.exe");
            string command = "\"" + helper + "\" " + Switch;
            if (command.Length >= 260 || dir.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Unusable recovery path.");
            RetireHelpers();
            Directory.CreateDirectory(dir);
            try
            {
                string cached = Path.Combine(dir, "Update.msi");
                Copy(Assembly.GetExecutingAssembly().Location, helper);
                using (var source = File.OpenRead(Assembly.GetExecutingAssembly().Location))
                using (var copy = File.OpenRead(helper))
                    if (Hash(source) != Hash(copy)) throw new InvalidDataException();
                Copy(path, cached);
                using (var input = File.OpenRead(cached))
                using (var original = File.OpenRead(path))
                {
                    if (Hash(original) != Hash(input)) throw new InvalidDataException();
                    Validate(cached, release);
                    input.Position = 0;
                    using (var file = new FileStream(Path.Combine(dir, "pending"), FileMode.CreateNew, FileAccess.Write))
                    using (var writer = new BinaryWriter(file))
                    {
                        writer.Write(folder);
                        writer.Write(old.ToString());
                        writer.Write(release.Tag);
                        writer.Write(release.Early);
                        writer.Write(Hash(input));
                        writer.Write(Snapshot(folder));
                        using (var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                        using (var app = machine.OpenSubKey(@"SOFTWARE\DIIISPL"))
                            writer.Write(app.GetValue("StartMenuShortcut") != null);
                        writer.Flush();
                        file.Flush(true);
                    }
                }
                using (var once = Registry.CurrentUser.CreateSubKey(Once))
                {
                    once.SetValue(Prefix + id, command, RegistryValueKind.String);
                    once.Flush();
                }
                return dir;
            }
            catch { Clear(dir); throw; }
        }

        internal static void Clear(string dir)
        {
            if (dir == null) return;
            try
            {
                using (var once = Registry.CurrentUser.OpenSubKey(Once, true))
                    if (once != null) once.DeleteValue(Prefix + Path.GetFileName(dir), false);
                foreach (var name in new[] { "pending", "Update.msi", "Restore.exe" })
                    File.Delete(Path.Combine(dir, name));
                Directory.Delete(dir, false);
            }
            catch (IOException) { } // The executing helper remains locked until exit.
            catch (UnauthorizedAccessException) { }
        }

        internal static bool NeedsRetry(Version registered, Version previous, Version target,
                                        bool intact, bool sameFolder)
        {
            return sameFolder && !intact && previous != null && target != null && target > previous &&
                   (registered == previous || registered == target);
        }

        private static bool Intact(string folder, Version version, bool dev)
        {
            string exe = Path.Combine(folder, "DIIISPL.exe");
            if (!File.Exists(exe) || Updater.SignatureProblem(exe) != null ||
                VersionText.MsiVersion(FileVersionInfo.GetVersionInfo(exe).ProductVersion) != version)
                return false;
            foreach (var name in new[] { "LICENSE.txt", "README.md", "MANUAL.md" })
                if (!File.Exists(Path.Combine(folder, name)) || new FileInfo(Path.Combine(folder, name)).Length == 0) return false;
            string dll = Path.Combine(folder, "DIIISPL.ExplorerTAP.dll");
            return !dev || (File.Exists(dll) && Updater.SignatureProblem(dll) == null);
        }

        // A crash can also persist removal of the old registration. An empty
        // directory is not evidence of a crash: respect deliberate uninstall.
        private static bool InterruptedCopy(string folder, Version target, string package)
        {
            string exe = Path.Combine(folder, "DIIISPL.exe");
            if (!File.Exists(exe) || File.Exists(Path.Combine(folder, "README.md")) ||
                (File.GetAttributes(exe) & FileAttributes.ReparsePoint) != 0) return false;
            using (var input = File.OpenRead(exe))
            {
                if (input.Length == 0 || input.Length != Updater.ProgramSize(package)) return false;
                if (Updater.SignatureProblem(exe) == null)
                    return VersionText.MsiVersion(FileVersionInfo.GetVersionInfo(exe).ProductVersion) == target;
                // NTFS can persist the new length before the file contents.
                int b;
                while ((b = input.ReadByte()) != -1) if (b != 0) return false;
                return true;
            }
        }

        internal static int Resume()
        {
            string helper = Assembly.GetExecutingAssembly().Location;
            string dir = Path.GetDirectoryName(helper);
            Guid id;
            if (!Guid.TryParseExact(Path.GetFileName(dir), "N", out id) ||
                !String.Equals(helper, Path.Combine(Root, id.ToString("N"), "Restore.exe"), StringComparison.OrdinalIgnoreCase))
                return 1;
            try
            {
                string folder, digest, snapshot;
                bool shortcut;
                Version previous;
                var release = new Updater.Release();
                using (var reader = new BinaryReader(File.OpenRead(Path.Combine(dir, "pending"))))
                {
                    folder = reader.ReadString();
                    previous = Version.Parse(reader.ReadString());
                    release.Tag = reader.ReadString();
                    release.Early = reader.ReadBoolean();
                    digest = reader.ReadString();
                    snapshot = reader.ReadString();
                    shortcut = reader.ReadBoolean();
                }
                Version target = VersionText.MsiVersion(release.Tag);
                Version registered = Registered();
                string current = Folder();
                if (folder.Length <= 3 || folder[1] != ':' || folder[2] != '\\' ||
                    folder.IndexOf('"') >= 0 || folder.EndsWith("\\") ||
                    !String.Equals(Path.GetFullPath(folder), folder, StringComparison.OrdinalIgnoreCase)) return 1;
                bool same = String.Equals(current, folder, StringComparison.OrdinalIgnoreCase);
                bool missing = (current == null || same) && (registered == null || current == null) &&
                    (registered == null || registered == previous || registered == target) &&
                    target != null && target > previous && File.Exists(Path.Combine(folder, "DIIISPL.exe"));
                bool intact = same && (registered == previous ? snapshot == Snapshot(folder) :
                    registered == target && Intact(folder, target, release.Early));
                if (!missing && !NeedsRetry(registered, previous, target, intact, same))
                {
                    Clear(dir);
                    return 0;
                }

                string path = Path.Combine(dir, "Update.msi");
                using (var input = File.OpenRead(path))
                {
                    if (Hash(input) != digest) return 2;
                    Validate(path, release);
                    if (missing && !InterruptedCopy(folder, target, path))
                    {
                        input.Close();
                        Clear(dir);
                        return 0;
                    }
                    var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"));
                    // On repair the original download can be gone. Recache from
                    // this verified source instead of prompting for the old path.
                    start.Arguments = (registered == target ? "/fva" : "/i") +
                        " \"" + path + "\" /qb /norestart";
                    if (missing)
                        start.Arguments += " INSTALLFOLDER=\"" + folder + "\" SHORTCUTCHOSEN=1 INSTALLSHORTCUT=" +
                            (shortcut ? "1" : "0");
                    start.UseShellExecute = true;
                    using (var process = Process.Start(start))
                    {
                        process.WaitForExit();
                        if (process.ExitCode != 0 && process.ExitCode != 3010) return 3;
                    }
                }
                if (!String.Equals(Folder(), folder, StringComparison.OrdinalIgnoreCase) ||
                    Registered() != target || !Intact(folder, target, release.Early)) return 4;
                Clear(dir);
                return 0;
            }
            catch (Exception) { return 1; }
        }
    }
}
