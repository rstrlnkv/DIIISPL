// DIIISPL — synthetic profile checks. No Windows calls or application data.
// Copyright (C) 2026 r.strlnkv
// Free software under the GNU General Public License v3 or later; see LICENSE.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace DIIISPL
{
    public static class ProfileCheck
    {
        private static int failures;
        private static int checks;

        private static void Check(bool ok, string name)
        {
            checks++;
            if (!ok) { failures++; Console.WriteLine("FAIL " + name); }
        }

        private static Native.DISPLAYCONFIG_PATH_INFO Route(uint targetAdapter, uint sourceAdapter, uint id)
        {
            var path = new Native.DISPLAYCONFIG_PATH_INFO();
            path.targetInfo.adapterId.LowPart = targetAdapter;
            path.targetInfo.targetAvailable = 1;
            path.sourceInfo.adapterId.LowPart = sourceAdapter;
            path.sourceInfo.id = id;
            return path;
        }

        private static List<Native.DISPLAYCONFIG_PATH_INFO>[] Match(Native.DISPLAYCONFIG_PATH_INFO[] routes,
            List<List<MonitorInfo>> groups)
        {
            int failed;
            return DisplaySources.Allocate(routes, groups, out failed);
        }

        // Compare every three-by-three availability matrix against all six assignments.
        private static void CheckAllSmallGraphs()
        {
            var groups = new List<List<MonitorInfo>>();
            for (uint i = 0; i < 3; i++)
            {
                var m = new MonitorInfo();
                m.Adapter.LowPart = i;
                groups.Add(new List<MonitorInfo> { m });
            }
            for (int mask = 0; mask < 512; mask++)
            {
                var routes = new List<Native.DISPLAYCONFIG_PATH_INFO>();
                for (int bit = 0; bit < 9; bit++)
                    if ((mask & (1 << bit)) != 0) routes.Add(Route((uint)(bit / 3), 0, (uint)(bit % 3)));

                bool possible = false;
                for (int a = 0; a < 3; a++)
                    for (int b = 0; b < 3; b++)
                    {
                        if (a == b) continue;
                        int c = 3 - a - b;
                        int required = (1 << a) | (1 << (3 + b)) | (1 << (6 + c));
                        if ((mask & required) == required) possible = true;
                    }

                var result = Match(routes.ToArray(), groups);
                bool valid = (result != null) == possible;
                if (result != null)
                {
                    var used = new HashSet<uint>();
                    for (int i = 0; i < 3; i++)
                    {
                        var path = result[i][0];
                        uint id = path.sourceInfo.id;
                        valid &= path.targetInfo.adapterId.Key == (ulong)i && used.Add(id) &&
                            (mask & (1 << (3 * i + (int)id))) != 0;
                    }
                }
                Check(valid, "matching matrix " + mask);
            }
        }

        private static void CheckMatching()
        {
            var a = new MonitorInfo { Active = true };
            var b = new MonitorInfo { Active = true };
            b.Adapter.LowPart = 1;
            var groups = new List<List<MonitorInfo>> { new List<MonitorInfo> { a }, new List<MonitorInfo> { b } };
            var routes = new[] { Route(0, 0, 0), Route(0, 0, 1), Route(1, 0, 0) };
            for (int order = 0; order < 2; order++)
            {
                for (int i = 0; i < 6; i++)
                {
                    int j = i % 2;
                    var tmp = routes[j];
                    routes[j] = routes[j + 1];
                    routes[j + 1] = tmp;
                    var result = Match(routes, groups);
                    Check(result != null && result[order][0].sourceInfo.id == 1 &&
                        result[1 - order][0].sourceInfo.id == 0, "flexible and constrained groups");
                }
                Check(Match(new[] { Route(0, 0, 0), Route(1, 0, 0) }, groups) == null,
                    "two groups with only one common choice");
                var both = Match(new[] { Route(0, 0, 0), Route(0, 0, 1), Route(1, 0, 0), Route(1, 0, 1) }, groups);
                Check(both != null && both[0][0].sourceInfo.id == 0 && both[1][0].sourceInfo.id == 1,
                    "preserve greedy success");
                groups.Reverse();
            }
        }

        private static void CheckAllocation()
        {
            var a = new MonitorInfo { Active = true, SourceId = 7 };
            var b = new MonitorInfo { Active = true, SourceId = 7 };
            b.Adapter.LowPart = 1;
            a.SourceAdapter.LowPart = b.SourceAdapter.LowPart = 9;
            var pair = new List<MonitorInfo> { a, b };
            var single = new List<List<MonitorInfo>> { pair };
            var split = new[] { Route(0, 0, 0), Route(1, 1, 0) };
            Check(Match(split, single) == null,
                "disjoint source adapters cannot clone");
            Check(Match(split, new List<List<MonitorInfo>> { new List<MonitorInfo> { a }, new List<MonitorInfo> { b } }) != null,
                "independent desktops may reuse a numeric ID");
            var routes = new[] { Route(1, 9, 7), Route(0, 8, 1), Route(0, 9, 7), Route(1, 8, 1) };
            var active = Match(routes, single)[0];
            Check(active != null && active.Count == 2 && active[0].sourceInfo.adapterId.Key == 9 &&
                active[1].sourceInfo.adapterId.Key == 9 && active[0].sourceInfo.id == 7 &&
                active[1].sourceInfo.id == 7 && active[0].targetInfo.adapterId.Key == 0 &&
                active[1].targetInfo.adapterId.Key == 1, "prefer current common source in member order");
            Array.Reverse(routes);
            var next = Match(routes, new List<List<MonitorInfo>> { pair, pair })[1];
            Check(next != null && next[0].sourceInfo.id == 1 && next[1].sourceInfo.id == 1,
                "reserve common source once");
            Check(Match(routes, new List<List<MonitorInfo>> { pair, pair, pair }) == null, "exhausted candidates");
            routes[0].targetInfo.targetAvailable = 0;
            routes[1].targetInfo.targetAvailable = 0;
            Check(Match(routes, single) == null, "ignore unavailable inactive paths");
            routes[1].flags = Native.DISPLAYCONFIG_PATH_ACTIVE;
            Check(Match(routes, single) != null, "retain active paths");
        }

        public static int Run(string directory)
        {
            string path = Path.Combine(directory, "fixture.layout");
            File.WriteAllText(path, "[profile]\nname=Test\ntaskbar=clear\n[taskbar]\nversion=2\nfuture=abc\n" +
                "[display]\nid=a\nwidth=999\n[display]\nwidth=5\n[display]\nid=A\nwidth=100\nheight=50\n" +
                "primary=1\nhz=NaN\nhdr=8\nrotation=8\nclone=4\n[display]\nid=B\nx=100\nwidth=100\nheight=50\n");
            Layout layout = Layout.Load(path);
            LayoutDisplay a = layout.Find("A"), b = layout.Find("B");
            Check(layout.Displays.Count == 2 && a.Width == 100, "last duplicate wins, blank ID dropped");
            Check(a.Hz == 0, "non-finite rate");
            Check(a.Rotation == 1 && a.Hdr == -1 && a.CloneGroup == -1 && layout.Auto, "legacy defaults");
            Layout saved = layout.DeepCopy();
            a.Width = 1;
            layout.RestoreFrom(saved);
            saved.Find("A").Width = 2;
            Check(layout.Find("A").Width == 100 && layout.SourcePath == path, "independent restore");
            layout.Save(path);
#if !DEV
            Check(File.ReadAllText(path).Contains("future=abc") && File.ReadAllText(path).Contains("taskbar = clear"),
                "stable preserves taskbar");
#endif
            layout = Layout.Load(path);
            a = layout.Find("A");
            b = layout.Find("B");
            var first = new MonitorInfo { Identity = "A", Active = true, Primary = true, Width = 100, Height = 50 };
            var second = new MonitorInfo { Identity = "B", Active = true, X = 100, Width = 100, Height = 50 };
            var live = new List<MonitorInfo> { first };
            Check(!layout.MatchesCurrent(live) && layout.ChangesNothing(live), "absent secondary");
            var profiles = new List<Layout> { layout };
            Check(AutoSwitch.Pick(AutoSwitch.Composition(live), profiles) == null, "missing auto target");
            live.Add(second);
            var composition = AutoSwitch.Composition(live);
            live.Reverse();
            Check(AutoSwitch.Same(composition, AutoSwitch.Composition(live)), "stable auto composition");
            Check(AutoSwitch.Pick(composition, profiles) == layout, "auto selection");
            layout.Auto = false;
            Check(AutoSwitch.Pick(composition, profiles) == null, "auto opt out");
            layout.Auto = true;
            second.Active = false;
            Check(!layout.ChangesNothing(live), "connected inactive");
            second.Active = true;
            second.SourceAdapter.LowPart = 1;
            Check(layout.MatchesCurrent(live) && layout.ChangesNothing(live), "adapter-local source IDs");
            second.SourceId = 1;
            for (int i = 0; i < 1000; i++)
            {
                live.Reverse();
                Check(layout.MatchesCurrent(live), "enumeration order");
            }
            Check(layout.OverlapProblem() == null, "touching edges");
            a.X = b.X = int.MaxValue - 10;
            Check(layout.OverlapProblem() != null, "overflowing edges");
            a.X = b.X = second.X = 0;
            a.CloneGroup = b.CloneGroup = 0;
            second.Primary = true;
            second.SourceId = 0;
            Check(!layout.ChangesNothing(live), "different adapters are not one clone source");
            second.SourceAdapter.LowPart = 0;
            Check(layout.ChangesNothing(live) && layout.OverlapProblem() == null, "same source clone");

            CheckAllocation();
            CheckMatching();
            CheckAllSmallGraphs();
            uint mods, vk;
            string error;
            Check(Hotkey.TryParse("Ctrl+Alt+Del", out mods, out vk, out error), "valid shortcut");
            Check(Hotkey.Matches("alt + Control + Delete", mods, vk), "shortcut aliases");
            Check(!Hotkey.Matches("Ctrl+Del", mods, vk), "different modifiers");
            Check(!Hotkey.TryParse("Ctrl+A+B", out mods, out vk, out error), "two keys");
            Check(Hotkey.TryParse("Ctrl++", out mods, out vk, out error) && vk == 0xBB, "literal plus");
            Check(!Hotkey.TryParse("Shift+A", out mods, out vk, out error), "unsafe shortcut");

            Store.DataDir = directory;
            string marker = Path.Combine(directory, "apply-busy");
            string stamp = Path.Combine(directory, "last-apply");
            File.WriteAllText(marker, "interrupted");
            using (var gate = ApplyGate.Enter())
            {
                Check(gate.Held && File.Exists(marker), "retain interrupted marker until completion");
                Directory.CreateDirectory(stamp);
                gate.Wait();
                gate.Stamp();
                Check(File.Exists(marker), "failed timestamp retains marker");
                Directory.Delete(stamp);
                gate.Stamp();
                Check(!File.Exists(marker) && File.Exists(stamp), "successful stamp clears marker");
            }

            int inside = 0, collisions = 0, entered = 0;
            var workers = new Thread[8];
            for (int i = 0; i < workers.Length; i++)
            {
                workers[i] = new Thread(delegate()
                {
                    for (int j = 0; j < 50; j++)
                        using (var gate = ApplyGate.Enter())
                        {
                            if (!gate.Held) continue;
                            if (Interlocked.Increment(ref inside) != 1) Interlocked.Increment(ref collisions);
                            Interlocked.Increment(ref entered);
                            Thread.Yield();
                            Interlocked.Decrement(ref inside);
                        }
                });
                workers[i].Start();
            }
            foreach (Thread worker in workers) worker.Join();
            Check(entered == 400 && collisions == 0, "serialized gate entries");

            for (int round = 0; round < 100; round++)
            {
                int winners = 0;
                var threads = new Thread[8];
                using (var start = new ManualResetEvent(false))
                {
                    for (int i = 0; i < threads.Length; i++)
                    {
                        threads[i] = new Thread(delegate()
                        {
                            start.WaitOne();
                            if (ApplyBusy.Begin()) Interlocked.Increment(ref winners);
                        });
                        threads[i].Start();
                    }
                    start.Set();
                    foreach (Thread thread in threads) thread.Join();
                }
                Check(winners == 1 && ApplyBusy.Active, "exclusive admission");
                ApplyBusy.End();
            }
            Console.WriteLine("{0} checks, {1} failures", checks, failures);
            return failures;
        }
    }
}
