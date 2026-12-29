using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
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
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Folder, "settings.json")));
            var bindings = doc.RootElement.GetProperty("hotkeys");
            bool Has(string action, string keys) => bindings.EnumerateArray().Any(k =>
                k.GetProperty("action").GetString() == action && k.GetProperty("keys").GetString() == keys);
            if (!Has("activate", "AltRight") || !Has("lock", "AltRight+Space")) throw new InvalidDataException();
        }
        catch { throw new Exception(L.Get("AquaKeys")); }
        try { return new AquaVoice { offset = new FileInfo(Log).Length }; }
        catch { throw new Exception(L.Get("AquaLog")); }
    }

    internal void Poll()
    {
        if (Invalid || Pasted) return;
        try
        {
            using var f = new FileStream(Log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (f.Length < offset || f.Length - offset > 262144) { Invalid = true; return; }
            if (f.Length == offset) return;
            f.Position = offset;
            byte[] data = new byte[(int)(f.Length - offset)];
            f.ReadExactly(data);
            offset = f.Position;
            string[] lines = (partial + Encoding.UTF8.GetString(data)).Split('\n');
            partial = lines[^1];
            if (partial.Length > 32768) { Invalid = true; return; }
            for (int i = 0; i < lines.Length - 1; i++) Observe(lines[i]);
        }
        catch { Invalid = true; }
    }
    void Observe(string line)
    {
        if (line.Contains("(DictationOrchestrator)"))
        {
            if (line.Contains("dictation.start_accepted")) { if (Started) Invalid = true; Started = true; }
            if (line.Contains("dictation.completed")) { if (!Stopping || !Started) Invalid = true; Completed = true; }
        }
        if (line.Contains("(IPCFloating)") && line.Contains("PASTE_ACK received") && Completed && !Invalid) Pasted = true;
    }

    // x64 INPUT with a KEYBDINPUT union at byte 8.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct Input
    {
        [FieldOffset(0)] public uint type;
        [FieldOffset(8)] public ushort vk;
        [FieldOffset(10)] public ushort scan;
        [FieldOffset(12)] public uint flags;
    }
    [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    static Input Alt(bool up) => new() { type = 1, vk = 0xA5, scan = 0x38, flags = up ? 3u : 1u };
    static Input Space(bool up) => new() { type = 1, vk = 0x20, scan = 0x39, flags = up ? 2u : 0u };
    internal void Press(bool stop)
    {
        if (new[] { 16, 17, 18, 32, 91, 92 }.Any(key => GetAsyncKeyState(key) < 0)) throw new Exception(L.Get("KeyBusy"));
        Input[] keys = stop ? [Alt(false), Alt(true)] : [Alt(false), Space(false), Space(true), Alt(true)];
        Stopping = stop;
        uint count = SendInput((uint)keys.Length, keys, 40);
        if (count != keys.Length)
        {
            if (count > 0) SendInput(2, [Space(true), Alt(true)], 40);
            throw new Exception(L.Get("AquaKeys"));
        }
    }
    internal static void Check()
    {
        const string start = "(DictationOrchestrator) dictation.start_accepted", end = "(DictationOrchestrator) dictation.completed", paste = "(IPCFloating) PASTE_ACK received";
        var a = new AquaVoice();
        a.Observe(start); a.Observe(paste);
        if (!a.Started || a.Pasted) Environment.Exit(5);
        a.Stopping = true; a.Observe(end); a.Observe(paste);
        if (!a.Pasted || a.Invalid) Environment.Exit(6);
        var b = new AquaVoice(); b.Observe(start); b.Observe(end); b.Observe(paste);
        if (!b.Invalid || b.Pasted) Environment.Exit(7);
    }
}
