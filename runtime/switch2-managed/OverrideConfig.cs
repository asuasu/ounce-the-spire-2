using System;
using System.IO;

namespace Switch2Compat;

// Reads a [section] key=value from /switch/sts2/override.cfg directly, for settings needed during
// Bootstrap.Initialize, before Godot's ProjectSettings exist. Comments start with ';'.
internal static class OverrideConfig
{
    private const string Path = "/switch/sts2/override.cfg";

    internal static bool Flag(string section, string key, bool fallback)
    {
        try
        {
            string current = "";
            foreach (string raw in File.ReadLines(Path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == ';')
                    continue;
                if (line[0] == '[' && line[^1] == ']')
                {
                    current = line[1..^1].Trim();
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq <= 0 || current != section || line[..eq].Trim() != key)
                    continue;
                string value = line[(eq + 1)..].Trim().ToLowerInvariant();
                return value is "true" or "1" || (value is not ("false" or "0") && fallback);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"STS2 COMPAT: {Path} unreadable: {ex.Message}");
        }
        return fallback;
    }
}
