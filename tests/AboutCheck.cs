// DIIISPL — monitor layout manager for Windows.
// Copyright (C) 2026 r.strlnkv
// Free software under the GNU General Public License v3 or later; see LICENSE.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DIIISPL
{
    internal static class AboutCheck
    {
        private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                if (child is T) yield return (T)child;
                if (child is DependencyObject)
                    foreach (T item in Find<T>((DependencyObject)child)) yield return item;
            }
        }

        private static void Click(Window window, string name)
        {
            Find<Button>(window).Single(b => name.Equals(b.Content))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        private static void Verify(AboutWindow window, string version, string id)
        {
            var check = Find<CheckBox>(window).Single(b => Text.AutoCheckLabel.Equals(b.Content));
            var download = Find<CheckBox>(window).Single(b => Text.AutoDownloadLabel.Equals(b.Content));
            if (check.IsChecked != true || download.IsChecked != false) throw new Exception("Unexpected defaults");
            download.IsChecked = true;
            if (!Settings.AutoDownload) throw new Exception("Opt-in lost");
            check.IsChecked = false;
            if (Settings.AutoCheck || Settings.AutoDownload || download.IsEnabled)
                throw new Exception("Opt-out failed");
            check.IsChecked = true;
            if (Settings.AutoDownload) throw new Exception("Unexpected reactivation");
            string channel = BuildInfo.Channel;
            string badge = channel == "stable" ? null : channel.ToUpperInvariant();
            foreach (string feed in new[] { "dev", "stable" })
            {
                Click(window, feed == "dev" ? "Dev" : "Stable");
                if (Settings.Channel != feed) throw new Exception("Feed switch failed");
                var content = (FrameworkElement)window.Content;
                content.Measure(new Size(460, 900));
                content.Arrange(new Rect(0, 0, 460, 900));
                var labels = Find<TextBlock>(window).ToList();
                var row = (StackPanel)labels.Single(t => t.Text == App.AppTitle).Parent;
                if (row.Children.Count != (badge == null ? 1 : 2) ||
                    (badge != null && !Find<TextBlock>(row).Any(t => t.Text == badge && t.ActualWidth > 0)))
                    throw new Exception("Unexpected badge or empty space in " + channel);
                foreach (string value in new[] { version, id, "1" })
                    if (!labels.Any(t => t.Text == value && t.ActualWidth > 0))
                        throw new Exception("Missing number " + value);
            }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                if (!ApplyBusy.Begin()) throw new Exception("Initial display gate");
                if (App.ReserveUpdate(() => { throw new Exception("Prompt during display change"); }) ||
                    !ApplyBusy.Active) throw new Exception("Lost active display operation");
                ApplyBusy.End();
                if (App.ReserveUpdate(() => false) || ApplyBusy.Active) throw new Exception("Canceled exit");
                try { App.ReserveUpdate(() => { throw new IOException(); }); }
                catch (IOException) { }
                if (ApplyBusy.Active || !App.ReserveUpdate(() => true) || ApplyBusy.Begin())
                    throw new Exception("Exit did not reserve the display gate exclusively");
                ApplyBusy.End();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(Theme.Build());
                App.Updates = new WindowsDelivery.UpdateSession<Updater.Release>(
                    delegate(string channel, out string error) { error = null; return null; },
                    delegate(Updater.Release release, WindowsDelivery.Transfer transfer, out string error) { throw new Exception("No download expected"); }, file => { }, release => release.Tag,
                    run => run(), () => 0, null, run => run());
                App.ConfigureUpdates();
                Settings.Language = args[0];
                File.WriteAllText(Store.PathFor("Test"), "[profile]\nname = Test");
                if (Text.Code != args[0]) throw new Exception("Wrong language");
                if (bool.Parse(args[3]))
                {
                    var manager = new MainWindow();
                    Exception failure = null;
                    bool opened = false;
                    app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate
                    {
                        var dialog = app.Windows.OfType<AboutWindow>().Single();
                        try { opened = true; Verify(dialog, args[1], args[2]); }
                        catch (Exception ex) { failure = ex; }
                        finally { dialog.Close(); }
                    }));
                    Click(manager, Text.About);
                    if (!opened || failure != null) throw new Exception("About dialog failed", failure);
                }
                else
                {
                    var dialog = new AboutWindow();
                    try { Verify(dialog, args[1], args[2]); }
                    finally { dialog.Close(); }
                }
                Console.WriteLine("OK {0} {1} {2}", Text.Code, args[1], args[2]);
                return 0;
            }
            catch (Exception ex) { Console.WriteLine(ex); return 1; }
        }
    }
}
