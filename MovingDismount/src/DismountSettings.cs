using System;
using System.Globalization;
using System.IO;
using TaleWorlds.Library;

namespace MovingDismount;

/// <summary>Values from Modules/MovingDismount/settings.txt, read when a mission starts. Missing keys use the default.</summary>
internal sealed class DismountSettings
{
    public bool Animations = true;
    public float RollSpeed = 7f;
    public float TumbleSpeed = 9.5f;
    public bool Debug;

    public static DismountSettings Current { get; private set; } = new();

    public static string Folder => System.IO.Path.Combine(BasePath.Name, "Modules", "MovingDismount");

    public static void Reload()
    {
        DismountSettings settings = new();
        try
        {
            string path = System.IO.Path.Combine(Folder, "settings.txt");
            if (File.Exists(path))
            {
                foreach (string raw in File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    int eq = line.IndexOf('=');
                    if (line.StartsWith("#") || eq <= 0)
                    {
                        continue;
                    }

                    string value = line.Substring(eq + 1).Trim();
                    switch (line.Substring(0, eq).Trim().ToLowerInvariant())
                    {
                        case "animations": settings.Animations = value == "1"; break;
                        case "roll_speed": settings.RollSpeed = Number(value, settings.RollSpeed); break;
                        case "tumble_speed": settings.TumbleSpeed = Number(value, settings.TumbleSpeed); break;
                        case "debug": settings.Debug = value == "1"; break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            DismountLog.Error("settings", ex);
        }

        Current = settings;
    }

    private static float Number(string value, float fallback) =>
        float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) && number >= 0f
            ? number
            : fallback;
}

/// <summary>debug.txt in the module folder: errors always, details only with debug=1.</summary>
internal static class DismountLog
{
    public static void Debug(string text)
    {
        if (DismountSettings.Current.Debug)
        {
            Write(text);
        }
    }

    public static void Error(string where, Exception ex) => Write($"ERROR in {where}: {ex}");

    private static void Write(string text)
    {
        try
        {
            File.AppendAllText(
                System.IO.Path.Combine(DismountSettings.Folder, "debug.txt"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // A read-only module folder must not break the mission.
        }
    }
}
