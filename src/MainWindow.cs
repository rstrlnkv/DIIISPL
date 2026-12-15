// DIIISPL — monitor layout manager for Windows.
// Copyright (C) 2026 r.strlnkv
// Free software under the GNU General Public License v3 or later; see LICENSE.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace DIIISPL
{
    internal class Item
    {
        public string Text;
        public object Value;
        public Item(string text, object value) { Text = text; Value = value; }
        public override string ToString() { return Text; }
    }

    internal class MainWindow : Window
    {
        public event Action ProfilesChanged;

        /// <summary>Say what would not fit in a hidden window. The tray listens.</summary>
        public event Action<string, bool> ApplyReported;

        /// <summary>The window went to the tray. The tray listens — it has something to say about it.</summary>
        public event Action HiddenToTray;

        private readonly ListBox _profileList = new ListBox();
        private readonly TextBlock _nameText = new TextBlock();
        private readonly TextBlock _nameHint = new TextBlock();
        private readonly TextBox _nameBox = new TextBox();
        private readonly Button _hotkeyButton = new Button();
        private Button _moreButton;
#if DEV
        private readonly Button _taskbarButton = new Button();   // Dev builds only
        // The screen with a strip at its bottom edge is the taskbar. This used to be
        // "TVMonitor" here: a monitor on a stand, in a program where
        // a monitor means a monitor.
        private const string TaskbarGlyph = "\uE90E";
        // Header and button row — to measure whether the caption fits in words.
        private Grid _headerGrid;
        private StackPanel _headerActions;
#endif
        private readonly Button _applyButton = new Button();
        private readonly Button _saveButton = new Button();
        private readonly MonitorCanvas _canvas = new MonitorCanvas();
        private readonly TextBlock _status = new TextBlock();
        private readonly Border _statusBar = new Border();

        private readonly CheckBox _enabledSwitch = new CheckBox();
        private readonly CheckBox _primarySwitch = new CheckBox();
        private readonly ComboBox _resCombo = new ComboBox();
        private readonly ComboBox _hzCombo = new ComboBox();
        private readonly ComboBox _rotCombo = new ComboBox();
        private readonly ComboBox _cloneCombo = new ComboBox();
        private readonly ComboBox _hdrCombo = new ComboBox();
        private readonly TextBlock _monitorTitle = new TextBlock();
        private readonly TextBlock _monitorSubtitle = new TextBlock();
        private readonly Border _propsPanel = new Border();

        private readonly WrapPanel _fieldsRow = new WrapPanel();
        private readonly TextBlock _offNote = new TextBlock();
        private UIElement _fieldRes, _fieldHz, _fieldRot, _fieldClone, _fieldHdr;

        private List<Layout> _profiles = new List<Layout>();
        private Layout _current;
        private string _currentOriginalName;
        private Dictionary<string, MonitorInfo> _live = new Dictionary<string, MonitorInfo>();
        private bool _updating;
        private bool _dirty;
        private bool _capturingHotkey;
        private bool _renaming;

        public MainWindow()
        {
            Title = "DIIISPL";
            Width = 1180;
            Height = 760;
            MinWidth = 960;
            MinHeight = 640;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = (Brush)Application.Current.Resources["Bg"];
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);

            Content = BuildUi();

#if DEV
            // The window width decides whether the taskbar button is captioned in words or with a number.
            SizeChanged += delegate { UpdateTaskbarButton(); };
#endif

            SourceInitialized += delegate { Fluent.ApplyWindowStyling(this); };
            PreviewKeyDown += OnPreviewKeyDown;

            // Leaving the window also leaves shortcut capture: otherwise the window stays
            // deaf to the keyboard, and on returning the person does not know it.
            Deactivated += delegate
            {
                if (!_capturingHotkey) return;
                _capturingHotkey = false;
                UpdateHeader();
                UpdateStatus(null);
            };
            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                e.Cancel = true;                  // the window is not closed but hidden in the tray

                // We accept the typed name rather than throw it away: the person typed it,
                // and silently losing it on window close is not justified. Done before
                // the save question — otherwise the name would not make it into it.
                if (_renaming) CommitRename(true, true);
                if (_dirty && !AskToSave()) return;

                // Unfinished modes are not carried into the tray with the window: otherwise on
                // the next open an input box with the old name hangs over the title,
                // or the window silently waits for a key press for a shortcut.
                CancelRename();
                _capturingHotkey = false;
                Hide();

                // The cross hides the window rather than closing the program. Silently, this reads
                // as "closed": then the person either wonders why a "closed"
                // program switches screens, or looks for the exit and cannot find it —
                // "Exit" is only in the icon menu, which one still has to guess exists.
                Raise(HiddenToTray);
            };

            ReloadLive();
            ReloadProfiles(null);
        }

        // ---------------------------------------------------------------- UI
        private UIElement BuildUi()
        {
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(248) });
            body.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetRow(body, 0);
            root.Children.Add(body);

            body.Children.Add(BuildSidebar());

            var main = BuildMain();
            Grid.SetColumn(main, 1);
            body.Children.Add(main);

            // The bottom strip appears only when there is something to say — otherwise the bottom of the window
            // would keep an empty step.
            _statusBar.Padding = new Thickness(20, 8, 20, 12);
            _statusBar.Visibility = Visibility.Collapsed;
            _status.Style = (Style)Application.Current.Resources["Caption"];
            // Wrapping, not an ellipsis: after applying, all the
            // warnings land here at once and did not fit in one line — the person
            // saw "Layout applied" and the truncated start of whatever went
            // wrong. There is nowhere to read them: the strip has no tooltip or scrolling.
            _status.TextWrapping = TextWrapping.Wrap;
            // The strip does not grow above four lines, and whatever does not fit
            // goes into the tooltip: truncating silently is the same ellipsis, only worse.
            _status.MaxHeight = 72;
            _statusBar.Child = _status;
            Grid.SetRow(_statusBar, 1);
            root.Children.Add(_statusBar);

            return root;
        }

        private UIElement BuildSidebar()
        {
            var panel = new Grid();
            panel.Margin = new Thickness(12, 8, 6, 12);
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // title
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // list header
            panel.RowDefinitions.Add(new RowDefinition());                              // list
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // "About"

            // The program name above the list — as in the MagicKeys window: first who this is,
            // then the content.
            var top = new StackPanel();
            top.Margin = new Thickness(10, 6, 10, 14);

            var brandName = new TextBlock();
            brandName.Text = App.AppTitle;
            brandName.Style = (Style)Application.Current.Resources["Subtitle"];
            top.Children.Add(brandName);

            var brandSub = new TextBlock();
            brandSub.Text = Text.AppTagline;
            brandSub.Style = (Style)Application.Current.Resources["Caption"];
            brandSub.Margin = new Thickness(0, 2, 0, 0);
            top.Children.Add(brandSub);

            panel.Children.Add(top);

            // Profile creation and actions on it are in the list header, next to its
            // title: they belong to the list, not to the window as a whole.
            //
            // The header is a separate grid row, not inside the title block: that one
            // has its own right margin, and the buttons ended up left of the list's right edge.
            // Here the right edge is shared with the list rows, and everything stands on one line.
            var headerRow = new Grid();
            headerRow.Margin = new Thickness(10, 0, 0, 6);
            Grid.SetRow(headerRow, 1);
            headerRow.ColumnDefinitions.Add(new ColumnDefinition());
            headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var header = new TextBlock();
            header.Text = Text.ProfilesHeader;
            header.Style = (Style)Application.Current.Resources["SectionHeader"];
            header.VerticalAlignment = VerticalAlignment.Center;
            headerRow.Children.Add(header);

            var headerButtons = new StackPanel();
            headerButtons.Orientation = Orientation.Horizontal;
            Grid.SetColumn(headerButtons, 1);

            var newButton = SmallButton("+", Text.NewProfileTip);
            newButton.Click += delegate { NewFromCurrent(); };
            headerButtons.Children.Add(newButton);

            var moreButton = SmallButton("···", Text.ProfileActionsTip);
            // Without a profile this button and "Shortcut" answered a press with
            // nothing: no action, no explanation. The neighbouring "Save" and "Apply"
            // are honestly greyed out in this state — there was a model already.
            moreButton.IsEnabled = false;
            _moreButton = moreButton;
            moreButton.Margin = new Thickness(2, 0, 0, 0);
            moreButton.Click += delegate
            {
                if (_current == null) return;
                var menu = BuildProfileMenu(_current);
                menu.PlacementTarget = moreButton;
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                menu.IsOpen = true;
            };
            headerButtons.Children.Add(moreButton);

            headerRow.Children.Add(headerButtons);
            panel.Children.Add(headerRow);

            _profileList.Background = Brushes.Transparent;
            _profileList.BorderThickness = new Thickness(0);
            _profileList.ItemContainerStyle = (Style)Application.Current.Resources["ProfileItem"];
            _profileList.SelectionChanged += delegate
            {
                if (_updating) return;
                var item = _profileList.SelectedItem as ListBoxItem;
                if (item == null) return;
                var layout = item.Tag as Layout;
                if (layout != null && !ReferenceEquals(layout, _current)) SelectProfile(layout);
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(_profileList, ScrollBarVisibility.Disabled);
            Grid.SetRow(_profileList, 2);
            panel.Children.Add(_profileList);

            // "About" — a row of the same kind as the profiles above: in MagicKeys
            // it is the same kind of list item, and the eye is more used to seeing a row here than a
            // button of another shape.
            var about = new Button();
            about.Style = (Style)Application.Current.Resources["BtnSubtle"];
            about.Content = Text.About;
            about.Padding = new Thickness(10, 8, 10, 8);
            about.Height = double.NaN;
            about.HorizontalContentAlignment = HorizontalAlignment.Left;
            about.HorizontalAlignment = HorizontalAlignment.Stretch;
            about.Margin = new Thickness(0, 8, 0, 0);
            about.Click += delegate { ShowAbout(); };
            Grid.SetRow(about, 3);
            panel.Children.Add(about);

            return panel;
        }

        /// <summary>A square button for one or two letters — for the list header.</summary>
        private static Button SmallButton(string caption, string tip)
        {
            var b = new Button();
            b.Style = (Style)Application.Current.Resources["BtnSubtle"];
            b.Content = caption;
            b.Width = 28;
            b.Height = 26;
            b.Padding = new Thickness(0);
            b.FontSize = 15;
            b.ToolTip = tip;
            return b;
        }

        private static UIElement Glyph(string glyph, string text)
        {
            var sp = new StackPanel();
            sp.Orientation = Orientation.Horizontal;
            var icon = new TextBlock();
            icon.Text = glyph;
            icon.FontFamily = (FontFamily)Application.Current.Resources["IconFont"];
            icon.FontSize = 14;
            icon.VerticalAlignment = VerticalAlignment.Center;
            icon.Margin = new Thickness(0, 0, 10, 0);
            sp.Children.Add(icon);
            var t = new TextBlock();
            t.Text = text;
            t.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(t);
            return sp;
        }

        private UIElement BuildMain()
        {
            var grid = new Grid();
            grid.Margin = new Thickness(8, 12, 20, 4);
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // --- header ---
            var header = new Grid();
            header.Margin = new Thickness(4, 0, 0, 14);
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
#if DEV
            _headerGrid = header;
#endif

            // By default the name is an ordinary heading. Editing is switched on by double-click,
            // the F2 key or the "Rename" item in the list on the left.
            var nameStack = new Grid();
            nameStack.HorizontalAlignment = HorizontalAlignment.Left;

            _nameText.Style = (Style)Application.Current.Resources["Subtitle"];
            _nameText.FontSize = 24;
            _nameText.VerticalAlignment = VerticalAlignment.Center;
            _nameText.Margin = new Thickness(2, 0, 0, 0);
            // The name must shrink more than seems reasonable. The button row
            // on the right grows with its content, and in a narrow window — especially in
            // Dev builds, which have one more button — the sum stops fitting:
            // at 240 the grid used to stick out past the edge and the buttons went beyond the
            // window border. A name under an ellipsis reads worse, but stays in place
            // and is fully visible in the list on the left.
            _nameText.MinWidth = 120;
            _nameText.TextTrimming = TextTrimming.CharacterEllipsis;
            _nameText.Cursor = Cursors.IBeam;
            _nameText.ToolTip = Text.RenameTip;
            _nameText.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ClickCount == 2) BeginRename();
            };
            nameStack.Children.Add(_nameText);

            _nameBox.Style = (Style)Application.Current.Resources["Input"];
            _nameBox.FontSize = 20;
            _nameBox.FontWeight = FontWeights.SemiBold;
            _nameBox.Height = 42;
            _nameBox.MinWidth = 320;
            _nameBox.MaxLength = 80;      // longer — and the file path would exceed the 260-character limit
            _nameBox.Visibility = Visibility.Collapsed;
            _nameBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { CommitRename(true); e.Handled = true; }
                else if (e.Key == Key.Escape) { CommitRename(false); e.Handled = true; }
            };
            _nameBox.LostFocus += delegate { if (_renaming) CommitRename(true, true); };
            nameStack.Children.Add(_nameBox);

            // Under the name is a line about what is in the profile: how many monitors and which
            // key. So the heading answers not only "what is this" but also "what is inside".
            var titleBlock = new StackPanel();
            titleBlock.VerticalAlignment = VerticalAlignment.Center;
            titleBlock.Children.Add(nameStack);
            _nameHint.Style = (Style)Application.Current.Resources["Caption"];
            _nameHint.Margin = new Thickness(4, 3, 0, 0);
            _nameHint.TextTrimming = TextTrimming.CharacterEllipsis;
            titleBlock.Children.Add(_nameHint);

            header.Children.Add(titleBlock);

            var actions = new StackPanel();
            actions.Orientation = Orientation.Horizontal;
            Grid.SetColumn(actions, 1);
