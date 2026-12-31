using System;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace PushToAI;

sealed partial class Controller
{
    AquaVoice aqua;
    bool Active => session != null || aqua != null;

    static bool AllowAquaSend(string app, bool tested, bool enabled, bool pasted, bool focused, bool changed)
        => (app is "Claude" or "Codex") && CanSend(tested, enabled) && pasted && focused && changed;

    static void CheckAquaTargets()
    {
        foreach (var app in new[] { "Claude", "Codex", "Other", null })
        {
            for (int flags = 0; flags < 32; flags++)
            {
                bool allowed = AllowAquaSend(app, (flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0, (flags & 8) != 0, (flags & 16) != 0);
                if (allowed != (flags == 30 && (app == "Claude" || app == "Codex"))) Environment.Exit(8);
            }
        }
    }

    async Task PushAqua(IntPtr window, View selected)
    {
        if (aqua == null)
        {
            owner = window;
            until = DateTime.UtcNow.AddMinutes(5);
            aqua = AquaVoice.Prepare();
            var focused = AutomationElement.FocusedElement;
            if (focused == null || focused.Current.IsPassword) throw new Exception(L.Get("AquaFocus"));
            if (selected != null || Target(owner) != null)
            {
                session = selected ?? new View(owner);
                if (!session.edit.Current.HasKeyboardFocus) throw new Exception(L.Get("AquaFocus"));
                before = session.Text();
            }
            Guard();
            aqua.Press(false, Guard);
            Note("Aqua Voice" + L.Get("Starting"), false);
            for (int i = 0; i < 36; i++)
            {
                await Task.Delay(120);
                Guard();
                aqua.Poll();
                if (aqua.Invalid || aqua.Completed) break;
                if (aqua.Started)
                {
                    armed = true;
                    tray.Icon = recording;
                    Note("Aqua Voice" + L.Get("Recording"), false);
                    return;
                }
            }
            throw new Exception(L.Get("AquaLog"));
        }

        armed = false;
        Guard();
        aqua.Poll();
        if (!aqua.Started || aqua.Invalid || aqua.Completed) throw new Exception(L.Get("AquaLog"));
        aqua.Press(true, Guard);
        // No chat view is created for other apps. Never send Enter or click a button there.
        if (session == null || (!dry && !L.AutoSend))
        {
            Reset("Aqua Voice" + L.Get("KeepDraft"), false);
            return;
        }
        Note("Aqua Voice" + L.Get("Transcribing"), false);
        until = DateTime.UtcNow.AddSeconds(45);
        string previous = null;
        var since = DateTime.UtcNow;
        while (DateTime.UtcNow < until)
        {
            await Task.Delay(250);
            Guard();
            aqua.Poll();
            if (aqua.Invalid) throw new Exception(L.Get("AquaLog"));
            if (!aqua.Pasted) continue;
            var current = Read();
            if (current.edit == null || !current.edit.Current.HasKeyboardFocus) throw new Exception(L.Get("AquaFocus"));
            var text = current.Text();
            if (!Changed(before, text) || current.Send() == null) { previous = null; continue; }
            if (previous != text) { previous = text; since = DateTime.UtcNow; continue; }
            if ((DateTime.UtcNow - since).TotalMilliseconds < 800) continue;
            if (text != current.Text() || current.root.Current.Name != session.title || !current.edit.Current.HasKeyboardFocus)
                throw new Exception(L.Get("Chat"));
            if (!AllowAquaSend(current.app, dry, L.AutoSend, aqua.Pasted, current.edit.Current.HasKeyboardFocus, Changed(before, text)))
            {
                Reset(current.app + L.Get(dry ? "DrySuccess" : "KeepDraft"), false);
                return;
            }
            InvokeButton(current.Send());
            Reset(current.app + L.Get("Requested"), false);
            return;
        }
        throw new Exception(L.Get("Timeout"));
    }
}
