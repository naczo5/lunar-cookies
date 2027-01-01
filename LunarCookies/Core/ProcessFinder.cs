using System.Diagnostics;

namespace LunarCookies.Core;

/// <summary>
/// Finds a Minecraft JVM without ever falling back to an unrelated Java window.
/// Check the JVM executable and Minecraft window title or installation path separately.
/// </summary>
public static class ProcessFinder
{
    private static readonly string[] StrongTitleKeywords =
    {
        "minecraft", "lunar client"
    };

    private static readonly string[] StrongPathKeywords =
    {
        ".lunarclient", "lunarclient", ".minecraft", "minecraft"
    };

    public static IReadOnlyList<Process> FindMinecraftProcesses()
    {
        return Process.GetProcesses()
            .Where(IsJavaProcess)
            .Select(p => new { Proc = p, Score = Score(p) })
            .Where(x => x.Score >= 100)
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => SafeStartTime(x.Proc))
            .Select(x => x.Proc)
            .ToList();
    }

    public static Process? FindMinecraftProcess()
    {
        IReadOnlyList<Process> matches = FindMinecraftProcesses();
        return matches.Count == 1 ? matches[0] : null;
    }

    // Kept for source compatibility with older callers.
    public static Process? FindLunarProcess() => FindMinecraftProcess();

    private static bool IsJavaProcess(Process p)
    {
        try
        {
            return IsJavaExecutable(p.ProcessName);
        }
        catch
        {
            return false;
        }
    }

    // OneLauncher uses the legacygl copies on older Intel GPUs. Keep the
    // normal Minecraft title/path checks and exclude the native launcher.
    internal static bool IsJavaExecutable(string name) =>
        name.Equals("javaw", StringComparison.OrdinalIgnoreCase)
        || name.Equals("java", StringComparison.OrdinalIgnoreCase)
        || name.Equals("javaw-legacygl", StringComparison.OrdinalIgnoreCase)
        || name.Equals("java-legacygl", StringComparison.OrdinalIgnoreCase);

    internal static bool IsGameTitle(string title)
    {
        if (StrongTitleKeywords.Any(keyword => title.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
            return true;

        // PolyPlus omits the Minecraft suffix when the game version is unavailable.
        const string prefix = "OneClient ";
        return title.Equals("OneClient", StringComparison.OrdinalIgnoreCase)
            || (title.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && Version.TryParse(title.AsSpan(prefix.Length), out _));
    }

    private static int Score(Process p)
    {
        int score = 0;
        try { if (IsGameTitle(p.MainWindowTitle)) score += 100; } catch { /* process may exit */ }

        try
        {
            string? path = p.MainModule?.FileName;
            if (!string.IsNullOrWhiteSpace(path))
            {
                foreach (string keyword in StrongPathKeywords)
                {
                    if (path.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                        score += 100;
                }
            }
        }
        catch
        {
            // Access to a higher-integrity process is expected to fail. A
            // Minecraft/Lunar window title remains a safe positive signal.
        }

        try
        {
            if (p.MainWindowHandle != IntPtr.Zero && score > 0)
                score += 10;
        }
        catch { /* process may exit */ }

        return score;
    }

    private static DateTime SafeStartTime(Process process)
    {
        try { return process.StartTime; }
        catch { return DateTime.MinValue; }
    }

    public static string Describe(Process? p)
    {
        if (p == null) return "none";
        string title = "";
        try { title = p.MainWindowTitle; } catch { /* process may exit */ }
        return $"PID {p.Id} ({p.ProcessName}) '{title}'";
    }
}