#if DEV
            _headerActions = actions;
#endif

#if DEV
            // the taskbar look is a property of the profile, not of a monitor, so here
            _taskbarButton.Style = (Style)Application.Current.Resources["Btn"];
            _taskbarButton.Height = 42;
            _taskbarButton.Margin = new Thickness(0, 0, 8, 0);
            _taskbarButton.Click += delegate { OpenTaskbarSettings(); };
            actions.Children.Add(_taskbarButton);
#endif

            _hotkeyButton.Style = (Style)Application.Current.Resources["Btn"];
            _hotkeyButton.Height = 42;
            _hotkeyButton.Margin = new Thickness(0, 0, 8, 0);
            _hotkeyButton.Click += delegate { BeginHotkeyCapture(); };
            actions.Children.Add(_hotkeyButton);

            _saveButton.Style = (Style)Application.Current.Resources["Btn"];
            _saveButton.Height = 42;
            _saveButton.Content = Glyph("", Text.Save);
            _saveButton.Margin = new Thickness(0, 0, 8, 0);
            _saveButton.Click += delegate { SaveCurrent(true); };
            actions.Children.Add(_saveButton);

            _applyButton.Style = (Style)Application.Current.Resources["BtnAccent"];
            _applyButton.Height = 42;
            _applyButton.Content = Glyph("", Text.Apply);
            _applyButton.Click += delegate { ApplyCurrent(); };
            actions.Children.Add(_applyButton);

            header.Children.Add(actions);
            grid.Children.Add(header);

            // --- canvas ---
            var canvasCard = new Border();
            canvasCard.Style = (Style)Application.Current.Resources["Card"];
            canvasCard.Margin = new Thickness(4, 0, 0, 14);
            canvasCard.Child = _canvas;
            _canvas.SelectionChanged += delegate { UpdateProperties(); };
            _canvas.LayoutChanged += delegate { MarkDirty(); UpdateStatus(null); };
            _canvas.DropRequested += delegate
            {
                var d = _canvas.Selected;
                if (d != null) OnEnabledChanged(true, true);
            };
            Grid.SetRow(canvasCard, 1);
            grid.Children.Add(canvasCard);

            // --- properties of the selected monitor ---
            _propsPanel.Style = (Style)Application.Current.Resources["Card"];
            _propsPanel.Margin = new Thickness(4, 0, 0, 8);
            _propsPanel.Padding = new Thickness(18, 14, 18, 16);
            _propsPanel.Child = BuildProperties();
            Grid.SetRow(_propsPanel, 2);
            grid.Children.Add(_propsPanel);

            return grid;
        }

        /// <summary>
        /// Properties of the selected monitor.
        ///
        /// The fields are not nailed to the grid but assembled for the particular monitor: a disabled one
        /// has nothing to configure, a duplicated output cannot do HDR, and there is no
        /// point asking for a refresh rate if the resolution has only one. Showing everything always
        /// means making the eye filter out what does not apply.
        /// </summary>
        private UIElement BuildProperties()
        {
            var outer = new StackPanel();

            // The name on the left, "Primary" on the right in the same row: it is a property of the
            // monitor in the layout, not a mode setting, and fits better next to the name.
            var titleRow = new Grid();
            titleRow.Margin = new Thickness(0, 0, 0, 12);
            titleRow.ColumnDefinitions.Add(new ColumnDefinition());
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleLeft = new StackPanel();
            titleLeft.Orientation = Orientation.Horizontal;
            _monitorTitle.Style = (Style)Application.Current.Resources["Subtitle"];
            _monitorTitle.FontSize = 16;
            _monitorTitle.VerticalAlignment = VerticalAlignment.Center;
            titleLeft.Children.Add(_monitorTitle);
            _monitorSubtitle.Style = (Style)Application.Current.Resources["Caption"];
            _monitorSubtitle.Margin = new Thickness(12, 0, 0, 0);
            _monitorSubtitle.VerticalAlignment = VerticalAlignment.Center;
            titleLeft.Children.Add(_monitorSubtitle);
            titleRow.Children.Add(titleLeft);

            _primarySwitch.ToolTip = Text.PrimaryTip;
            UIElement primary = WrapSwitch(_primarySwitch, Text.PrimaryScreen);
            Grid.SetColumn(primary, 1);
            titleRow.Children.Add(primary);

            outer.Children.Add(titleRow);

            var switches = new StackPanel();
            switches.Margin = new Thickness(0, 0, 18, 0);
            switches.VerticalAlignment = VerticalAlignment.Center;
            switches.Children.Add(WrapSwitch(_enabledSwitch, Text.Enabled));

            _fieldRes = Field(Text.Resolution, _resCombo, 150);
            _fieldHz = Field(Text.Refresh, _hzCombo, 100);
            _fieldRot = Field(Text.Rotation, _rotCombo, 120);
            _fieldClone = Field(Text.Cloning, _cloneCombo, 170);
            _fieldHdr = Field(Text.Hdr, _hdrCombo, 120);

            _offNote.Style = (Style)Application.Current.Resources["Caption"];
            _offNote.Text = Text.TurnOnNote;
            _offNote.VerticalAlignment = VerticalAlignment.Center;

            _fieldsRow.Orientation = Orientation.Horizontal;
            outer.Children.Add(_fieldsRow);
            _fieldsRow.Children.Add(switches);

            _enabledSwitch.Checked += delegate { OnEnabledChanged(true, false); };
            _enabledSwitch.Unchecked += delegate { OnEnabledChanged(false, false); };
            _primarySwitch.Checked += delegate { OnPrimaryChanged(true); };
            _primarySwitch.Unchecked += delegate { OnPrimaryChanged(false); };
            _resCombo.SelectionChanged += delegate { OnResChanged(); };
            _hzCombo.SelectionChanged += delegate { OnHzChanged(); };
            _rotCombo.SelectionChanged += delegate { OnRotChanged(); };
            _cloneCombo.SelectionChanged += delegate { OnCloneChanged(); };
            _hdrCombo.SelectionChanged += delegate { OnHdrChanged(); };

            foreach (var c in new[] { _resCombo, _hzCombo, _rotCombo, _cloneCombo, _hdrCombo })
                c.Style = (Style)Application.Current.Resources["Combo"];

            return outer;
        }

        private UIElement WrapSwitch(CheckBox box, string text)
        {
            box.Style = (Style)Application.Current.Resources["Switch"];
            var t = new TextBlock();
            t.Text = text;
            box.Content = t;
            box.VerticalAlignment = VerticalAlignment.Center;
            box.Height = 34;
            return box;
        }

        private UIElement Field(string label, UIElement control, double width)
        {
            var sp = new StackPanel();
            sp.Width = width;
            sp.Margin = new Thickness(0, 0, 8, 0);
            var l = new TextBlock();
            l.Text = label;
            l.Style = (Style)Application.Current.Resources["Caption"];
            l.Margin = new Thickness(2, 0, 0, 6);
            sp.Children.Add(l);
            sp.Children.Add(control);
            return sp;
        }

        /// <summary>Keep in the properties row only what applies to this monitor.</summary>
        private void ShowFields(params UIElement[] fields)
        {
            while (_fieldsRow.Children.Count > 1) _fieldsRow.Children.RemoveAt(1);
            foreach (UIElement f in fields) if (f != null) _fieldsRow.Children.Add(f);
        }

        // ---------------------------------------------------------------- data
        public void ReloadLive()
        {
            _live.Clear();
            foreach (var m in Monitors.Enumerate()) _live[m.Identity] = m;
            _canvas.Live = _live;
        }

        /// <summary>
        /// Re-read the list, staying on the same profile and leaving unsaved changes alone.
        ///
        /// Called when the list must be refreshed not at the person's request: the
        /// screen picture changed, the window was brought back from the tray. Both places used to call
        /// `ReloadProfiles(null)`, which means "select the first": the person did
        /// nothing, and the selection jumped to someone else's profile. With an unsaved edit
        /// it was worse — a "Save changes?" question appeared out of nowhere.
        /// </summary>
        public void RefreshProfiles()
        {
            // While a rebuild is in progress, we do not touch the list at all: the screen picture change
            // is caused by the rebuild itself, and re-reading the list wipes out
            // both the "Rebuilding screens…" caption and the button's busy flag.
            if (ApplyBusy.Active) return;

            if (_dirty)
            {
                // We do not touch the unsaved by someone else's hands — but only the unsaved.
                // A just-connected monitor gets into the layout only here,
                // and without this call it appeared neither in the profile nor in the bottom row
                // until switching to another profile and back.
                if (_current != null)
                {
                    SyncLayoutWithLive(_current);
                    _canvas.Live = _live;
                    _canvas.Rebuild();
                }
                RefreshProfileList();
                SelectListItemFor(_current);
                UpdateHeader();
                UpdateProperties();
                return;
            }
            ReloadProfiles(_current != null ? _current.Name : null);
        }

        public void ReloadProfiles(string selectName)
        {
            _profiles = Store.LoadAll();
            RefreshProfileList();

            Layout target = null;
            if (selectName != null)
                foreach (var l in _profiles) if (l.Name == selectName) { target = l; break; }
            if (target == null && _profiles.Count > 0) target = _profiles[0];

            if (target != null) SelectProfile(target);
            else
            {
                _current = null;
                _canvas.Layout = null;
                _canvas.Rebuild();
                UpdateHeader();
                UpdateProperties();
                UpdateStatus(Text.NoProfilesHint);
            }
        }

        private void RefreshProfileList()
        {
            _updating = true;
            _profileList.Items.Clear();
            var live = new List<MonitorInfo>(_live.Values);

            foreach (var l in _profiles)
            {
                bool isActive = l.MatchesCurrent(live);

                var item = new ListBoxItem();
                item.Style = (Style)Application.Current.Resources["ProfileItem"];
                item.Tag = l;

                var sp = new StackPanel();

                var titleRow = new StackPanel();
                titleRow.Orientation = Orientation.Horizontal;

                var name = new TextBlock();
                name.Text = l.Name;
                name.FontWeight = FontWeights.SemiBold;
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                titleRow.Children.Add(name);

                // the active layout is marked with an accent-colour dot to the right of the name
                var dot = new System.Windows.Shapes.Ellipse();
                dot.Width = 7; dot.Height = 7;
                dot.Margin = new Thickness(8, 1, 0, 0);
                dot.VerticalAlignment = VerticalAlignment.Center;
                dot.Fill = (Brush)Application.Current.Resources["Accent"];
                dot.ToolTip = Text.ActiveDotTip;
                dot.Visibility = isActive ? Visibility.Visible : Visibility.Collapsed;
                titleRow.Children.Add(dot);

                sp.Children.Add(titleRow);

                var sub = new TextBlock();
                sub.Style = (Style)Application.Current.Resources["Caption"];
                sub.Margin = new Thickness(0, 2, 0, 0);
                int on = 0;
                foreach (var d in l.Displays) if (d.Enabled) on++;
                sub.Text = string.IsNullOrEmpty(l.Hotkey)
                    ? Text.MonitorsCount(on)
                    : (l.Hotkey + "   ·   " + Text.MonitorsCount(on));
                sp.Children.Add(sub);

                // There is deliberately no "applied now" row here: the dot by the name
                // says the same thing, and with it the list rows stop being the same
                // height and the list starts jumping on switching.

                item.Content = sp;
                item.ContextMenu = BuildProfileMenu(l);
                item.MouseDoubleClick += delegate { BeginRename(); };
                _profileList.Items.Add(item);
                if (ReferenceEquals(l, _current)) _profileList.SelectedItem = item;
            }
            _updating = false;
        }

        /// <summary>Editing the profile list: rename, reorder, delete.</summary>
        private ContextMenu BuildProfileMenu(Layout layout)
        {
            var menu = new ContextMenu();
            menu.Style = (Style)Application.Current.Resources["FlyoutMenu"];

            // The SelectProfile answer must be read: if the person changed their mind in
            // the unsaved-changes question, there was no switch, and "current" is the previous
            // profile. The item used to silently rename and delete not the row
            // that was clicked.
            menu.Items.Add(MenuAction(Text.Rename, "F2", delegate
            {
                if (!SelectProfile(layout)) return;
                BeginRename();
            }));
            menu.Items.Add(MenuAction(Text.MoveUp, "Alt+↑", delegate { MoveProfile(layout, -1); }));
            menu.Items.Add(MenuAction(Text.MoveDown, "Alt+↓", delegate { MoveProfile(layout, +1); }));

            // Exclusion from automation is also a profile property, so it lives
            // next to rename and order, not in the general settings.
            // The tick is set by hand, not via IsCheckable: after a click the person must
            // see the result only after the write to disk.
            var pick = new MenuItem();
            pick.Style = (Style)Application.Current.Resources["FlyoutMenuItem"];
            pick.Header = Text.AutoPick;
            pick.IsChecked = layout.Auto;
            pick.Click += delegate { ToggleAutoPick(layout); };
            menu.Items.Add(pick);

            var sep = new Separator();
            sep.Style = (Style)Application.Current.Resources["MenuSeparator"];
            menu.Items.Add(sep);

            menu.Items.Add(MenuAction(Text.Delete, "", delegate
            {
                if (!SelectProfile(layout)) return;
                DeleteCurrent();
            }));
            return menu;
        }

        /// <summary>
        /// Include or exclude a profile from automatic selection.
        ///
        /// Written to disk at once, as the shortcut and the order are:
        /// the decision is made by a click, and keeping it in memory until "Save"
        /// would mean losing it when the window closes.
        /// </summary>
        private void ToggleAutoPick(Layout layout)
        {
            if (!TryWriteProfile(delegate { Store.ToggleAuto(layout); })) return;
            RefreshProfileList();
            SelectListItemFor(_current);
            Raise(ProfilesChanged);
        }

        private MenuItem MenuAction(string header, string gesture, Action action)
        {
            var item = new MenuItem();
            item.Style = (Style)Application.Current.Resources["FlyoutMenuItem"];
            item.Header = header;
            item.InputGestureText = gesture;
            item.Click += delegate { action(); };
            return item;
        }

        private void MoveProfile(Layout layout, int delta)
        {
            int index = _profiles.IndexOf(layout);
            int target = index + delta;
            if (index < 0 || target < 0 || target >= _profiles.Count) return;

            _profiles.RemoveAt(index);
            _profiles.Insert(target, layout);
            if (!TryWriteProfile(delegate { Store.SaveOrder(_profiles); }))
            {
                _profiles.RemoveAt(target);
                _profiles.Insert(index, layout);
                return;
            }
            RefreshProfileList();

            // The selection stays on the profile that is open rather than jumping to the
            // moved one. Before, from another row's menu the list highlighted one thing,
            // while the header, canvas and "Save" referred to another.
            SelectListItemFor(_current);
            Raise(ProfilesChanged);
        }

        private void SelectListItemFor(Layout layout)
        {
            _updating = true;
            foreach (ListBoxItem item in _profileList.Items)
                if (ReferenceEquals(item.Tag, layout)) { _profileList.SelectedItem = item; break; }
            _updating = false;
        }

        /// <summary>
        /// Switch to a profile. False means "did not switch": the person changed their mind in
        /// the unsaved-changes question. Every caller must read the answer: a switch is
        /// usually followed by an action on the "current" profile, and if the
        /// switch did not happen, the action goes to the previous one. That is how the
        /// "Rename" item in another row's menu renamed the wrong one.
        /// </summary>
        private bool SelectProfile(Layout layout)
        {
            // Nowhere to switch — so nothing to do.
            //
            // This branch used to fall through and reset `_dirty` along with
            // `_currentOriginalName`. While the name went to disk at once, no harm
            // was done; now the name is an in-memory edit, and the reset cut it off from the file.
            // The open profile's menu items call exactly `SelectProfile(_current)`:
            // after "Rename" the window showed the new name and claimed
            // there was nothing to save, while the profile on disk stayed the old one — the edit
            // vanished silently or, conversely, spawned a second file.
            if (ReferenceEquals(layout, _current)) return true;

            // Edits used to be saved silently on any switch — so a profile could be
            // overwritten without noticing. Now the decision is always the user's.
            if (_dirty && _current != null)
            {
                // Changed their mind — return the selection to the previous profile, otherwise
                // the list would show one and the canvas would keep another.
                if (!AskToSave()) { SelectListItemFor(_current); return false; }
            }
            _current = layout;
            _currentOriginalName = layout.Name;
            _dirty = false;
            SyncLayoutWithLive(_current);
            _canvas.Layout = _current;
            // Which one to select is decided by the canvas itself: it also ensures that a selected one
            // always exists — otherwise the properties panel below would stay empty.
            _canvas.Rebuild();
            UpdateHeader();
            UpdateProperties();
            UpdateStatus(null);
            SelectListItemFor(layout);
            return true;
        }

        /// <summary>Adds to the profile the monitors it does not yet have (a new one was connected — it is visible at once).</summary>
        private void SyncLayoutWithLive(Layout layout)
        {
            foreach (var kv in _live)
            {
                if (layout.Find(kv.Key) != null) continue;
                var m = kv.Value;
                var d = new LayoutDisplay();
                d.Identity = m.Identity;
                d.Name = m.Name;
                d.Enabled = false;
                d.Width = m.PreferredWidth > 0 ? m.PreferredWidth : 1920;
                d.Height = m.PreferredHeight > 0 ? m.PreferredHeight : 1080;
                d.Hz = m.PreferredHz > 0 ? m.PreferredHz : 60;
                d.Hdr = -1;
                PlaceRightOfAll(layout, d);
                layout.Displays.Add(d);
            }
        }

        /// <summary>
        /// Place a monitor flush to the right of the layout.
        ///
        /// We count only the enabled ones: disabled ones in the profile keep coordinates
        /// from when they were in the layout, and by them the place was found far
        /// to the right — leaving a gap between monitors in empty space.
        /// </summary>
        private void PlaceRightOfAll(Layout layout, LayoutDisplay d)
        {
            int right = 0;
            foreach (var o in layout.Displays)
            {
                if (ReferenceEquals(o, d) || !o.Enabled) continue;
                right = Math.Max(right, o.X + o.DesktopWidth);
            }
            d.X = right;
            d.Y = 0;
        }

        // ---------------------------------------------------------------- actions
        private void NewFromCurrent()
        {
            if (!AskToSave()) return;
            ReloadLive();
            var layout = Layout.FromCurrent(Text.NewProfileName);
            if (!layout.HasActiveDisplay) { UpdateStatus(Text.CaptureFailed); return; }
            if (!TryWriteProfile(delegate
            {
                layout.Name = Store.UniqueName(layout.Name);
                Store.Save(layout);
            })) return;
            ReloadProfiles(layout.Name);
            Raise(ProfilesChanged);
            UpdateStatus(Text.ProfileCreated);
            // Asking to rename and not opening the field is asking in vain:
            // focus used to go to the hidden _nameBox, the cursor appeared
            // nowhere, and the typed text went nowhere.
            BeginRename();
        }

        private void DeleteCurrent()
        {
            if (_current == null) return;
            var dialog = new ConfirmDialog(Text.DeleteTitle, Text.DeleteBody(_current.Name), Text.Delete);
            dialog.Owner = this;
            if (dialog.ShowDialog() != true) return;

            Store.Delete(_current);
            _dirty = false;
            _current = null;
            ReloadProfiles(null);
            Raise(ProfilesChanged);
        }

        internal bool PrepareUpdate()
        {
            if (_renaming) CommitRename(true, true);
            return AskBeforeClosing();
        }

        /// <summary>
        /// Ask about unsaved changes before exiting the program. False — the person
        /// changed their mind, exit is not allowed. Called from the tray icon menu: there exit
        /// bypasses window close.
        /// </summary>
        public bool AskBeforeClosing()
        {
            if (!_dirty) return true;
            if (!IsVisible) Show();       // asking about a profile that cannot be seen is dishonest
            return AskToSave();
        }

        /// <summary>
        /// Ask about unsaved edits — silently overwriting a profile is not allowed.
        /// Returns whether to proceed with what was started: Esc means "I changed my mind",
        /// and then neither switching to another profile nor hiding the window is needed.
        /// </summary>
        private bool AskToSave()
        {
            if (_current == null || !_dirty) return true;
            // The second button is called "Don't save", not "Cancel". The dialog
            // appears on window close and on switching to another profile — there
            // "Cancel" reads as "stay and change nothing", while it did
            // exactly the opposite: silently discarded the edits.
            var dialog = new ConfirmDialog(Text.SaveTitle(_current.Name), Text.SaveBody, Text.Save, Text.DontSave);
            dialog.Owner = IsVisible ? this : null;

            dialog.ShowDialog();
            if (!dialog.Answer.HasValue) return false;
            return dialog.Answer.Value ? SaveCurrent(false) : DiscardEdits();
        }

        /// <summary>
        /// Return the profile to what is on disk.
        ///
        /// Clearing one flag was not enough: the edit stayed in the object, and the program
        /// thought there was nothing to save while showing the changed one. And the
        /// "Apply" button starts with `SaveCurrent`, i.e. it **would have written the discarded
        /// edit to disk and rotated the real monitor**. Discarding means
        /// re-reading, not forgetting.
        /// </summary>
        private bool DiscardEdits()
        {
            if (_current == null) return true;

            // We read our own file, not the first namesake by name: the name inside
            // the file and the file's own name can diverge, and then "Don't save"
            // would return the contents of someone else's profile.
            Layout fresh = null;
            try
            {
                fresh = string.IsNullOrEmpty(_current.SourcePath)
                    ? Store.LoadByName(_currentOriginalName) : Layout.Load(_current.SourcePath);
            }
            catch (System.IO.IOException) { }
            catch (UnauthorizedAccessException) { }
            if (fresh == null) { UpdateStatus(Text.ProfileReadFailed); return false; }

            _current.RestoreFrom(fresh);
            _dirty = false;
            _canvas.Rebuild();
            // The list too: it holds the name as plain text typed at the last
            // rebuild — without this the discarded name would remain in the row.
            RefreshProfileList();
            SelectListItemFor(_current);
            UpdateHeader();
            UpdateProperties();
            return true;
        }

        private bool TryWriteProfile(Action write)
        {
            try { write(); return true; }
            catch (System.IO.IOException) { }
            catch (UnauthorizedAccessException) { }
            UpdateStatus(Text.ProfileWriteFailed);
            return false;
        }

        private bool SaveCurrent(bool report)
        {
            if (_current == null) return false;
            if (!TryWriteProfile(delegate
            {
                if (string.IsNullOrWhiteSpace(_current.Name)) _current.Name = Store.UniqueName(Text.DefaultProfileName);
                _canvas.Normalize();
                Store.Rename(_currentOriginalName, _current);
            })) return false;
            _currentOriginalName = _current.Name;
            _dirty = false;
            _saveButton.IsEnabled = false;
            Raise(ProfilesChanged);
            if (report) UpdateStatus(Text.Saved);
            return true;
        }

        /// <summary>
        /// Apply the layout. The work runs in a background thread, not here.
        ///
        /// `Applier.Apply` used to be called right in the window thread, and inside it are pauses
        /// of seconds and retries: the window froze, Windows hung
        /// "Not responding" on the title, and there was no "applying…" at all.
        /// The person decided they had missed the button and pressed again once or twice —
        /// the presses piled up and after the thaw rebuilt the displays back to back.
        /// That is exactly the load from which on 19.08.2026 the machine went into a blue
        /// screen, and the only protection against it was a 1.2 s latch.
        /// </summary>
        private void ApplyCurrent()
        {
            if (_current == null) return;

            // Windows will not accept an overlapping layout — it would arrange the screens
            // its own way, and the profile would stay with impossible coordinates. Before,
            // overlap was only reported at the bottom, but applied anyway.
            //
            // The check goes before the busy flag: taking it for a refusal
            // is pointless, and leaving here without releasing it would grey out the button forever.
            string overlap = _canvas.OverlapProblem();
            if (overlap != null) { UpdateStatus(overlap); return; }

            // We ask for the busy flag before writing to disk: otherwise on "wait"
            // the profile is already saved and the unsaved flag cleared, although the phrase
            // promises that nothing happened.
            if (!ApplyBusy.Begin())
            {
                UpdateStatus(Text.BusyWait);
                return;
            }

            if (!SaveCurrent(false)) { ApplyBusy.End(); return; }

            // A copy goes to the thread, not the live profile. The window is no longer locked:
            // while the rebuild runs, the person can move monitors, and
            // "Don't save" calls Displays.Clear() — right under the hands of
            // Applier, which iterates this same list. At best a layout
            // that is neither on disk nor on the canvas would go to the screens;
            // at worst, an exception in a pool thread, where nobody catches it, i.e.
            // a silent process death in the middle of rebuilding the displays.
            Layout layout = _current.DeepCopy();
            _applyButton.IsEnabled = false;
            UpdateStatus(Text.Rebuilding);

            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                ApplyResult result;
                // The catch is mandatory: this is a pool thread, and an exception escaping from here
                // takes down the whole process — with the tray icon and the
                // hotkeys, in the middle of rebuilding the displays.
                try { result = Applier.Apply(layout); }
                catch (Exception ex)
                {
                    result = new ApplyResult();
                    result.Error = ex.Message;
                }
                finally { ApplyBusy.End(); }

                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _applyButton.IsEnabled = _current != null;

                    ReloadLive();
                    _canvas.Refresh();
                    RefreshProfileList();

                    // A hidden window will not show the result: the bottom strip would stay
                    // in the invisible window, and the next open would start clean.
                    // So where there is no one to tell, we call the one who has the tray.
                    var parts = new List<string>();
                    // The profile name in the line is mandatory: while the rebuild ran, the person
                    // could have moved to another profile, and "Layout applied" would refer
                    // to one that is no longer on screen.
                    if (result.Success) parts.Add(Text.ApplyDone(layout.Name));
                    else parts.Add(Text.ApplyFailedShort(layout.Name, result.Error));
                    foreach (string w in result.Warnings) parts.Add(w);
                    string text = string.Join("  ", parts.ToArray());
                    UpdateStatus(text);

                    // In the tray tooltip — only the first sentence and the count of the rest:
                    // it lives a few seconds, is truncated silently at 255 characters,
                    // and the whole set of warnings exceeds 255 easily.
                    if (!IsVisible)
                    {
                        string brief = parts[0];
                        if (parts.Count > 1) brief += Text.MoreNotes(parts.Count - 1);
                        Raise(ApplyReported, brief, !result.Success);
                    }
                }));
            });
        }

        private static void Raise(Action a) { if (a != null) a(); }

        private static void Raise(Action<string, bool> a, string text, bool alarming)
        {
            if (a != null) a(text, alarming);
        }

        // ---------------------------------------------------------------- properties
        // ---------------------------------------------------------------- renaming
        private void BeginRename()
        {
            if (_current == null) return;
            _renaming = true;
            _updating = true;
            _nameBox.Text = _current.Name;
            _updating = false;
            _nameText.Visibility = Visibility.Collapsed;
            _nameBox.Visibility = Visibility.Visible;
            _nameBox.Focus();
            _nameBox.SelectAll();
        }

        private void CommitRename(bool keep) { CommitRename(keep, false); }

        private void CommitRename(bool keep, bool fromFocusLoss)
        {
            if (!_renaming) return;

            if (keep && _current != null)
            {
                string name = _nameBox.Text.Trim();
                if (name.Length > 0 && name != _current.Name)
                {
                    // A name already taken by another profile is not accepted. It used to be:
                    // Store.Rename deleted its own file and wrote over someone else's — the namesake
                    // vanished silently, along with its whole layout.
                    //
                    // The field stays open: closing it and losing
                    // what was typed means making the person type it all again, and
                    // no longer seeing what did not fit.
                    string clash = Store.NameInUse(name, _currentOriginalName);
                    if (clash != null)
                    {
                        UpdateStatus(fromFocusLoss
                            ? Text.NameUnchanged(clash)
                            : Text.NameTaken(clash));

                        // Focus is returned only if the edit was confirmed by the person —
                        // Enter. Not when leaving with the mouse: pulling focus back
                        // from its loss handler means not letting the person out
                        // of the field until they guess a name.
                        if (!fromFocusLoss) { _nameBox.Focus(); _nameBox.SelectAll(); return; }
                    }
                    else
                    {
                        // The name is a profile edit like any other, and goes to
                        // disk together with everything else. Before, SaveCurrent stood here:
                        // renaming silently wrote the unsaved layout as well —
                        // without the question the program always asks
                        // elsewhere.
                        _current.Name = name;
                        MarkDirty();
                        RefreshProfileList();
                        SelectListItemFor(_current);
                    }
                }
            }

            _renaming = false;
            _nameBox.Visibility = Visibility.Collapsed;
            _nameText.Visibility = Visibility.Visible;
            UpdateHeader();
        }

        /// <summary>
        /// Write to the bottom strip the outcome of an apply not started from here — by hotkey
        /// or from the icon menu. Without this the full breakdown was nowhere:
        /// it does not fit in the tray tooltip, and it never reached the window, and the advice
        /// "open the window" led nowhere.
        /// </summary>
        public void ShowApplyResult(string profileName, ApplyResult result)
        {
            var parts = new List<string>();
            if (result.Success) parts.Add(Text.ApplyDone(profileName));
            else parts.Add(Text.ApplyFailedShort(profileName, result.Error));
            foreach (string w in result.Warnings) parts.Add(w);
            UpdateStatus(string.Join("  ", parts.ToArray()));
        }

        /// <summary>Close the name field, changing nothing.</summary>
        private void CancelRename()
        {
            if (!_renaming) return;
            _renaming = false;
            _nameBox.Visibility = Visibility.Collapsed;
            _nameText.Visibility = Visibility.Visible;
            UpdateHeader();
        }

        /// <summary>The "About" window. Opens both from here and from the tray icon menu.</summary>
        public void ShowAbout()
        {
            var window = new AboutWindow();
            if (IsVisible) window.Owner = this;
            window.ShowDialog();
        }

