using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace PushToAI;

sealed partial class Controller
{
    delegate bool WindowCallback(IntPtr window, IntPtr data);
    [DllImport("user32")] static extern bool EnumWindows(WindowCallback callback, IntPtr data);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32")] static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32")] static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr window, uint flags);

    static IntPtr Foreground()
    {
        // Electron may report Chrome_RenderWidgetHostHWND instead of its top-level window.
        // GA_ROOT follows parents only, never the owner of a separate dialog.
        const uint GA_ROOT = 2;
        var raw = GetForegroundWindow();
        return raw == IntPtr.Zero ? raw : GetAncestor(raw, GA_ROOT);
    }
    static IntPtr ChooseWindow(IntPtr current, List<IntPtr> matches)
        => matches.Contains(current) ? current : matches.Count == 1 ? matches[0] : IntPtr.Zero;

    static void CheckDestination()
    {
        if (ChooseWindow(1, []) != 0 || ChooseWindow(1, [2]) != 2 ||
            ChooseWindow(1, [2, 3]) != 0 || ChooseWindow(3, [2, 3]) != 3)
            Environment.Exit(10);
    }

    static async Task<(IntPtr, View)> ActivateChat(IntPtr current, string app, Func<bool> cancelled)
    {
        var matches = new List<IntPtr>();
        const uint GW_OWNER = 4;
        if (!EnumWindows((window, _) =>
        {
            if (IsWindowVisible(window) && GetWindow(window, GW_OWNER) == IntPtr.Zero && Target(window) == app)
                matches.Add(window);
            return true;
        }, IntPtr.Zero)) throw new Exception(app + L.Get("ActivationFailed"));
        var window = ChooseWindow(current, matches);
        if (window == IntPtr.Zero) throw new Exception(app + L.Get(matches.Count == 0 ? "OpenTarget" : "ManyTargets"));
        return await FocusChat(current, window, app, cancelled);
    }

    // On stop, never choose a replacement window, even if it is the only match.
    static async Task<(IntPtr, View)> FocusChat(IntPtr current, IntPtr window, string app,
        Func<bool> cancelled, View expected = null)
    {
        View CheckedView()
        {
            var view = new View(window);
            if (view.app != app || view.edit.Current.IsPassword || (expected != null && !expected.Same(view)))
                throw new Exception(L.Get("Chat"));
            return view;
        }
        var failed = new Exception(app + L.Get("ActivationFailed"));
        if (cancelled() || current != Foreground() || !IsWindowVisible(window) || Target(window) != app) throw failed;
        const int SW_RESTORE = 9;
        if (IsIconic(window)) ShowWindowAsync(window, SW_RESTORE);
        if (current != window) SetForegroundWindow(window);
        View candidate = null;
        for (int i = 0; i < 30 && (IsIconic(window) || Foreground() != window); i++)
        {
            await Task.Delay(50);
            var front = Foreground();
            if (cancelled() || (front != current && front != window && front != IntPtr.Zero))
                throw new Exception(L.Get("ChangedTarget"));
            if (candidate == null && i >= 2 && front == current && !IsIconic(window) && Target(window) == app)
            {
                candidate = CheckedView();
                if (Foreground() == window) break;
                if (cancelled() || Foreground() != current || candidate.app != app || candidate.edit.Current.IsPassword)
                    throw new Exception(L.Get("ChangedTarget"));
                // A background tray app may be denied foreground activation. Ask the
                // verified editor for focus, then activate its actual top-level window.
                candidate.edit.SetFocus();
                if (Foreground() == window) SetForegroundWindow(window);
            }
        }
        void Verify()
        {
            if (cancelled()) throw new Exception(L.Get("ChangedTarget"));
            if (IsIconic(window) || Foreground() != window) throw new Exception(app + L.Get("ForegroundFailed"));
        }
        Verify();
        var chat = CheckedView();
        Verify();
        if (candidate != null && !candidate.Same(chat)) throw new Exception(L.Get("Chat"));
        if (chat.app != app || chat.edit.Current.IsPassword) throw failed;
        // Electron can acknowledge focus on its window before the editor is ready.
        // Re-read the same editor before retrying, so a chat change cancels the press.
        for (int attempt = 0; attempt < 3 && !chat.edit.Current.HasKeyboardFocus; attempt++)
        {
            if (attempt > 0)
            {
                var refreshed = CheckedView();
                Verify();
                if (!chat.Same(refreshed)) throw new Exception(L.Get("Chat"));
                chat = refreshed;
            }
            chat.edit.SetFocus();
            for (int i = 0; i < 8; i++)
            {
                await Task.Delay(50);
                Verify();
                if (chat.edit.Current.HasKeyboardFocus) break;
            }
        }
        Verify();
        if (!chat.edit.Current.HasKeyboardFocus || chat.title != chat.root.Current.Name) throw failed;
        return (window, chat);
    }
}
