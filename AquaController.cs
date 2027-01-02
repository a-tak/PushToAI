using System;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace PushToAI;

sealed partial class Controller
{
    static readonly TimeSpan AquaRecordingLimit = TimeSpan.FromMinutes(30);
    static DateTime AquaDeadline(DateTime start) => start + AquaRecordingLimit;
    AquaVoice aqua;
    string aquaDraft;
    static bool CanSwitchWindow(bool usingAqua, bool chat, bool stopping) => usingAqua && chat && !stopping;

    bool RecordingCancelled() => CancellationReason(owner, allowSwitch: true) != null;

    static bool MatchesDraft(ChatIdentity original, ChatIdentity current, string draft, string text) =>
        original == current && draft == text;

    async Task<bool> ReturnToChat(IntPtr current)
    {
        try
        {
            if (current != owner || !session.edit.Current.HasKeyboardFocus)
            {
                Diagnostics.Write("aqua.return_requested");
                await FocusChat(current, owner, session.app, RecordingCancelled, session);
            }
            var chat = Read();
            if (chat.edit == null || chat.edit.Current.IsPassword || !chat.edit.Current.HasKeyboardFocus ||
                !MatchesDraft(session.Identity, chat.Identity, aquaDraft, chat.RawText()) || chat.root.Current.Name != session.title)
                throw new Exception(L.Get("Chat"));
            Guard();
            Diagnostics.Write("aqua.chat_verified");
            return true;
        }
        catch (Exception ex) when (!RecordingCancelled())
        {
            // Aqua is still recording. A retry must stop this recording, never start another.
            Diagnostics.Write($"aqua.return_failed type={ex.GetType().Name} status={L.StatusKey(ex.Message)}");
            Note(L.Get("ReturnToChat"), true);
            return false;
        }
    }
    bool Active => session != null || aqua != null;

    static bool AllowAquaSend(string app, bool tested, bool enabled, bool pasted, bool focused, bool changed)
        => (app is "Claude" or "Codex") && CanSend(tested, enabled) && pasted && focused && changed;

    static void CheckAquaTargets()
    {
        for (int mask = 0; mask < 8; mask++)
            if (CanSwitchWindow((mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0) != (mask == 3))
                Environment.Exit(13);
        var chat = new ChatIdentity(1, 12, "Codex", "A", "editor");
        if (!MatchesDraft(chat, chat, "", "") || MatchesDraft(chat, chat, "draft", "draft "))
            Environment.Exit(15);
        foreach (var other in new[] { chat with { Window = 2 }, chat with { ProcessId = 13 },
            chat with { App = "Claude" }, chat with { Title = "B" }, chat with { Editor = "other" } })
            if (MatchesDraft(chat, other, "", "")) Environment.Exit(16);
        var start = DateTime.UtcNow;
        var deadline = AquaDeadline(start);
        if (start.AddMinutes(7) > deadline || deadline != start.AddMinutes(30)) Environment.Exit(12);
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
            until = AquaDeadline(DateTime.UtcNow);
            Diagnostics.Write($"aqua.start_requested limit_minutes={AquaRecordingLimit.TotalMinutes}");
            aqua = AquaVoice.Prepare();
            var focused = AutomationElement.FocusedElement;
            if (focused == null || focused.Current.IsPassword) throw new Exception(L.Get("AquaFocus"));
            if (selected != null || Target(owner) != null)
            {
                session = selected ?? new View(owner);
                if (!session.edit.Current.HasKeyboardFocus) throw new Exception(L.Get("AquaFocus"));
                aquaDraft = session.RawText();
                before = aquaDraft.Trim();
            }
            Guard();
            aqua.Press(false, Guard);
            Note("Aqua Voice" + L.Get("Starting"), false);
            for (int i = 0; i < 36; i++)
            {
                await Task.Delay(120);
                if (session == null) Guard();
                else if (RecordingCancelled()) throw new Exception(L.Get("ChangedTarget"));
                aqua.Poll();
                if (aqua.Invalid || aqua.Completed) break;
                if (aqua.Started)
                {
                    Diagnostics.Write("aqua.recording");
                    armed = true;
                    tray.Icon = recording;
                    Note("Aqua Voice" + L.Get("Recording"), false);
                    return;
                }
            }
            if (!aqua.Invalid) Diagnostics.Write("aqua.start_unconfirmed");
            throw new Exception(L.Get("AquaLog"));
        }

        if (session != null && !await ReturnToChat(window)) return;
        armed = false;
        Guard();
        aqua.Poll();
        if (!aqua.Started || aqua.Invalid || aqua.Completed) throw new Exception(L.Get("AquaLog"));
        aqua.Press(true, Guard);
        Diagnostics.Write("aqua.stop_requested");
        // No chat view is created for other apps. Never send Enter or click a button there.
        if (session == null || (!dry && !L.AutoSend))
        {
            Diagnostics.Write("aqua.draft_without_wait");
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
                Diagnostics.Write("aqua.draft_confirmed");
                Reset(current.app + L.Get(dry ? "DrySuccess" : "KeepDraft"), false);
                return;
            }
            InvokeButton(current.Send());
            Diagnostics.Write("aqua.send_requested");
            Reset(current.app + L.Get("Requested"), false);
            return;
        }
        Diagnostics.Write($"aqua.transcription_timeout completed={aqua.Completed} pasted={aqua.Pasted}");
        throw new Exception(L.Get("Timeout"));
    }
}
