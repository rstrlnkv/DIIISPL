// DIIISPL — synthetic integration tests. No application, registry or driver calls.
// Copyright (C) 2026 r.strlnkv
// Free software under the GNU General Public License v3 or later; see LICENSE.

using System;
using System.Collections.Generic;
using System.IO;

namespace DIIISPL
{
    // Fail the same destination in both the replace and direct-write paths.
    internal static class Faults
    {
        public static string Blocked;
        public static bool FailStage;
        public static void Replace(string temp, string path, string backup)
        {
            if (path == Blocked) throw new IOException("replace");
            File.Replace(temp, path, backup);
        }
        public static void WriteAllText(string path, string text, Encoding encoding)
        {
            if (FailStage && path.EndsWith(".new")) throw new IOException("stage");
            if (path == Blocked)
            {
                if (FailStage) File.WriteAllText(path, "");
                throw new IOException("direct write");
            }
            File.WriteAllText(path, text, encoding);
        }
        public static FileStream OpenStage(string path, FileMode mode, FileAccess access, FileShare share)
        {
            if (FailStage) throw new IOException("stage");
            return new FileStream(path, mode, access, share);
        }
    }

    internal static class Monitors
    {
        public static List<MonitorInfo> Live = new List<MonitorInfo>();
        public static List<MonitorInfo> Enumerate() { return Live; }
    }

    internal class Applier
    {
        public bool Success;
        public string Error = "fixture";
        public List<string> Warnings = new List<string>();
        public static int Calls;
        public static Applier Apply(Layout l) { Calls++; return new Applier(); }
    }

    internal static partial class ExplorerTap
    {
        public static string LastError = "fixture";
        public static string Describe(string s) { return s; }
        public static bool ApplyAll(string look, uint color, float radius, bool line)
        {
            Calls++;
            return color == 0xFF112233 && line;
        }
        public static bool Available = true;
        public static List<IntPtr> Bars = new List<IntPtr>();
        public static List<IntPtr> FindTaskbars() { return Bars; }
        public static string Parse(string accent) { return accent; }
        public static int Calls;
        public static bool ApplyTo(IntPtr h, string accent, uint color, float radius, bool line)
        {
            Calls++;
            return true;
        }
    }

#if DEV
    internal static class TaskbarWatcher
    {
        public static string Report(TaskbarSettings settings) { return "fixture"; }
    }

    internal partial class TransferProbe
    {
        private class ConfirmDialog
        {
            public object Owner;
            public ConfirmDialog(params string[] labels) {}
            public bool? ShowDialog() { return true; }
        }
        private class Hint { public string Text; }
        private Hint _hint = new Hint();
        private string _profileName = "Next";
        private TaskbarSettings _settings = new TaskbarSettings();

        public void Probe()
        {
            _settings.AdoptLegacy("opaque");
            Faults.Blocked = Store.PathFor("Row");
            bool escaped = false;
            try { CopyToAllProfiles(); }
            catch (IOException) { escaped = true; }
            Faults.Blocked = null;
            OfflineFlows.Check(!escaped && !string.IsNullOrEmpty(_hint.Text),
                "Dev copy error is reported to the dialog");
            CopyToAllProfiles();
            OfflineFlows.Check(Store.LoadAll().TrueForAll(l => l.Taskbar[TaskbarState.Desktop].Accent == "opaque"),
                "Dev copy retry reaches selected and other profiles");
        }
    }
#endif

    internal static partial class FakeWatcher
    {
        private static TaskbarSettings _settings = new TaskbarSettings();
        private static readonly Dictionary<IntPtr, string> _appliedPerBar = new Dictionary<IntPtr, string>();
        private const int MONITOR_DEFAULTTONEAREST = 2;
        private static IntPtr MonitorFromWindow(IntPtr h, int flag) { return h; }
        private static bool BatterySaverOn() { return false; }
        private static bool StartOpened() { return false; }
        private static bool SearchOpened() { return false; }
        private static bool TaskViewOpened() { return false; }
        private static bool HasWindow(IntPtr h, bool maximized) { return false; }

