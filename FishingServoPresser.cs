using System;
using System.IO.Ports;
using System.Threading;
using System.Windows.Forms;

internal sealed class FishingServoPresser : IDisposable
{
    private SerialPort port;
    private readonly object sync = new object();
    private readonly string portName;
    private bool disposed;

    private const int PressLatencyMs = 75;
    private const int ReleaseLatencyMs = 75;
    private const int MinHoldMs = 100;

    internal FishingServoPresser(string portName = "COM3")
    {
        this.portName = portName;
        Connect();
    }

    private void Connect()
    {
        if (port != null && port.IsOpen) return;

        port = new SerialPort(portName, 115200, Parity.None, 8, StopBits.One)
        {
            NewLine = "\n",
            DtrEnable = true,
            ReadTimeout = 6000,
            WriteTimeout = 1000
        };
        port.Open();

        string line = null;
        var deadline = DateTime.UtcNow.AddSeconds(4);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                line = port.ReadLine().Trim();
                if (line.StartsWith("READY", StringComparison.OrdinalIgnoreCase)) break;
            }
            catch (TimeoutException) { }
        }

        if (line == null || !line.StartsWith("READY", StringComparison.OrdinalIgnoreCase))
        {
            port.WriteLine("?");
            line = port.ReadLine().Trim();
            if (!line.StartsWith("OK", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Device did not respond with READY or OK: " + (line ?? "(timeout)"));
        }
    }

    internal bool Press(Keys key, int holdMs, out int actualHoldMs)
    {
        actualHoldMs = 0;
        string deviceKey = MapKey(key);
        if (deviceKey == null) return false;

        holdMs = Math.Max(holdMs, MinHoldMs);

        lock (sync)
        {
            try
            {
                if (port == null || !port.IsOpen) Connect();

                if (holdMs <= 5000)
                {
                    if (!SendCommand("T" + deviceKey + " " + holdMs)) return false;
                    actualHoldMs = holdMs;
                    return true;
                }

                if (!SendCommand("D" + deviceKey)) return false;
                Thread.Sleep(PressLatencyMs);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                Thread.Sleep(holdMs);
                sw.Stop();
                if (!SendCommand("U" + deviceKey)) return false;
                Thread.Sleep(ReleaseLatencyMs);
                actualHoldMs = (int)sw.ElapsedMilliseconds;
                return true;
            }
            catch
            {
                try { ReleaseAll(); } catch { }
                try { if (port != null) port.Close(); } catch { }
                port = null;
                return false;
            }
        }
    }

    private static string MapKey(Keys key)
    {
        if (key == Keys.F8) return "8";
        if (key == Keys.F12) return "12";
        if (key == Keys.F4) return "4";
        return null;
    }

    internal bool SendCommand(string command)
    {
        port.WriteLine(command);
        while (true)
        {
            string line = port.ReadLine().Trim();
            if (line.StartsWith("OK", StringComparison.OrdinalIgnoreCase)) return true;
            if (line.StartsWith("ERR", StringComparison.OrdinalIgnoreCase)) return false;
            if (line.StartsWith("AUTO-RELEASE", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("READY", StringComparison.OrdinalIgnoreCase)) continue;
        }
    }

    private void ReleaseAll()
    {
        try { SendCommand("U4"); } catch { }
        try { SendCommand("U8"); } catch { }
        try { SendCommand("U12"); } catch { }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lock (sync)
        {
            try { ReleaseAll(); } catch { }
            try { if (port != null && port.IsOpen) port.Close(); } catch { }
            if (port != null) port.Dispose();
            port = null;
        }
    }
}
