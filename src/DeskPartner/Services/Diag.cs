using System.IO;
using System.Text;

namespace DeskPartner.Services;

/// <summary>
/// Opt-in frame diagnostics. Enabled only when DESKPARTNER_DIAG=1 so shipping
/// builds never touch the disk in the capture loop.
/// </summary>
public static class Diag
{
    private static readonly bool On = Environment.GetEnvironmentVariable("DESKPARTNER_DIAG") == "1";
    private static readonly string LogPath =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "deskpartner-diag.log");
    private static readonly object Sync = new();
    private static int _ticks;
    private static int _loops;
    private static int _sleeps;

    public static bool Enabled => On;

    public static void Tick(string tag, string detail)
    {
        if (!On) return;
        // Every 30th frame keeps the file readable over a minute of streaming.
        if (Interlocked.Increment(ref _ticks) % 30 != 0) return;
        Write(tag, detail);
    }

    public static void Count(string tag, string detail)
    {
        if (!On) return;
        bool due = tag switch
        {
            "loop" => Interlocked.Increment(ref _loops) % 60 == 0,
            "sleep" => Interlocked.Increment(ref _sleeps) % 60 == 0,
            _ => false
        };
        if (due) Write(tag, detail);
    }

    public static void Note(string tag, string detail)
    {
        if (!On) return;
        Write(tag, detail);
    }

    private static void Write(string tag, string detail)
    {
        try
        {
            lock (Sync)
                File.AppendAllText(LogPath, $"{DateTime.UtcNow:HH:mm:ss.fff} {tag} {detail}\n", Encoding.UTF8);
        }
        catch { }
    }
}