        public static void Probe()
        {
            _settings[TaskbarState.Desktop].Enabled = true;
            ExplorerTap.Bars.Add(new IntPtr(7));
            TickCore();
            TickCore();
            OfflineFlows.Check(ExplorerTap.Calls == 1, "watcher suppresses redundant calls");
            ExplorerTap.Bars.Clear();
            TickCore();
            ExplorerTap.Bars.Add(new IntPtr(7));
            TickCore();
            OfflineFlows.Check(ExplorerTap.Calls == 2, "reused taskbar handle after disappearance");
            foreach (var state in TaskbarSettings.Order) _settings[state].Enabled = true;
            OfflineFlows.Check(Evaluate(IntPtr.Zero, true, true, true, true) == TaskbarState.BatterySaver &&
                Evaluate(IntPtr.Zero, false, true, true, false) == TaskbarState.SearchOpened, "taskbar priority");
        }
    }

    internal partial class CanvasProbe
    {
        public Layout Layout;
        public void Rebuild() {}
        public void CheckGeometry()
        {
            double best = 18;
            int snap = 3;
            bool safe = true;
            try { TrySnap(ref best, ref snap, int.MinValue, 0, 18); }
            catch (OverflowException) { safe = false; }
            OfflineFlows.Check(safe && snap == 3, "snap handles extreme distance");
            TrySnap(ref best, ref snap, 22, 7, 18);
            OfflineFlows.Check(snap == 7, "normal snap");
            Layout = new Layout();
            Layout.Displays.Add(new LayoutDisplay { X = int.MaxValue - 9, Width = 10, Height = 20 });
            Layout.Displays.Add(new LayoutDisplay { X = int.MinValue, Width = 10, Height = 20 });
            OfflineFlows.Check(Validate() == Text.GapBetween, "no wrapped screen adjacency");
            Layout.Displays[0].X = 25;
            Layout.Displays[1].X = 35;
            Normalize();
            OfflineFlows.Check(Layout.Displays[1].X == 10 && Layout.Displays[0].Primary && Validate() == null,
                "normalize adjacent screens");
        }
    }

    internal partial class EditorProbe
    {
        private class ConfirmDialog
        {
            public object Owner;
            public static bool? Choice;
            public bool? Answer { get { return Choice; } }
            public ConfirmDialog(params string[] labels) {}
            public bool? ShowDialog() { return Choice ?? false; }
        }
        private class Button { public bool IsEnabled = true; }
        private Button _saveButton = new Button();
        private Button _applyButton = new Button();
        private Layout _current;
        private string _currentOriginalName;
        private bool _dirty;
        private bool IsVisible = true;
        private CanvasProbe _canvas = new CanvasProbe();
        private string status;
        private Action ProfilesChanged;
        private void UpdateStatus(string s) { status = s; }
        private void Raise(Action a) {}
        private void RefreshProfileList() {}
        private void SelectListItemFor(Layout l) {}
        private void UpdateHeader() {}
        private void UpdateProperties() {}

