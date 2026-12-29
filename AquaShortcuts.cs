using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace PushToAI;

internal sealed record AquaShortcuts(string Start, string Stop)
{
    internal static AquaShortcuts Parse(JsonElement settings)
    {
        var bindings = settings.GetProperty("hotkeys");
        string Read(string action) => bindings.EnumerateArray()
            .Single(b => b.GetProperty("action").GetString() == action)
            .GetProperty("keys").GetString() ?? throw new InvalidDataException();

        var pair = new AquaShortcuts(Read("lock"), Read("activate"));
        if (Keys(pair.Start).Order().SequenceEqual(Keys(pair.Stop).Order())) throw new InvalidDataException();
        return pair;
    }

    // Aqua stores physical key names. Never fall back to typing an unknown key.
    static ushort VirtualKey(string code) => code switch
    {
        "AltLeft" => 0xA4, "AltRight" => 0xA5,
        "ControlLeft" => 0xA2, "ControlRight" => 0xA3,
        "ShiftLeft" => 0xA0, "ShiftRight" => 0xA1,
        "MetaLeft" => 0x5B, "MetaRight" => 0x5C,
        "Space" => 0x20,
        ['K','e','y', >= 'A' and <= 'Z' and var letter] => letter,
        ['D','i','g','i','t', >= '0' and <= '9' and var digit] => digit,
        _ when code.StartsWith('F') && int.TryParse(code.AsSpan(1), out int n)
            && n is >= 1 and <= 24 && code == $"F{n}" => (ushort)(0x6F + n),
        _ => throw new InvalidDataException()
    };

    static bool Modifier(ushort vk) => vk is >= 0xA0 and <= 0xA5 or 0x5B or 0x5C;

    static ushort[] Keys(string shortcut)
    {
        var keys = shortcut.Split('+').Select(VirtualKey).ToArray();
        if (keys.Distinct().Count() != keys.Length || keys.Count(k => !Modifier(k)) > 1 ||
            (keys.Length == 1 && keys[0] < 0x5B)) throw new InvalidDataException();
        return keys.OrderByDescending(Modifier).ToArray();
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
    [DllImport("user32.dll")] static extern uint MapVirtualKeyW(uint code, uint mapType);

    static Input Down(ushort vk)
    {
        uint scan = MapVirtualKeyW(vk, 4); // MAPVK_VK_TO_VSC_EX includes the E0 prefix.
        if (scan == 0) throw new InvalidDataException();
        return new Input { type = 1, vk = vk, scan = (byte)scan, flags = (scan >> 8) == 0xE0 ? 1u : 0u };
    }
    static Input Up(Input key) { key.flags |= 2; return key; }

    internal void Press(bool stop)
    {
        var keys = Keys(stop ? Stop : Start);
        if (new[] { 16, 17, 18, 91, 92 }.Any(k => GetAsyncKeyState(k) < 0) ||
            keys.Any(k => GetAsyncKeyState(k) < 0)) throw new Exception(L.Get("KeyBusy"));
        var down = keys.Select(Down).ToArray();
        Input[] inputs = [..down, ..down.Reverse().Select(Up)];
        int sent = (int)SendInput((uint)inputs.Length, inputs, 40);
        if (sent == inputs.Length) return;
        int held = Math.Min(sent, inputs.Length - sent);
        if (held > 0) SendInput((uint)held, inputs[^held..], 40);
        throw new Exception(L.Get("AquaKeys"));
    }

    internal static void Check()
    {
        static AquaShortcuts Example(string start, string stop)
        {
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new { hotkeys = new[] {
                new { action = "activate", keys = stop }, new { action = "lock", keys = start }
            }}));
            return Parse(doc.RootElement);
        }
        var original = Example("AltRight+Space", "AltRight");
        var custom = Example("ControlLeft+ShiftRight+KeyD", "F9");
        if (original.Stop != "AltRight" || Down(Keys(original.Start)[0]) is not { scan: 0x38, flags: 1 } ||
            !Keys(custom.Start).SequenceEqual(new ushort[] { 0xA2, 0xA1, 0x44 }) ||
            Keys(custom.Stop).Single() != 0x78 || Up(Down(0xA3)).flags != 3) Environment.Exit(10);
        foreach (string invalid in new[] { "", "KeyD", "Enter", "AltRight", "AltRight+Enter", "F25", "ControlLeft+ControlLeft" })
        {
            try { Example(invalid, "AltRight"); Environment.Exit(11); }
            catch (InvalidDataException) { }
        }
    }
}
