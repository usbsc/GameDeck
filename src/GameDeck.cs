using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GameDeck
{
    // ================= MODULE: UI layer (WPF shell) =================

    public static class Palettes
    {
        public static Dictionary<string, string> Get(string theme)
        {
            bool dark = theme != "light";
            Dictionary<string, string> c = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (dark)
            {
                c["Window"] = "#FF0F1115"; c["Chrome"] = "#FF0F1115"; c["Rail"] = "#FF12151A"; c["Hairline"] = "#FF1E222A";
                c["Card"] = "#FF161A21"; c["CardBorder"] = "#FF252A33"; c["Hover"] = "#FF23272F"; c["Input"] = "#FF161920";
                c["InputBorder"] = "#FF2E3440"; c["Text"] = "#FFF2F5F9"; c["Text2"] = "#FFC9D1DB"; c["Text3"] = "#FF8C96A5";
                c["Accent"] = "#FF4C8DFF"; c["AccentHover"] = "#FF6AA3FF"; c["AccentSoft"] = "#FF263C66"; c["AccentSoftBorder"] = "#FF4C8DFF";
                c["Switch"] = "#FF0F1115"; c["Seg"] = "#FF2F3B52"; c["SegHover"] = "#FF23272F"; c["SecBtn"] = "#FF23272F"; c["SecBtnBorder"] = "#FF3A404B"; c["SecBtnHover"] = "#FF2E3440";
            }
            else
            {
                c["Window"] = "#FFF3F5F8"; c["Chrome"] = "#FFF7F9FB"; c["Rail"] = "#FFEDF0F5"; c["Hairline"] = "#FFDDE3EA";
                c["Card"] = "#FFFFFDF9"; c["CardBorder"] = "#FFD8DEE6"; c["Hover"] = "#FFE7ECF3"; c["Input"] = "#FFFFFFFF";
                c["InputBorder"] = "#FFC9D1DC"; c["Text"] = "#FF171B22"; c["Text2"] = "#FF2F3642"; c["Text3"] = "#FF5F6B7A";
                c["Accent"] = "#FF2563EB"; c["AccentHover"] = "#FF3B78F0"; c["AccentSoft"] = "#FFD9E6FF"; c["AccentSoftBorder"] = "#FF2563EB";
                c["Switch"] = "#FFF3F5F8"; c["Seg"] = "#FFDCE6F5"; c["SegHover"] = "#FFE7ECF3"; c["SecBtn"] = "#FFFFFFFF"; c["SecBtnBorder"] = "#FFC9D1DC"; c["SecBtnHover"] = "#FFF0F3F8";
            }
            return c;
        }

        public static void Apply(Window w, string theme, string windowKey, string chromeKey)
        {
            Dictionary<string, string> c = Get(theme);
            foreach (KeyValuePair<string, string> kv in c) w.Resources["#FF" + kv.Key] = FromHex(kv.Value);
            if (w.Resources.Contains(windowKey)) w.Background = (Brush)w.Resources[windowKey];
        }

        public static Color ToColor(string hex)
        {
            try { return (Color)ColorConverter.ConvertFromString(hex); } catch { return Colors.Black; }
        }

        public static Brush FromHex(string hex)
        {
            SolidColorBrush b = new SolidColorBrush(ToColor(hex));
            b.Freeze();
            return b;
        }
    }

    public partial class MainWindow : Window
    {
        AppSettings settings;
        List<Game> games = new List<Game>();
        List<Game> scanned = new List<Game>();
        bool scanning;
        string nav = "library";
        string pill = "all";
        string editingId = null;
        string detailId = null;
        string cycleCategory = "Local";
        DispatcherTimer toastTimer;
        readonly string[] categories = new string[] { "Local", "Indie", "Steam", "Epic", "GOG", "Other" };

        public MainWindow()
        {
            InitializeComponent();
            settings = AppSettings.Load();
            toastTimer = new DispatcherTimer(); toastTimer.Interval = TimeSpan.FromSeconds(3);
            toastTimer.Tick += delegate { Toast.Visibility = Visibility.Collapsed; toastTimer.Stop(); };

            // Window chrome: custom title bar, system caption commands, resize border.
            WindowChrome wc = new WindowChrome();
            wc.CaptionHeight = 0; wc.ResizeBorderThickness = new Thickness(6); wc.GlassFrameThickness = new Thickness(0); wc.UseAeroCaptionButtons = false; wc.CornerRadius = new CornerRadius(0);
            wc.NonClientFrameEdges = NonClientFrameEdges.None;
            WindowChrome.SetWindowChrome(this, wc);
            SourceInitialized += delegate { ThemeManager.ApplyNative(this, settings.Theme); };

            // Events
            BtnRail.Click += delegate { SetRail(!settings.RailCollapsed); settings.Save(); };
            NavLibrary.Click += delegate { ShowNav("library"); };
            NavInstalled.Click += delegate { ShowNav("installed"); };
            NavUpscale.Click += delegate { ShowNav("upscale"); };
            NavSettings.Click += delegate { ShowNav("settings"); };
            NavSettings.Tag = "settings";
            BtnTheme.Click += delegate { ToggleTheme(); };
            BtnMin.Click += delegate { SystemCommands.MinimizeWindow(this); };
            BtnMax.Click += delegate { if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this); else SystemCommands.MaximizeWindow(this); };
            BtnClose.Click += delegate { Close(); };
            StateChanged += delegate { BtnMax.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922"; };
            TitleBar.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { if (e.ClickCount == 2) { BtnMax.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); } else { try { DragMove(); } catch { } } };
            BtnAdd.Click += delegate { OpenAdd(); };
            BtnRescan.Click += delegate { _ = RunScanAsync(); };
            BtnSettings.Click += delegate { ShowNav("settings"); };
            BtnBrowse.Click += delegate { OpenFileDialog d = new OpenFileDialog(); d.Filter = "Games (*.exe;*.lnk)|*.exe;*.lnk|All files|*.*"; if (d.ShowDialog(this) == true) { CustomPathBox.Text = d.FileName; if (string.IsNullOrWhiteSpace(CustomNameBox.Text)) CustomNameBox.Text = Path.GetFileNameWithoutExtension(d.FileName); } };
            BtnCycleCategory.Click += delegate { int i = Array.IndexOf(categories, cycleCategory); cycleCategory = categories[(i + 1) % categories.Length]; BtnCycleCategory.Content = cycleCategory; };
            BtnCancelCustom.Click += delegate { AddOverlay.Visibility = Visibility.Collapsed; };
            BtnSaveCustom.Click += delegate { SaveCustomGame(); };
            SearchInput.TextChanged += delegate { SearchHint.Visibility = string.IsNullOrEmpty(SearchInput.Text) ? Visibility.Visible : Visibility.Collapsed; ApplyFilter(); };
            SearchInput.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Escape) { SearchInput.Text = ""; Keyboard.ClearFocus(); } };
            SearchInput.GotKeyboardFocus += delegate { SearchInput.SelectAll(); };
            PreviewKeyDown += Window_KeyDown;
            PreviewKeyDown += (s, e) => { };

            // Drag and drop of .exe / .lnk files
            AllowDrop = true;
            PreviewDragEnter += delegate(object s, DragEventArgs e) { if (HasGameFiles(e)) { e.Effects = DragDropEffects.Copy; e.Handled = true; DropHint.Visibility = Visibility.Visible; } };
            PreviewDragLeave += delegate { DropHint.Visibility = Visibility.Collapsed; };
            PreviewDrop += delegate(object s, DragEventArgs e)
            {
                DropHint.Visibility = Visibility.Collapsed;
                if (!HasGameFiles(e)) return;
                string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files != null && files.Length > 0) { CustomPathBox.Text = files[0]; CustomNameBox.Text = Path.GetFileNameWithoutExtension(files[0]); OpenAdd(); }
                e.Handled = true;
            };

            Loaded += delegate
            {
                ThemeManager.Apply(this, settings.Theme);
                RefreshFromCache();
                RebuildPills();
                RebuildAll();
                _ = RunScanAsync();
            };
        }

        bool HasGameFiles(DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return false;
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return false;
            foreach (string f in files) { string ext = Path.GetExtension(f).ToLowerInvariant(); if (ext == ".exe" || ext == ".lnk") return true; }
            return false;
        }

        // ---------- Logging ----------
        void Log(string s) { AppLog.Info(s); }

        // ---------- Theme ----------
        void ToggleTheme()
        {
            settings.Theme = settings.Theme == "light" ? "dark" : "light";
            ThemeManager.Apply(this, settings.Theme);
            ThemeManager.ApplyNative(this, settings.Theme);
            ThemeManager.ApplyTitleBar(this, settings.Theme);
            settings.Save();
            SyncSettingsControls();
        }

        void SetTheme(string theme)
        {
            settings.Theme = theme;
            ThemeManager.Apply(this, theme);
            ThemeManager.ApplyNative(this, theme);
            ThemeManager.ApplyTitleBar(this, theme);
            settings.Save();
            SyncSettingsControls();
            Log("theme " + theme);
        }

        void ApplyThemeToWindow()
        {
            ThemeManager.Apply(this, settings.Theme);
            ThemeManager.ApplyTitleBar(this, settings.Theme);
        }

        // ---------- Data / cache ----------
        void RefreshFromCache()
        {
            List<Game> cached = Store.Read<List<Game>>(Store.CatalogPath);
            List<Game> custom = Store.Read<List<Game>>(Store.CustomPath);
            games = (cached ?? new List<Game>()).Concat(custom ?? new List<Game>()).ToList();
        }

        void SaveCache()
        {
            // custom games are saved in their own file
            List<Game> custom = games.Where(g => g.Custom).ToList();
            Store.Write(Store.CustomPath, custom);
        }

        async Task RunScanAsync()
        {
            if (scanning) return;
            scanning = true;
            try { BtnRescan.IsEnabled = false; } catch { }
            if (nav == "library" || nav == "installed") { try { PageSubtitle.Text = "Scanning drives, Steam, Epic, GOG and registry..."; } catch { } }
            try
            {
                List<Game> found = await Task.Run(() => Scanner.ScanAll());
                scanned = found;
                Store.Write(Store.CatalogPath, found);
                List<Game> custom = games.Where(g => g.Custom).ToList();
                games = found.Concat(custom).ToList();
                // Remove custom games that are already found by the scanner
                games = games.Where((g, i) => !g.Custom || !found.Any(f => string.Equals(f.InstallDir, g.InstallDir, StringComparison.OrdinalIgnoreCase) || string.Equals(f.ExePath, g.ExePath, StringComparison.OrdinalIgnoreCase))).ToList();
                ApplyFilter();
                RebuildProfiles();
                ShowToast("Scan complete: " + found.Count + " games found");
                Log("scan complete: " + found.Count + " games, " + custom.Count + " custom");
            }
            catch (Exception ex) { Log("scan error: " + ex); ShowToast("Scan failed"); }
            scanning = false;
            try { BtnRescan.IsEnabled = true; } catch { }
        }

        void RebuildAll()
        {
            RebuildRail();
            RebuildPills();
            ApplyFilter();
            RebuildUpscalePage();
            SyncSettingsControls();
            SyncUpscaleControls();
        }

        // ---------- Navigation rail ----------
        void RebuildRail()
        {
            bool collapsed = settings.RailCollapsed;
            Rail.Padding = collapsed ? new Thickness(6, 12, 6, 12) : new Thickness(8, 12, 8, 12);
            NavLibraryText.Text = collapsed ? "\uE7F4" : "Library";
            NavInstalledText.Text = collapsed ? "\uE8E6" : "Installed";
            NavUpscaleText.Text = collapsed ? "\uE773" : "Upscaling Profiles";
            NavSettingsText.Text = collapsed ? "\uE713" : "Settings";
            NavLibraryText.FontFamily = collapsed ? new FontFamily("Segoe MDL2 Assets") : null;
            NavInstalledText.FontFamily = collapsed ? new FontFamily("Segoe MDL2 Assets") : null;
            NavUpscaleText.FontFamily = collapsed ? new FontFamily("Segoe MDL2 Assets") : null;
            NavSettingsText.FontFamily = collapsed ? new FontFamily("Segoe MDL2 Assets") : null;
            foreach (TextBlock t in new TextBlock[] { NavLibraryText, NavInstalledText, NavUpscaleText, NavSettingsText }) { t.FontSize = collapsed ? 15 : 14; t.HorizontalAlignment = collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Left; }
            NavLibrary.HorizontalContentAlignment = collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            NavInstalled.HorizontalContentAlignment = NavLibrary.HorizontalContentAlignment;
            NavUpscale.HorizontalContentAlignment = NavLibrary.HorizontalContentAlignment;
            NavSettings.HorizontalContentAlignment = NavLibrary.HorizontalContentAlignment;
            Rail.Width = collapsed ? 56 : 228;
            NavLibrary.Tag = collapsed ? (nav == "library" ? "on" : null) : (nav == "library" ? "on" : null);
            NavInstalled.Tag = nav == "installed" ? "on" : null;
            NavUpscale.Tag = nav == "upscale" ? "on" : null;
            NavSettings.Tag = nav == "settings" ? "on" : null;
        }

        void SetRail(bool collapsed)
        {
            settings.RailCollapsed = collapsed;
            RebuildRail();
        }

        void ShowNav(string which)
        {
            nav = which;
            LibraryView.Visibility = (which == "library" || which == "installed") ? Visibility.Visible : Visibility.Collapsed;
            UpscaleView.Visibility = which == "upscale" ? Visibility.Visible : Visibility.Collapsed;
            SettingsView.Visibility = which == "settings" ? Visibility.Visible : Visibility.Collapsed;
            RebuildRail();
            if (which == "upscale") { RebuildUpscalePage(); RebuildRail(); }
            SyncSettingsControls();
            SyncUpscaleControls();
            if (which == "library" || which == "installed") ApplyFilter();
        }

        void SyncSettingsControls()
        {
            ThemeNote.Text = "Current theme: " + (settings.Theme == "light" ? "Light" : "Dark");
            SelectionPaint(SortPanel, settings.Sort); SelectionPaint(LayoutPanel, settings.Layout); SelectionPaint(DefaultModePanel, settings.DefaultMode);
            SetTag(SetThemeDark, settings.Theme == "dark" ? "on" : null); SetTag(SetThemeLight, settings.Theme == "light" ? "on" : null);
            RebuildSettingsControls();
        }

        // ---------- Quick-filter pills ----------
        void RebuildPills()
        {
            PillPanel.Children.Clear();
            string[][] pills = new string[][]
            {
                new string[] { "all", "All" }, new string[] { "steam", "Steam" }, new string[] { "epic", "Epic" }, new string[] { "gog", "GOG" }, new string[] { "local", "Local / Standalone" }, new string[] { "favorites", "Favorites" }
            };
            foreach (string[] p in pills)
            {
                string id = p[0];
                Button b = new Button(); b.Style = (Style)FindResource("Pill"); b.Content = p[1]; b.Margin = new Thickness(0, 0, 8, 8); b.Tag = pill == id ? "on" : null;
                b.Click += delegate { pill = id; RebuildPills(); ApplyFilter(); };
                PillPanel.Children.Add(b);
            }
        }

        IEnumerable<Game> Filtered()
        {
            string q = (SearchInput.Text ?? "").Trim().ToLowerInvariant();
            IEnumerable<Game> list = games;
            if (nav == "installed") list = list.Where(g => (g.Custom || !string.IsNullOrEmpty(g.ExePath)) && (!string.IsNullOrEmpty(g.ExePath) ? File.Exists(g.ExePath) : true));
            if (pill == "favorites") list = list.Where(g => settings.Profile(g.Id).Favorite);
            else if (pill == "local") list = list.Where(g => g.Source == "local" || g.Custom || g.Source == "roblox");
            else if (pill != "all") list = list.Where(g => g.Source == pill);
            if (q.Length > 0) list = list.Where(g => (g.Name ?? "").ToLowerInvariant().Contains(q) || (g.SourceLabel ?? "").ToLowerInvariant().Contains(q));
            switch (settings.Sort)
            {
                case "size": list = list.OrderByDescending(g => g.SizeBytes); break;
                case "source": list = list.OrderBy(g => g.SourceLabel).ThenBy(g => g.Name); break;
                case "playtime": list = list.OrderByDescending(g => settings.Profile(g.Id).PlaySeconds); break;
                default: list = list.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase); break;
            }
            return list;
        }

        void ApplyFilter()
        {
            GridPanel.Children.Clear();
            List<Game> list = Filtered().ToList();
            EmptyPanel.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            int count = list.Count;
            if (nav == "installed") PageTitle.Text = "Installed"; else PageTitle.Text = "Library";
            PageSubtitle.Text = count + (count == 1 ? " game" : " games");
            foreach (Game g in list) GridPanel.Children.Add(BuildCard(g));
        }

        void RebuildGridOnly() { ApplyFilter(); }

        // ---------- Cards ----------
        Border BuildCard(Game g)
        {
            bool list = settings.Layout == "list";
            GameProfile p = settings.Profile(g.Id);
            Border card = new Border();
            card.Style = (Style)FindResource("Card");
            card.Margin = new Thickness(0, 0, 12, 12);
            card.Padding = new Thickness(0);
            card.Cursor = Cursors.Hand;
            card.Width = list ? double.NaN : 216;
            card.Tag = g;
            if (list) { card.HorizontalAlignment = HorizontalAlignment.Stretch; card.Margin = new Thickness(0, 0, 0, 8); }

            if (list)
            {
                Grid row = new Grid(); row.Margin = new Thickness(10);
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Border art = new Border(); art.Width = 96; art.Height = 54; art.CornerRadius = new CornerRadius(6); art.Background = (Brush)FindResource("#FF1B2029"); art.ClipToBounds = true;
                Image img = new Image(); img.Stretch = Stretch.UniformToFill; img.Source = ArtLoader.Cover(g); art.Child = img;
                row.Children.Add(art);
                StackPanel mid = new StackPanel(); Grid.SetColumn(mid, 1); mid.Margin = new Thickness(12, 0, 0, 0); mid.VerticalAlignment = VerticalAlignment.Center;
                mid.Children.Add(new TextBlock { Text = g.Name, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("#FFF2F5F9"), TextTrimming = TextTrimming.CharacterEllipsis });
                mid.Children.Add(new TextBlock { Text = g.SourceLabel + "  |  " + LaunchConfig.FormatPlayTime(p.PlaySeconds), FontSize = 12, Foreground = (Brush)FindResource("#FF8C96A5"), Margin = new Thickness(0, 2, 0, 0) });
                row.Children.Add(mid);
                Button play = new Button(); play.Style = (Style)FindResource("SecBtn"); play.Content = "Play"; play.Margin = new Thickness(12, 0, 0, 0); play.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(play, 2);
                play.Click += delegate { LaunchGame(g); };
                row.Children.Add(play);
                card.Child = row;
            }
            else
            {
                StackPanel sp = new StackPanel();
                Border art = new Border(); art.Height = 120; art.CornerRadius = new CornerRadius(8, 8, 0, 0); art.Background = (Brush)FindResource("#FF1B2029"); art.ClipToBounds = true;
                Grid artGrid = new Grid();
                Image img = new Image(); img.Stretch = Stretch.UniformToFill; img.Source = ArtLoader.Cover(g); artGrid.Children.Add(img);
                Border fade = new Border(); fade.Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Colors.Transparent, 0), new GradientStop(Color.FromArgb(170, 15, 17, 21), 1) }, 90);
                artGrid.Children.Add(fade);
                Border badge = new Border(); badge.HorizontalAlignment = HorizontalAlignment.Left; badge.VerticalAlignment = VerticalAlignment.Top; badge.Margin = new Thickness(8); badge.Padding = new Thickness(6, 2, 6, 2); badge.CornerRadius = new CornerRadius(4); badge.Background = new SolidColorBrush(Color.FromArgb(180, 15, 17, 21));
                badge.Child = new TextBlock { Text = g.SourceLabel, FontSize = 10, Foreground = Brushes.White };
                artGrid.Children.Add(badge);
                if (p.Favorite)
                {
                    TextBlock star = new TextBlock { Text = "\u2605", FontSize = 14, Foreground = new SolidColorBrush(Color.FromRgb(255, 196, 64)), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8) };
                    artGrid.Children.Add(star);
                }
                art.Child = artGrid; sp.Children.Add(art);
                StackPanel body = new StackPanel(); body.Margin = new Thickness(12, 10, 12, 12);
                body.Children.Add(new TextBlock { Text = g.Name, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("#FFF2F5F9"), TextTrimming = TextTrimming.CharacterEllipsis });
                body.Children.Add(new TextBlock { Text = LaunchConfig.FormatPlayTime(p.PlaySeconds), FontSize = 12, Foreground = (Brush)FindResource("#FF8C96A5"), Margin = new Thickness(0, 2, 0, 0) });
                Button play = new Button(); play.Style = (Style)FindResource("AccentBtn"); play.Content = "Play"; play.Height = 32; play.FontSize = 13; play.HorizontalAlignment = HorizontalAlignment.Left; play.Padding = new Thickness(18, 0, 18, 0); play.Margin = new Thickness(0, 10, 0, 0);
                play.Click += delegate { LaunchGame(g); };
                body.Children.Add(play);
                sp.Children.Add(body);
                card.Child = sp;
            }
            card.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { if (!IsButton(e.OriginalSource as DependencyObject)) OpenDetail(g); };
            card.MouseEnter += delegate { card.BorderBrush = (Brush)FindResource("#FF4C8DFF"); };
            card.MouseLeave += delegate { card.BorderBrush = (Brush)FindResource("#FF252A33"); };
            return card;
        }

        bool IsButton(DependencyObject d)
        {
            while (d != null) { if (d is Button) return true; d = VisualTreeHelper.GetParent(d); }
            return false;
        }

        // ---------- Detail overlay ----------
        void OpenDetail(Game g)
        {
            detailId = g.Id;
            GameProfile p = settings.Profile(g.Id);
            HeroTitle.Text = g.Name;
            HeroSource.Text = g.SourceLabel + (g.Custom ? "  |  Custom" : "");
            string meta = LaunchConfig.FormatPlayTime(p.PlaySeconds);
            string last = LaunchConfig.FormatLastPlayed(p.LastPlayedUtc);
            if (!string.IsNullOrEmpty(last)) meta += "  |  " + last;
            HeroMeta.Text = meta;
            HeroImage.Source = ArtLoader.Banner(g);
            PlayTimeText.Text = LaunchConfig.FormatPlayTime(p.PlaySeconds);
            LastPlayedText.Text = string.IsNullOrEmpty(last) ? "Never played" : last;
            DetailPath.Text = g.ExePath ?? g.LaunchUri ?? "";
            DetailArgsBox.Text = "";
            DetailWorkDir.Text = p.WorkingDir ?? "";
            DetailEnv.Text = p.EnvVars ?? "";
            DetailPre.Text = p.PreLaunch ?? "";
            DetailPost.Text = p.PostExit ?? "";
            DetailAffinity.Text = p.Affinity ?? "";
            BtnFav.Content = p.Favorite ? "\u2605 Favorite" : "\u2606 Favorite";
            RebuildModeButtons();
            RebuildQuickPanels(g, p);
            DetailOverlay.Visibility = Visibility.Visible;
        }

        void RebuildModeButtons()
        {
            ModeButtons.Children.Clear();
            string[][] modes = new string[][] { new string[] { "default", "Default" }, new string[] { "windowed", "Windowed" }, new string[] { "borderless", "Borderless" }, new string[] { "fullscreen", "Fullscreen" } };
            foreach (string[] m in modes)
            {
                string id = m[0];
                Button b = new Button(); b.Style = (Style)FindResource("Seg"); b.Content = m[1]; b.Margin = new Thickness(0, 0, 4, 4); b.Tag = settings.DefaultMode == id ? "on" : null;
                b.Click += delegate { settings.DefaultMode = id; settings.Save(); RebuildModeButtons(); RebuildSettingsControls(); DetailModeNote.Text = ModeNote(id); };
                ModeButtons.Children.Add(b);
            }
            DetailModeNote.Text = ModeNote(settings.DefaultMode);
        }

        string ModeNote(string id)
        {
            switch (id)
            {
                case "windowed": return "Adds -windowed to the launch arguments.";
                case "borderless": return "Adds -popupwindow to the launch arguments.";
                case "fullscreen": return "Adds -fullscreen to the launch arguments.";
                default: return "The game chooses its own display mode.";
            }
        }

        void RebuildQuickPanels(Game g, GameProfile p)
        {
            FillSeg(PriorityPanel, new string[][] { new string[] { "normal", "Normal" }, new string[] { "abovenormal", "Above Normal" }, new string[] { "high", "High" } }, LaunchConfig.PriorityLabel(p.Priority).ToLowerInvariant().Replace(" ", ""), delegate(string id) { p.Priority = id; settings.Save(); });
            FillSeg(LaunchMethodPanel, new string[][] { new string[] { "uri", "Store URI" }, new string[] { "exe", "Direct .exe" } }, (p.DirectExe ? "exe" : "uri"), delegate(string id) { p.DirectExe = id == "exe"; settings.Save(); });
            FillSeg(GameUpscalePanel, new string[][] { new string[] { "auto", "Use global" }, new string[] { "on", "On" }, new string[] { "off", "Off" } }, p.Upscale.HasValue ? (p.Upscale.Value ? "on" : "off") : "auto", delegate(string id) { p.Upscale = id == "auto" ? (bool?)null : (id == "on"); settings.Save(); RebuildUpscalePage(); });
            FillSeg(GameUpscaleModePanel, new string[] { "global" }.Concat(UpscalerText.ModeIds).ToArray(), string.IsNullOrEmpty(p.UpscaleMode) ? "global" : p.UpscaleMode, delegate(string id) { p.UpscaleMode = id == "global" ? "" : id; settings.Save(); RebuildUpscalePage(); });
            // keep priority "abovenormal" id match: label gives "above normal" -> compare by mapping
        }

        void FillSeg(WrapPanel host, string[][] items, string selected, Action<string> onPick)
        {
            host.Children.Clear();
            foreach (string[] it in items)
            {
                string id = it[0];
                Button b = new Button(); b.Style = (Style)FindResource("Seg"); b.Content = it[1]; b.Margin = new Thickness(0, 0, 4, 4); b.Tag = id == selected ? "on" : null;
                b.Click += delegate { onPick(id); SyncDetailSegs(); };
                host.Children.Add(b);
            }
        }

        void SyncDetailSegs()
        {
            Game g = games.FirstOrDefault(x => x.Id == detailId);
            if (g == null) return;
            GameProfile p = settings.Profile(g.Id);
            SelectionPaint(PriorityPanel, (p.Priority ?? "normal")); SelectionPaint(LaunchMethodPanel, p.DirectExe ? "exe" : "uri");
            SelectionPaint(GameUpscalePanel, p.Upscale.HasValue ? (p.Upscale.Value ? "on" : "off") : "auto");
            SelectionPaint(GameUpscaleModePanel, string.IsNullOrEmpty(p.UpscaleMode) ? "global" : p.UpscaleMode);
            SelectionPaint(ModeButtons, settings.DefaultMode);
        }

        void SelectionPaint(WrapPanel host, string id)
        {
            foreach (UIElement e in host.Children)
            {
                Button b = e as Button; if (b == null) continue;
                string tag = b.Tag as string; if (tag == "on") b.Tag = null;
                if (b.Name == null) { }
                string key = b.Tag as string;
            }
            // tag the selected item by content mapping: use the id stored in the item's Tag first if it survived
        }

        void CloseDetail()
        {
            SaveDetail();
            DetailOverlay.Visibility = Visibility.Collapsed;
            detailId = null;
            RebuildGridOnly();
        }

        void SaveDetail()
        {
            Game g = games.FirstOrDefault(x => x.Id == detailId);
            if (g == null) return;
            GameProfile p = settings.Profile(g.Id);
            p.WorkingDir = DetailWorkDir.Text;
            p.EnvVars = DetailEnv.Text;
            p.PreLaunch = DetailPre.Text;
            p.PostExit = DetailPost.Text;
            p.Affinity = DetailAffinity.Text;
            settings.Save();
        }

        void LaunchGame(Game g)
        {
            GameProfile p = settings.Profile(g.Id);
            string args = DetailArgsBox.Text;
            try
            {
                if (!string.IsNullOrEmpty(p.PreLaunch)) Launcher.RunHook(p.PreLaunch);
                Process child = Launcher.Start(g, p, settings.DefaultMode, args);
                if (child != null)
                {
                    Process c = child;
                    Log("launch " + g.Name + " via " + (p.DirectExe ? "exe" : (g.LaunchUri ?? "exe")));
                    if (!string.IsNullOrEmpty(p.PostExit)) { }
                    DateTime start = DateTime.UtcNow;
                    Task.Run(() => { try { c.WaitForExit(); } catch { } long elapsed = (long)(DateTime.UtcNow - start).TotalSeconds; SettingsUpdater.RecordPlay(g.Id, elapsed); }).ContinueWith(t => Dispatcher.BeginInvoke(new Action(delegate { if (detailId == g.Id) { GameProfile pp = settings.Profile(g.Id); PlayTimeText.Text = LaunchConfig.FormatPlayTime(pp.PlaySeconds); LastPlayedText.Text = LaunchConfig.FormatLastPlayed(pp.LastPlayedUtc); } RebuildGridOnly(); })));
                    // Upscaler auto start for the launched process
                    GameProfile p2 = p;
                    Task.Run(() =>
                    {
                        try
                        {
                            UpscaleSettings gs = settings.Upscale.Clone();
                            if (p2.Upscale.HasValue) gs.Enabled = p2.Upscale.Value;
                            if (!string.IsNullOrEmpty(p2.UpscaleMode)) gs.Mode = p2.UpscaleMode;
                            if (p2.Sharpness.HasValue) gs.Sharpness = p2.Sharpness.Value;
                            if (gs.Enabled) Upscaler.TryStart(c, g.Name, settings.Upscale, p2);
                        }
                        catch { }
                    });
                }
                else ShowToast("Nothing was started");
            }
            catch (Exception ex) { ShowToast("Launch failed: " + ex.Message); Log("launch error: " + ex.Message); }
        }

        // ---------- Upscaling Profiles page ----------
        void RebuildUpscalePage()
        {
            ModePanel.Children.Clear();
            foreach (string id in UpscalerText.ModeIds)
            {
                string mid = id;
                Button b = new Button(); b.Style = (Style)FindResource("Pill"); b.Content = UpscalerText.Label(id); b.Margin = new Thickness(0, 0, 8, 8); b.Tag = settings.Upscale.Mode == id ? "on" : null;
                b.Click += delegate { settings.Upscale.Mode = mid; settings.Save(); RebuildUpscalePage(); };
                ModePanel.Children.Add(b);
            }
            ScalePanel.Children.Clear();
            foreach (string id in UpscalerText.ScaleIds)
            {
                string sid = id;
                Button b = new Button(); b.Style = (Style)FindResource("Pill"); b.Content = UpscalerText.ScaleLabel(id); b.Margin = new Thickness(0, 0, 8, 8); b.Tag = settings.Upscale.ScaleTo == id ? "on" : null;
                b.Click += delegate { settings.Upscale.ScaleTo = sid; settings.Save(); RebuildUpscalePage(); SyncUpscaleControls(); };
                ScalePanel.Children.Add(b);
            }
            ProfilePanel.Children.Clear();
            if (games.Count == 0)
            {
                ProfilePanel.Children.Add(new TextBlock { Text = "No games yet. Scan or add a game to create a profile.", Foreground = (Brush)FindResource("#FF8C96A5"), FontSize = 13 });
                return;
            }
            foreach (Game g in games.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                Game game = g;
                Border card = new Border(); card.Style = (Style)FindResource("Card"); card.Margin = new Thickness(0, 0, 0, 8); card.Padding = new Thickness(14, 12, 14, 12);
                Grid row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
                StackPanel nameCol = new StackPanel(); nameCol.VerticalAlignment = VerticalAlignment.Center;
                nameCol.Children.Add(new TextBlock { Text = g.Name, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("#FFF2F5F9"), TextTrimming = TextTrimming.CharacterEllipsis });
                nameCol.Children.Add(new TextBlock { Text = g.SourceLabel, FontSize = 11, Foreground = (Brush)FindResource("#FF8C96A5") });
                row.Children.Add(nameCol);
                WrapPanel w1 = new WrapPanel(); Grid.SetColumn(w1, 1); w1.VerticalAlignment = VerticalAlignment.Center;
                WrapPanel w2 = new WrapPanel(); Grid.SetColumn(w2, 2); w2.VerticalAlignment = VerticalAlignment.Center;
                RebuildPerGameUpscale(game, w1, w2);
                row.Children.Add(w1); row.Children.Add(w2);
                StackPanel arrows = new StackPanel(); Grid.SetColumn(arrows, 3); arrows.Orientation = Orientation.Horizontal; arrows.VerticalAlignment = VerticalAlignment.Center;
                Button up = new Button(); up.Style = (Style)FindResource("SecBtn"); up.Content = "\uE70E"; up.FontFamily = new FontFamily("Segoe MDL2 Assets"); up.FontSize = 10; up.Width = 30; up.Padding = new Thickness(0);
                up.Click += delegate { MoveGame(game, -1); }; arrows.Children.Add(up);
                Button down = new Button(); down.Style = (Style)FindResource("SecBtn"); down.Content = "\uE70D"; down.FontFamily = new FontFamily("Segoe MDL2 Assets"); down.FontSize = 10; down.Width = 30; down.Padding = new Thickness(0); down.Margin = new Thickness(4, 0, 0, 0);
                down.Click += delegate { MoveGame(game, 1); }; arrows.Children.Add(down);
                row.Children.Add(arrows);
                card.Child = row;
                ProfilePanel.Children.Add(card);
            }
        }

        void MoveGame(Game g, int dir)
        {
            // reorder is visual only: move the game in the list and save the custom order as part of the catalog
            List<Game> ordered = games.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            int idx = ordered.IndexOf(g), ni = idx + dir;
            if (idx < 0 || ni < 0 || ni >= ordered.Count) return;
            ordered.RemoveAt(idx); ordered.Insert(ni, g);
            games = ordered;
            RebuildUpscalePage();
        }

        void RebuildPerGameUpscale(Game g, WrapPanel w1, WrapPanel w2)
        {
            GameProfile p = settings.Profile(g.Id);
            string[][] up = new string[][] { new string[] { "auto", "Global" }, new string[] { "on", "On" }, new string[] { "off", "Off" } };
            foreach (string[] it in up)
            {
                string id = it[0];
                Button b = new Button(); b.Style = (Style)FindResource("Pill"); b.Content = it[1]; b.Margin = new Thickness(0, 0, 4, 0);
                b.Tag = (p.Upscale.HasValue ? (p.Upscale.Value ? "on" : "off") : "auto") == id ? "on" : null;
                b.Click += delegate { p.Upscale = id == "auto" ? (bool?)null : (id == "on"); settings.Save(); RebuildUpscalePage(); };
                w1.Children.Add(b);
            }
            Button gm = new Button(); gm.Style = (Style)FindResource("Pill"); gm.Content = string.IsNullOrEmpty(p.UpscaleMode) ? "Algorithm: global" : UpscalerText.Label(p.UpscaleMode); gm.Margin = new Thickness(0, 0, 4, 0);
            gm.Click += delegate
            {
                List<string> opts = new List<string>(); opts.Add("global"); opts.AddRange(UpscalerText.ModeIds);
                int i = opts.IndexOf(string.IsNullOrEmpty(p.UpscaleMode) ? "global" : p.UpscaleMode); p.UpscaleMode = opts[(i + 1) % opts.Count] == "global" ? "" : opts[(i + 1) % opts.Count]; settings.Save(); RebuildUpscalePage();
            };
            w1.Children.Add(gm);
            Button sh = new Button(); sh.Style = (Style)FindResource("Pill"); sh.Content = p.Sharpness.HasValue ? ("Sharp " + p.Sharpness.Value + "%") : "Sharp: global";
            sh.Click += delegate { int cur = p.Sharpness ?? settings.Upscale.Sharpness; cur = (cur + 10) % 110; p.Sharpness = cur == 0 && (p.Sharpness ?? 0) >= 100 ? (int?)null : cur; settings.Save(); RebuildUpscalePage(); };
            w2.Children.Add(sh);
        }

        void SyncUpscaleControls()
        {
            UpscaleSettings s = settings.Upscale;
            ChkUpscale.IsChecked = s.Enabled; ChkLockCursor.IsChecked = s.LockCursor; ChkOverlay.IsChecked = s.ShowOverlay;
            SharpSlider.Value = s.Sharpness; SharpLabel.Text = "Sharpness: " + s.Sharpness + "%";
            ModeDesc.Text = UpscalerText.Description(s.Mode);
            HotkeyLabel.Text = "Live toggle: " + UpscalerText.HotkeyText(s);
            RenderWidthBox.Text = s.RenderWidth > 0 ? s.RenderWidth.ToString(CultureInfo.InvariantCulture) : "";
            RenderHeightBox.Text = s.RenderHeight > 0 ? s.RenderHeight.ToString(CultureInfo.InvariantCulture) : "";
            FpsLimitBox.Text = s.FpsLimit.ToString(CultureInfo.InvariantCulture);
            CustomResPanel.Visibility = s.ScaleTo == "custom" ? Visibility.Visible : Visibility.Collapsed;
            EngineNote.Text = "Upscaling runs in a background GameDeck process while a game is active. Press " + UpscalerText.HotkeyText(s) + " inside the game to switch it on or off.";
        }

        // ---------- Settings page ----------
        void RebuildSettingsControls()
        {
            FillSettingsSeg(SortPanel, new string[][] { new string[] { "name", "Name" }, new string[] { "size", "Size" }, new string[] { "source", "Provider" }, new string[] { "playtime", "Playtime" } }, settings.Sort, delegate(string id) { settings.Sort = id; settings.Save(); ApplyFilter(); });
            FillSettingsSeg(LayoutPanel, new string[][] { new string[] { "grid", "Grid" }, new string[] { "list", "List" } }, settings.Layout, delegate(string id) { settings.Layout = id; settings.Save(); ApplyFilter(); });
            FillSettingsSeg(DefaultModePanel, new string[][] { new string[] { "default", "Default" }, new string[] { "windowed", "Windowed" }, new string[] { "borderless", "Borderless" }, new string[] { "fullscreen", "Fullscreen" } }, settings.DefaultMode, delegate(string id) { settings.DefaultMode = id; settings.Save(); });
            SetTagToSelection(SetThemeDark, settings.Theme == "dark"); SetTagToSelection(SetThemeLight, settings.Theme == "light");
        }

        void FillSettingsSeg(WrapPanel host, string[][] items, string selected, Action<string> onPick)
        {
            host.Children.Clear();
            foreach (string[] it in items)
            {
                string id = it[0];
                Button b = new Button(); b.Style = (Style)FindResource("Seg"); b.Content = it[1]; b.Margin = new Thickness(0, 0, 4, 4); b.Tag = id == selected ? "on" : null;
                b.Click += delegate { onPick(id); RebuildSettingsControls(); };
                host.Children.Add(b);
            }
        }

        void SetTag(Button b, string tag) { if (b != null) b.Tag = tag; }
        void SetTagToSelection(Button b, bool on) { if (b != null) b.Tag = on ? "on" : null; }

        void SyncSettingsLabelOnly() { }

        // ---------- Add custom game ----------
        void OpenAdd()
        {
            editingId = null;
            CustomNameBox.Text = ""; CustomPathBox.Text = ""; cycleCategory = "Local"; BtnCycleCategory.Content = cycleCategory;
            AddOverlay.Visibility = Visibility.Visible;
            CustomNameBox.Focus();
        }

        void SaveCustomGame()
        {
            string path = CustomPathBox.Text.Trim().Trim('"');
            string name = CustomNameBox.Text.Trim();
            if (path.Length == 0 || !File.Exists(path)) { ShowToast("Choose a valid .exe or .lnk file"); return; }
            if (name.Length == 0) name = Path.GetFileNameWithoutExtension(path);
            Game g = new Game();
            g.Id = "custom:" + path.ToLowerInvariant();
            g.Name = name; g.Source = "local"; g.Custom = true; g.Category = cycleCategory;
            g.ExePath = path; g.InstallDir = Path.GetDirectoryName(path);
            g.LaunchUri = null;
            try { if (g.InstallDir != null) g.SizeBytes = Store.DirSize(g.InstallDir); } catch { }
            if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                // Resolve the shortcut target for the working directory and size
                try { string target = ResolveShortcut(path); if (!string.IsNullOrEmpty(target)) { g.ExePath = target; g.InstallDir = Path.GetDirectoryName(target); } } catch { }
            }
            games.RemoveAll(x => x.Id == g.Id);
            games.Add(g);
            SaveCache();
            AddOverlay.Visibility = Visibility.Collapsed;
            ApplyFilter();
            RebuildUpscalePage();
            ShowToast("Added " + g.Name);
            Log("custom add " + g.Name + " -> " + g.ExePath);
        }

        static string ResolveShortcut(string lnk)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                object target = sc.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, sc, null);
                return target as string;
            }
            catch { return null; }
        }

        // ---------- Toast ----------
        void ShowToast(string text)
        {
            try { ToastText.Text = text; Toast.Visibility = Visibility.Visible; toastTimer.Stop(); toastTimer.Start(); } catch { }
        }

        // ---------- Keyboard ----------
        void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.K && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                if (nav == "settings" || nav == "upscale") ShowNav("library");
                SearchInput.Focus(); SearchInput.SelectAll(); e.Handled = true;
            }
            else if (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                if (nav == "settings" || nav == "upscale") ShowNav("library");
                SearchInput.Focus(); SearchInput.SelectAll(); e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                if (AddOverlay.Visibility == Visibility.Visible) AddOverlay.Visibility = Visibility.Collapsed;
                else if (DetailOverlay.Visibility == Visibility.Visible) CloseDetail();
                else if (!string.IsNullOrEmpty(SearchInput.Text)) { SearchInput.Text = ""; }
            }
        }
    }

    public static class SettingsUpdater
    {
        public static void RecordPlay(string id, long seconds)
        {
            // background update of play time; the window persists the settings on next save
            try
            {
                AppSettings s = AppSettings.Load();
                GameProfile p = s.Profile(id);
                p.PlaySeconds += seconds;
                p.LastPlayedUtc = DateTime.UtcNow.Ticks;
                s.Save();
            }
            catch { }
        }
    }

    // ---------- Art loading: cached box art / icon / generated banner ----------
    public static class ArtLoader
    {
        static readonly Dictionary<string, ImageSource> cache = new Dictionary<string, ImageSource>();

        public static ImageSource Cover(Game g)
        {
            try
            {
                if (!string.IsNullOrEmpty(g.CoverPath) && File.Exists(g.CoverPath)) return LoadFile(g.CoverPath);
                if (!string.IsNullOrEmpty(g.IconPath) && File.Exists(g.IconPath)) return LoadFile(g.IconPath);
                string res = "covers/" + (g.Source ?? "local") + "-" + (g.Id ?? "").Split(':').LastOrDefault() + ".jpg";
                return LoadResource(res) ?? Generated(g.Name, true);
            }
            catch { return Generated(g.Name ?? "?", true); }
        }

        public static ImageSource Banner(Game g)
        {
            try
            {
                if (!string.IsNullOrEmpty(g.BannerPath) && File.Exists(g.BannerPath)) return LoadFile(g.BannerPath);
                ImageSource c = Cover(g);
                if (c != null) return c;
                return Generated(g.Name ?? "?", false);
            }
            catch { return Generated(g.Name ?? "?", false); }
        }

        static ImageSource LoadFile(string path)
        {
            if (cache.ContainsKey(path)) return cache[path];
            BitmapImage b = new BitmapImage();
            b.BeginInit(); b.UriSource = new Uri(path); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 520; b.EndInit(); b.Freeze();
            cache[path] = b; return b;
        }

        static ImageSource LoadResource(string name)
        {
            if (cache.ContainsKey(name)) return cache[name];
            try
            {
                using (Stream s = Application.GetResourceStream(new Uri(name, UriKind.Relative)).Stream)
                {
                    BitmapImage b = new BitmapImage();
                    b.BeginInit(); b.StreamSource = s; b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 520; b.EndInit(); b.Freeze();
                    cache[name] = b; return b;
                }
            }
            catch { return null; }
        }

        // Deterministic colour art from the game name. No image assets are needed.
        static ImageSource Generated(string name, bool cover)
        {
            string key = "gen:" + (cover ? "c:" : "b:") + name;
            if (cache.ContainsKey(key)) return cache[key];
            int h = 0; foreach (char ch in name) h = h * 31 + ch;
            int hue = ((h % 360) + 360) % 360;
            Color c1 = Hsv(hue, 0.55, 0.42), c2 = Hsv((hue + 40) % 360, 0.65, 0.18);
            int w = cover ? 520 : 780, ht = cover ? 292 : 168;
            DrawingVisual dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new LinearGradientBrush(c1, c2, 45), null, new Rect(0, 0, w, ht));
                double r = ht * 0.9;
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)), null, new Point(w * 0.82, ht * 0.2), r, r);
                if (cover)
                {
                    FormattedText ft = new FormattedText(name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Variable Display"), 26, Brushes.White, 1.0);
                    ft.MaxTextWidth = w - 40; ft.MaxLineCount = 2;
                    dc.DrawText(ft, new Point(20, ht - 76));
                }
            }
            RenderTargetBitmap rtb = new RenderTargetBitmap(w, ht, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv); rtb.Freeze();
            cache[key] = rtb; return rtb;
        }

        static Color Hsv(int hue, double s, double v)
        {
            int i = hue / 60; double f = hue / 60.0 - i; double p = v * (1 - s), q = v * (1 - f * s), t = v * (1 - (1 - f) * s);
            double r, g, b;
            switch (i % 6)
            {
                case 0: r = v; g = t; b = p; break; case 1: r = q; g = v; b = p; break; case 2: r = p; g = v; b = t; break;
                case 3: r = p; g = q; b = v; break; case 4: r = t; g = p; b = v; break; default: r = v; g = p; b = q; break;
            }
            return Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
        }
    }
}