#if DEV
        /// <summary>Open a separate taskbar settings screen for the current profile.</summary>
        private void OpenTaskbarSettings()
        {
            if (_current == null) return;

            var before = _current.Taskbar.Copy();
            var window = new TaskbarWindow(_current.Name, _current.Taskbar);
            window.Owner = this;
            window.ShowDialog();

            // the preview changed the look on the fly, so we count it as changed by fact
            if (!SameSettings(before, _current.Taskbar)) MarkDirty();
            UpdateTaskbarButton();
            UpdateStatus(null);
        }

        private static bool SameSettings(TaskbarSettings a, TaskbarSettings b)
        {
            foreach (TaskbarState s in TaskbarSettings.Order)
                if (a[s].Serialize() != b[s].Serialize()) return false;
            return true;
        }

        private void UpdateTaskbarButton()
        {
            _taskbarButton.IsEnabled = _current != null;
            int on = 0;
            if (_current != null)
                foreach (TaskbarState s in TaskbarSettings.Order) if (_current.Taskbar[s].Enabled) on++;

            string count = on > 0 ? on.ToString(CultureInfo.InvariantCulture) : "";
            string words = on > 0 ? Text.TaskbarButtonN(on) : Text.TaskbarButton;

            // The caption in words while it fits. The button used to always
            // show a single number: the shrinking was done for a narrow window but applied
            // at any width — and in a wide window "4" next to "F16" said
            // nothing, while half of the header sat empty between the button and
            // the profile name.
            //
            // Whether it fits is not a pixel threshold but a measurement: the button row is asked
            // for its width and added to the name shrunk to the limit.
            // So the caption stays in words in English too, where it is shorter, and
            // shrinks where "Ctrl+Shift+F12" grew in the shortcut.
            bool compact = false;
            _taskbarButton.Content = Glyph(TaskbarGlyph, words);
            if (_headerGrid != null && _headerGrid.ActualWidth > 0)
            {
                _headerActions.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                compact = _headerActions.DesiredSize.Width + _nameText.MinWidth > _headerGrid.ActualWidth;
                if (compact) _taskbarButton.Content = Glyph(TaskbarGlyph, count);
            }

            // The tooltip holds what the button lacks. While the caption is in words,
            // repeating it is pointless; one shrunk to a number — on the contrary, needs naming.
            _taskbarButton.ToolTip = (ExplorerTap.Available ? Text.TaskbarTip : Text.TaskbarMissing)
                                     + (compact ? Environment.NewLine + words : "");
        }
