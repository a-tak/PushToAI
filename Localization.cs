using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Microsoft.Win32;

namespace PushToAI;

internal static class L
{
    const string Settings = @"Software\PushToAI";
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static readonly string[] Choices = ["auto", "ja", "en"];
    static readonly Dictionary<string, Dictionary<string, string>> Messages = Load();
    static Dictionary<string, Dictionary<string, string>> Load()
    {
        using var stream = typeof(L).Assembly.GetManifestResourceStream("Strings.json");
        return JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(stream);
    }
    static int ReadLanguage()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Settings);
            return Math.Max(0, Array.IndexOf(Choices, key?.GetValue("Language") as string));
        }
        catch { return 0; }
    }
    internal static int Index { get; private set; } = ReadLanguage();
    static string Resolve(int index, string system) => index == 0 ? (system == "ja" ? "ja" : "en") : Choices[index];
    internal static string Get(string id) => Messages[id][Resolve(Index, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName)];
    internal static string StatusKey(string message)
    {
        foreach (var pair in Messages)
            if (pair.Value.ContainsValue(message)) return pair.Key;
        return "unknown";
    }
    internal static void Select(int index)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Settings);
        key.SetValue("Language", Choices[index]);
        Index = index;
    }
    internal static readonly string[] Destinations = ["", "Claude", "Codex"];
    internal static string Destination
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(Settings);
                var value = key?.GetValue("Destination") ?? "";
                if (value is string name && Array.IndexOf(Destinations, name) >= 0) return name;
            }
            catch { }
            // Never silently route to the foreground if a saved choice cannot be read.
            return null;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(Settings);
            key.SetValue("Destination", value);
        }
    }
    static bool UsesAqua(object value) => value is "Aqua";

    internal static bool Aqua
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(Settings);
                return UsesAqua(key?.GetValue("Engine"));
            }
            catch { return false; }
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(Settings);
            key.SetValue("Engine", value ? "Aqua" : "Native");
        }
    }
    internal static bool PcPriority
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(Settings);
                return key?.GetValue("PcPriority") is 1;
            }
            catch { return false; }
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(Settings);
            key.SetValue("PcPriority", value ? 1 : 0, RegistryValueKind.DWord);
        }
    }
    internal static bool AutoSend
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(Settings);
                return (key?.GetValue("AutoSend") ?? 1) is 1;
            }
            catch { return false; }
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(Settings);
            key.SetValue("AutoSend", value ? 1 : 0, RegistryValueKind.DWord);
        }
    }
    static string Command => "\"" + Environment.ProcessPath + "\"";
    internal static bool Startup
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Run);
            return string.Equals(key?.GetValue("PushToAI") as string, Command, StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(Run);
            if (value) key.SetValue("PushToAI", Command);
            else if (Startup) key.DeleteValue("PushToAI", false);
        }
    }
    internal static void Check()
    {
        if (UsesAqua(null) || UsesAqua("Native") || UsesAqua("Unknown") || !UsesAqua("Aqua")) Environment.Exit(9);
        if (Resolve(0, "ja") != "ja" || Resolve(0, "fr") != "en" || Resolve(1, "en") != "ja" || Resolve(2, "ja") != "en") Environment.Exit(2);
        foreach (var pair in Messages.Values)
            foreach (string lang in new[] { "ja", "en" })
                if (string.IsNullOrWhiteSpace(pair[lang]) || pair[lang].Contains('\uFFFD')) Environment.Exit(3);
    }
}
