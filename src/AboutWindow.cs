// DIIISPL — monitor layout manager for Windows.
// Copyright (C) 2026 r.strlnkv
// Free software under the GNU General Public License v3 or later; see LICENSE.

using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DIIISPL
{
    /// <summary>
    /// About: icon, version, author and update.
    ///
    /// Nothing about third-party code or the licence is here on purpose: the licence text travels
    /// with the program as the file LICENSE.txt, third-party code is described in NOTICE.md, and the
    /// page footer has a licence line. The exception is the Dev build: it
    /// carries third-party components, and the "Licences" button shows their licences.
    /// </summary>
    internal class AboutWindow : Window
    {
        private readonly TextBlock _updateStatus = new TextBlock();
        private readonly Button _updateAction = new Button();
        private readonly Button _stableButton = new Button();
        private readonly Button _devButton = new Button();
        private readonly TextBlock _channelHint = new TextBlock();

        private Updater.Release _found;      // the release found, if it is newer
        /// <summary>"What's new" under the found-release line — empty and invisible until something is found.</summary>
        private readonly StackPanel _notes = new StackPanel();
        private bool _busy;

        public AboutWindow()
        {
            Title = Text.About;
            Width = 560;
            MinWidth = 480;
            MinHeight = 520;

            // Height follows the content, not hard-coded. It used to be 700, and
            // the window always opened with a scrollbar — though only a couple of dozen
            // pixels did not fit. Scrolling inside stayed: on a short
            // screen it is needed, and the work area sets its ceiling.
            SizeToContent = SizeToContent.Height;
            MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height - 80);
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = (Brush)Application.Current.Resources["Bg"];
            UseLayoutRounding = true;

            Content = Build();
            SourceInitialized += delegate { Fluent.ApplyWindowStyling(this); };
            ShowChannel();
            ShowIdle();
            if (App.Updates != null)
            {
                App.Updates.Changed += SyncUpdates;
                Closed += delegate { App.Updates.Changed -= SyncUpdates; };
                SyncUpdates();
            }
        }

        // ---------------------------------------------------------------- layout
        private UIElement Build()
        {
            var stack = new StackPanel();
            stack.MaxWidth = 420;
            stack.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Margin = new Thickness(0, 28, 0, 24);

            stack.Children.Add(Mark());
            stack.Children.Add(NameRow());
            stack.Children.Add(Tagline());
            stack.Children.Add(Numbers());
            stack.Children.Add(Author());
            stack.Children.Add(UpdateCard());
            stack.Children.Add(Buttons());
            stack.Children.Add(Footer());

            var scroll = new ScrollViewer();
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroll.Padding = new Thickness(24, 0, 18, 0);
            scroll.Content = stack;
            Loaded += delegate { scroll.ScrollToTop(); };
            return scroll;
        }

        /// <summary>The program icon, large. Taken from the program itself — no separate file needed.</summary>
        private UIElement Mark()
        {
            var image = new Image();
            image.Width = 96;
            image.Height = 96;
            image.HorizontalAlignment = HorizontalAlignment.Center;
            image.Margin = new Thickness(0, 0, 0, 18);

            try
            {
                IntPtr handle = Native.LoadImage(Native.GetModuleHandle(null), "#32512",
                                                 Native.IMAGE_ICON, 256, 256, 0);
                if (handle != IntPtr.Zero)
                {
                    try
                    {
                        image.Source = Imaging.CreateBitmapSourceFromHIcon(
                            handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    }
                    finally { Native.DestroyIcon(handle); }
                }
            }
            catch { /* without the icon the page still reads fine */ }

            return image;
        }

        /// <summary>The installed build keeps its label when the user changes feeds.</summary>
        private UIElement NameRow()
        {
            var row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            row.HorizontalAlignment = HorizontalAlignment.Center;

            var name = new TextBlock();
            name.Text = App.AppTitle;
            name.FontSize = 34;
            name.FontWeight = FontWeights.SemiBold;
            name.FontFamily = (FontFamily)Application.Current.Resources["UiFontDisplay"];
            name.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(name);

            string label = Text.BuildBadge(BuildInfo.Channel);
            if (label == null) return row;

            var badge = new TextBlock();
            badge.Text = label;
            badge.FontSize = 11;
            badge.FontWeight = FontWeights.SemiBold;
            badge.Foreground = (Brush)Application.Current.Resources["AccentText"];
            badge.VerticalAlignment = VerticalAlignment.Center;

            var badgeBox = new Border();
            badgeBox.Background = (Brush)Application.Current.Resources["Accent"];
            badgeBox.CornerRadius = new CornerRadius(9);
            badgeBox.Padding = new Thickness(9, 3, 9, 4);
            badgeBox.Margin = new Thickness(10, 6, 0, 0);
            badgeBox.VerticalAlignment = VerticalAlignment.Center;
            badgeBox.Child = badge;
            row.Children.Add(badgeBox);
            return row;
        }

        private UIElement Tagline()
        {
            var t = new TextBlock();
            t.Text = Text.AboutTagline;
            t.Style = (Style)Application.Current.Resources["Caption"];
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.Margin = new Thickness(0, 6, 0, 20);
            return t;
        }

        /// <summary>Three numbers in a row: version, build number, how many profiles.</summary>
        private UIElement Numbers()
        {
            int profiles = 0;
            try { profiles = Store.LoadAll().Count; } catch { }

            var grid = new Grid();
            for (int i = 0; i < 3; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // The full version (with -dev.N) is longer than "0.2.4", so it gets a smaller size.
            Add(grid, 0, Updater.DisplayText, Text.AboutVersion, 18);
            string build = string.IsNullOrEmpty(BuildInfo.Identifier) ? BuildInfo.Number : BuildInfo.Identifier;
            Add(grid, 1, build, Text.AboutBuild, 22);
            Add(grid, 2, profiles.ToString(), Text.AboutProfiles, 22);

            var card = new Border();
            card.Style = (Style)Application.Current.Resources["Card"];
            card.Padding = new Thickness(18, 16, 18, 16);
            card.Margin = new Thickness(0, 0, 0, 12);
            card.Child = grid;
            return card;
        }

        private static void Add(Grid grid, int column, string value, string caption, double size)
        {
            var box = new StackPanel();
            box.Margin = new Thickness(3, 0, 3, 0);

            var big = new TextBlock();
            big.Text = value;
            big.FontSize = size;
            big.FontWeight = FontWeights.SemiBold;
            big.HorizontalAlignment = HorizontalAlignment.Center;
            // A long build ID must fit its column, including the last revision letter.
            box.Children.Add(new Viewbox { Height = 30, StretchDirection = StretchDirection.DownOnly, Child = big });

            var small = new TextBlock();
            small.Text = caption;
            small.FontSize = 10;
            small.Margin = new Thickness(0, 3, 0, 0);
            small.HorizontalAlignment = HorizontalAlignment.Center;
            small.Foreground = (Brush)Application.Current.Resources["TextTer"];
            box.Children.Add(small);

            Grid.SetColumn(box, column);
            grid.Children.Add(box);
        }

        private UIElement Author()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var label = new TextBlock();
            label.Text = Text.AboutAuthor;
            label.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(label);

            var right = new StackPanel();
            right.Orientation = Orientation.Horizontal;
            Grid.SetColumn(right, 1);

            var name = new TextBlock();
            name.Text = Text.AboutAuthorName;
            name.VerticalAlignment = VerticalAlignment.Center;
            name.Foreground = (Brush)Application.Current.Resources["TextSec"];
            right.Children.Add(name);

            UIElement telegram = Link("@r_strlnkv", "https://t.me/r_strlnkv");
            ((FrameworkElement)telegram).Margin = new Thickness(10, 0, 0, 0);
            right.Children.Add(telegram);

            grid.Children.Add(right);

            var card = new Border();
            card.Style = (Style)Application.Current.Resources["Card"];
            card.Padding = new Thickness(18, 14, 18, 14);
            card.Margin = new Thickness(0, 0, 0, 12);
            card.Child = grid;
            return card;
        }

        /// <summary>Update check and channel choice — in one card.</summary>
        private UIElement UpdateCard()
        {
            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition());
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _updateStatus.VerticalAlignment = VerticalAlignment.Center;
            _updateStatus.TextWrapping = TextWrapping.Wrap;
            _updateStatus.Margin = new Thickness(0, 0, 12, 0);
            top.Children.Add(_updateStatus);

            _updateAction.Style = (Style)Application.Current.Resources["Btn"];
            _updateAction.MinWidth = 108;
            _updateAction.Height = 32;
            _updateAction.Click += delegate { Act(); };
            Grid.SetColumn(_updateAction, 1);
            top.Children.Add(_updateAction);

            var line = new Border();
            line.Height = 1;
            line.Background = (Brush)Application.Current.Resources["Stroke"];
            line.Margin = new Thickness(0, 14, 0, 14);

            var bottom = new Grid();
            bottom.ColumnDefinitions.Add(new ColumnDefinition());
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var label = new TextBlock();
            label.Text = Text.AboutChannel;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new Thickness(0, 0, 12, 0);   // otherwise the caption bumps into the button
            bottom.Children.Add(label);

            var switcher = new StackPanel();
            switcher.Orientation = Orientation.Horizontal;
            Grid.SetColumn(switcher, 1);

            _stableButton.Content = Text.ChannelStable;
            _stableButton.Height = 30;
            _stableButton.MinWidth = 96;
            _stableButton.Click += delegate { SetChannel(Settings.Stable); };
            switcher.Children.Add(_stableButton);

            _devButton.Content = Text.ChannelDev;
            _devButton.Height = 30;
            _devButton.MinWidth = 76;
            _devButton.Margin = new Thickness(6, 0, 0, 0);
            _devButton.Click += delegate { SetChannel(Settings.Dev); };
            switcher.Children.Add(_devButton);

            bottom.Children.Add(switcher);

            _channelHint.Style = (Style)Application.Current.Resources["Caption"];
            _channelHint.TextWrapping = TextWrapping.Wrap;
            _channelHint.Margin = new Thickness(0, 10, 0, 0);

            var stack = new StackPanel();
            stack.Children.Add(top);
            _notes.Visibility = Visibility.Collapsed;
            stack.Children.Add(_notes);
            stack.Children.Add(line);
            stack.Children.Add(bottom);
            stack.Children.Add(_channelHint);
            UpdateOptions(stack);
            stack.Children.Add(LanguageRow());

            var card = new Border();
            card.Style = (Style)Application.Current.Resources["Card"];
            card.Padding = new Thickness(18, 16, 18, 16);
            card.Margin = new Thickness(0, 0, 0, 12);
            card.Child = stack;
            return card;
        }

        /// <summary>
        /// Language choice — next to the update channel, in the same card: both rows
        /// are about "what the program should be like", and both change once in a lifetime.
        ///
        /// There are exactly as many buttons as languages the program sees — built-in and
        /// ones lying around as files — and each is labelled in itself: a person looking for their own
        /// language recognises it by its spelling, not by a translation of its name into another.
        /// </summary>
        private UIElement LanguageRow()
        {
            var line = new Border();
            line.Height = 1;
            line.Background = (Brush)Application.Current.Resources["Stroke"];
            line.Margin = new Thickness(0, 14, 0, 14);

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var label = new TextBlock();
            label.Text = Text.AboutLanguage;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new Thickness(0, 0, 12, 0);
            row.Children.Add(label);

            var buttons = new WrapPanel();
            buttons.Orientation = Orientation.Horizontal;
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(buttons, 1);

            bool first = true;
            foreach (string code in Text.AvailableCodes())
            {
                string pick = code;
                var b = new Button();
                b.Content = Text.NameOf(code);
                b.Height = 30;
                b.MinWidth = 96;
                b.Margin = new Thickness(first ? 0 : 6, 0, 0, 0);
                b.Style = (Style)Application.Current.Resources[code == Text.Code ? "BtnAccent" : "Btn"];
                b.Click += delegate { SetLanguage(pick); };
                buttons.Children.Add(b);
                first = false;
            }
            row.Children.Add(buttons);

            var hint = new TextBlock();
            hint.Style = (Style)Application.Current.Resources["Caption"];
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Margin = new Thickness(0, 10, 0, 0);
            hint.Text = Text.LangRestart;

            var stack = new StackPanel();
            stack.Children.Add(line);
            stack.Children.Add(row);
            stack.Children.Add(hint);
            return stack;
        }

        /// <summary>
        /// Change language. A restart, not rebuilding windows on the fly: the windows are built in
        /// code, and walking through all of them without missing any is work that would have to be
        /// repeated with every new caption. A restart is more honest and does not lie.
        /// </summary>
        private void SetLanguage(string code)
        {
            if (code == Text.Code) return;

            // Text.NameOf, not Lang.NativeName: a language that arrived as a file
            // has no built-in name, and the question would read "Switch to English?"
            // on pressing "Čeština".
            var ask = new ConfirmDialog(Text.LangRestartTitle(Text.NameOf(code)),
                                        Text.LangRestart, Text.LangRestartOk);
            ask.Owner = this;
            if (ask.ShowDialog() != true) return;

            // Choosing one's own system language is recorded as "as in Windows".
            // Otherwise going back to it would be impossible: there is no separate button
            // for that, and an explicit choice once made beats the system forever —
            // including when the person later changes the language of Windows itself.
            string keep = code == Text.Resolve(Text.Auto) ? Text.Auto : code;

            var app = Application.Current as App;
            if (app != null) app.RestartForLanguage(keep);
        }

        private UIElement Buttons()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.Margin = new Thickness(0, 0, 0, 12);

            var news = new Button();
            news.Style = (Style)Application.Current.Resources["Btn"];
            news.Content = Text.WhatsNew;
            news.Height = 38;
            news.Margin = new Thickness(0, 0, 6, 0);
            news.Click += delegate { ShowChangelog(); };
            grid.Children.Add(news);

            var github = new Button();
            github.Style = (Style)Application.Current.Resources["Btn"];
            github.Content = "GitHub";
            github.Height = 38;
            github.Margin = new Thickness(6, 0, 0, 0);
            github.Click += delegate { Updater.OpenPage(Updater.ProjectPage); };
            Grid.SetColumn(github, 1);
            grid.Children.Add(github);

#if DEV
            // Only Dev bundles third-party components, so only Dev has a Licences page.
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition());
            var licenses = new Button();
            licenses.Style = (Style)Application.Current.Resources["Btn"];
            licenses.Content = Text.AboutLicenses;
            licenses.Height = 38;
            licenses.Margin = new Thickness(0, 12, 0, 0);
            licenses.Click += delegate { new LicensesWindow { Owner = this }.ShowDialog(); };
            Grid.SetRow(licenses, 1);
            Grid.SetColumnSpan(licenses, 2);
            grid.Children.Add(licenses);