        private void ReloadLive() {}
        private void ReloadProfiles(string name) { AskToSave(); }
        private void BeginRename() {}
        public void NewProfileProbe()
        {
            _current = new Layout { Name = "Toggle" };
            Store.Save(_current);
            _currentOriginalName = _current.Name;
            _current.Name = "RenamePending";
            _current.Displays.Add(new LayoutDisplay { Identity = "Dirty" });
            _dirty = true;
            ToggleAutoPick(_current);
            var saved = Layout.Load(_current.SourcePath);
            OfflineFlows.Check(!saved.Auto && saved.Name == "Toggle" && saved.Displays.Count == 0 &&
                _current.Name == "RenamePending" && _current.Displays.Count == 1, "auto toggle saves only auto flag");
            int count = Store.LoadAll().Count;
            ConfirmDialog.Choice = null;
            NewFromCurrent();
            OfflineFlows.Check(Store.LoadAll().Count == count && _dirty, "cancel before capture creates no file");
            _dirty = false;
            Monitors.Live[0].Active = false;
            count = Store.LoadAll().Count;
            NewFromCurrent();
            OfflineFlows.Check(Store.LoadAll().Count == count, "new profile requires active display");
            string old = File.ReadAllText(_current.SourcePath);
            OfflineFlows.Check(CliSaveInactive(saved.Name) && File.ReadAllText(_current.SourcePath) == old,
                "CLI rejects all inactive capture");
            Monitors.Live[0].Active = true;
        }

        private bool CliSaveInactive(string name) { return OfflineFlows.Command("/save", name) == 1; }
        public void Probe()
        {
            _currentOriginalName = "Editor";
            _current = new Layout { Name = _currentOriginalName };
            Store.Save(_current);
            _canvas.Layout = _current;
            _dirty = true;
            _current.Name = "Edited";
            ConfirmDialog.Choice = null;
            OfflineFlows.Check(!AskToSave() && _dirty && _current.Name == "Edited", "dismissal without explicit discard");
            _dirty = true;
            _current.Name = "Edited";
            ConfirmDialog.Choice = false;
            OfflineFlows.Check(AskToSave() && !_dirty && _current.Name == "Editor", "explicit discard restores saved profile");
            _dirty = true;
            _current.Name = "Blocked";
            Directory.CreateDirectory(Store.PathFor("Blocked"));
            bool threw = false;
            try { ApplyCurrent(); }
            catch (Exception) { threw = true; }
            OfflineFlows.Check(!threw && _dirty && !ApplyBusy.Active && _applyButton.IsEnabled &&
                !string.IsNullOrEmpty(status), "apply save failure releases latch and retains edits");
            ApplyBusy.End();
            ConfirmDialog.Choice = true;
            bool stayed = false;
            try { stayed = !AskToSave(); }
            catch (Exception) { }
            OfflineFlows.Check(stayed && _dirty, "save error blocks closing");
            Directory.Delete(Store.PathFor("Blocked"));
            OfflineFlows.Check(AskToSave() && !_dirty && !File.Exists(Store.PathFor("Editor")),
                "editor save retry completes rename");
            var decoy = new Layout { Name = "Blocked", Hotkey = "Ctrl+F3" };
            decoy.Save(Store.PathFor("Decoy"));
            _current.SourcePath = Store.PathFor("Unavailable");
            _current.Name = "Pending";
            _dirty = true;
            ConfirmDialog.Choice = false;
            OfflineFlows.Check(!AskToSave() && _dirty && _current.Name == "Pending",
                "missing source cannot discard against a namesake");

        }
    }

    public static class OfflineFlows
    {
        public static string Root;
        private static int failures;
        internal static void Check(bool ok, string name)
        {
            Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
            if (!ok) failures++;
        }

