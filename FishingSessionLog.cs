using System;
using System.IO;

internal sealed class FishingSessionLog : IDisposable
{
    private readonly StreamWriter writer;

    internal FishingSessionLog(string directory)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, DateTime.UtcNow.ToString("yyyy-MM-dd_HHmmss") + ".log");
        writer = new StreamWriter(path, false) { AutoFlush = true };
        writer.WriteLine("utc,event,detail");
        Write("session_start", "opened");
    }

    internal void Write(string evt, string detail)
    {
        if (writer == null) return;
        try { writer.WriteLine(DateTime.UtcNow.ToString("o") + "," + evt + "," + (detail ?? "").Replace(",", ";")); }
        catch { }
    }

    public void Dispose()
    {
        if (writer != null)
        {
            try { Write("session_end", "closed"); writer.Dispose(); } catch { }
        }
    }
}
