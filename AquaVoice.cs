using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace PushToAI;

// Only new lifecycle markers are used. No transcript history or clipboard access.
internal sealed class AquaVoice
{
    static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Aqua Voice");
    static readonly string Log = Path.Combine(Folder, "logs", "main.log");
    long offset;
    string partial = "";
    internal bool Started { get; private set; }
    internal bool Completed { get; private set; }
    internal bool Pasted { get; private set; }
    internal bool Stopping { get; private set; }
    internal bool Invalid { get; private set; }

    internal static AquaVoice Prepare()
    {
        var processes = Process.GetProcessesByName("Aqua Voice");
        foreach (var p in processes) p.Dispose();
        if (processes.Length == 0) throw new Exception(L.Get("AquaMissing"));
        var shortcuts = ReadShortcuts();
        try { return new AquaVoice { shortcuts = shortcuts, offset = new FileInfo(Log).Length }; }
        catch (Exception ex) { Diagnostics.Write($"aqua.log_open_failed {ex.GetType().Name}"); throw new Exception(L.Get("AquaLog")); }
    }

    AquaShortcuts shortcuts;
    internal static AquaShortcuts ReadShortcuts()
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Folder, "settings.json")));
            return AquaShortcuts.Parse(doc.RootElement);
        }
        catch { throw new Exception(L.Get("AquaKeys")); }
    }

    void Invalidate(string reason)
    {
        Invalid = true;
        Diagnostics.Write($"aqua.invalid reason={reason}");
    }

    internal void Poll()
    {
        if (Invalid || Pasted) return;
        try
        {
            using var f = new FileStream(Log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (f.Length < offset) { Invalidate("log_truncated"); return; }
            if (f.Length - offset > 262144) { Invalidate("log_gap"); return; }
            if (f.Length == offset) return;
            f.Position = offset;
            byte[] data = new byte[(int)(f.Length - offset)];
            f.ReadExactly(data);
            offset = f.Position;
            string[] lines = (partial + Encoding.UTF8.GetString(data)).Split('\n');
            partial = lines[^1];
            if (partial.Length > 32768) { Invalidate("line_too_long"); return; }
            for (int i = 0; i < lines.Length - 1; i++) Observe(lines[i]);
        }
        catch (Exception ex) { Invalidate("log_read_" + ex.GetType().Name); }
    }
    void Observe(string line)
    {
        if (line.Contains("(DictationOrchestrator)"))
        {
            if (line.Contains("dictation.start_accepted")) { if (Started) Invalidate("duplicate_start"); Started = true; }
            if (line.Contains("dictation.completed")) { if (!Stopping || !Started) Invalidate("unexpected_completion"); Completed = true; }
        }
        if (line.Contains("(IPCFloating)") && line.Contains("PASTE_ACK received") && Completed && !Invalid)
        {
            if (line.Contains("success: true")) Pasted = true;
            else Invalidate("paste_unconfirmed");
        }
    }

    internal void Press(bool stop, Action guard)
    {
        if (ReadShortcuts() != shortcuts) throw new Exception(L.Get("AquaKeys"));
        guard();
        shortcuts.Press(stop);
        Stopping = stop;
    }
    internal static void Check()
    {
        AquaShortcuts.Check();
        const string start = "(DictationOrchestrator) dictation.start_accepted", end = "(DictationOrchestrator) dictation.completed", paste = "(IPCFloating) PASTE_ACK received { success: true }";
        var a = new AquaVoice();
        a.Observe(start); a.Observe(paste);
        if (!a.Started || a.Pasted) Environment.Exit(5);
        a.Stopping = true; a.Observe(end); a.Observe(paste);
        if (!a.Pasted || a.Invalid) Environment.Exit(6);
        var failed = new AquaVoice { Stopping = true };
        failed.Observe(start); failed.Observe(end); failed.Observe(paste.Replace("true", "false"));
        if (failed.Pasted || !failed.Invalid) Environment.Exit(14);
        var b = new AquaVoice(); b.Observe(start); b.Observe(end); b.Observe(paste);
        if (!b.Invalid || b.Pasted) Environment.Exit(7);
    }
}