        private static void Storage()
        {
            var a = new Layout { Name = "Alpha", Order = 1 };
            var b = new Layout { Name = "Beta", Order = 0 };
            Store.Save(a);
            Store.Save(b);
            string original = File.ReadAllText(a.SourcePath);
            Faults.Blocked = a.SourcePath;
            Faults.FailStage = true;
            bool failed = false;
            try { Store.Save(a); } catch (IOException) { failed = true; }
            Faults.Blocked = null;
            Faults.FailStage = false;
            Check(failed && File.ReadAllText(a.SourcePath) == original, "staging failure never truncates original");
            Store.Save(a);
            string foreign = a.SourcePath + ".new";
            File.WriteAllText(foreign, "foreign");
            Store.Save(a);
            Check(File.Exists(foreign) && File.ReadAllText(foreign) == "foreign", "unrelated sidecar survives save");

            a.Name = "PendingRename";
            a.Displays.Add(new LayoutDisplay { Identity = "Pending" });
            var rows = new List<Layout> { a, b };
            Faults.Blocked = b.SourcePath;
            failed = false;
            try { Store.SaveOrder(rows); } catch (IOException) { failed = true; }
            Faults.Blocked = null;
            Check(failed && a.Order == 1 && b.Order == 0 && File.ReadAllText(a.SourcePath) == original,
                "second row failure rolls back disk and memory");
            Store.SaveOrder(rows);
            var persisted = Layout.Load(a.SourcePath);
            Check(persisted.Order == 0 && persisted.Name == "Alpha" && persisted.Displays.Count == 0 &&
                a.Name == "PendingRename" && a.Displays.Count == 1, "reorder persists only metadata");

            string source = b.SourcePath;
            b.Name = "Late";
            string late = Store.PathFor(b.Name);
            Directory.CreateDirectory(late);
            try { Store.Rename("Beta", b); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            Directory.Delete(late);
            File.WriteAllText(late, "other");
            failed = false;
            try { Store.Rename("Beta", b); } catch (IOException) { failed = true; }
            Check(failed && b.SourcePath == source && File.Exists(source) && File.ReadAllText(late) == "other",
                "retry cannot overwrite late destination");
            failed = false;
            try { Store.Save(new Layout { Name = "Late" }); } catch (IOException) { failed = true; }
            Check(failed && File.ReadAllText(late) == "other", "new profile cannot replace late destination");
        }

        internal static int Command(params string[] args)
        {
            TextWriter saved = Console.Out;
            try { Console.SetOut(TextWriter.Null); return Cli.Run(args); }
            finally { Console.SetOut(saved); }
        }

        public static int Run(string root)
        {
            Root = root;
            var original = new Layout { Name = "Desk", Hotkey = "Ctrl+F1", Auto = false };
            original.Displays.Add(new LayoutDisplay { Identity = "A", Width = 1920, Height = 1080 });
            Store.Save(original);
            string source = original.SourcePath;
            string initial = File.ReadAllText(source);
            Check(Command("/save", "Desk") == 1 && File.ReadAllText(source) == initial, "empty capture preserves existing file");
            Store.Save(original);
            Monitors.Live.Add(new MonitorInfo { Identity = "A", Active = true, Width = 800, Height = 600 });
            Check(Command("/save", "   ") == 2 && !File.Exists(Store.PathFor("   ")), "blank CLI name");
            Check(Command("-save", "Desk") == 0 && Store.LoadByName("Desk").Find("A").Width == 800 &&
                Store.LoadByName("Desk").Hotkey == original.Hotkey && !Store.LoadByName("Desk").Auto, "CLI retake keeps metadata");
            Check(Command("/auto") == 0 && Command("/state") == 0 && Command("/list") == 0 &&
                Applier.Calls == 0, "CLI diagnostic commands never apply");
            Check(Command("/apply", "missing") == 2 && Command("/aply") == 2 && Applier.Calls == 0, "CLI rejects missing and unknown");
            Check(Command("/switch", "Desk") == 1 && Applier.Calls == 1, "CLI propagates simulated apply failure");

            original.Name = "Next";
            string blocked = Store.PathFor(original.Name);
            Directory.CreateDirectory(blocked);
            bool failed = false;
            try { Store.Rename("Desk", original); }
            catch (UnauthorizedAccessException) { failed = true; }
            catch (IOException) { failed = true; }
            Check(failed && File.Exists(source) && original.SourcePath == source, "rename failure keeps source binding");
            Directory.Delete(blocked);
            Store.Rename("Desk", original);
            Check(!File.Exists(source) && Store.LoadAll().Count == 1, "rename retry leaves one profile");

            var row = new Layout { Name = "Row", Order = 9 };
            string rowPath = Store.PathFor(row.Name);
            Store.Save(row);
            Faults.Blocked = rowPath;
            var rows = new List<Layout> { row };
            try { Store.SaveOrder(rows); }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            Check(row.Order == 9, "failed reorder retains pending order");
            Faults.Blocked = null;
            Store.SaveOrder(rows);
            Check(File.Exists(rowPath) && Layout.Load(rowPath).Order == 0, "reorder retry writes row");

            Settings.Language = "en";
            Settings.AutoSwitch = false;
            File.AppendAllText(Path.Combine(Store.DataDir, "settings.ini"), "foreign = keep\n");
            Settings.AutoDownload = true;
            Check(!Settings.AutoSwitch && Settings.AutoDownload &&
                File.ReadAllText(Path.Combine(Store.DataDir, "settings.ini")).Contains("foreign = keep"), "external settings edit survives save");
            Check(Command("/lang", "CON") == 2 && Command("/lang", "auto") == 2, "reserved language codes");
            string folder = Path.Combine(Store.DataDir, "lang");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "zz.lang"), "language.name = First\\nSecond\ncommon.save = One\ncommon.save = Two\n");
            string label = LangFile.NameOf("zz");
            LangFile.WriteTemplate("zz");
            Check(label == "First\nSecond" && LangFile.NameOf("zz") == label, "language name template round trip");
            var strings = new Dictionary<string, string>();
            LangFile.Overlay("zz", strings);
            Check(strings["common.save"] == "Two" && strings.ContainsKey("upd.hours.few"), "translation override and plural export");

