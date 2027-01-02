using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Text;
using System.Windows.Forms;
using System.Drawing;
using System.Windows.Automation;
using Microsoft.Win32.SafeHandles;
using E = System.Windows.Automation.AutomationElement;
using T = System.Windows.Automation.ControlType;
using System.Windows.Interop;
using System.Windows.Threading;
using App = System.Windows.Application;
namespace PushToAI;

sealed partial class Controller
{
    [StructLayout(LayoutKind.Sequential)] struct Device { public IntPtr handle; public uint type; }
    [DllImport("user32")] static extern uint GetRawInputDeviceList([Out] Device[] list, ref uint count, int size);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern uint GetRawInputDeviceInfo(IntPtr h, uint cmd, StringBuilder data, ref uint size);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sa, uint mode, uint flags, IntPtr tpl);
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
    [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr h, int id);
    static string DevicePath(bool tel = false)
    {
        uint count = 0; int size = Marshal.SizeOf(typeof(Device));
        GetRawInputDeviceList(null, ref count, size);
        var list = new Device[count]; uint n = GetRawInputDeviceList(list, ref count, size);
        if (n > count) return null;
        foreach (var item in list)
        {
            if (item.type != 2) continue;
            uint len = 1024; var name = new StringBuilder(1024);
            GetRawInputDeviceInfo(item.handle, 0x20000007, name, ref len);
            if (name.ToString().ToLowerInvariant().Contains(@"hid#vid_3511&pid_2f06&mi_00&col0" + (tel ? "2#" : "1#"))) return name.ToString();
        }
        return null;
    }
    static string Target(IntPtr h)
    {
        try
        {
            int id; GetWindowThreadProcessId(h, out id);
            using (var p = Process.GetProcessById(id))
            {
                if (p.ProcessName.Equals("claude", StringComparison.OrdinalIgnoreCase) && p.MainModule.FileName.ToLowerInvariant().Contains(@"\windowsapps\claude_")) return "Claude";
                if ((p.ProcessName == "ChatGPT" || p.ProcessName == "Codex") && p.MainModule.FileName.ToLowerInvariant().Contains(@"\windowsapps\openai.codex_")) return "Codex";
            }
        }
        catch { }
        return null;
    }
    static bool Changed(string original, string text) { return !String.IsNullOrWhiteSpace(text) && original != text; }
    static bool Press(byte[] b, int n) { return n >= 3 && b[0] == 1 && b[1] == 1 && b[2] == 0; }
    volatile bool phone; volatile bool armed; volatile bool connected, paused, ending;
    volatile PriorityMic priority;
    static bool PhonePress(byte[] b, int n, bool canStart, bool canStop) =>
        n == 3 && b[0] == 2 && b[1] == 0 && b[2] == 0 && (canStart || canStop);

    void ClosePriority()
    {
        var old = priority;
        priority = null;
        old?.Dispose();
    }

    void UpdatePriority()
    {
        bool enabled = panel.Priority.IsChecked == true;
        panel.Priority.IsEnabled = !busy && !Active;
        if (!enabled || paused || ending || !connected || !phone)
        {
            ClosePriority();
            return;
        }
        try
        {
            if (priority != null) priority.DiscardInput();
            else if (!Active && !busy) priority = new PriorityMic();
        }
        catch
        {
            ClosePriority();
            panel.Priority.IsChecked = false;
            SavePriority();
            Note(L.Get("PriorityFailed"), true);
        }
    }

    void SavePriority()
    {
        try { L.PcPriority = panel.Priority.IsChecked == true; }
        catch { Note(L.Get("Error"), true); }
    }
    void Listen(bool tel)
    {
        while (!ending)
        {
            try
            {
                var path = DevicePath(tel);
                if (path != null) using (var f = new FileStream(CreateFile(path, 0x80000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero), FileAccess.Read, 1, true))
                {
                    if (tel) phone = true; else connected = true; Console.WriteLine("HID connected " + tel); var b = new byte[512]; long last = 0;
                    while (true)
                    {
                        int n = f.Read(b, 0, b.Length); if (n == 0) break;
                        if (dry) Console.WriteLine("report " + BitConverter.ToString(b, 0, 3));
                        if (tel)
                        {
                            var mode = priority;
                            bool stopping = armed;
                            if (!paused && PhonePress(b, n, mode != null, stopping))
                            {
                                var phoneWindow = Foreground();
                                panel.Dispatcher.BeginInvoke((Action)(() =>
                                {
                                    // A queued stop must never turn into a new dictation.
                                    if (mode != priority || stopping != armed || stopping != Active || panel.IsVisible) return;
                                    Push(phoneWindow);
                                }));
                            }
                            continue;
                        }
                        if (b[0] != 1) continue;
                        bool pressed = Press(b, n); long now = DateTime.UtcNow.Ticks;
                        if (pressed && now - last > 4500000 && !paused)
                        {
                            Console.WriteLine("HID press"); last = now; IntPtr h = Foreground();
                            panel.Dispatcher.BeginInvoke((Action)(() => Push(h)));
                        }

                    }
                }
            }
            catch (Exception err) { Console.WriteLine(err.Message); }
            if (tel) phone = false; else connected = false; Thread.Sleep(1600);
        }
    }
    readonly record struct ChatIdentity(IntPtr Window, int ProcessId, string App, string Title, string Editor);
    class View
    {
        public readonly ChatIdentity Identity;
        public E edit, root; public string title, id, app;
        public E[] buttons;
        public System.Windows.Rect rect; public View(IntPtr h, View start = null)
        {
            app = Target(h); if (app == null) throw new Exception(L.Get("Other"));
            root = E.FromHandle(h); title = root.Current.Name;
            var edits = root.FindAll(TreeScope.Descendants, new PropertyCondition(E.ControlTypeProperty, T.Edit)).Cast<E>().Where(x => x.Current.ClassName.Contains("ProseMirror") && !x.Current.IsOffscreen).ToArray();
            if (start != null && app == "Codex" && edits.Length == 0) { rect = start.rect; id = start.id; }
            else
            {
                if (edits.Length != 1) throw new Exception(L.Get("Editor"));
                edit = edits[0]; id = String.Join(".", edit.GetRuntimeId());
                rect = edit.Current.BoundingRectangle;
            }
            Identity = new(h, root.Current.ProcessId, app, title, id);
            buttons = root.FindAll(TreeScope.Descendants, new PropertyCondition(E.ControlTypeProperty, T.Button)).Cast<E>().Where(x =>
            {
                var c = x.Current; var r = c.BoundingRectangle;
                return !c.IsOffscreen && r.Width > 0 && r.Left > rect.Left - 200 && r.Left < rect.Right + 230 && r.Top >= rect.Top - 240 && r.Top < rect.Bottom + 210;
            }).ToArray();
        }
        public string RawText()
        {
            object obj;
            if (edit.TryGetCurrentPattern(ValuePattern.Pattern, out obj)) return ((ValuePattern)obj).Current.Value;
            if (edit.TryGetCurrentPattern(TextPattern.Pattern, out obj)) return ((TextPattern)obj).DocumentRange.GetText(-1);
            throw new Exception(L.Get("Unreadable"));
        }
        public string Text() => RawText().Trim();
        public E Find(params string[] names)
        {
            var a = buttons.Where(x => x.Current.IsEnabled && names.Contains(x.Current.Name.Trim(), StringComparer.OrdinalIgnoreCase)).ToArray();
            return a.Length == 1 ? a[0] : null;
        }
        public E Mic() { return Find("音声入力", "Dictate", "Dictation", "Voice input", "Start dictation", "Start voice input"); }
        public E Send() { return Find("送信", "メッセージを送信", "メッセージを送信する", "Send", "Send message"); }
        public bool Same(View v) => Identity == v.Identity;
    }
    static void Inspect()
    {
        Console.WriteLine("HID " + (DevicePath() != null));
        foreach (var p in Process.GetProcesses().Where(x => x.ProcessName == "ChatGPT" || x.ProcessName == "claude"))
        {
            var h = p.MainWindowHandle; if (h == IntPtr.Zero) continue;
            try
            {
                var v = new View(h);
                Console.WriteLine(v.app + " mic=" + (v.Mic() != null) + " empty=" + (v.Text() == "") + " id=" + v.id);
                foreach (var b in v.buttons.Reverse().Take(9)) Console.WriteLine(b.Current.Name + " " + b.Current.IsEnabled + " " + b.GetSupportedPatterns().Any(z => z == InvokePattern.Pattern));
            }
            catch (Exception e) { Console.WriteLine(e.Message); }
        }
    }
    static E StopButton(View v) { return v.Find("音声入力を停止", "Stop dictation", "Stop voice input", "Stop recording", "録音を停止"); }
    NotifyIcon tray = new NotifyIcon();
    [DllImport("user32")] static extern bool DestroyIcon(IntPtr handle);
    static Icon MakeIcon(Color color)
    {
        using (var bitmap = new Bitmap(32, 32))
        using (var g = Graphics.FromImage(bitmap))
        using (var bg = new SolidBrush(color))
        using (var pen = new Pen(Color.White, 2.6f))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.FillEllipse(bg, 0, 0, 32, 32); g.FillEllipse(Brushes.White, 12, 5, 8, 9);
            g.FillRectangle(Brushes.White, 12, 9, 8, 6); g.FillEllipse(Brushes.White, 12, 10, 8, 9);
            g.DrawArc(pen, 8, 7, 16, 16, 0, 180); g.DrawLine(pen, 16, 23, 16, 27);
            IntPtr handle = bitmap.GetHicon(); var icon = (Icon)Icon.FromHandle(handle).Clone(); DestroyIcon(handle); return icon;
        }
    }
    readonly Icon pausedIcon = MakeIcon(Color.Gray);
    readonly Icon idle = MakeIcon(Color.Teal), recording = MakeIcon(Color.Crimson);
    string state = L.Get("Waiting");
    readonly TrayPanel panel = new();
    readonly HwndSource source;
    IntPtr Handle => source.Handle;
    string before; View session; IntPtr owner; bool registered, busy;
    DateTime until; string lastApp = "";
    void Note(string s, bool balloon)
    {
        Console.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " " + s); state = s; tray.Text = "PushToAI | " + s;
        if (balloon) tray.ShowBalloonTip(2200, "PushToAI", s, ToolTipIcon.Info);
    }
    void Reset(string s, bool warn)
    {
        armed = false; aquaDraft = null; aqua = null; before = null; session = null; owner = IntPtr.Zero; tray.Icon = paused ? pausedIcon : idle; Note(s, warn);
    }
    string CancellationReason(IntPtr window, bool allowSwitch = false)
    {
        if (paused) return "paused";
        if (ending) return "exiting";
        if (!connected || !phone) return "disconnected";
        if (!allowSwitch && owner != window) return "window_changed";
        return DateTime.UtcNow > until ? "timeout" : null;
    }
    void Guard()
    {
        if (CancellationReason(Foreground()) is string reason)
        {
            if (until != DateTime.MinValue) Diagnostics.Write($"cancel reason={reason}");
            throw new Exception(L.Get("ChangedTarget"));
        }
    }
    void InvokeButton(E b)
    {
        Guard();
        if (b == null || !b.Current.IsEnabled || b.Current.IsOffscreen) throw new Exception(L.Get("Button"));
        var action = (InvokePattern)b.GetCurrentPattern(InvokePattern.Pattern);
        Guard(); action.Invoke();
    }
    View Read()
    {
        Guard(); var v = new View(owner, session); Guard();
        if (!session.Same(v)) throw new Exception(L.Get("Chat"));
        return v;
    }
    [StructLayout(LayoutKind.Sequential)] struct InputDevice { public ushort page, usage; public uint flags; public IntPtr target; }
    [DllImport("user32")] static extern bool RegisterRawInputDevices(InputDevice[] a, uint n, int s);
    [DllImport("user32")] static extern uint GetRawInputData(IntPtr h, uint cmd, byte[] data, ref uint cb, uint head);
    long lastPush;
    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 255)
        {
            uint size = 2048; byte[] b = new byte[size];
            if (GetRawInputData(lParam, 0x10000003, b, ref size, 24) >= 35 && size <= 2048 && BitConverter.ToInt32(b, 0) == 2)
            {
                uint len = 1024; var name = new StringBuilder(1024);
                GetRawInputDeviceInfo(new IntPtr(BitConverter.ToInt64(b, 8)), 0x20000007, name, ref len);
                if (name.ToString().ToLowerInvariant().Contains(@"hid#vid_3511&pid_2f06&mi_00&col01#") && b[32] == 1 && b[33] == 1 && b[34] == 0)
                {
                    if (dry) Console.WriteLine("Raw press");
                    Push(Foreground());
                }
            }
        }
        return IntPtr.Zero;
    }
    async void Push(IntPtr h)
    {
        if (ending || paused || busy || !phone || !connected || h == IntPtr.Zero || h != Foreground()) return;
        if (!Active && panel.Destination == "" && !panel.UseAqua && Target(h) == null) return;
        long ms = DateTime.UtcNow.Ticks; if (ms - lastPush < 6500000) return; lastPush = ms; busy = true;
        try
        {
            View selected = null;
            if (!Active && panel.Destination != "")
            {
                if (panel.Destination == null) throw new Exception(L.Get("ChooseDestination"));
                string destination = panel.Destination;
                (h, selected) = await ActivateChat(h, destination,
                    () => paused || ending || !phone || !connected || panel.Destination != destination);
                if (h != Foreground() || Target(h) != destination) throw new Exception(L.Get("ChangedTarget"));
            }
            if (aqua != null || (!Active && panel.UseAqua))
            {
                await PushAqua(h, selected);
                return;
            }
            if (session == null)
            {
                owner = h; until = DateTime.UtcNow.AddMinutes(5); session = selected ?? new View(h);
                before = session.Text();
                if (before.Length > 0)
                {
                    Guard();
                    object pattern;
                    if (session.edit.TryGetCurrentPattern(TextPattern.Pattern, out pattern))
                    {
                        var range = ((TextPattern)pattern).DocumentRange;
                        range.MoveEndpointByRange(System.Windows.Automation.Text.TextPatternRangeEndpoint.Start, range, System.Windows.Automation.Text.TextPatternRangeEndpoint.End);
                        range.Select();
                    }
                }
                var mic = session.Mic();
                if (mic == null) throw new Exception(L.Get("NoMic"));
                InvokeButton(mic); Note(session.app + L.Get("Starting"), false);
                for (int i = 0; i < 15; i++)
                {
                    await System.Threading.Tasks.Task.Delay(220);
                    var v = Read();
                    if (StopButton(v) != null)
                    {
                        armed = true;
                        tray.Icon = recording; Note(session.app + L.Get("Recording"), false); return;
                    }
                }
                throw new Exception(L.Get("Denied"));
            }
            armed = false; var now = Read(); var stop = StopButton(now);
            if (stop == null) throw new Exception(L.Get("Ended"));
            InvokeButton(stop);
            // Leave transcription to the target app without looking for a send button.
            if (!dry && !L.AutoSend)
            {
                Reset(now.app + L.Get("KeepDraft"), false);
                return;
            }
            Note(now.app + L.Get("Transcribing"), false);
            string previous = null; DateTime stable = DateTime.UtcNow;
            until = DateTime.UtcNow.AddSeconds(45);
            while (DateTime.UtcNow < until)
            {
                await System.Threading.Tasks.Task.Delay(300);
                var v = Read();
                if (v.edit == null) continue; string text = v.Text(); if (dry) Console.WriteLine("text=" + (text.Length > 0) + " mic=" + (v.Mic() != null) + " send=" + (v.Send() != null));
                if (!Changed(before, text) || v.Mic() == null || StopButton(v) != null || v.Find("文字起こしをキャンセル", "Cancel transcription") != null || v.Send() == null)
                {
                    previous = null; continue;
                }
                if (previous != text) { previous = text; stable = DateTime.UtcNow; continue; }
                if ((DateTime.UtcNow - stable).TotalMilliseconds < 800) continue;
                if (v.Text() != text || v.root.Current.Name != session.title) continue;
                if (!CanSend(dry, L.AutoSend))
                {
                    Reset(v.app + L.Get(dry ? "DrySuccess" : "KeepDraft"), false);
                    return;
                }
                InvokeButton(v.Send()); Reset(v.app + L.Get("Requested"), false); return;
            }
            throw new Exception(L.Get("Timeout"));
        }
        catch (Exception ex)
        {
            Diagnostics.Write($"error type={ex.GetType().Name} status={L.StatusKey(ex.Message)}");
            Reset(ex.GetType() == typeof(Exception) ? ex.Message : L.Get("ChangedScreen"), true);
        }
        finally { busy = false; }
    }
    void Tick()
    {
        UpdatePriority();
        IntPtr h = Foreground(); string app = Target(h);
        bool want = connected && !paused && (app != null || panel.UseAqua) && panel.Suppress.IsChecked == true;
        if (registered && !want) { UnregisterHotKey(Handle, 91); registered = false; }
        if (want && !registered) registered = RegisterHotKey(Handle, 91, 0, 179);
        bool allowSwitch = CanSwitchWindow(aqua != null, session != null, aqua?.Stopping == true);
        if (Active && until != DateTime.MinValue && CancellationReason(h, allowSwitch) is string reason)
        {
            Diagnostics.Write($"cancel reason={reason} aqua={aqua != null} stopping={aqua?.Stopping}");
            until = DateTime.MinValue;
            if (!busy) Reset(L.Get("Cancelled"), true);
        }
        if (aqua != null && armed && !busy)
        {
            aqua.Poll();
            if (aqua.Invalid || aqua.Completed) Reset(L.Get("AquaLog"), true);
        }
        string status = paused ? L.Get("Paused") : (!connected || !phone) ? L.Get("Wait") :
            panel.Destination == null ? L.Get("ChooseDestination") :
            panel.Destination != "" ? L.Get("Destination") + " · " + panel.Destination :
            app == null ? L.Get("Idle") : app + L.Get("Ready") + (want && !registered ? L.Get("Conflict") : "");
        if (priority != null) status = L.Get("Priority") + " · " + status;
        if (!Active && !busy)
        {
            if (status != lastApp) { Note(status, false); lastApp = status; }
            if (panel.IsVisible) panel.Status.Text = paused ? L.Get("Paused") : priority != null ? L.Get("Priority") : connected && phone ? L.Get("Connected") : L.Get("Wait");
        }
    }
    Controller()
    {
        source = new HwndSource(new HwndSourceParameters("PushToAI.Input") { WindowStyle = 0, Width = 0, Height = 0 });
        source.AddHook(Hook);
        panel.Priority.IsChecked = L.PcPriority;
        panel.Priority.Click += (_, _) => { SavePriority(); Tick(); };
        panel.LanguageChanged += () => { lastApp = ""; Tick(); };
        panel.Pause.Click += (_, _) => { paused = !paused; tray.Icon = paused ? pausedIcon : idle; panel.Hide(); Tick(); };
        panel.Quit.Click += (_, _) => { ending = true; panel.CanExit = true; App.Current.Shutdown(); };
        tray.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Right || e.Button == MouseButtons.Left)
                panel.Open(state, paused, dry, Active);
        };
        tray.Icon = paused ? pausedIcon : idle; tray.Visible = true;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) }; timer.Tick += (s, e) => Tick(); timer.Start();
        App.Current.Exit += (s, e) => { ending = true; timer.Stop(); priority?.Dispose(); if (registered) UnregisterHotKey(Handle, 91); tray.Visible = false; tray.Dispose(); pausedIcon.Dispose(); idle.Dispose(); recording.Dispose(); source.Dispose(); };
        var handle = Handle; RegisterRawInputDevices(new[] { new InputDevice { page = 12, usage = 1, flags = 256, target = handle } }, 1, Marshal.SizeOf(typeof(InputDevice)));
        new Thread(() => Listen(true)) { IsBackground = true }.Start(); new Thread(() => Listen(false)) { IsBackground = true }.Start();
    }
    static bool dry;
    static bool CanSend(bool testMode, bool enabled) => !testMode && enabled;
    [STAThread]
    static void Main(string[] args)
    {
        dry = args.Contains("--test"); if (args.Contains("--selftest"))
        {
            if (!Changed("draft", "draft test") || Changed("draft", "draft") || Changed("draft", " ") || !Changed("", "test") ||
              !Press(new byte[] { 1, 1, 0 }, 3) || Press(new byte[] { 1, 0, 0 }, 3) || Press(new byte[] { 2, 0, 0 }, 3)) Environment.Exit(1);
            if (!CanSend(false, true) || CanSend(false, false) || CanSend(true, true) || CanSend(true, false))
                Environment.Exit(4);
            byte[] call = [2, 0, 0];
            if (PhonePress(call, 3, false, false) || !PhonePress(call, 3, true, false) ||
                !PhonePress(call, 3, false, true) || !PhonePress(call, 3, true, true) ||
                PhonePress(call, 2, true, false) || PhonePress([2, 1, 0], 3, true, true) ||
                PhonePress([1, 1, 0], 3, true, false)) Environment.Exit(11);
            CheckDestination(); CheckAquaTargets(); Diagnostics.Check(); L.Check(); Console.WriteLine("PASS"); return;
        }
        if (args.Contains("--inspect")) { Inspect(); return; }
        bool fresh;
        // 旧版との二重起動を防ぐため、Mutex名は維持する。
        using (var single = new Mutex(true, "Local\\LoopVoice.Shokz.3511", out fresh))
        {
            if (!fresh) return;
            Diagnostics.Write("startup");
            var app = new App { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown }; var controller = new Controller();
            if (args.Contains("--menu"))
            {
                app.Dispatcher.InvokeAsync(() => controller.panel.Open(controller.state, false, dry, false), DispatcherPriority.ApplicationIdle);
            }
            app.Run();
            GC.KeepAlive(controller);
        }
    }
}
