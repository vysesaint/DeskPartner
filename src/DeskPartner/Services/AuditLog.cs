using System.IO;
using System.Text.Json;

namespace DeskPartner.Services;

public static class AuditLog
{
    private static readonly object Sync = new();

    public static void Write(string evt, string detail, string actor = "local")
    {
        try
        {
            AppPaths.Ensure();
            var line = JsonSerializer.Serialize(new
            {
                ts = DateTimeOffset.Now.ToString("o"),
                evt,
                actor,
                detail
            });
            lock (Sync) File.AppendAllText(AppPaths.AuditFile, line + Environment.NewLine);
        }
        catch { }
    }

    public static string ReadAll()
    {
        try { return File.Exists(AppPaths.AuditFile) ? File.ReadAllText(AppPaths.AuditFile) : ""; }
        catch { return ""; }
    }
}