            Check(EdidInfo.Parse(new byte[127]) == null, "truncated EDID");
            var data = new byte[128];
            data[8] = 4; data[9] = 67; data[10] = 1; data[12] = 5;
            data[57] = 255; data[59] = 88; data[60] = 10;
            Check(EdidInfo.Parse(data).Identity == "ABC:0001:X", "EDID text serial preferred");
            FakeWatcher.Probe();
            var old = new Version(1, 0, 0);
            var next = new Version(1, 0, 1);
            Check(Logic.NeedsRetry(old, old, next, false, true) && !Logic.NeedsRetry(old, old, next, true, true) &&
                !Logic.NeedsRetry(next, old, next, false, false), "recovery requires damage and same folder");
            Check(Logic.Claim("failed", "a", "a|4", false, false, 5) == 2 &&
                Logic.Claim("failed", "a", "a|5", false, false, 5) == 0 &&
                Logic.Claim("failed", "a", "b|4", false, false, 5) == 0, "migration claim boot and binding");
            var asset = new Uri("https://github.com/example/demo/releases/download/v1/a.msi");
            Check(Logic.Source(asset, "example", "demo", "v1", "a.msi") &&
                !Logic.Source(asset, "example", "demo", "v2", "a.msi") &&
                !Logic.Storage(new Uri("http://release-assets.githubusercontent.com/file")), "offline transfer identity");
            Check(VersionText.MsiVersion("255.255.65535") != null && VersionText.MsiVersion("255.255.65536") == null &&
                !VersionText.CanUpgrade("1.0.1", "1.0.0", next), "MSI bounds and installed floor");
#if DEV
            int calls = ExplorerTap.Calls;
            Check(Command("/taskbar", "typo") == 2 && Command("/taskbar", "clear", "zz") == 2 &&
                Command("/taskbar", "clear", "#112233", "lines") == 2 && ExplorerTap.Calls == calls,
                "Dev CLI rejects invalid look, color and line");
            Check(Command("/taskbar", "clear", "#112233", "line") == 0 && ExplorerTap.Calls == calls + 1,
                "Dev CLI passes opaque RGB and line flag");
            new TransferProbe().Probe();
#endif
            new CanvasProbe().CheckGeometry();
            new EditorProbe().Probe();
            new EditorProbe().NewProfileProbe();
            Storage();
            return failures;
        }
    }
}
