using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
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
        // Colours from the Freebuff desktop matte palette. Dark and Light are the two UI modes;
        // System follows the Windows app theme setting.
        public static Dictionary<string, string> Get(string theme)
        {
            bool dark = Resolve(theme) != "light";
            Dictionary<string, string> c = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (dark)
            {
                c["Shell"] = "#FF1A1B1B"; c["Window"] = "#FF121312"; c["Surface"] = "#FF131514"; c["Surface2"] = "#FF191B1A";
                c["Raised"] = "#FF202320"; c["Selected"] = "#FF262A25"; c["TabTrack"] = "#FF222622"; c["Popover"] = "#FF161816";
                c["Border"] = "#FF1F221F"; c["Edge"] = "#1AFFFFFF"; c["ControlBorder"] = "#12FFFFFF"; c["ControlBorderHover"] = "#1FFFFFFF";
                c["Text"] = "#FFEBECEA"; c["Text2"] = "#FFACAFAB"; c["Text3"] = "#FF919590"; c["Placeholder"] = "#FF9EA29B";
                c["Accent"] = "#FF6DA34D"; c["AccentInk"] = "#FF6DA34D"; c["AccentHover"] = "#FF62924A"; c["OnAccent"] = "#FFFFFFFF";
                c["Scrim"] = "#B8000000"; c["Scroll"] = "#3DFFFFFF"; c["Logo"] = "#FF6DA34D"; c["Star"] = "#FFF5C86F"; c["Caption"] = "#FFEBECEA";
            }
            else
            {
                c["Shell"] = "#FFEDEEED"; c["Window"] = "#FFF9FAF9"; c["Surface"] = "#FFFFFFFF"; c["Surface2"] = "#FFF3F4F3";
                c["Raised"] = "#FFEAECEA"; c["Selected"] = "#FFE2E6E2"; c["TabTrack"] = "#FFE4E7E4"; c["Popover"] = "#FFFFFFFF";
                c["Border"] = "#FFE3E5E3"; c["Edge"] = "#1F14231C"; c["ControlBorder"] = "#1414231C"; c["ControlBorderHover"] = "#2414231C";
                c["Text"] = "#FF181A19"; c["Text2"] = "#FF515452"; c["Text3"] = "#FF595C59"; c["Placeholder"] = "#FF646765";
                c["Accent"] = "#FF6DA34D"; c["AccentInk"] = "#FF406C25"; c["AccentHover"] = "#FF7FAE62"; c["OnAccent"] = "#FFFFFFFF";
                c["Scrim"] = "#4D000000"; c["Scroll"] = "#3314231C"; c["Logo"] = "#FF181A19"; c["Star"] = "#FFD98B0A"; c["Caption"] = "#FF181A19";
            }
            return c;
        }

        // "system" resolves to the Windows app theme. Dark and Light pass through.
        public static string Resolve(string theme)
        {
            string t = (theme ?? "").ToLowerInvariant();
            if (t == "light" || t == "dark") return t;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("AppsUseLightTheme");
                        if (v is int) return ((int)v) != 0 ? "light" : "dark";
                    }
                }
            }
            catch { }
            return "dark";
        }

        public static void Apply(Window w, string theme)
        {
            Dictionary<string, string> c = Get(theme);
            foreach (KeyValuePair<string, string> kv in c) w.Resources["#FF" + kv.Key] = FromHex(kv.Value);
            w.Background = (Brush)w.Resources["#FFWindow"];
            MainWindow mw = w as MainWindow;
            if (mw != null && mw.Browser != null) { mw.Browser.SetTheme(c); if (mw.themeHolder != null) mw.themeHolder.NotifyTheme(); }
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
        bool scanning;
        bool firstScanDone;
        string nav = "library";
        string pill = "all";
        string detailId = null;
        System.Windows.Threading.DispatcherTimer toastTimer;
        readonly string[] categories = new string[] { "Local", "Indie", "Steam", "Epic", "GOG", "Other" };
        const double RailWide = 232, RailNarrow = 58;
        bool comboReady;
        int lastCols = 0;
        double cardWidth = 240;
        string detailWorkDir = "";
        string detailPrePath = "";
        string detailPostPath = "";
        List<ComboBox> allCombos = new List<ComboBox>();

        public MainWindow()
        {
            InitializeComponent();
            try { Icon = BrandArt.AppIcon(); } catch { }
            settings = AppSettings.Load();
            RestoreWindowBounds();
            toastTimer = new System.Windows.Threading.DispatcherTimer();
            toastTimer.Interval = TimeSpan.FromSeconds(3);
            toastTimer.Tick += delegate { Toast.Visibility = Visibility.Collapsed; toastTimer.Stop(); };

            // Window chrome: custom extended title bar, resize border, native caption commands.
            WindowChrome wc = new WindowChrome();
            wc.CaptionHeight = 0;
            wc.ResizeBorderThickness = new Thickness(6);
            wc.GlassFrameThickness = new Thickness(0);
            wc.UseAeroCaptionButtons = false;
            wc.CornerRadius = new CornerRadius(0);
            wc.NonClientFrameEdges = NonClientFrameEdges.None;
            WindowChrome.SetWindowChrome(this, wc);
            SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                HwndSource source = HwndSource.FromHwnd(h);
                if (source != null) source.AddHook(WndProc);
                ApplyCaptionTheme(h);
            };
            allCombos.AddRange(new ComboBox[] { ThemeCombo, SortCombo, LayoutCombo, DefaultModeCombo, CategoryCombo, ModeCombo, ScaleCombo, RenderResCombo, FpsCombo, DetailModeCombo, DetailArgsCombo, DetailWorkDirCombo, DetailPreCombo, DetailPostCombo, DetailPriorityCombo, DetailAffinityCombo, DetailLaunchMethodCombo, DetailGameUpscaleCombo, DetailGameModeCombo });
            foreach (ComboBox combo in allCombos) combo.Tag = "combo";

            // Events
            BtnRail.Click += delegate { SetRail(!settings.RailCollapsed); settings.Save(); };
            NavLibrary.Click += delegate { ShowNav("library"); };
            NavInstalled.Click += delegate { ShowNav("installed"); };
            NavUpscale.Click += delegate { ShowNav("upscale"); };
            NavSettings.Click += delegate { ShowNav("settings"); };
            NavSettings.Tag = "settings";
            BtnTheme.Click += delegate { ToggleTheme(); };
            AddedComboBox = delegate(ComboBox c) { c.Tag = "combo"; };
            PreviewMouseDown += delegate(object s, MouseButtonEventArgs e)
            {
                // Read-only drop-downs open with one click anywhere on the control.
                OpenComboFromClick(e.OriginalSource);
            };
            KeyDown += delegate(object s, KeyEventArgs e) { CloseCombos(null); };
            Activated += delegate { CloseCombos(null); };
            Deactivated += delegate { CloseCombos(null); };
            DetailBackdrop.MouseLeftButtonDown += delegate { CloseDetail(); };
            AddOverlay.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { if (e.OriginalSource == AddOverlay || e.OriginalSource == AddBackdrop) AddOverlay.Visibility = Visibility.Collapsed; };
            DetailOverlay.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { if (e.OriginalSource == DetailOverlay || e.OriginalSource == DetailBackdrop) CloseDetail(); };
            BtnMin.Click += delegate { SystemCommands.MinimizeWindow(this); };
            BtnMax.Click += delegate { if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this); else SystemCommands.MaximizeWindow(this); };
            BtnClose.Click += delegate { Close(); };
            StateChanged += delegate
            {
                BtnMax.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
                IntPtr h = new WindowInteropHelper(this).Handle;
                if (h != IntPtr.Zero) ApplyCaptionTheme(h);
            };
            TitleBar.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { if (e.ClickCount == 2) { BtnMax.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); } else { try { DragMove(); } catch { } } };
            BtnAdd.Click += delegate { OpenAdd(); };
            BtnRescan.Click += delegate { StartScan(); };
            BtnEmptyRescan.Click += delegate { StartScan(); };
            BtnEmptyAdd.Click += delegate { OpenAdd(); };
            BtnRescanNow.Click += delegate { StartScan(); };
            BtnBackLibrary.Click += delegate { ShowNav("library"); };
            BtnBrowse.Click += delegate { OpenFileDialog d = new OpenFileDialog(); d.Filter = "Games (*.exe;*.lnk)|*.exe;*.lnk|All files|*.*"; if (d.ShowDialog(this) == true) { CustomPathBox.Text = d.FileName; if (string.IsNullOrWhiteSpace(CustomNameBox.Text)) CustomNameBox.Text = Path.GetFileNameWithoutExtension(d.FileName); } };
            BtnCancelCustom.Click += delegate { AddOverlay.Visibility = Visibility.Collapsed; };
            BtnSaveCustom.Click += delegate { SaveCustomGame(); };
            SearchInput.TextChanged += delegate { SearchHint.Visibility = string.IsNullOrEmpty(SearchInput.Text) ? Visibility.Visible : Visibility.Collapsed; ApplyFilter(); };
            PreviewKeyDown += Window_KeyDown;
            BtnDetailClose.Click += delegate { CloseDetail(); };
            BtnFav.Click += delegate { ToggleFavorite(); };
            BtnPlay.Click += delegate { Game g = games.FirstOrDefault(x => x.Id == detailId); if (g != null) LaunchGame(g); };
            BtnCover.Click += delegate { PickCoverForDetail(); };
            BtnHide.Click += delegate { HideDetailGame(); };
            BtnSaveBrowse.Click += delegate { BrowseSaveFolder(); };
            BtnBackupSaves.Click += delegate { BackupDetailSaves(); };
            BtnRestoreSaves.Click += delegate { RestoreDetailSaves(); };
            BtnWorkDir.Click += delegate { PickWorkDir(); };
            BtnPreBrowse.Click += delegate { PickHookFile(true); };
            BtnPostBrowse.Click += delegate { PickHookFile(false); };

            // Page control callbacks
            ChkUpscale.Click += delegate { settings.Upscale.Enabled = ChkUpscale.IsChecked == true; settings.Save(); };
            ChkLockCursor.Click += delegate { settings.Upscale.LockCursor = ChkLockCursor.IsChecked == true; settings.Save(); };
            ChkOverlay.Click += delegate { settings.Upscale.ShowOverlay = ChkOverlay.IsChecked == true; settings.Save(); };
            SharpSlider.ValueChanged += delegate { if (!sliderReady) return; settings.Upscale.Sharpness = (int)SharpSlider.Value; SharpLabel.Text = "Sharpness: " + settings.Upscale.Sharpness + "%"; settings.Save(); };
            ChkAdvanced.Click += delegate { AdvancedPanel.Visibility = ChkAdvanced.IsChecked == true ? Visibility.Visible : Visibility.Collapsed; };
            ModeCombo.SelectionChanged += delegate { if (comboReady) return; settings.Upscale.Mode = ComboId(ModeCombo); settings.Save(); RebuildUpscalePage(); };
            ScaleCombo.SelectionChanged += delegate { if (comboReady) return; settings.Upscale.ScaleTo = ComboId(ScaleCombo); settings.Save(); RebuildUpscalePage(); };
            RenderResCombo.SelectionChanged += delegate { if (comboReady) return; ParseRenderRes(); };
            FpsCombo.SelectionChanged += delegate { if (comboReady) return; ParseFpsLimit(); };
            ThemeCombo.SelectionChanged += delegate { if (comboReady) return; SetTheme(ComboId(ThemeCombo)); };
            SortCombo.SelectionChanged += delegate { if (comboReady) return; settings.Sort = ComboId(SortCombo); settings.Save(); ApplyFilter(); RebuildSettingsControls(); };
            LayoutCombo.SelectionChanged += delegate { if (comboReady) return; settings.Layout = ComboId(LayoutCombo); settings.Save(); ApplyFilter(); RebuildSettingsControls(); };
            DefaultModeCombo.SelectionChanged += delegate { if (comboReady) return; settings.DefaultMode = ComboId(DefaultModeCombo); settings.Save(); RebuildSettingsControls(); Game dg = games.FirstOrDefault(x => x.Id == detailId); if (dg != null) RebuildQuickPanels(dg, settings.Profile(dg.Id)); };
            DetailModeCombo.SelectionChanged += delegate { if (comboReady) return; SaveDetailMode(ComboId(DetailModeCombo)); };
            DetailArgsCombo.SelectionChanged += delegate { if (comboReady) return; OnArgsModeChanged(); };
            DetailWorkDirCombo.SelectionChanged += delegate { if (comboReady) return; OnWorkDirModeChanged(); };
            DetailPreCombo.SelectionChanged += delegate { if (comboReady) return; OnPreModeChanged(); };
            DetailPostCombo.SelectionChanged += delegate { if (comboReady) return; OnPostModeChanged(); };
            DetailPriorityCombo.SelectionChanged += delegate { if (comboReady) return; SaveQuickString("priority", ComboId(DetailPriorityCombo)); };
            DetailAffinityCombo.SelectionChanged += delegate { if (comboReady) return; SaveQuickString("affinity", ComboId(DetailAffinityCombo)); };
            DetailLaunchMethodCombo.SelectionChanged += delegate { if (comboReady) return; GameProfile pp = settings.Profile(detailId); pp.DirectExe = ComboId(DetailLaunchMethodCombo) == "exe"; settings.Save(); };
            DetailGameUpscaleCombo.SelectionChanged += delegate { if (comboReady) return; GameProfile pp = settings.Profile(detailId); string id = ComboId(DetailGameUpscaleCombo); pp.Upscale = id == "auto" ? (bool?)null : (id == "on"); OnUpscaleChanged(); };
            DetailGameModeCombo.SelectionChanged += delegate { if (comboReady) return; GameProfile pp = settings.Profile(detailId); string id = ComboId(DetailGameModeCombo); pp.UpscaleMode = id == "global" ? "" : id; OnUpscaleChanged(); };
            Root.SizeChanged += delegate { OnRootResized(); };

            // Drag and drop of .exe / .lnk files
            AllowDrop = true;
            NavLibrary.Tag = null; NavInstalled.Tag = null; NavUpscale.Tag = null; NavSettings.Tag = null;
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
                Palettes.Apply(this, Palettes.Resolve(settings.Theme));
                RefreshFromCache();
                RebuildPills();
                RebuildRail();
                RebuildUpscalePage();
                RebuildSettingsControls();
                SyncUpscaleControls();
                ApplyFilter();
                StartScan();
                TryHookSystemTheme();
            };
            Closing += delegate { SaveWindowBounds(); };
            Closed += delegate { UnhookSystemTheme(); };
        }

        bool sliderReady;
        bool HasGameFiles(DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return false;
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return false;
            foreach (string f in files) { string ext = Path.GetExtension(f).ToLowerInvariant(); if (ext == ".exe" || ext == ".lnk") return true; }
            return false;
        }

        void Log(string s) { AppLog.Info(s); }

        // One dark or light system caption theme covers the whole window, so menus,
        // drop-down popups, tool tips and the resize frame follow the app theme.
        const int WM_SETTINGCHANGE = 0x001A;
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, string l);

        void ApplyCaptionTheme(IntPtr h)
        {
            try
            {
                int dark = Palettes.Resolve(settings.Theme) == "light" ? 0 : 1;
                if (DwmSetWindowAttribute(h, 20, ref dark, 4) != 0) DwmSetWindowAttribute(h, 19, ref dark, 4);
                SendMessage(h, WM_SETTINGCHANGE, new IntPtr(dark), "ImmersiveColorSet");
            }
            catch { }
        }



        // Text content for selectable pills. The pill keeps its own Tag; the text shows the
        // press state so the label colour follows the selected background.
        void SetChip(Button b, string text, bool on)
        {
            b.Tag = on ? "on" : null;
            // Selected chips use the accent fill with white text; the others inherit Text2.
            TextBlock t = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.Medium };
            if (on) t.Foreground = ThemeKey("OnAccent");
            b.Content = t;
        }

        // Palette brush for code-created visuals. The name is a palette key ("Text", "Accent").
        Brush ThemeKey(string name)
        {
            Brush b = Browser != null ? Browser[name] : null;
            if (b != null) return b;
            return Brushes.Gray;
        }

        // ---------- Theme and scaling ----------
        void ToggleTheme() { SetTheme(Palettes.Resolve(settings.Theme) == "light" ? "dark" : "light"); }

        void SetTheme(string theme)
        {
            settings.Theme = theme;
            settings.Save();
            RefreshTheme();
            Log("theme " + theme);
        }

        // Repaints the theme-dependent parts of the window. Used by SetTheme and by the
        // System theme mode when Windows changes its app theme.
        void RefreshTheme()
        {
            Palettes.Apply(this, Palettes.Resolve(settings.Theme));
            IntPtr h = new WindowInteropHelper(this).Handle;
            if (h != IntPtr.Zero) ApplyCaptionTheme(h);
            RebuildSettingsControls();
            RebuildPills();
            RebuildRail();
            ApplyFilter();
            RebuildUpscalePage();
            Game dg = games.FirstOrDefault(x => x.Id == detailId);
            if (dg != null) { SaveDetail(); RebuildQuickPanels(dg, settings.Profile(dg.Id)); }
        }

        void TryHookSystemTheme()
        {
            try { Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnSystemPreference; } catch { }
        }

        void UnhookSystemTheme()
        {
            try { Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnSystemPreference; } catch { }
        }

        void OnSystemPreference(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
        {
            if (settings.Theme != "system") return;
            Dispatcher.BeginInvoke(new Action(delegate { if (settings.Theme == "system") RefreshTheme(); }));
        }

        // Restore the saved window position and size, kept inside a visible screen.
        void RestoreWindowBounds()
        {
            double w = settings.WindowWidth, h = settings.WindowHeight;
            if (w < 200 || h < 200) return;
            double left = settings.WindowLeft, top = settings.WindowTop;
            if (double.IsNaN(left) || double.IsNaN(top) || double.IsInfinity(left) || double.IsInfinity(top)) return;
            try
            {
                System.Drawing.Rectangle primary = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                double dipPerPx = SystemParameters.PrimaryScreenWidth / Math.Max(1, primary.Width);
                if (dipPerPx <= 0) dipPerPx = 1;
                System.Drawing.Rectangle rough = new System.Drawing.Rectangle((int)(left / dipPerPx), (int)(top / dipPerPx), (int)(w / dipPerPx), (int)(h / dipPerPx));
                System.Drawing.Rectangle wa = System.Windows.Forms.Screen.FromRectangle(rough).WorkingArea;
                double wl = wa.Left * dipPerPx, wt = wa.Top * dipPerPx, ww = wa.Width * dipPerPx, wh = wa.Height * dipPerPx;
                w = Math.Max(MinWidth, Math.Min(w, Math.Max(MinWidth, ww)));
                h = Math.Max(MinHeight, Math.Min(h, Math.Max(MinHeight, wh)));
                left = Math.Max(wl, Math.Min(left, wl + Math.Max(0, ww - 180)));
                top = Math.Max(wt, Math.Min(top, wt + Math.Max(0, wh - 90)));
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual;
                Left = left; Top = top; Width = w; Height = h;
                if (settings.WindowMaximized) WindowState = WindowState.Maximized;
                return;
            }
            catch { }
            double vx = SystemParameters.VirtualScreenLeft, vy = SystemParameters.VirtualScreenTop;
            double vw = SystemParameters.VirtualScreenWidth, vh = SystemParameters.VirtualScreenHeight;
            if (double.IsNaN(vw) || double.IsNaN(vh) || vw < 200 || vh < 200) return;
            w = Math.Max(MinWidth, Math.Min(w, vw));
            h = Math.Max(MinHeight, Math.Min(h, vh));
            left = Math.Max(vx, Math.Min(left, vx + vw - 180));
            top = Math.Max(vy, Math.Min(top, vy + vh - 90));
            WindowStartupLocation = System.Windows.WindowStartupLocation.Manual;
            Left = left; Top = top; Width = w; Height = h;
            if (settings.WindowMaximized) WindowState = WindowState.Maximized;
        }

        // Keep the maximized window inside the monitor work area, so it never covers the taskbar.
        [StructLayout(LayoutKind.Sequential)] struct NATIVE_POINT { public int X; public int Y; }
        [StructLayout(LayoutKind.Sequential)] struct NATIVE_RECT { public int Left; public int Top; public int Right; public int Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct MINMAXINFO { public NATIVE_POINT ptReserved; public NATIVE_POINT ptMaxSize; public NATIVE_POINT ptMaxPosition; public NATIVE_POINT ptMinTrackSize; public NATIVE_POINT ptMaxTrackSize; }
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public NATIVE_RECT rcMonitor; public NATIVE_RECT rcWork; public uint dwFlags; }
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

        IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == 0x0024)
            {
                try
                {
                    MINMAXINFO mmi = (MINMAXINFO)Marshal.PtrToStructure(lParam, typeof(MINMAXINFO));
                    IntPtr monitor = MonitorFromWindow(hwnd, 2);
                    if (monitor != IntPtr.Zero)
                    {
                        MONITORINFO info = new MONITORINFO();
                        info.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                        if (GetMonitorInfo(monitor, ref info))
                        {
                            mmi.ptMaxPosition.X = Math.Abs(info.rcWork.Left - info.rcMonitor.Left);
                            mmi.ptMaxPosition.Y = Math.Abs(info.rcWork.Top - info.rcMonitor.Top);
                            mmi.ptMaxSize.X = Math.Abs(info.rcWork.Right - info.rcWork.Left);
                            mmi.ptMaxSize.Y = Math.Abs(info.rcWork.Bottom - info.rcWork.Top);
                        }
                    }
                    Marshal.StructureToPtr(mmi, lParam, true);
                    handled = true;
                }
                catch { }
            }
            return IntPtr.Zero;
        }

        void SaveWindowBounds()
        {
            try
            {
                Rect b = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
                if (double.IsNaN(b.Left) || double.IsNaN(b.Top) || double.IsNaN(b.Width) || double.IsNaN(b.Height) || b.Width < 200 || b.Height < 200) return;
                settings.WindowLeft = b.Left; settings.WindowTop = b.Top; settings.WindowWidth = b.Width; settings.WindowHeight = b.Height;
                settings.WindowMaximized = WindowState == WindowState.Maximized;
                settings.Save();
            }
            catch { }
        }

        // The window layout fills the window and reflows as it resizes.
        void OnRootResized()
        {
            if (Root.ActualWidth <= 0 || Root.ActualHeight <= 0) return;
            if (nav != "library" && nav != "installed") return;
            int cols = settings.Layout == "list" ? 1 : CardCols(ContentWidth());
            if (cols != lastCols) ApplyFilter(); else UpdateCardWidths();
        }

        // Width available to the card panel.
        double ContentWidth()
        {
            double w = Root.ActualWidth > 0 ? Root.ActualWidth : ActualWidth;
            if (w <= 0) w = 1200;
            double rail = settings.RailCollapsed ? RailNarrow : RailWide;
            // 56 is the page padding; 14 is the slim scrollbar cell.
            return Math.Max(200, w - rail - 2 - 56 - 14);
        }

        int CardCols(double avail) { return Math.Max(1, (int)Math.Floor(avail / 228.0)); }

        double CardWidth(double avail, int cols, double gap) { return Math.Max(180, Math.Floor(avail / cols) - gap); }

        void UpdateCardWidths()
        {
            if (nav != "library" && nav != "installed") return;
            double avail = ContentWidth();
            bool isList = settings.Layout == "list";
            int cols = isList ? 1 : CardCols(avail);
            double w = CardWidth(avail, cols, isList ? 0 : 12);
            lastCols = cols; cardWidth = w;
            foreach (UIElement e in GridPanel.Children) { Border b = e as Border; if (b != null) b.Width = w - (isList ? 0 : 12); }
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
            List<Game> custom = games.Where(g => g.Custom).ToList();
            Store.Write(Store.CustomPath, custom);
        }

        void StartScan()
        {
            if (scanning) return;
            scanning = true;
            BtnRescan.IsEnabled = false;
            if (nav == "library" || nav == "installed") PageSubtitle.Text = "Scanning drives, Steam, Epic, GOG and registry...";
            Task.Run(delegate { return Scanner.ScanAll(); }).ContinueWith(delegate(Task<List<Game>> t)
            {
                Dispatcher.BeginInvoke(new Action(delegate { OnScanDone(t); }));
            });
        }

        void OnScanDone(Task<List<Game>> t)
        {
            scanning = false;
            BtnRescan.IsEnabled = true;
            if (t.IsFaulted || t.IsCanceled) { ShowToast("Scan failed"); return; }
            List<Game> found = t.Result;
            Store.Write(Store.CatalogPath, found);
            List<Game> custom = games.Where(g => g.Custom).ToList();
            custom = custom.Where(c => !found.Any(f => string.Equals(f.InstallDir, c.InstallDir, StringComparison.OrdinalIgnoreCase) || string.Equals(f.ExePath, c.ExePath, StringComparison.OrdinalIgnoreCase))).ToList();
            games = found.Concat(custom).ToList();
            ApplyFilter();
            RebuildUpscalePage();
            RebuildHiddenPanel();
            if (!firstScanDone) { firstScanDone = true; ShowToast("Scan complete: " + found.Count + " games found"); }
            Log("scan complete: " + found.Count + " games, " + custom.Count + " custom");
        }

        // ---------- Navigation rail ----------
        void RebuildRail()
        {
            bool c = settings.RailCollapsed;
            Rail.Width = c ? RailNarrow : RailWide;
            Rail.Padding = c ? new Thickness(6, 8, 6, 10) : new Thickness(10, 8, 10, 10);
            RailLabel1.Visibility = c ? Visibility.Collapsed : Visibility.Visible;
            RailLabel2.Visibility = c ? Visibility.Collapsed : Visibility.Visible;
            TextBlock[] icons = new TextBlock[] { NavLibraryIcon, NavInstalledIcon, NavUpscaleIcon, NavSettingsIcon };
            TextBlock[] labels = new TextBlock[] { NavLibraryText, NavInstalledText, NavUpscaleText, NavSettingsText };
            Button[] items = new Button[] { NavLibrary, NavInstalled, NavUpscale, NavSettings };
            for (int i = 0; i < items.Length; i++)
            {
                labels[i].Visibility = c ? Visibility.Collapsed : Visibility.Visible;
                items[i].HorizontalContentAlignment = c ? HorizontalAlignment.Center : HorizontalAlignment.Left;
                items[i].Padding = c ? new Thickness(0) : new Thickness(10, 0, 10, 0);
            }
            NavLibrary.Tag = nav == "library" ? "on" : null;
            NavInstalled.Tag = nav == "installed" ? "on" : null;
            NavUpscale.Tag = nav == "upscale" ? "on" : null;
            NavSettings.Tag = nav == "settings" ? "on" : null;
            PaintNav();
        }

        // Selected nav item: the NavItem trigger sets the background. The icon and the
        // label sit inside the button, so their colours and weight are set here.
        void PaintNav()
        {
            bool d = nav == "library", i = nav == "installed", u = nav == "upscale", st = nav == "settings";
            NavLibraryIcon.Foreground = ThemeKey(d ? "AccentInk" : "Text3"); NavLibraryText.Foreground = ThemeKey(d ? "Text" : "Text2"); NavLibraryText.FontWeight = d ? FontWeights.Medium : FontWeights.Normal;
            NavInstalledIcon.Foreground = ThemeKey(i ? "AccentInk" : "Text3"); NavInstalledText.Foreground = ThemeKey(i ? "Text" : "Text2"); NavInstalledText.FontWeight = i ? FontWeights.Medium : FontWeights.Normal;
            NavUpscaleIcon.Foreground = ThemeKey(u ? "AccentInk" : "Text3"); NavUpscaleText.Foreground = ThemeKey(u ? "Text" : "Text2"); NavUpscaleText.FontWeight = u ? FontWeights.Medium : FontWeights.Normal;
            NavSettingsIcon.Foreground = ThemeKey(st ? "AccentInk" : "Text3"); NavSettingsText.Foreground = ThemeKey(st ? "Text" : "Text2"); NavSettingsText.FontWeight = st ? FontWeights.Medium : FontWeights.Normal;
        }

        void SetRail(bool collapsed) { settings.RailCollapsed = collapsed; RebuildRail(); if (nav == "library" || nav == "installed") ApplyFilter(); }


        void ShowNav(string which)
        {
            nav = which;
            LibraryView.Visibility = (which == "library" || which == "installed") ? Visibility.Visible : Visibility.Collapsed;
            UpscaleView.Visibility = which == "upscale" ? Visibility.Visible : Visibility.Collapsed;
            SettingsView.Visibility = which == "settings" ? Visibility.Visible : Visibility.Collapsed;
            if (which == "upscale") RebuildUpscalePage();
            if (which == "library" || which == "installed") ApplyFilter();
            RebuildRail();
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
                Button b = new Button(); b.Style = (Style)FindResource("Chip"); SetChip(b, p[1], pill == id);
                b.Click += delegate { pill = id; RebuildPills(); ApplyFilter(); };
                PillPanel.Children.Add(b);
            }
        }

        IEnumerable<Game> Filtered()
        {
            string q = (SearchInput.Text ?? "").Trim().ToLowerInvariant();
            IEnumerable<Game> list = games;
            list = list.Where(g => !settings.Profile(g.Id).Hidden);
            if (nav == "installed") list = list.Where(g => (g.Custom || !string.IsNullOrEmpty(g.ExePath)) && (string.IsNullOrEmpty(g.ExePath) || File.Exists(g.ExePath)));
            if (pill == "favorites") list = list.Where(g => settings.Profile(g.Id).Favorite);
            else if (pill == "local") list = list.Where(g => g.Source == "local" || g.Custom || g.Source == "roblox");
            else if (pill != "all") list = list.Where(g => g.Source == pill);
            if (q.Length > 0) list = list.Where(g => (g.Name ?? "").ToLowerInvariant().Contains(q) || (g.SourceLabel ?? "").ToLowerInvariant().Contains(q));
            switch (settings.Sort)
            {
                case "size": list = list.OrderByDescending(g => g.SizeBytes); break;
                case "source": list = list.OrderBy(g => g.SourceLabel).ThenBy(g => g.Name); break;
                case "playtime": list = list.OrderByDescending(g => settings.Profile(g.Id).PlaySeconds); break;
                case "lastplayed": list = list.OrderByDescending(g => settings.Profile(g.Id).LastPlayedUtc).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase); break;
                default: list = list.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase); break;
            }
            return list;
        }

        void ApplyFilter()
        {
            if (GridPanel == null) return;
            GridPanel.Children.Clear();
            List<Game> list = Filtered().ToList();
            EmptyPanel.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            PageTitle.Text = nav == "installed" ? "Installed" : "Library";
            PageSubtitle.Text = list.Count + (list.Count == 1 ? " game" : " games");
            double avail = ContentWidth();
            bool isList = settings.Layout == "list";
            lastCols = isList ? 1 : CardCols(avail);
            cardWidth = CardWidth(avail, lastCols, isList ? 0 : 12);
            foreach (Game g in list) GridPanel.Children.Add(BuildCard(g));
        }

        // ---------- Cards ----------
        Border BuildCard(Game g)
        {
            bool list = settings.Layout == "list";
            GameProfile p = settings.Profile(g.Id);
            Border card = new Border();
            card.Style = (Style)FindResource("Card");
            card.Padding = new Thickness(0);
            card.Cursor = Cursors.Hand;
            if (list) { card.Width = cardWidth; card.Margin = new Thickness(0, 0, 0, 8); }
            else { card.Width = cardWidth; card.Margin = new Thickness(0, 0, 12, 12); }
            if (list)
            {
                Grid row = new Grid(); row.Margin = new Thickness(10);
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(88) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Border art = new Border(); art.Width = 88; art.Height = 50; art.CornerRadius = new CornerRadius(11); art.Background = ThemeKey("Surface2"); art.ClipToBounds = true;
                Image img = new Image(); img.Stretch = Stretch.UniformToFill; img.Source = ArtLoader.Cover(g, p); art.Child = img;
                row.Children.Add(art);
                StackPanel mid = new StackPanel(); Grid.SetColumn(mid, 1); mid.Margin = new Thickness(12, 0, 0, 0); mid.VerticalAlignment = VerticalAlignment.Center;
                mid.Children.Add(new TextBlock { Text = g.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = ThemeKey("Text"), TextTrimming = TextTrimming.CharacterEllipsis });
                mid.Children.Add(new TextBlock { Text = g.SourceLabel + "  |  " + LaunchConfig.FormatPlayTime(p.PlaySeconds), FontSize = 12, Foreground = ThemeKey("Text3"), Margin = new Thickness(0, 2, 0, 0) });
                row.Children.Add(mid);
                Button play = new Button(); play.Style = (Style)FindResource("PrimaryBtn"); play.Content = "Play"; play.Height = 28; play.Padding = new Thickness(12, 0, 12, 0); play.Margin = new Thickness(12, 0, 0, 0); play.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(play, 2);
                play.Click += delegate { LaunchGame(g); };
                row.Children.Add(play);
                card.Child = row;
            }
            else
            {
                StackPanel sp = new StackPanel();
                Border art = new Border(); art.Height = 120; art.CornerRadius = new CornerRadius(17, 17, 0, 0); art.Background = ThemeKey("Surface2"); art.ClipToBounds = true;
                Grid artGrid = new Grid();
                Image img = new Image(); img.Stretch = Stretch.UniformToFill; img.Source = ArtLoader.Cover(g, p); artGrid.Children.Add(img);
                Border fade = new Border(); fade.Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(Colors.Transparent, 0), new GradientStop(Color.FromArgb(150, 10, 12, 11), 1) }, 90);
                artGrid.Children.Add(fade);
                Border badge = new Border(); badge.HorizontalAlignment = HorizontalAlignment.Left; badge.VerticalAlignment = VerticalAlignment.Top; badge.Margin = new Thickness(8); badge.Padding = new Thickness(7, 3, 7, 3); badge.CornerRadius = new CornerRadius(8); badge.Background = ThemeKey("Popover");
                badge.Child = new TextBlock { Text = g.SourceLabel, FontSize = 10.5, Foreground = ThemeKey("Text2"), FontWeight = FontWeights.Medium };
                artGrid.Children.Add(badge);
                if (p.Favorite)
                {
                    TextBlock star = new TextBlock { Text = "\u2605", FontSize = 13, Foreground = ThemeKey("Star"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8) };
                    artGrid.Children.Add(star);
                }
                art.Child = artGrid; sp.Children.Add(art);
                StackPanel body = new StackPanel(); body.Margin = new Thickness(12, 10, 12, 12);
                body.Children.Add(new TextBlock { Text = g.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = ThemeKey("Text"), TextTrimming = TextTrimming.CharacterEllipsis });
                body.Children.Add(new TextBlock { Text = LaunchConfig.FormatPlayTime(p.PlaySeconds), FontSize = 12, Foreground = ThemeKey("Text3"), Margin = new Thickness(0, 2, 0, 0) });
                Button play = new Button(); play.Style = (Style)FindResource("PrimaryBtn"); play.Content = "Play"; play.Height = 28; play.FontSize = 12; play.HorizontalAlignment = HorizontalAlignment.Left; play.Padding = new Thickness(14, 0, 14, 0); play.Margin = new Thickness(0, 10, 0, 0);
                play.Click += delegate { LaunchGame(g); };
                body.Children.Add(play);
                sp.Children.Add(body);
                card.Child = sp;
            }
            card.AllowDrop = true;
            card.DragOver += delegate(object s, DragEventArgs e) { if (FirstImageFile(e.Data) != null) { e.Effects = DragDropEffects.Copy; e.Handled = true; } };
            card.Drop += delegate(object s, DragEventArgs e) { string imgPath = FirstImageFile(e.Data); if (imgPath != null) { SetCover(g, imgPath); e.Handled = true; } };
            card.ContextMenu = BuildCardMenu(g, p);
            card.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { if (!IsButton(e.OriginalSource as DependencyObject)) OpenDetail(g); };
            card.MouseEnter += delegate { card.BorderBrush = ThemeKey("Accent"); };
            card.MouseLeave += delegate { card.BorderBrush = ThemeKey("Border"); };
            card.Unloaded += delegate { if (card.ContextMenu != null) card.ContextMenu.DataContext = null; };
            return card;
        }

        bool IsButton(DependencyObject d)
        {
            while (d != null) { if (d is Button) return true; d = VisualTreeHelper.GetParent(d); }
            return false;
        }

        string FirstImageFile(IDataObject data)
        {
            if (data == null || !data.GetDataPresent(DataFormats.FileDrop)) return null;
            string[] files = data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return null;
            foreach (string f in files) if (ArtLoader.IsImagePath(f)) return f;
            return null;
        }

        MenuItem CardMenuItem(string header, Action onClick)
        {
            MenuItem mi = new MenuItem();
            mi.Header = header;
            mi.Style = (Style)FindResource("DeckMenuItem");
            mi.Click += delegate { onClick(); };
            return mi;
        }

        ContextMenu BuildCardMenu(Game g, GameProfile p)
        {
            ContextMenu cm = new ContextMenu();
            cm.Style = (Style)FindResource("DeckMenu");
            cm.DataContext = themeHolder;
            cm.Opened += delegate { CloseCombos(null); };
            List<MenuItem> items = new List<MenuItem>();
            items.Add(CardMenuItem("Change cover image...", delegate { PickCover(g); }));
            if (!string.IsNullOrEmpty(p.CoverPath)) items.Add(CardMenuItem("Remove custom cover", delegate { RemoveCover(g); }));
            items.Add(CardMenuItem("Back up saves", delegate { BackupCardSaves(g); }));
            items.Add(CardMenuItem("Restore saves", delegate { RestoreCardSaves(g); }));
            items.Add(CardMenuItem("Hide game", delegate { HideGame(g); }));
            foreach (MenuItem mi in items)
            {
                mi.DataContext = themeHolder;
                mi.Click += delegate(object s, RoutedEventArgs e) { e.Handled = true; };
                cm.Items.Add(mi);
            }
            return cm;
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
            HeroImage.Source = ArtLoader.Cover(g, p);
            PlayTimeText.Text = LaunchConfig.FormatPlayTime(p.PlaySeconds);
            LastPlayedText.Text = string.IsNullOrEmpty(last) ? "Never played" : last;
            DetailPath.Text = g.ExePath ?? g.LaunchUri ?? "";
            detailWorkDir = p.WorkingDir ?? "";
            detailPrePath = p.PreLaunch ?? "";
            detailPostPath = p.PostExit ?? "";
            DetailArgsBox.Text = p.LaunchArgs ?? "";
            DetailEnv.Text = p.EnvVars ?? "";
            ChkAdvanced.IsChecked = false;
            AdvancedPanel.Visibility = Visibility.Collapsed;
            DetailSaveDir.Text = p.SaveDir ?? "";
            SaveNote.Text = SaveBackups.Summary(g);
            BtnFav.Content = p.Favorite ? "\u2605 Favorite" : "\u2606 Favorite";
            RebuildQuickPanels(g, p);
            CloseCombos(null);
            DetailOverlay.Visibility = Visibility.Visible;
        }

        void ToggleFavorite()
        {
            Game g = games.FirstOrDefault(x => x.Id == detailId);
            if (g == null) return;
            GameProfile p = settings.Profile(g.Id);
            p.Favorite = !p.Favorite;
            settings.Save();
            BtnFav.Content = p.Favorite ? "\u2605 Favorite" : "\u2606 Favorite";
            ApplyFilter();
        }

        string ModeName(string id)
        {
            switch (id ?? "")
            {
                case "windowed": return "Windowed";
                case "borderless": return "Borderless";
                case "fullscreen": return "Fullscreen";
                default: return "Game chooses";
            }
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
            comboReady = true;
            string defLabel = "Use Settings default (" + ModeName(settings.DefaultMode) + ")";
            FillCombo(DetailModeCombo, new string[][] {
                new string[] { "", defLabel },
                new string[] { "default", "Game chooses its own mode" },
                new string[] { "windowed", "Windowed" },
                new string[] { "borderless", "Borderless" },
                new string[] { "fullscreen", "Fullscreen" }
            }, string.IsNullOrEmpty(p.LaunchMode) ? "" : p.LaunchMode);
            FillCombo(DetailArgsCombo, new string[][] {
                new string[] { "none", "None" },
                new string[] { "custom", "Custom options..." }
            }, string.IsNullOrEmpty(p.LaunchArgs) ? "none" : "custom");
            FillCombo(DetailWorkDirCombo, new string[][] {
                new string[] { "", "Automatic (game folder)" },
                new string[] { "custom", "Chosen folder" }
            }, string.IsNullOrEmpty(detailWorkDir) ? "" : "custom");
            FillCombo(DetailPreCombo, new string[][] {
                new string[] { "", "None" },
                new string[] { "custom", "Program or script..." }
            }, string.IsNullOrEmpty(detailPrePath) ? "" : "custom");
            FillCombo(DetailPostCombo, new string[][] {
                new string[] { "", "None" },
                new string[] { "custom", "Program or script..." }
            }, string.IsNullOrEmpty(detailPostPath) ? "" : "custom");
            FillCombo(DetailPriorityCombo, new string[][] {
                new string[] { "normal", "Normal" },
                new string[] { "abovenormal", "Above normal" },
                new string[] { "high", "High" }
            }, LaunchConfig.PriorityLabel(p.Priority) == "High" ? "high" : (LaunchConfig.PriorityLabel(p.Priority) == "Above Normal" ? "abovenormal" : "normal"));
            FillCombo(DetailAffinityCombo, AffinityOptions(p.Affinity), string.IsNullOrEmpty(p.Affinity) ? "" : p.Affinity.Trim());
            FillCombo(DetailLaunchMethodCombo, new string[][] {
                new string[] { "uri", "Store launcher (recommended)" },
                new string[] { "exe", "Start the game .exe directly" }
            }, p.DirectExe ? "exe" : "uri");
            FillCombo(DetailGameUpscaleCombo, new string[][] {
                new string[] { "auto", "Use the global setting" },
                new string[] { "on", "On for this game" },
                new string[] { "off", "Off for this game" }
            }, p.Upscale.HasValue ? (p.Upscale.Value ? "on" : "off") : "auto");
            FillCombo(DetailGameModeCombo, new string[][] { new string[] { "global", "Use the global method" } }.Concat(UpscalerText.ModeIds.Select(x => new string[] { x, UpscalerText.Label(x) })).ToArray(), string.IsNullOrEmpty(p.UpscaleMode) ? "global" : p.UpscaleMode);
            comboReady = false;
            DetailModeNote.Text = string.IsNullOrEmpty(p.LaunchMode) ? "Uses the default from Settings: " + ModeNote(settings.DefaultMode) : ModeNote(p.LaunchMode);
            CustomArgsPanel.Visibility = string.IsNullOrEmpty(p.LaunchArgs) ? Visibility.Collapsed : Visibility.Visible;
            UpdateWorkDirNote();
            UpdateHookNotes();
        }

        string[][] AffinityOptions(string current)
        {
            List<string[]> list = new List<string[]>();
            list.Add(new string[] { "", "Automatic (all cores)" });
            int cores = Environment.ProcessorCount;
            int[] counts = new int[] { 2, 4, 6, 8, 12, 16 };
            string cur = (current ?? "").Trim();
            bool found = cur.Length == 0;
            foreach (int n in counts)
            {
                if (n > cores) continue;
                string id = "0-" + (n - 1).ToString(CultureInfo.InvariantCulture);
                list.Add(new string[] { id, "First " + n + " cores" });
                if (id == cur) found = true;
            }
            if (!found && cur.Length > 0) list.Add(new string[] { cur, "Saved choice (" + cur + ")" });
            return list.ToArray();
        }

        void FillCombo(ComboBox c, string[][] items, string selected)
        {
            c.Items.Clear();
            ComboBoxItem sel = null;
            foreach (string[] it in items)
            {
                ComboBoxItem ci = new ComboBoxItem();
                ci.Content = it[1];
                ci.Tag = it[0];
                c.Items.Add(ci);
                if (it[0] == selected) sel = ci;
            }
            if (sel == null && c.Items.Count > 0) sel = c.Items[0] as ComboBoxItem;
            c.SelectedItem = sel;
        }

        string ComboId(ComboBox c)
        {
            ComboBoxItem ci = c.SelectedItem as ComboBoxItem;
            if (ci == null) return "";
            string id = ci.Tag as string;
            return id ?? "";
        }

        void SelectCombo(ComboBox c, string id)
        {
            bool old = comboReady;
            comboReady = true;
            ComboBoxItem found = null;
            foreach (object o in c.Items)
            {
                ComboBoxItem ci = o as ComboBoxItem;
                if (ci != null && (ci.Tag as string) == id) { found = ci; break; }
            }
            if (found != null) c.SelectedItem = found;
            comboReady = old;
        }

        void SaveDetailMode(string id)
        {
            Game g = games.FirstOrDefault(x => x.Id == detailId);
            if (g == null) return;
            GameProfile p = settings.Profile(g.Id);
            p.LaunchMode = string.IsNullOrEmpty(id) ? null : id;
            settings.Save();
            DetailModeNote.Text = string.IsNullOrEmpty(p.LaunchMode) ? "Uses the default from Settings: " + ModeNote(settings.DefaultMode) : ModeNote(p.LaunchMode);
            ApplyFilter();
        }

        void OnArgsModeChanged()
        {
            bool custom = ComboId(DetailArgsCombo) == "custom";
            CustomArgsPanel.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
            if (custom) DetailArgsBox.Focus();
            else DetailArgsBox.Text = "";
        }

        void OnWorkDirModeChanged()
        {
            if (ComboId(DetailWorkDirCombo) != "custom") detailWorkDir = "";
            UpdateWorkDirNote();
            if (ComboId(DetailWorkDirCombo) == "custom" && string.IsNullOrEmpty(detailWorkDir)) PickWorkDir();
        }

        void UpdateWorkDirNote()
        {
            if (ComboId(DetailWorkDirCombo) == "custom")
                DetailWorkDirNote.Text = string.IsNullOrEmpty(detailWorkDir) ? "Click Browse to choose the folder to start in." : "Starts in: " + detailWorkDir;
            else
                DetailWorkDirNote.Text = "Starts in the game's install folder.";
        }

        void PickWorkDir()
        {
            using (System.Windows.Forms.FolderBrowserDialog d = new System.Windows.Forms.FolderBrowserDialog())
            {
                d.Description = "Choose the folder the game starts in";
                d.ShowNewFolderButton = false;
                if (!string.IsNullOrEmpty(detailWorkDir) && Directory.Exists(detailWorkDir)) d.SelectedPath = detailWorkDir;
                if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    detailWorkDir = d.SelectedPath;
                    SelectCombo(DetailWorkDirCombo, "custom");
                    UpdateWorkDirNote();
                }
                else if (string.IsNullOrEmpty(detailWorkDir)) SelectCombo(DetailWorkDirCombo, "");
            }
        }

        void OnPreModeChanged()
        {
            if (ComboId(DetailPreCombo) != "custom") detailPrePath = "";
            UpdateHookNotes();
            if (ComboId(DetailPreCombo) == "custom" && string.IsNullOrEmpty(detailPrePath)) PickHookFile(true);
        }

        void OnPostModeChanged()
        {
            if (ComboId(DetailPostCombo) != "custom") detailPostPath = "";
            UpdateHookNotes();
            if (ComboId(DetailPostCombo) == "custom" && string.IsNullOrEmpty(detailPostPath)) PickHookFile(false);
        }

        void UpdateHookNotes()
        {
            if (ComboId(DetailPreCombo) == "custom")
                DetailPreNote.Text = string.IsNullOrEmpty(detailPrePath) ? "Click Browse to choose a program or script." : detailPrePath;
            else
                DetailPreNote.Text = "Nothing runs before the game starts.";
            if (ComboId(DetailPostCombo) == "custom")
                DetailPostNote.Text = string.IsNullOrEmpty(detailPostPath) ? "Click Browse to choose a program or script." : detailPostPath;
            else
                DetailPostNote.Text = "Nothing runs after the game closes.";
        }

        void PickHookFile(bool before)
        {
            OpenFileDialog d = new OpenFileDialog();
            d.Title = before ? "Choose a program or script to run before the game" : "Choose a program or script to run after the game";
            d.Filter = "Programs and scripts (*.exe;*.cmd;*.bat;*.ps1)|*.exe;*.cmd;*.bat;*.ps1|All files|*.*";
            if (d.ShowDialog(this) == true)
            {
                if (before) { detailPrePath = d.FileName; SelectCombo(DetailPreCombo, "custom"); }
                else { detailPostPath = d.FileName; SelectCombo(DetailPostCombo, "custom"); }
                UpdateHookNotes();
            }
            else if (before && string.IsNullOrEmpty(detailPrePath)) SelectCombo(DetailPreCombo, "");
            else if (!before && string.IsNullOrEmpty(detailPostPath)) SelectCombo(DetailPostCombo, "");
        }

        void SaveQuickString(string which, string id)
        {
            Game g = games.FirstOrDefault(x => x.Id == detailId);
            if (g == null) return;
            GameProfile p = settings.Profile(g.Id);
            if (which == "priority") p.Priority = id;
            else if (which == "affinity") p.Affinity = string.IsNullOrEmpty(id) ? null : id;
            settings.Save();
        }

        void OnUpscaleChanged()
        {
            SaveDetail();
            RebuildUpscalePage();
        }

        void CloseDetail()
        {
            SaveDetail();
            CloseCombos(null);
            DetailOverlay.Visibility = Visibility.Collapsed;
            detailId = null;
            ApplyFilter();
        }

        void CloseCombos(ComboBox keep)
        {
            foreach (ComboBox c in allCombos) if (c != keep && c.IsDropDownOpen) c.IsDropDownOpen = false;
            foreach (ComboBox c in OpenCombos()) c.IsDropDownOpen = false;
        }

        // Opens a read-only drop-down from a mouse press anywhere on the control.
        void OpenComboFromClick(object origin)
        {
            DependencyObject d = origin as DependencyObject;
            ComboBox hit = null;
            while (d != null)
            {
                ComboBox cc = d as ComboBox;
                if (cc != null) { hit = cc; break; }
                d = d is Visual ? VisualTreeHelper.GetParent(d) : null;
            }
            if (hit != null && !hit.IsEditable && !hit.IsDropDownOpen) { CloseCombos(hit); hit.IsDropDownOpen = true; }
        }

        List<ComboBox> OpenCombos()
        {
            List<ComboBox> list = new List<ComboBox>();
            try
            {
                if (ProfilePanel == null) return list;
                foreach (UIElement rowEl in ProfilePanel.Children)
                {
                    Border card = rowEl as Border;
                    if (card == null) continue;
                    Grid grid = card.Child as Grid;
                    if (grid == null || grid.Children.Count < 2) continue;
                    WrapPanel wrap = grid.Children[1] as WrapPanel;
                    if (wrap == null) continue;
                    foreach (UIElement e in wrap.Children)
                    {
                        ComboBox c = e as ComboBox;
                        if (c != null) list.Add(c);
                    }
                }
            }
            catch { }
            return list;
        }

        void SaveDetail()
        {
            Game g = games.FirstOrDefault(x => x.Id == detailId);
            if (g == null) return;
            GameProfile p = settings.Profile(g.Id);
            p.LaunchArgs = ComboId(DetailArgsCombo) == "custom" ? DetailArgsBox.Text : "";
            p.WorkingDir = ComboId(DetailWorkDirCombo) == "custom" ? detailWorkDir : "";
            p.PreLaunch = ComboId(DetailPreCombo) == "custom" ? detailPrePath : "";
            p.PostExit = ComboId(DetailPostCombo) == "custom" ? detailPostPath : "";
            p.EnvVars = DetailEnv.Text;
            p.SaveDir = (DetailSaveDir.Text ?? "").Trim();
            settings.Save();
        }

        // ---------- Save backups ----------
        void UpdateSaveNote()
        {
            Game g = games.FirstOrDefault(x => x.Id == detailId);
            if (g != null) SaveNote.Text = SaveBackups.Summary(g);
        }

        void BrowseSaveFolder()
        {
            using (System.Windows.Forms.FolderBrowserDialog d = new System.Windows.Forms.FolderBrowserDialog())
            {
                d.Description = "Choose the save folder for this game";
                d.ShowNewFolderButton = false;
                string cur = (DetailSaveDir.Text ?? "").Trim();
                if (cur.Length > 0 && Directory.Exists(cur)) d.SelectedPath = cur;
                if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK) DetailSaveDir.Text = d.SelectedPath;
            }
        }

        void BackupDetailSaves()
        {
            Game g = games.FirstOrDefault(x => x.Id == detailId);
            if (g == null) return;
            string dir = (DetailSaveDir.Text ?? "").Trim().Trim('"');
            string msg;
            bool ok = SaveBackups.Backup(g, dir, out msg);
            if (ok)
            {
                GameProfile p = settings.Profile(g.Id);
                p.SaveDir = dir;
                settings.Save();
                ApplyFilter();
            }
            UpdateSaveNote();
            ShowToast(msg);
        }

        void RestoreDetailSaves()
        {
            Game g = games.FirstOrDefault(x => x.Id == detailId);
            if (g == null) return;
            string dir = (DetailSaveDir.Text ?? "").Trim().Trim('"');
            string msg;
            bool ok = SaveBackups.Restore(g, dir, out msg);
            if (ok)
            {
                GameProfile p = settings.Profile(g.Id);
                p.SaveDir = dir;
                settings.Save();
            }
            ShowToast(msg);
        }

        void BackupCardSaves(Game g)
        {
            GameProfile p = settings.Profile(g.Id);
            string dir = (p.SaveDir ?? "").Trim();
            if (dir.Length == 0) { ShowToast("Set a save folder in game details first."); return; }
            string msg;
            SaveBackups.Backup(g, dir, out msg);
            ShowToast(msg);
        }

        void RestoreCardSaves(Game g)
        {
            GameProfile p = settings.Profile(g.Id);
            string dir = (p.SaveDir ?? "").Trim();
            if (dir.Length == 0) { ShowToast("Set a save folder in game details first."); return; }
            string msg;
            SaveBackups.Restore(g, dir, out msg);
            ShowToast(msg);
        }

        // ---------- Hidden games ----------
        void HideDetailGame()
        {
            Game g = games.FirstOrDefault(x => x.Id == detailId);
            if (g == null) return;
            SaveDetail();
            HideGame(g);
        }

        void HideGame(Game g)
        {
            GameProfile p = settings.Profile(g.Id);
            p.Hidden = true;
            settings.Save();
            if (detailId == g.Id) { CloseCombos(null); DetailOverlay.Visibility = Visibility.Collapsed; detailId = null; }
            ApplyFilter();
            RebuildUpscalePage();
            RebuildSettingsControls();
            ShowToast("Hidden " + g.Name + ". Show it in Settings.");
            Log("hide " + g.Name);
        }

        void ShowGame(Game g)
        {
            GameProfile p = settings.Profile(g.Id);
            p.Hidden = false;
            settings.Save();
            ApplyFilter();
            RebuildUpscalePage();
            RebuildSettingsControls();
            ShowToast("Shown " + g.Name);
            Log("show " + g.Name);
        }

        // ---------- Custom covers ----------
        void PickCoverForDetail()
        {
            Game g = games.FirstOrDefault(x => x.Id == detailId);
            if (g != null) PickCover(g);
        }

        void PickCover(Game g)
        {
            OpenFileDialog d = new OpenFileDialog();
            d.Title = "Choose a cover image";
            d.Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff";
            if (d.ShowDialog(this) == true) SetCover(g, d.FileName);
        }

        static void DeleteCoverFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                string dir = Path.Combine(AppLog.DataDir, "covers") + Path.DirectorySeparatorChar;
                if (path.StartsWith(dir, StringComparison.OrdinalIgnoreCase) && File.Exists(path)) File.Delete(path);
            }
            catch { }
        }

        void SetCover(Game g, string sourcePath)
        {
            if (!ArtLoader.CanLoadImage(sourcePath)) { ShowToast("That file is not a supported image."); return; }
            try
            {
                string dir = Path.Combine(AppLog.DataDir, "covers");
                Directory.CreateDirectory(dir);
                string ext = Path.GetExtension(sourcePath).ToLowerInvariant();
                string dest = Path.Combine(dir, "custom-" + Guid.NewGuid().ToString("N") + ext);
                File.Copy(sourcePath, dest, true);
                GameProfile p = settings.Profile(g.Id);
                string old = p.CoverPath;
                p.CoverPath = dest;
                settings.Save();
                DeleteCoverFile(old);
                ApplyFilter();
                if (detailId == g.Id) HeroImage.Source = ArtLoader.Cover(g, p);
                ShowToast("Cover updated for " + g.Name);
                Log("cover set " + g.Name);
            }
            catch (Exception ex) { ShowToast("Could not set the cover: " + ex.Message); }
        }

        void RemoveCover(Game g)
        {
            GameProfile p = settings.Profile(g.Id);
            string old = p.CoverPath;
            p.CoverPath = null;
            settings.Save();
            DeleteCoverFile(old);
            ApplyFilter();
            if (detailId == g.Id) HeroImage.Source = ArtLoader.Cover(g, p);
            ShowToast("Custom cover removed");
            Log("cover removed " + g.Name);
        }

        void LaunchGame(Game g)
        {
            GameProfile p = settings.Profile(g.Id);
            string args = p.LaunchArgs ?? "";
            string mode = string.IsNullOrEmpty(p.LaunchMode) ? settings.DefaultMode : p.LaunchMode;
            try
            {
                if (!string.IsNullOrEmpty(p.PreLaunch)) Launcher.RunHook(p.PreLaunch);
                Process child = Launcher.Start(g, p, mode, args);
                if (child == null) { ShowToast("Nothing was started"); return; }
                string id = g.Id; string name = g.Name; string post = p.PostExit;
                Log("launch " + name + " via " + (p.DirectExe ? "exe" : (g.LaunchUri ?? "exe")));
                UpscaleSettings global = settings.Upscale;
                Task.Run(delegate
                {
                    DateTime start = DateTime.UtcNow;
                    try { child.WaitForExit(); } catch { }
                    try
                    {
                        long elapsed = (long)(DateTime.UtcNow - start).TotalSeconds;
                        AppSettings s = AppSettings.Load();
                        GameProfile pp = s.Profile(id);
                        pp.PlaySeconds += elapsed;
                        pp.LastPlayedUtc = DateTime.UtcNow.Ticks;
                        s.Save();
                    }
                    catch { }
                    if (!string.IsNullOrEmpty(post)) Launcher.RunHook(post);
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        AppSettings s = AppSettings.Load();
                        GameProfile pp = s.Profile(id);
                        settings.Profile(id).PlaySeconds = pp.PlaySeconds;
                        settings.Profile(id).LastPlayedUtc = pp.LastPlayedUtc;
                        if (detailId == id) { PlayTimeText.Text = LaunchConfig.FormatPlayTime(pp.PlaySeconds); LastPlayedText.Text = LaunchConfig.FormatLastPlayed(pp.LastPlayedUtc); }
                        ApplyFilter();
                    }));
                });
                if (global.Enabled || (p.Upscale.HasValue && p.Upscale.Value))
                {
                    bool want = p.Upscale.HasValue ? p.Upscale.Value : global.Enabled;
                    if (want) { UpscaleSettings gs = global.Clone(); if (!string.IsNullOrEmpty(p.UpscaleMode)) gs.Mode = p.UpscaleMode; if (p.Sharpness.HasValue) gs.Sharpness = p.Sharpness.Value; Upscaler.TryStartWith(child, name, gs); }
                }
            }
            catch (Exception ex) { ShowToast("Launch failed: " + ex.Message); Log("launch error: " + ex.Message); }
        }

        // ---------- Upscaling Profiles page ----------
        string[][] ModeOptions()
        {
            return UpscalerText.ModeIds.Select(id => new string[] { id, UpscalerText.Label(id) }).ToArray();
        }

        string[][] ScaleOptions()
        {
            return UpscalerText.ScaleIds.Select(id => new string[] { id, UpscalerText.ScaleLabel(id) }).ToArray();
        }

        string[][] RenderResOptions()
        {
            List<string[]> list = new List<string[]>();
            list.Add(new string[] { "auto", "Match the game window" });
            int[][] presets = new int[][] { new int[] { 1280, 720 }, new int[] { 1600, 900 }, new int[] { 1920, 1080 }, new int[] { 2560, 1440 }, new int[] { 3840, 2160 } };
            string cur = settings.Upscale.RenderWidth > 0 && settings.Upscale.RenderHeight > 0 ? settings.Upscale.RenderWidth.ToString(CultureInfo.InvariantCulture) + "x" + settings.Upscale.RenderHeight.ToString(CultureInfo.InvariantCulture) : "auto";
            bool found = cur == "auto";
            foreach (int[] pr in presets)
            {
                string id = pr[0].ToString(CultureInfo.InvariantCulture) + "x" + pr[1].ToString(CultureInfo.InvariantCulture);
                list.Add(new string[] { id, pr[0].ToString(CultureInfo.InvariantCulture) + " \u00d7 " + pr[1].ToString(CultureInfo.InvariantCulture) });
                if (id == cur) found = true;
            }
            if (!found) list.Add(new string[] { cur, cur.Replace("x", " \u00d7 ") });
            return list.ToArray();
        }

        string[][] FpsOptions()
        {
            List<string[]> list = new List<string[]>();
            list.Add(new string[] { "0", "Off" });
            int[] values = new int[] { 30, 60, 90, 120, 144, 165, 240 };
            bool found = settings.Upscale.FpsLimit <= 0;
            foreach (int v in values)
            {
                list.Add(new string[] { v.ToString(CultureInfo.InvariantCulture), v.ToString(CultureInfo.InvariantCulture) + " FPS" });
                if (v == settings.Upscale.FpsLimit) found = true;
            }
            if (!found) list.Add(new string[] { settings.Upscale.FpsLimit.ToString(CultureInfo.InvariantCulture), settings.Upscale.FpsLimit.ToString(CultureInfo.InvariantCulture) + " FPS" });
            return list.ToArray();
        }

        void RebuildUpscalePage()
        {
            ProfilePanel.Children.Clear();
            if (games.Count == 0)
            {
                ProfilePanel.Children.Add(new TextBlock { Text = "No games yet. Scan or add a game to create a profile.", Foreground = ThemeKey("Text2"), FontSize = 12 });
            }
            else
            {
                List<Game> shown = games.Where(x => !settings.Profile(x.Id).Hidden).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                if (shown.Count == 0) ProfilePanel.Children.Add(new TextBlock { Text = "All games are hidden. Show them again in Settings.", Foreground = ThemeKey("Text2"), FontSize = 12 });
                foreach (Game g in shown)
                {
                    Game game = g;
                    Border card = new Border(); card.Style = (Style)FindResource("Card"); card.Margin = new Thickness(0, 0, 0, 8); card.Padding = new Thickness(14, 12, 14, 12);
                    Grid row = new Grid();
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    StackPanel nameCol = new StackPanel(); nameCol.VerticalAlignment = VerticalAlignment.Center;
                    nameCol.Children.Add(new TextBlock { Text = g.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = ThemeKey("Text"), TextTrimming = TextTrimming.CharacterEllipsis });
                    nameCol.Children.Add(new TextBlock { Text = g.SourceLabel, FontSize = 11, Foreground = ThemeKey("Text3") });
                    row.Children.Add(nameCol);
                    WrapPanel w1 = new WrapPanel(); w1.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(w1, 1);
                    RebuildPerGameUpscale(game, w1);
                    row.Children.Add(w1);
                    card.Child = row;
                    ProfilePanel.Children.Add(card);
                }
            }
            SyncUpscaleControls();
        }

        void RebuildPerGameUpscale(Game g, WrapPanel w1)
        {
            GameProfile p = settings.Profile(g.Id);
            string cur = p.Upscale.HasValue ? (p.Upscale.Value ? "on" : "off") : "auto";
            ComboBox cUp = new ComboBox(); cUp.Style = (Style)FindResource("DeckComboReadOnly"); cUp.Width = 150; cUp.Margin = new Thickness(0, 0, 6, 4);
            FillCombo(cUp, new string[][] {
                new string[] { "auto", "Upscaling: global" },
                new string[] { "on", "Upscaling: on" },
                new string[] { "off", "Upscaling: off" }
            }, cur);
            cUp.SelectionChanged += delegate { GameProfile pp = settings.Profile(g.Id); string id = ComboId(cUp); pp.Upscale = id == "auto" ? (bool?)null : (id == "on"); settings.Save(); RebuildUpscalePage(); };
            w1.Children.Add(cUp);
            ComboBox cMode = new ComboBox(); cMode.Style = (Style)FindResource("DeckComboReadOnly"); cMode.Width = 170; cMode.Margin = new Thickness(0, 0, 6, 4);
            List<string[]> modeItems = new List<string[]>();
            modeItems.Add(new string[] { "global", "Method: global" });
            foreach (string id in UpscalerText.ModeIds) modeItems.Add(new string[] { id, "Method: " + UpscalerText.Label(id) });
            FillCombo(cMode, modeItems.ToArray(), string.IsNullOrEmpty(p.UpscaleMode) ? "global" : p.UpscaleMode);
            cMode.SelectionChanged += delegate { GameProfile pp = settings.Profile(g.Id); string id = ComboId(cMode); pp.UpscaleMode = id == "global" ? "" : id; settings.Save(); RebuildUpscalePage(); };
            w1.Children.Add(cMode);
            ComboBox cSharp = new ComboBox(); cSharp.Style = (Style)FindResource("DeckComboReadOnly"); cSharp.Width = 176; cSharp.Margin = new Thickness(0, 0, 6, 4);
            if (AddedComboBox != null) { AddedComboBox(cUp); AddedComboBox(cMode); AddedComboBox(cSharp); }
            List<string[]> sharpItems = new List<string[]>();
            sharpItems.Add(new string[] { "global", "Sharpness: global" });
            for (int v = 0; v <= 100; v += 10) sharpItems.Add(new string[] { v.ToString(CultureInfo.InvariantCulture), "Sharpness: " + v.ToString(CultureInfo.InvariantCulture) + "%" });
            string selSharp = p.Sharpness.HasValue ? p.Sharpness.Value.ToString(CultureInfo.InvariantCulture) : "global";
            if (p.Sharpness.HasValue && (p.Sharpness.Value % 10) != 0) sharpItems.Add(new string[] { selSharp, "Sharpness: " + selSharp + "%" });
            FillCombo(cSharp, sharpItems.ToArray(), selSharp);
            cSharp.SelectionChanged += delegate
            {
                GameProfile pp = settings.Profile(g.Id);
                string id = ComboId(cSharp);
                int v;
                if (id == "global" || !int.TryParse(id, out v)) pp.Sharpness = null;
                else pp.Sharpness = Math.Max(0, Math.Min(100, v));
                settings.Save(); RebuildUpscalePage();
            };
            w1.Children.Add(cSharp);
        }

        void SyncUpscaleControls()
        {
            UpscaleSettings s = settings.Upscale;
            sliderReady = false;
            comboReady = true;
            ChkUpscale.IsChecked = s.Enabled; ChkLockCursor.IsChecked = s.LockCursor; ChkOverlay.IsChecked = s.ShowOverlay;
            SharpSlider.Value = Math.Max(0, Math.Min(100, s.Sharpness)); SharpLabel.Text = "Sharpness: " + s.Sharpness + "%";
            FillCombo(ModeCombo, ModeOptions(), s.Mode);
            FillCombo(ScaleCombo, ScaleOptions(), s.ScaleTo);
            FillCombo(RenderResCombo, RenderResOptions(), s.RenderWidth > 0 && s.RenderHeight > 0 ? s.RenderWidth.ToString(CultureInfo.InvariantCulture) + "x" + s.RenderHeight.ToString(CultureInfo.InvariantCulture) : "auto");
            FillCombo(FpsCombo, FpsOptions(), s.FpsLimit > 0 ? s.FpsLimit.ToString(CultureInfo.InvariantCulture) : "0");
            comboReady = false;
            ModeDesc.Text = UpscalerText.Description(s.Mode);
            HotkeyLabel.Text = "Live toggle: " + UpscalerText.HotkeyText(s);
            CustomResPanel.Visibility = s.ScaleTo == "custom" ? Visibility.Visible : Visibility.Collapsed;
            EngineNote.Text = "Upscaling runs in a background GameDeck process while a game is active. Press " + UpscalerText.HotkeyText(s) + " inside the game to switch it on or off.";
            sliderReady = true;
        }

        void ParseRenderRes()
        {
            string id = ComboId(RenderResCombo);
            int w = 0, h = 0;
            if (id != "auto" && id != "")
            {
                string[] parts = id.Split('x');
                if (parts.Length == 2) { int.TryParse(parts[0], out w); int.TryParse(parts[1], out h); }
            }
            settings.Upscale.RenderWidth = w > 0 ? w : 0;
            settings.Upscale.RenderHeight = h > 0 ? h : 0;
            settings.Save();
            SyncUpscaleControls();
        }

        void ParseFpsLimit()
        {
            int f; int.TryParse(ComboId(FpsCombo), out f);
            settings.Upscale.FpsLimit = f > 0 ? Math.Min(1000, f) : 0;
            settings.Save();
            SyncUpscaleControls();
        }

        // ---------- Settings page ----------
        void RebuildSettingsControls()
        {
            string theme = settings.Theme ?? "dark";
            string resolved = Palettes.Resolve(theme);
            ThemeNote.Text = theme == "system" ? "Follows Windows (now " + (resolved == "light" ? "Light" : "Dark") + ")." : (resolved == "light" ? "Light: paper surfaces with dark text." : "Dark: matte surfaces with light text.");
            comboReady = true;
            FillCombo(ThemeCombo, new string[][] { new string[] { "dark", "Dark" }, new string[] { "light", "Light" }, new string[] { "system", "Follow Windows" } }, theme == "dark" || theme == "light" ? theme : "system");
            FillCombo(SortCombo, new string[][] { new string[] { "name", "Name" }, new string[] { "size", "Size" }, new string[] { "source", "Store" }, new string[] { "playtime", "Play time" }, new string[] { "lastplayed", "Last played" } }, settings.Sort);
            FillCombo(LayoutCombo, new string[][] { new string[] { "grid", "Grid of cards" }, new string[] { "list", "Compact list" } }, settings.Layout);
            FillCombo(DefaultModeCombo, new string[][] { new string[] { "default", "Game chooses" }, new string[] { "windowed", "Windowed" }, new string[] { "borderless", "Borderless" }, new string[] { "fullscreen", "Fullscreen" } }, settings.DefaultMode);
            comboReady = false;
            DefaultModeNote.Text = ModeNote(settings.DefaultMode) + " You can change this for one game in its details.";
            RebuildHiddenPanel();
        }

        void RebuildHiddenPanel()
        {
            if (HiddenPanel == null) return;
            HiddenPanel.Children.Clear();
            List<Game> hidden = games.Where(x => settings.Profile(x.Id).Hidden).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (hidden.Count == 0)
            {
                HiddenPanel.Children.Add(new TextBlock { Text = "No hidden games.", Foreground = ThemeKey("Text3"), FontSize = 12 });
                return;
            }
            foreach (Game g in hidden)
            {
                Game game = g;
                Border row = new Border(); row.Background = ThemeKey("Surface2"); row.CornerRadius = new CornerRadius(11); row.Padding = new Thickness(12, 8, 10, 8); row.Margin = new Thickness(0, 0, 0, 6);
                Grid line = new Grid();
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                StackPanel info = new StackPanel(); info.VerticalAlignment = VerticalAlignment.Center;
                info.Children.Add(new TextBlock { Text = g.Name, FontSize = 13, FontWeight = FontWeights.Medium, Foreground = ThemeKey("Text"), TextTrimming = TextTrimming.CharacterEllipsis });
                info.Children.Add(new TextBlock { Text = g.SourceLabel, FontSize = 11, Foreground = ThemeKey("Text3") });
                line.Children.Add(info);
                Button show = new Button(); show.Style = (Style)FindResource("SecBtn"); show.Content = "Show"; show.Height = 28; show.Padding = new Thickness(12, 0, 12, 0); Grid.SetColumn(show, 1); show.VerticalAlignment = VerticalAlignment.Center;
                show.Click += delegate { ShowGame(game); };
                line.Children.Add(show);
                row.Child = line;
                HiddenPanel.Children.Add(row);
            }
        }

        // ---------- Add custom game ----------
        void OpenAdd()
        {
            if (DetailOverlay.Visibility == Visibility.Visible) CloseDetail();
            CloseCombos(null);
            CustomNameBox.Text = ""; CustomPathBox.Text = "";
            comboReady = true;
            FillCombo(CategoryCombo, categories.Select(c => new string[] { c, c }).ToArray(), "Local");
            comboReady = false;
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
            g.Name = name; g.Source = "local"; g.Custom = true; g.Category = ComboId(CategoryCombo);
            g.ExePath = path; g.InstallDir = Path.GetDirectoryName(path);
            if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            {
                try { string target = ResolveShortcut(path); if (!string.IsNullOrEmpty(target)) { g.ExePath = target; g.InstallDir = Path.GetDirectoryName(target); } } catch { }
            }
            try { if (g.InstallDir != null) g.SizeBytes = Store.DirSize(g.InstallDir); } catch { }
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

        // ---------- Keyboard: Ctrl+K / Ctrl+F search, Esc closes ----------
        void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if ((e.Key == Key.K || e.Key == Key.F) && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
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

    // ---------- Art loading: cached built-in cover art or a generated cover ----------
    public static class ArtLoader
    {
        static readonly Dictionary<string, ImageSource> cache = new Dictionary<string, ImageSource>();

        // Built-in cover art, keyed by the game name without trademark signs.
        static string BuiltInKey(Game g)
        {
            string name = (g.Name ?? "").Trim().ToLowerInvariant().Replace("\u2122", "").Replace("\u00ae", "").Trim();
            switch (name)
            {
                case "counter-strike 2": return "steam-730";
                case "battlefield 1": return "steam-1238840";
                case "war thunder": return "steam-236390";
                case "world of warships": return "steam-552990";
                case "hell let loose": return "steam-686810";
                case "roblox": return "roblox";
            }
            return null;
        }

        public static ImageSource Cover(Game g, GameProfile p)
        {
            try
            {
                string customPath = p != null ? p.CoverPath : null;
                if (string.IsNullOrEmpty(customPath)) customPath = g.CoverPath;
                ImageSource custom = LoadFile(customPath);
                if (custom != null) return custom;
                string key = BuiltInKey(g);
                if (key == null)
                {
                    string idKey = (g.Id ?? "").Split(':').LastOrDefault();
                    key = (g.Source ?? "local") + "-" + (idKey ?? "");
                }
                ImageSource res = LoadResource("covers/" + key + ".jpg");
                if (res != null) return res;
                return Generated(g.Name ?? "?");
            }
            catch { return Generated(g.Name ?? "?"); }
        }

        public static bool IsImagePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif" || ext == ".tif" || ext == ".tiff";
        }

        public static bool CanLoadImage(string path)
        {
            try
            {
                if (!IsImagePath(path) || !File.Exists(path)) return false;
                using (FileStream fs = File.OpenRead(path))
                {
                    BitmapDecoder dec = BitmapDecoder.Create(fs, BitmapCreateOptions.None, BitmapCacheOption.None);
                    return dec.Frames.Count > 0 && dec.Frames[0].PixelWidth > 0;
                }
            }
            catch { return false; }
        }

        static ImageSource LoadFile(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return null;
                string full = Path.GetFullPath(path);
                if (!File.Exists(full)) return null;
                FileInfo fi = new FileInfo(full);
                string key = "file:" + full.ToLowerInvariant() + "|" + fi.LastWriteTimeUtc.Ticks + "|" + fi.Length;
                if (cache.ContainsKey(key)) return cache[key];
                BitmapImage b = new BitmapImage();
                using (FileStream fs = File.OpenRead(full))
                {
                    b.BeginInit(); b.StreamSource = fs; b.CacheOption = BitmapCacheOption.OnLoad; b.EndInit();
                }
                b.Freeze();
                cache[key] = b;
                return b;
            }
            catch { return null; }
        }

        static ImageSource LoadResource(string name)
        {
            if (cache.ContainsKey(name)) return cache[name];
            try
            {
                // Art is an embedded assembly resource, for example covers/steam-730.jpg.
                using (Stream s = typeof(ArtLoader).Assembly.GetManifestResourceStream(name))
                {
                    if (s == null) return null;
                    BitmapImage b = new BitmapImage();
                    b.BeginInit(); b.StreamSource = s; b.CacheOption = BitmapCacheOption.OnLoad; b.EndInit(); b.Freeze();
                    cache[name] = b; return b;
                }
            }
            catch { return null; }
        }

        static ImageSource Generated(string name)
        {
            string key = "gen:" + name;
            if (cache.ContainsKey(key)) return cache[key];
            int h = 0; foreach (char ch in name) h = h * 31 + ch;
            int hue = ((h % 360) + 360) % 360;
            Color c1 = Hsv(hue, 0.55, 0.42), c2 = Hsv((hue + 40) % 360, 0.65, 0.18);
            int w = 520, ht = 292;
            DrawingVisual dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new LinearGradientBrush(c1, c2, 45), null, new Rect(0, 0, w, ht));
                double r = ht * 0.9;
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)), null, new Point(w * 0.82, ht * 0.2), r, r);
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

    // ---------- Brand mark: GameDeck gamepad icon for the window and taskbar ----------
    public static class BrandArt
    {
        public static ImageSource AppIcon()
        {
            try
            {
                int s = 256;
                DrawingVisual dv = new DrawingVisual();
                using (DrawingContext dc = dv.RenderOpen())
                {
                    LinearGradientBrush bg = new LinearGradientBrush(Color.FromRgb(123, 174, 91), Color.FromRgb(79, 127, 58), 90);
                    dc.DrawRoundedRectangle(bg, null, new Rect(0, 0, s, s), 56, 56);
                    SolidColorBrush ink = new SolidColorBrush(Color.FromRgb(247, 250, 245));
                    dc.DrawRoundedRectangle(ink, null, new Rect(16, 68, 224, 118), 59, 59);
                    dc.DrawEllipse(ink, null, new Point(60, 162), 44, 50);
                    dc.DrawEllipse(ink, null, new Point(196, 162), 44, 50);
                    SolidColorBrush cut = new SolidColorBrush(Color.FromRgb(86, 136, 64));
                    dc.DrawRoundedRectangle(cut, null, new Rect(48, 118, 56, 20), 10, 10);
                    dc.DrawRoundedRectangle(cut, null, new Rect(66, 100, 20, 56), 10, 10);
                    dc.DrawEllipse(cut, null, new Point(176, 112), 12, 12);
                    dc.DrawEllipse(cut, null, new Point(200, 132), 12, 12);
                }
                RenderTargetBitmap rtb = new RenderTargetBitmap(s, s, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(dv); rtb.Freeze();
                return rtb;
            }
            catch { return null; }
        }
    }

    // ---------- Program entry ----------
    public static class Program
    {
        [STAThread]
        public static int Main(string[] rawArgs)
        {
            string[] args = rawArgs ?? new string[0];
            if (args.Length >= 2 && args[0] == "--upscale") return UpscaleHost.Run(args[1]);
            if (args.Length >= 1 && args[0] == "--scan")
            {
                List<Game> list = Scanner.ScanAll();
                foreach (Game g in list) Console.WriteLine(g.SourceLabel + " | " + g.Name + " | " + (g.ExePath ?? g.LaunchUri) + " | " + g.SizeBytes);
                Console.WriteLine(list.Count + " games");
                return 0;
            }
            System.Windows.Application app = new System.Windows.Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow w = new MainWindow();
            app.Run(w);
            return 0;
        }
    }
}
