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
    public void Open(string status, bool paused, bool dry, bool recording)
    {
        Status.Text = status;
        Mode.Text = dry ? "テスト中・送信なし" : "2回目の短押しで下書きごと送信";
        PauseText.Text = paused ? "再開" : "一時停止";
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
