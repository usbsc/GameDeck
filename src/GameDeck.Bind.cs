using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace GameDeck
{
    // ================= MODULE: XAML binding =================
    // No XAML code generation is used (csc only). This partial class parses the
    // markup and binds every named control to a field of MainWindow.

    public partial class MainWindow
    {
        internal Grid Root;
        internal Border Shell, TitleBar, Rail, EmptyPanel, Toast, DropHint, AddBackdrop, DetailBackdrop;
        internal Button NavLibrary, NavInstalled, NavUpscale, NavSettings, BtnRail, BtnTheme, BtnMin, BtnMax, BtnClose, BtnAdd, BtnRescan, BtnEmptyAdd, BtnEmptyRescan, BtnBrowse, BtnCancelCustom, BtnSaveCustom, BtnFav, BtnDetailClose, BtnPlay, BtnRescanNow, BtnBackLibrary, BtnCover, BtnHide, BtnSaveBrowse, BtnBackupSaves, BtnRestoreSaves, BtnWorkDir, BtnPreBrowse, BtnPostBrowse;
        internal TextBlock NavLibraryIcon, NavLibraryText, NavInstalledIcon, NavInstalledText, NavUpscaleIcon, NavUpscaleText, NavSettingsIcon, NavSettingsText, RailLabel1, RailLabel2, PageTitle, PageSubtitle, SearchHint, ModeDesc, SharpLabel, EngineNote, HotkeyLabel, ThemeNote, ScaleNote, DefaultModeNote, ToastText, HeroTitle, HeroSource, HeroMeta, PlayTimeText, LastPlayedText, DetailPath, DetailModeNote, DetailWorkDirNote, DetailPreNote, DetailPostNote, SaveNote;
        internal ScrollViewer UpscaleView, SettingsView;
        internal TextBox SearchInput, CustomNameBox, CustomPathBox, DetailArgsBox, DetailEnv, DetailSaveDir;
        internal CheckBox ChkUpscale, ChkLockCursor, ChkOverlay, ChkAdvanced;
        internal ComboBox ThemeCombo, SortCombo, LayoutCombo, DefaultModeCombo, CategoryCombo, ModeCombo, ScaleCombo, RenderResCombo, FpsCombo, DetailModeCombo, DetailArgsCombo, DetailWorkDirCombo, DetailPreCombo, DetailPostCombo, DetailPriorityCombo, DetailAffinityCombo, DetailLaunchMethodCombo, DetailGameUpscaleCombo, DetailGameModeCombo;
        internal Slider SharpSlider;
        internal Image HeroImage;
        internal Grid LibraryView, AddOverlay, DetailOverlay;
        internal WrapPanel PillPanel, GridPanel;
        internal StackPanel ProfilePanel, HiddenPanel, CustomResPanel, CustomArgsPanel, AdvancedPanel;

        // Parsed markup root (never shown).
        FrameworkElement Database;

        // Called when a drop-down is created in code, so it can be tracked like the named ones.
        internal Action<ComboBox> AddedComboBox;

        public void InitializeComponent()
        {
            // The markup lives in this assembly resource. Read it as text and parse it.
            Application app = Application.Current;
            if (app == null) { app = new Application(); app.ShutdownMode = ShutdownMode.OnMainWindowClose; }
            Assembly asm = typeof(MainWindow).Assembly;
            using (System.IO.Stream s = asm.GetManifestResourceStream("GameDeck.xaml"))
            {
                if (s == null) throw new InvalidOperationException("GameDeck.xaml resource not found");
                using (System.IO.StreamReader r = new System.IO.StreamReader(s))
                {
                    Window w = (Window)System.Windows.Markup.XamlReader.Parse(r.ReadToEnd());
                    Database = w;
                    Resources = w.Resources;
                    Content = w.Content;
                    w.Content = null;
                    FontFamily = w.FontFamily; FontSize = w.FontSize;
                    UseLayoutRounding = w.UseLayoutRounding; SnapsToDevicePixels = w.SnapsToDevicePixels;
                    Title = w.Title; Width = w.Width; Height = w.Height; MinWidth = w.MinWidth; MinHeight = w.MinHeight;
                    WindowStartupLocation = w.WindowStartupLocation;
                    WindowStyle = w.WindowStyle;
                    TextOptions.SetTextFormattingMode(this, TextOptions.GetTextFormattingMode(w));
                    TextOptions.SetTextRenderingMode(this, TextOptions.GetTextRenderingMode(w));
                }
            }
            Bind();
            // Bindings inside style setters read the element DataContext, so the window
            // provides the theme table under the property name Theme. Direct element
            // attributes with {DynamicResource #FFKey} read the window resources.
            Browser = new ThemeBridge();
            themeHolder = new ThemeHolder(this);
            DataContext = themeHolder;
        }

        public ThemeBridge Browser;

        internal sealed class ThemeHolder : INotifyPropertyChanged
        {
            readonly MainWindow owner;
            public ThemeHolder(MainWindow o) { owner = o; }
            public ThemeBridge Theme { get { return owner.Browser; } }
            public event PropertyChangedEventHandler PropertyChanged;
            public void NotifyTheme() { PropertyChangedEventHandler h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs("Theme")); }
        }
        internal ThemeHolder themeHolder;

        T Find<T>(string name) where T : class
        {
            T o = Database.FindName(name) as T;
            if (o == null) throw new InvalidOperationException("XAML element not found: " + name);
            return o;
        }

        void Bind()
        {
            Root = Find<Grid>("Root");
            Shell = Find<Border>("Shell"); TitleBar = Find<Border>("TitleBar"); Rail = Find<Border>("Rail"); EmptyPanel = Find<Border>("EmptyPanel"); Toast = Find<Border>("Toast"); DropHint = Find<Border>("DropHint"); AddBackdrop = Find<Border>("AddBackdrop"); DetailBackdrop = Find<Border>("DetailBackdrop");
            NavLibrary = Find<Button>("NavLibrary"); NavInstalled = Find<Button>("NavInstalled"); NavUpscale = Find<Button>("NavUpscale"); NavSettings = Find<Button>("NavSettings");
            BtnRail = Find<Button>("BtnRail"); BtnTheme = Find<Button>("BtnTheme"); BtnMin = Find<Button>("BtnMin"); BtnMax = Find<Button>("BtnMax"); BtnClose = Find<Button>("BtnClose"); BtnAdd = Find<Button>("BtnAdd"); BtnRescan = Find<Button>("BtnRescan"); BtnEmptyAdd = Find<Button>("BtnEmptyAdd"); BtnEmptyRescan = Find<Button>("BtnEmptyRescan"); BtnBrowse = Find<Button>("BtnBrowse"); BtnCancelCustom = Find<Button>("BtnCancelCustom"); BtnSaveCustom = Find<Button>("BtnSaveCustom"); BtnFav = Find<Button>("BtnFav"); BtnDetailClose = Find<Button>("BtnDetailClose"); BtnPlay = Find<Button>("BtnPlay"); BtnRescanNow = Find<Button>("BtnRescanNow"); BtnBackLibrary = Find<Button>("BtnBackLibrary"); BtnCover = Find<Button>("BtnCover"); BtnHide = Find<Button>("BtnHide"); BtnSaveBrowse = Find<Button>("BtnSaveBrowse"); BtnBackupSaves = Find<Button>("BtnBackupSaves"); BtnRestoreSaves = Find<Button>("BtnRestoreSaves"); BtnWorkDir = Find<Button>("BtnWorkDir"); BtnPreBrowse = Find<Button>("BtnPreBrowse"); BtnPostBrowse = Find<Button>("BtnPostBrowse");
            NavLibraryIcon = Find<TextBlock>("NavLibraryIcon"); NavLibraryText = Find<TextBlock>("NavLibraryText"); NavInstalledIcon = Find<TextBlock>("NavInstalledIcon"); NavInstalledText = Find<TextBlock>("NavInstalledText"); NavUpscaleIcon = Find<TextBlock>("NavUpscaleIcon"); NavUpscaleText = Find<TextBlock>("NavUpscaleText"); NavSettingsIcon = Find<TextBlock>("NavSettingsIcon"); NavSettingsText = Find<TextBlock>("NavSettingsText"); RailLabel1 = Find<TextBlock>("RailLabel1"); RailLabel2 = Find<TextBlock>("RailLabel2");
            PageTitle = Find<TextBlock>("PageTitle"); PageSubtitle = Find<TextBlock>("PageSubtitle"); SearchHint = Find<TextBlock>("SearchHint"); ModeDesc = Find<TextBlock>("ModeDesc"); SharpLabel = Find<TextBlock>("SharpLabel"); EngineNote = Find<TextBlock>("EngineNote"); HotkeyLabel = Find<TextBlock>("HotkeyLabel"); ThemeNote = Find<TextBlock>("ThemeNote"); ScaleNote = Find<TextBlock>("ScaleNote"); DefaultModeNote = Find<TextBlock>("DefaultModeNote"); ToastText = Find<TextBlock>("ToastText"); HeroTitle = Find<TextBlock>("HeroTitle"); HeroSource = Find<TextBlock>("HeroSource"); HeroMeta = Find<TextBlock>("HeroMeta"); PlayTimeText = Find<TextBlock>("PlayTimeText"); LastPlayedText = Find<TextBlock>("LastPlayedText"); DetailPath = Find<TextBlock>("DetailPath"); DetailModeNote = Find<TextBlock>("DetailModeNote"); DetailWorkDirNote = Find<TextBlock>("DetailWorkDirNote"); DetailPreNote = Find<TextBlock>("DetailPreNote"); DetailPostNote = Find<TextBlock>("DetailPostNote"); SaveNote = Find<TextBlock>("SaveNote");
            UpscaleView = Find<ScrollViewer>("UpscaleView"); SettingsView = Find<ScrollViewer>("SettingsView");
            SearchInput = Find<TextBox>("SearchInput"); CustomNameBox = Find<TextBox>("CustomNameBox"); CustomPathBox = Find<TextBox>("CustomPathBox"); DetailArgsBox = Find<TextBox>("DetailArgsBox"); DetailEnv = Find<TextBox>("DetailEnv"); DetailSaveDir = Find<TextBox>("DetailSaveDir");
            ChkUpscale = Find<CheckBox>("ChkUpscale"); ChkLockCursor = Find<CheckBox>("ChkLockCursor"); ChkOverlay = Find<CheckBox>("ChkOverlay"); ChkAdvanced = Find<CheckBox>("ChkAdvanced");
            ThemeCombo = Find<ComboBox>("ThemeCombo"); SortCombo = Find<ComboBox>("SortCombo"); LayoutCombo = Find<ComboBox>("LayoutCombo"); DefaultModeCombo = Find<ComboBox>("DefaultModeCombo"); CategoryCombo = Find<ComboBox>("CategoryCombo"); ModeCombo = Find<ComboBox>("ModeCombo"); ScaleCombo = Find<ComboBox>("ScaleCombo"); RenderResCombo = Find<ComboBox>("RenderResCombo"); FpsCombo = Find<ComboBox>("FpsCombo"); DetailModeCombo = Find<ComboBox>("DetailModeCombo"); DetailArgsCombo = Find<ComboBox>("DetailArgsCombo"); DetailWorkDirCombo = Find<ComboBox>("DetailWorkDirCombo"); DetailPreCombo = Find<ComboBox>("DetailPreCombo"); DetailPostCombo = Find<ComboBox>("DetailPostCombo"); DetailPriorityCombo = Find<ComboBox>("DetailPriorityCombo"); DetailAffinityCombo = Find<ComboBox>("DetailAffinityCombo"); DetailLaunchMethodCombo = Find<ComboBox>("DetailLaunchMethodCombo"); DetailGameUpscaleCombo = Find<ComboBox>("DetailGameUpscaleCombo"); DetailGameModeCombo = Find<ComboBox>("DetailGameModeCombo");
            SharpSlider = Find<Slider>("SharpSlider"); HeroImage = Find<Image>("HeroImage");
            LibraryView = Find<Grid>("LibraryView"); AddOverlay = Find<Grid>("AddOverlay"); DetailOverlay = Find<Grid>("DetailOverlay");
            PillPanel = Find<WrapPanel>("PillPanel"); GridPanel = Find<WrapPanel>("GridPanel");
            ProfilePanel = Find<StackPanel>("ProfilePanel"); HiddenPanel = Find<StackPanel>("HiddenPanel"); CustomResPanel = Find<StackPanel>("CustomResPanel"); CustomArgsPanel = Find<StackPanel>("CustomArgsPanel"); AdvancedPanel = Find<StackPanel>("AdvancedPanel");
        }
    }

    // Brush table for style setters. A setter binds Theme[Key], where Key is a palette name
    // ("Accent", "Text2", "Surface" ...). Palettes.Apply fills this table for the active theme
    // and the window notifies the bindings that Theme changed. Element attributes that
    // cannot bind use {DynamicResource #FFKey} from the window resources.
    public class ThemeBridge
    {
        Dictionary<string, Brush> values = new Dictionary<string, Brush>(StringComparer.OrdinalIgnoreCase);

        public Brush this[string key]
        {
            get
            {
                Brush b;
                if (key == null)
                    return null;
                Dictionary<string, Brush> table = values;
                if (table.TryGetValue(key, out b))
                    return b;
                try
                {
                    SolidColorBrush c = new SolidColorBrush((Color)ColorConverter.ConvertFromString(key));
                    c.Freeze();
                    return c;
                }
                catch { return null; }
            }
        }

        public void SetTheme(Dictionary<string, string> table)
        {
            // The table holds the final colours of the active theme. Every brush is rebuilt;
            // the window then notifies the bindings that Theme changed.
            Dictionary<string, Brush> next = new Dictionary<string, Brush>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, string> kv in table)
            {
                SolidColorBrush b = new SolidColorBrush(Palettes.ToColor(kv.Value));
                b.Freeze();
                next[kv.Key] = b;
            }
            values.Clear();
            values = next;
        }
    }
}
