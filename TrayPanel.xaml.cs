using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace PushToAI;

public partial class TrayPanel : Window
{
    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr h, IntPtr insert, int x, int y, int width, int height, uint flags);
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);
    internal bool CanExit { get; set; }
    public TrayPanel()
    {
        InitializeComponent();
        VersionLabel.Text = "v" + typeof(TrayPanel).Assembly.GetName().Version.ToString(3);
        Closing += (_, e) =>
        {
            if (!Application.Current.Dispatcher.HasShutdownStarted && !CanExit) { e.Cancel = true; Hide(); }
        };
        Deactivated += (_, _) => Hide();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Hide(); };
        SourceInitialized += (_, _) =>
        {
            int round = 2;
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref round, sizeof(int));
        };
    }
    internal event Action LanguageChanged;
    internal string Destination { get; private set; } = L.Destination;
    void OnDestination(object sender, System.Windows.Controls.SelectionChangedEventArgs args)
    {
        int index = Destinations.SelectedIndex;
        if (index < 0 || L.Destinations[index] == Destination) return;
        try { L.Destination = L.Destinations[index]; Destination = L.Destinations[index]; }
        catch
        {
            Destinations.SelectedIndex = Array.IndexOf(L.Destinations, Destination);
            MessageBox.Show(L.Get("Error"), "PushToAI");
        }
        LanguageChanged?.Invoke();
    }
    bool isPaused, testing, readingStartup;

    internal bool UseAqua { get; private set; } = L.Aqua;
    void OnEngine(object sender, System.Windows.Controls.SelectionChangedEventArgs args)
    {
        if (Engines.SelectedIndex < 0 || (Engines.SelectedIndex == 1) == UseAqua) return;
        try { L.Aqua = Engines.SelectedIndex == 1; UseAqua = L.Aqua; }
        catch { Engines.SelectedIndex = UseAqua ? 1 : 0; MessageBox.Show(L.Get("Error"), "PushToAI"); }
        RefreshLabels();
        LanguageChanged?.Invoke();
    }
    void RefreshLabels()
    {
        Mode.Visibility = testing ? Visibility.Visible : Visibility.Collapsed;
        Mode.Text = testing ? L.Get("Test") : "";
        EngineLabel.Text = L.Get("Engine");
        DestinationLabel.Text = L.Get("Destination");
        ForegroundChoice.Content = L.Get("Foreground");
        System.Windows.Automation.AutomationProperties.SetName(Destinations, DestinationLabel.Text);
        Native.Content = L.Get("Native");
        System.Windows.Automation.AutomationProperties.SetName(Engines, EngineLabel.Text);
        AutoSend.ToolTip = L.Get("SendHint");
        AutoSend.Content = L.Get("AutoSend");
        Priority.Content = L.Get("Priority");
        PriorityHint.Text = L.Get("PriorityHint");
        PauseText.Text = L.Get(isPaused ? "Resume" : "Pause");
        Suppress.Content = L.Get("Suppress");
        Suppress.ToolTip = L.Get(UseAqua ? "MediaHint" : "Hint");
        Startup.Content = L.Get("Startup");
        LangLabel.Text = L.Get("Language");
        Automatic.Content = L.Get("Auto");
        QuitText.Text = L.Get("Quit");
        System.Windows.Automation.AutomationProperties.SetName(Pause, PauseText.Text);
        System.Windows.Automation.AutomationProperties.SetName(Quit, QuitText.Text);
        System.Windows.Automation.AutomationProperties.SetName(Languages, LangLabel.Text);
    }

    void OnLanguage(object sender, System.Windows.Controls.SelectionChangedEventArgs args)
    {
        int index = Languages.SelectedIndex;
        if (index < 0 || index == L.Index) return;
        try { L.Select(index); }
        catch { Languages.SelectedIndex = L.Index; MessageBox.Show(L.Get("Error"), "PushToAI"); return; }
        RefreshLabels();
        LanguageChanged?.Invoke();
    }

    bool readingAutoSend;
    void ReadAutoSend()
    {
        readingAutoSend = true;
        try
        {
            AutoSend.IsEnabled = !testing;
            AutoSend.IsChecked = !testing && L.AutoSend;
        }
        finally { readingAutoSend = false; }
    }

    void OnAutoSend(object sender, RoutedEventArgs args)
    {
        if (readingAutoSend || testing) return;
        try { L.AutoSend = AutoSend.IsChecked == true; }
        catch { MessageBox.Show(L.Get("Error"), "PushToAI"); }
        ReadAutoSend();
    }

    void ReadStartup()
    {
        readingStartup = true; try { Startup.IsChecked = L.Startup; Startup.IsEnabled = true; }
        catch { Startup.IsEnabled = false; }
        finally { readingStartup = false; }
    }

    void OnStartup(object sender, RoutedEventArgs args)
    {
        if (readingStartup) return; try { L.Startup = Startup.IsChecked == true; }
        catch { MessageBox.Show(L.Get("Error"), "PushToAI"); }
        ReadStartup();
    }

    public void Open(string status, bool paused, bool dry, bool recording)
    {
        Status.Text = status;
        isPaused = paused;
        testing = dry;
        Destinations.SelectedIndex = Array.IndexOf(L.Destinations, Destination);
        Engines.SelectedIndex = UseAqua ? 1 : 0;
        ReadAutoSend();
        Languages.SelectedIndex = L.Index;
        RefreshLabels();
        ReadStartup();
        PauseGlyph.Text = paused ? "\uE768" : "\uE769";
        Badge.Background = new SolidColorBrush(paused ? Colors.SlateGray : recording ? Colors.Crimson : Color.FromRgb(0, 121, 111));
        var pt = Forms.Cursor.Position;
        var area = Forms.Screen.FromPoint(pt).WorkingArea;
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        SetWindowPos(hwnd, IntPtr.Zero, pt.X, pt.Y, 0, 0, 0x15);
        Show();
        UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(this);
        int w = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
        int h = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);
        int x = Math.Clamp(pt.X - w / 2, area.Left + 8, Math.Max(area.Left + 8, area.Right - w - 8));
        int y = pt.Y - h - 10 >= area.Top ? pt.Y - h - 10 : Math.Min(pt.Y + 10, area.Bottom - h - 8);
        SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, 0x15);
        Activate();
        Pause.Focus();
    }
}
