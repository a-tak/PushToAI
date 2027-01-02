using System;
using System.IO;

namespace PushToAI;

internal static class Diagnostics
{
    static string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PushToAI", "logs");

    internal static void Check()
    {
        // The self-test runs in a separate process. Keep simulated failures out of the real log.
        folder = Directory.CreateTempSubdirectory("PushToAI-test-").FullName;
        var path = Path.Combine(folder, "PushToAI.log");
        var backup = Path.Combine(folder, "PushToAI.old.log");
        AquaVoice.Check();
        if (!File.ReadAllText(path).Contains("reason=unexpected_completion")) Environment.Exit(10);
        using (var stream = File.OpenWrite(path)) stream.SetLength(1024 * 1024);
        Write("rotation_test");
        if (!File.Exists(backup) || !File.ReadAllText(path).Contains("rotation_test")) Environment.Exit(11);
        File.Delete(backup);
        File.Delete(path);
        Directory.Delete(folder);
    }

    // Only pass fixed event names, counters and exception types. Never log input or Aqua log lines.
    internal static void Write(string entry)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "PushToAI.log");
            var file = new FileInfo(path);
            if (file.Exists && file.Length >= 1024 * 1024)
                File.Move(path, Path.Combine(folder, "PushToAI.old.log"), true);
            File.AppendAllText(path, $"{DateTimeOffset.Now:O} {entry}{Environment.NewLine}");
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.GetType().Name); }
    }
}