#endif

        private void UpdateHeader()
        {
            // Shortcut capture lives exactly until the next redraw of the title.
            //
            // The flag used to be cleared only on Esc, Delete and a successful shortcut, while
            // the button got its normal caption back from here — from any place where
            // the profile changes. Both capture flags vanished, the capture itself
            // remained: the window stopped hearing the keyboard altogether, and the very first
            // key pressed went off as a hotkey into someone else's profile and straight to disk.
            _capturingHotkey = false;

            _updating = true;
            _nameText.Text = _current != null ? _current.Name : "";
            _nameHint.Text = DescribeCurrent();
            _applyButton.IsEnabled = _current != null && !ApplyBusy.Active;
#if DEV
            UpdateTaskbarButton();
#endif
            _saveButton.IsEnabled = _current != null && _dirty;
            _hotkeyButton.IsEnabled = _current != null;
            if (_moreButton != null) _moreButton.IsEnabled = _current != null;
            _hotkeyButton.Content = Glyph("", _current != null && !string.IsNullOrEmpty(_current.Hotkey)
                ? _current.Hotkey : Text.HotkeyButton);
            _updating = false;
        }

        /// <summary>A short line under the profile name: what is in it and how it is switched.</summary>
        private string DescribeCurrent()
        {
            if (_current == null) return "";

            int on = 0;
            foreach (var d in _current.Displays) if (d.Enabled) on++;

            var parts = new List<string>();
            parts.Add(on == 1 ? Text.OneMonitor : Text.MonitorsCount(on));
            if (!string.IsNullOrEmpty(_current.Hotkey)) parts.Add(Text.KeyLabel(_current.Hotkey));
#if DEV
            if (_current.Taskbar != null && _current.Taskbar.AnyEnabled) parts.Add(Text.OwnTaskbarLook);
#endif

            return string.Join(" · ", parts.ToArray());
        }

        private void UpdateProperties()
        {
            _updating = true;
            var d = _canvas.Selected;
            bool has = d != null;
            _propsPanel.IsEnabled = has;
            _propsPanel.Opacity = has ? 1.0 : 0.45;

            if (!has)
            {
                _monitorTitle.Text = Text.PickMonitor;
                _monitorSubtitle.Text = "";
                _resCombo.ItemsSource = null;
                _hzCombo.ItemsSource = null;
                ShowFields();
                _updating = false;
                return;
            }

            MonitorInfo live;
            _live.TryGetValue(d.Identity, out live);

            _monitorTitle.Text = d.Name;
            string subtitle = live != null
                ? (live.ConnectionType + " · " + (live.Active ? Text.NowOn : Text.NowOff))
                : Text.NowUnplugged;
            if (d.Enabled && d.CloneGroup >= 0) subtitle += " · " + Text.NoHdrInClone;
            _monitorSubtitle.Text = subtitle;

            _enabledSwitch.IsChecked = d.Enabled;
            _primarySwitch.IsChecked = d.Primary;
            _primarySwitch.IsEnabled = d.Enabled;

            // resolutions
            var resItems = new List<Item>();
            var resList = live != null ? live.Modes : new List<Resolution>();
            bool found = false;
            foreach (var r in resList)
            {
                resItems.Add(new Item(r.Width + " × " + r.Height, r));
                if (r.Width == d.Width && r.Height == d.Height) found = true;
            }
            if (!found)
            {
                var custom = new Resolution();
                custom.Width = d.Width; custom.Height = d.Height;
                custom.Rates.Add(d.Hz > 0 ? d.Hz : 60);
                resItems.Insert(0, new Item(d.Width + " × " + d.Height, custom));
            }
            _resCombo.ItemsSource = resItems;
            foreach (Item it in resItems)
            {
                var r = (Resolution)it.Value;
                if (r.Width == d.Width && r.Height == d.Height) { _resCombo.SelectedItem = it; break; }
            }

            FillRates(d, live);

            var rotItems = new List<Item>();
            // With a side, not bare degrees: "270°" does not tell the person
            // which way the screen will turn, and checking that by flipping the desktop is
            // an expensive pleasure.
            rotItems.Add(new Item(Text.RotPlain, Native.DISPLAYCONFIG_ROTATION_IDENTITY));
            rotItems.Add(new Item(Text.Rot90, Native.DISPLAYCONFIG_ROTATION_ROTATE90));
            rotItems.Add(new Item(Text.Rot180, Native.DISPLAYCONFIG_ROTATION_ROTATE180));
            rotItems.Add(new Item(Text.Rot270, Native.DISPLAYCONFIG_ROTATION_ROTATE270));
            _rotCombo.ItemsSource = rotItems;
            foreach (Item it in rotItems) if ((uint)it.Value == d.Rotation) _rotCombo.SelectedItem = it;

            var cloneItems = new List<Item>();
            cloneItems.Add(new Item(Text.CloneSeparate, null));
            foreach (var other in _current.Displays)
            {
                if (ReferenceEquals(other, d) || !other.Enabled) continue;
                cloneItems.Add(new Item(Text.CloneDup(other.Name), other));
            }
            _cloneCombo.ItemsSource = cloneItems;
            _cloneCombo.SelectedItem = cloneItems[0];
            if (d.CloneGroup >= 0)
            {
                foreach (Item it in cloneItems)
                {
                    var other = it.Value as LayoutDisplay;
                    if (other != null && other.CloneGroup == d.CloneGroup) { _cloneCombo.SelectedItem = it; break; }
                }
            }
            _cloneCombo.IsEnabled = d.Enabled;

            var hdrItems = new List<Item>();
            hdrItems.Add(new Item(Text.HdrLeave, -1));
            hdrItems.Add(new Item(Text.HdrOn, 1));
            hdrItems.Add(new Item(Text.HdrOff, 0));
            _hdrCombo.ItemsSource = hdrItems;
            foreach (Item it in hdrItems) if ((int)it.Value == d.Hdr) _hdrCombo.SelectedItem = it;

            // Windows does not provide advanced colour to outputs merged into duplication —
            // verified on LG UltraGear + Q80A at both 60 and 120 Hz
            bool cloned = d.CloneGroup >= 0;
            // There is no tooltip about HDR being unavailable in duplication here: in that case the field
            // is not shown at all, and the reason is written in the line under the monitor name.
            _hdrCombo.IsEnabled = d.Enabled && !cloned;

            // What to show: a disabled monitor has nothing to configure, the refresh rate is needed
            // only when there is a choice, duplication — only if there is something to duplicate with, HDR — only
            // where it is possible at all. The reason HDR is missing in duplication is already
            // written in the line above, under the monitor name.
            if (!d.Enabled)
            {
                ShowFields(_offNote);
            }
            else
            {
                int others = 0;
                foreach (var other in _current.Displays)
                    if (!ReferenceEquals(other, d) && other.Enabled) others++;

                ShowFields(_fieldRes,
                           _hzCombo.Items.Count > 1 ? _fieldHz : null,
                           _fieldRot,
                           others > 0 ? _fieldClone : null,
                           cloned ? null : _fieldHdr);
            }

            _updating = false;
        }

        private void FillRates(LayoutDisplay d, MonitorInfo live)
        {
            var rates = new List<double>();
            if (live != null)
            {
                foreach (var r in live.Modes)
                    if (r.Width == d.Width && r.Height == d.Height) { rates.AddRange(r.Rates); break; }
            }
            if (rates.Count == 0 && d.Hz > 0) rates.Add(d.Hz);
            bool has = false;
            foreach (double hz in rates) if (Math.Abs(hz - d.Hz) < 0.6) has = true;
            if (!has && d.Hz > 0) rates.Insert(0, d.Hz);

            var items = new List<Item>();
            foreach (double hz in rates) items.Add(new Item(hz.ToString("0.##") + " " + Text.Hz, hz));
            _hzCombo.ItemsSource = items;
            foreach (Item it in items) if (Math.Abs((double)it.Value - d.Hz) < 0.6) { _hzCombo.SelectedItem = it; break; }
            if (_hzCombo.SelectedItem == null && items.Count > 0) _hzCombo.SelectedItem = items[0];
        }

        /// <param name="keepPosition">
        /// The monitor was dragged onto the canvas — the coordinates are already chosen by the user, and
        /// there is no need to pick them again.
        /// </param>
        private void OnEnabledChanged(bool enabled, bool keepPosition)
        {
            if (_updating || _canvas.Selected == null) return;
            var d = _canvas.Selected;
            d.Enabled = enabled;
            if (enabled)
            {
                // We always check for overlap, even when the user chose the place:
                // it is easy to drop a monitor on top of a neighbour, and desktops
                // cannot overlap — Windows will not accept such a layout.
                bool overlaps = false;
                foreach (var o in _current.Displays)
                {
                    if (ReferenceEquals(o, d) || !o.Enabled) continue;
                    if (d.X < o.X + o.DesktopWidth && o.X < d.X + d.DesktopWidth &&
                        d.Y < o.Y + o.DesktopHeight && o.Y < d.Y + d.DesktopHeight) { overlaps = true; break; }
                }
                if (overlaps || (!keepPosition && d.X == 0 && d.Y == 0 && AnyOtherAtOrigin(d)))
                    PlaceRightOfAll(_current, d);
            }
            else
            {
                d.Primary = false;
                d.CloneGroup = -1;
            }
            EnsurePrimary();
            _canvas.Normalize();
            _canvas.Relayout();
            MarkDirty();
            UpdateProperties();
            UpdateStatus(null);
        }

        private bool AnyOtherAtOrigin(LayoutDisplay d)
        {
            foreach (var o in _current.Displays)
                if (!ReferenceEquals(o, d) && o.Enabled && o.X == 0 && o.Y == 0) return true;
            return false;
        }

        private void EnsurePrimary()
        {
            bool any = false;
            foreach (var o in _current.Displays) if (o.Enabled && o.Primary) any = true;
            if (any) return;
            foreach (var o in _current.Displays) if (o.Enabled) { o.Primary = true; return; }
        }

        private void OnPrimaryChanged(bool primary)
        {
            if (_updating || _canvas.Selected == null) return;
            var d = _canvas.Selected;
            if (!primary)
            {
                // Exactly one primary is required, so the tick cannot be removed —
                // but it used to just jump back, and the switch looked
                // sticky. Saying what to do instead costs one line.
                _updating = true; _primarySwitch.IsChecked = true; _updating = false;
                UpdateStatus(Text.PrimaryOnlyOne);
                return;
            }
            foreach (var o in _current.Displays) o.Primary = ReferenceEquals(o, d);
            _canvas.Normalize();
            _canvas.Relayout();
            MarkDirty();
            UpdateStatus(null);
        }

        private void OnResChanged()
        {
            if (_updating || _canvas.Selected == null) return;
            var item = _resCombo.SelectedItem as Item;
            if (item == null) return;
            var r = (Resolution)item.Value;
            var d = _canvas.Selected;
            d.Width = r.Width;
            d.Height = r.Height;
            MonitorInfo live;
            _live.TryGetValue(d.Identity, out live);
            _updating = true;
            FillRates(d, live);
            _updating = false;
            var sel = _hzCombo.SelectedItem as Item;
            if (sel != null) d.Hz = (double)sel.Value;
            SyncCloneGroup(d);
            _canvas.Relayout();
            MarkDirty();
            UpdateStatus(null);
        }

        private void OnHzChanged()
        {
            if (_updating || _canvas.Selected == null) return;
            var item = _hzCombo.SelectedItem as Item;
            if (item == null) return;
            _canvas.Selected.Hz = (double)item.Value;
            _canvas.Refresh();
            MarkDirty();
        }

        private void OnRotChanged()
        {
            if (_updating || _canvas.Selected == null) return;
            var item = _rotCombo.SelectedItem as Item;
            if (item == null) return;
            _canvas.Selected.Rotation = (uint)item.Value;
            SyncCloneGroup(_canvas.Selected);
            _canvas.Relayout();
            MarkDirty();
            UpdateStatus(null);
        }

        private void OnCloneChanged()
        {
            if (_updating || _canvas.Selected == null) return;
            var item = _cloneCombo.SelectedItem as Item;
            if (item == null) return;
            var d = _canvas.Selected;
            var other = item.Value as LayoutDisplay;

            if (other == null) { d.CloneGroup = -1; }
            else
            {
                if (other.CloneGroup < 0) other.CloneGroup = NextCloneGroup();
                d.CloneGroup = other.CloneGroup;
                d.X = other.X; d.Y = other.Y;
                if (d.DesktopWidth != other.DesktopWidth || d.DesktopHeight != other.DesktopHeight)
                    UpdateStatus(Text.CloneModesDiffer);
            }
            CleanupCloneGroups();
            _canvas.Relayout();
            MarkDirty();
            UpdateProperties();
        }

        private void SyncCloneGroup(LayoutDisplay d)
        {
            if (d.CloneGroup < 0) return;
            foreach (var o in _current.Displays)
                if (!ReferenceEquals(o, d) && o.CloneGroup == d.CloneGroup) { o.X = d.X; o.Y = d.Y; }
        }

        private int NextCloneGroup()
        {
            int max = -1;
            foreach (var o in _current.Displays) max = Math.Max(max, o.CloneGroup);
            return max + 1;
        }

        private void CleanupCloneGroups()
        {
            var counts = new Dictionary<int, int>();
            foreach (var o in _current.Displays)
            {
                if (o.CloneGroup < 0 || !o.Enabled) continue;
                int c; counts.TryGetValue(o.CloneGroup, out c); counts[o.CloneGroup] = c + 1;
            }
            foreach (var o in _current.Displays)
                if (o.CloneGroup >= 0 && (!o.Enabled || counts[o.CloneGroup] < 2)) o.CloneGroup = -1;
        }

        private void OnHdrChanged()
        {
            if (_updating || _canvas.Selected == null) return;
            var item = _hdrCombo.SelectedItem as Item;
            if (item == null) return;
            var d = _canvas.Selected;
            d.Hdr = (int)item.Value;

            // in a duplication group HDR must be the same, otherwise Windows sends the whole group to SDR
            if (d.CloneGroup >= 0)
                foreach (var o in _current.Displays)
                    if (o.CloneGroup == d.CloneGroup) o.Hdr = d.Hdr;

            _canvas.Refresh();
            MarkDirty();

            if (d.Hdr == 1 && d.CloneGroup >= 0)
                UpdateStatus(Text.HdrNotInClone);
        }

        private void MarkDirty()
        {
            _dirty = true;
            _saveButton.IsEnabled = true;
        }

        /// <summary>
        /// The strip at the bottom of the window. By itself it is silent: which layout is applied
        /// is told by the dot in the list on the left, and the profile name and its contents are visible in the title
        /// and on the canvas. Only interference and answers to actions remain here.
        /// </summary>
        private void UpdateStatus(string text)
        {
            if (text == null && _current != null) text = _canvas.Validate();

            _status.Text = text ?? "";
            _status.ToolTip = string.IsNullOrEmpty(_status.Text) ? null : _status.Text;
            _statusBar.Visibility = string.IsNullOrEmpty(_status.Text)
                ? Visibility.Collapsed : Visibility.Visible;
        }
        // ---------------------------------------------------------------- hotkey
        private void BeginHotkeyCapture()
        {
            if (_current == null) return;
            _capturingHotkey = true;
            _hotkeyButton.Content = Glyph("", Text.PressCombo);
            UpdateStatus(Text.PressComboHint);
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!_capturingHotkey && !_renaming && _current != null)
            {
                if (e.Key == Key.F2) { BeginRename(); e.Handled = true; return; }
                if (Keyboard.Modifiers == ModifierKeys.Alt)
                {
                    Key arrow = e.Key == Key.System ? e.SystemKey : e.Key;
                    if (arrow == Key.Up) { MoveProfile(_current, -1); e.Handled = true; return; }
                    if (arrow == Key.Down) { MoveProfile(_current, +1); e.Handled = true; return; }
                }
            }

            if (!_capturingHotkey) return;
            e.Handled = true;

            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) { _capturingHotkey = false; UpdateHeader(); UpdateStatus(null); return; }
            if (key == Key.Delete || key == Key.Back)
            {
                _current.Hotkey = "";
                _capturingHotkey = false;
                MarkDirty();
                if (!SaveCurrent(false)) { UpdateHeader(); return; }
                UpdateHeader(); RefreshProfileList();
                UpdateStatus(Text.ComboRemoved);
                return;
            }
            if (key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftAlt || key == Key.RightAlt ||
                key == Key.LeftShift || key == Key.RightShift || key == Key.LWin || key == Key.RWin) return;

            string combo = Hotkey.Describe(Keyboard.Modifiers, key);
            if (combo == null) { UpdateStatus(Text.ComboImpossible); return; }

            // We check **before** writing. The shortcut used to be saved at once, and
            // the parsing came after, silently: a single letter went into the profile, and
            // the program took it from the whole system without saying a word.
            uint mods, vk; string err;
            if (!Hotkey.TryParse(combo, out mods, out vk, out err))
            {
                UpdateStatus(Text.ComboRejected(combo, err));
                return;
            }

            // One shortcut assigned to two profiles got a cheerful "assigned", and
            // then the tooltip "taken by another program" popped up: there is no
            // other program, it is taken by our own profile, and which of the two
            // stayed working is not visible from the window. We look for the namesake in advance.
            foreach (var other in _profiles)
            {
                if (ReferenceEquals(other, _current)) continue;
                if (!Hotkey.Matches(other.Hotkey, mods, vk)) continue;
                UpdateStatus(Text.ComboBusy(combo, other.Name));
                return;
            }

            _capturingHotkey = false;
            _current.Hotkey = combo;
            MarkDirty();
            if (!SaveCurrent(false)) { UpdateHeader(); return; }
            UpdateHeader();
            RefreshProfileList();
            // The shortcut works only while the program is running, and autostart is
            // off by default and hidden in the icon menu. We must not stay silent about this:
            // the person assigns a key, reboots — and it does not work, while the
            // window still insists that everything is assigned. This key
            // is what the program exists for.
            UpdateStatus(Text.ComboSet(combo, _current.Name) +
                (App.AutoStartEnabled ? "" : Text.ComboNeedsAutostart));
        }
    }
}