#endif

            return grid;
        }

        /// <summary>Release history — in its own window, from what lies inside the program.</summary>
        private void ShowChangelog()
        {
            var window = new ChangelogWindow();
            window.Owner = this;
            window.ShowDialog();
        }

        private UIElement Footer()
        {
            var t = new TextBlock();
            t.Text = Text.AboutFooter(App.AppTitle);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.Margin = new Thickness(0, 8, 0, 0);
            t.FontSize = 11;
            t.Foreground = (Brush)Application.Current.Resources["TextTer"];
            return t;
        }

        // ---------------------------------------------------------------- update
        private CheckBox _autoCheck, _autoDownload;
        private Button _cancelDownload, _checkAgain;
        private TextBlock _lastCheck;

        private void UpdateOptions(StackPanel stack)
        {
            _autoCheck = new CheckBox { Content = Text.AutoCheckLabel,
                IsChecked = Settings.AutoCheck, Margin = new Thickness(0, 12, 0, 0) };
            _autoDownload = new CheckBox { Content = Text.AutoDownloadLabel,
                IsChecked = Settings.AutoDownload, Margin = new Thickness(0, 8, 0, 0) };
            _autoCheck.SetResourceReference(Control.ForegroundProperty, "Text");
            _autoDownload.SetResourceReference(Control.ForegroundProperty, "Text");
            RoutedEventHandler checkChanged = delegate
            {
                Settings.AutoCheck = _autoCheck.IsChecked == true;
                if (!Settings.AutoCheck) { Settings.AutoDownload = false; _autoDownload.IsChecked = false; }
                SaveUpdateOptions();
            };
            _autoCheck.Checked += checkChanged;
            _autoCheck.Unchecked += checkChanged;
            RoutedEventHandler downloadChanged = delegate
            {
                if (Settings.AutoDownload == (_autoDownload.IsChecked == true)) return;
                Settings.AutoDownload = _autoDownload.IsChecked == true;
                SaveUpdateOptions();
            };
            _autoDownload.Checked += downloadChanged;
            _autoDownload.Unchecked += downloadChanged;
            stack.Children.Add(_autoCheck);
            stack.Children.Add(_autoDownload);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            _lastCheck = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            _lastCheck.SetResourceReference(StyleProperty, "Caption");
            _cancelDownload = new Button { Content = Text.Cancel, Height = 30 };
            _cancelDownload.SetResourceReference(StyleProperty, "Btn");
            _cancelDownload.Click += delegate { App.Updates.Cancel(); };
            _checkAgain = new Button { Content = Text.CheckButton, Height = 30 };
            _checkAgain.SetResourceReference(StyleProperty, "Btn");
            _checkAgain.Click += delegate { App.Updates.Check(); };
            actions.Children.Add(_lastCheck);
            actions.Children.Add(_cancelDownload);
            actions.Children.Add(_checkAgain);
            stack.Children.Add(actions);
            RefreshOptions();
        }

        private void SaveUpdateOptions()
        {
            App.ConfigureUpdates();
        }

        private void RefreshOptions()
        {
            var updates = App.Updates;
            bool available = updates != null && !updates.Busy;
            _autoCheck.IsEnabled = available;
            _autoDownload.IsEnabled = available && Settings.AutoCheck;
            _cancelDownload.Visibility = updates != null && updates.CanCancel ? Visibility.Visible : Visibility.Collapsed;
            _checkAgain.Visibility = available && updates.Offer != null && !updates.Waiting ? Visibility.Visible : Visibility.Collapsed;
            _lastCheck.Text = Updater.Ago(Settings.LastCheck);
            _lastCheck.Visibility = updates != null && (updates.Offer != null || updates.Current ||
                updates.Busy || updates.Error != null || updates.Launched) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void SetChannel(string channel)
        {
            if (_busy || Settings.Channel == channel) return;
            Settings.Channel = channel;
            Settings.LastCheck = null;
            ShowChannel();
            App.ConfigureUpdates();
        }

        private void ShowChannel()
        {
            bool dev = Settings.Channel == Settings.Dev;

            _stableButton.Style = (Style)Application.Current.Resources[dev ? "Btn" : "BtnAccent"];
            _devButton.Style = (Style)Application.Current.Resources[dev ? "BtnAccent" : "Btn"];
            // The caption must name the difference, not hint at it. It used to read
            // "with the unfinished bits" — a choice between two channels that does not
            // say what one has and the other lacks.
            _channelHint.Text = dev
                ? Text.ChannelDevHint
                : Text.ChannelStableHint;
        }

        /// <summary>Normal view: when checked and the "Check now" button.</summary>
        private void ShowIdle()
        {
            SetBusy(false);
            _updateStatus.Text = Updater.Ago(Settings.LastCheck);
            ShowHighlights(null);
            _updateStatus.Foreground = (Brush)Application.Current.Resources["TextSec"];
            _updateAction.Content = Text.CheckButton;
            _updateAction.Style = (Style)Application.Current.Resources["Btn"];
        }

        private void SetBusy(bool busy)
        {
            // A response from the previous feed must never enable its Update button.
            _busy = busy;
            _stableButton.IsEnabled = _devButton.IsEnabled = _updateAction.IsEnabled = !busy;
        }

        /// <summary>
        /// Show "what's new" right here. The release description is already downloaded:
        /// it used to be parsed and thrown away, and the person went to the browser
        /// for the same text. Old releases have no such section — then we show nothing.
        /// </summary>
        private void ShowHighlights(Updater.Release release, int limit = 5)
        {
            _notes.Children.Clear();
            _notes.Visibility = Visibility.Collapsed;
            if (release == null) return;

            int more;
            var lines = Updater.Highlights(release, limit, out more);
            if (lines.Count == 0) return;

            foreach (string s in lines)
            {
                var t = new TextBlock();
                t.Style = (Style)Application.Current.Resources["Caption"];
                t.Text = "•  " + s;
                t.TextWrapping = TextWrapping.Wrap;
                t.Margin = new Thickness(0, 6, 0, 0);
                _notes.Children.Add(t);
            }

            if (more > 0)
            {
                // The latest GitHub page omits changes from the earlier releases.
                var link = new Button();
                link.Style = (Style)Application.Current.Resources["BtnSubtle"];
                link.Content = Text.MoreInNotes(more);
                link.Margin = new Thickness(0, 8, 0, 0);
                link.HorizontalAlignment = HorizontalAlignment.Left;
                link.Click += delegate { ShowHighlights(release, limit + 10); };
                _notes.Children.Add(link);
            }
            _notes.Visibility = Visibility.Visible;
        }

        private void Say(string text, bool alarming)
        {
            _updateStatus.Text = text;
            _updateStatus.Foreground = (Brush)Application.Current.Resources[alarming ? "Text" : "TextSec"];
        }

        private void SyncUpdates()
        {
            var updates = App.Updates;
            RefreshOptions();
            SetBusy(updates.Busy);
            if (_found != updates.Offer)
            {
                _found = updates.Offer;
                ShowHighlights(_found);
            }
            _updateAction.Content = _found == null ? Text.CheckButton :
                updates.Ready ? Text.InstallNow : Text.DownloadNow;
            _updateAction.Style = (Style)Application.Current.Resources[_found == null ? "Btn" : "BtnAccent"];
            if (updates.Checking) Say(Text.Checking, false);
            else if (updates.Installing) Say(Text.Installing, false);
            else if (updates.Busy) Say(Text.Downloading + " " + updates.Progress, false);
            else if (updates.Error != null) Say(updates.Error, true);
            else if (updates.Waiting) Say(Text.NetworkWait, false);
            else if (updates.Launched) Say(Text.InstallerStarted, false);
            else if (_found != null) Say(Text.NewVersionFound(_found.Number) +
                (updates.Ready ? " · " + Text.PackageReady : ""), true);
            else if (updates.Current) Say(Text.UpToDate, false);
            else ShowIdle();
        }

        private void Act()
        {
            if (_busy) return;
            var updates = App.Updates;
            Updater.Release release = _found;
            if (release == null) { updates.Check(); return; }
            if (!updates.Ready) { updates.Start(); return; }
#if DEV
            // Leaving a Dev build for the common release is not just "a newer version":
            // the taskbar look disappears together with this build. This has to be
            // said before installing, not shown as an empty spot after it. The
            // settings in profiles survive the move — the file keeps them
            // as they are and gives them back if Dev is installed again.
            if (release != null && !release.Early)
            {
                var warn = new ConfirmDialog(Text.DowngradeTitle,
                    Text.DowngradeBody(release.Number),
                    Text.DowngradeOk);
                warn.Owner = this;
                if (warn.ShowDialog() != true) return;
            }
#endif
            updates.Take(release, Text.InstallerMismatch, delegate(string file)
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    string error;
                    var app = (App)Application.Current;
                    bool reserved = false;
                    bool started = Updater.Install(file, release, delegate
                    {
                        return Dispatcher.Invoke(new Func<bool>(delegate
                        {
                            return reserved = IsVisible && app.CanExitForUpdate();
                        }));
                    }, out error);
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (started) { app.ExitForUpdate(); return; }
                        if (reserved) ApplyBusy.End();
                        updates.Installed(error ?? (ApplyBusy.Active ? Text.BusyWait : ""));
                    }));
                });
            });
        }

        // ---------------------------------------------------------------- misc
        /// <summary>A link opened with whatever the system opens it with.</summary>
        private static UIElement Link(string text, string target)
        {
            var button = new Button();
            button.Style = (Style)Application.Current.Resources["BtnSubtle"];
            button.Content = text;
            button.Padding = new Thickness(0);
            button.HorizontalAlignment = HorizontalAlignment.Left;
            button.Foreground = (Brush)Application.Current.Resources["Accent"];
            button.Click += delegate { Updater.OpenPage(target); };
            return button;
        }
    }
}
