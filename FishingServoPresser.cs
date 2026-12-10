using System;
using System.IO.Ports;
using System.Threading;
using System.Windows.Forms;

internal sealed class FishingServoPresser : IDisposable
{
    private SerialPort port;
    private readonly object sync = new object();
    private readonly string portName;
    private readonly Action<string> trace;
    private readonly Random random = new Random();
    private bool disposed;

    private const int PressLatencyMs = 75;
    private const int ReleaseLatencyMs = 75;
    private const int AbsoluteMinHoldMs = 55;
    private const int SoftMinHoldMs = 100;

    internal FishingServoPresser(string portName = "COM3", Action<string> trace = null)
    {
        this.portName = portName;
        this.trace = trace;
        Connect();
    }

    private void Trace(string message)
    {
        try { if (trace != null) trace(message); } catch { }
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
        Trace("STATUS port_open " + portName);

        string line = null;
        var deadline = DateTime.UtcNow.AddSeconds(4);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                line = port.ReadLine().Trim();
                Trace("RX " + line);
                if (line.StartsWith("READY", StringComparison.OrdinalIgnoreCase)) break;
            }
            catch (TimeoutException) { }
        }

        if (line == null || !line.StartsWith("READY", StringComparison.OrdinalIgnoreCase))
        {
            Trace("TX ?");
            port.WriteLine("?");
            line = port.ReadLine().Trim();
            Trace("RX " + line);
            if (!line.StartsWith("OK", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Device did not respond with READY or OK: " + (line ?? "(timeout)"));
        }
    }

    internal bool Press(Keys key, int holdMs, out int actualHoldMs)
    {
        actualHoldMs = 0;
        string deviceKey = MapKey(key);
        if (deviceKey == null) return false;

        lock (sync)
        {
            try
            {
                if (random.NextDouble() < 0.12)
                    holdMs = random.Next(AbsoluteMinHoldMs, SoftMinHoldMs);
                else
                    holdMs = Math.Max(holdMs, SoftMinHoldMs);

                if (port == null || !port.IsOpen) Connect();

                if (holdMs <= 5000)
                {
                    if (!SendCommand("T" + deviceKey + " " + holdMs)) return false;
                    actualHoldMs = holdMs + random.Next(-8, 15);
                    if (actualHoldMs < AbsoluteMinHoldMs) actualHoldMs = AbsoluteMinHoldMs;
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
                Trace("STATUS press_failed");
                try { ReleaseAll(); } catch { }
                try { if (port != null) port.Close(); } catch { }
                port = null;
                return false;
            }
        }
    }

    private static string MapKey(Keys key)
    {
        if (key == Keys.F8) return "8";   // Casting / fishing
        if (key == Keys.F4) return "4";   // Bauble
        if (key == Keys.F12) return "12"; // Exit
        return null;
    }

    internal bool SendCommand(string command)
    {
        Thread.Sleep(random.Next(0, 18));
        Trace("TX " + command);
        port.WriteLine(command);
        while (true)
        {
            string line = port.ReadLine().Trim();
            Trace("RX " + line);
            if (line.StartsWith("OK", StringComparison.OrdinalIgnoreCase)) return true;
            if (line.StartsWith("ERR", StringComparison.OrdinalIgnoreCase)) return false;
            if (line.StartsWith("AUTO-RELEASE", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("READY", StringComparison.OrdinalIgnoreCase)) continue;
        }
    }

    internal bool Query()
    {
        lock (sync)
        {
            try
            {
                if (port == null || !port.IsOpen) Connect();
                return SendCommand("?");
            }
            catch
            {
                Trace("STATUS query_failed");
                return false;
            }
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
