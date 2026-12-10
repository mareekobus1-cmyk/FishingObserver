using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

public sealed class FishingTestLog : IDisposable
{
    private const string TimesHeader = "start_utc,end_utc";
    private const string PrivateHeader = TimesHeader + ",mode";
    private const string ActionsHeader = "session_start_utc,action_utc,key,target_hold_ms,actual_hold_ms,reason";
    private readonly string directory;
    private readonly string leasePath;
    private FileStream lease;
    private string openRow;
    private DateTimeOffset started;

    public string PrivateLogPath { get; private set; }
    public string ActionsLogPath { get; private set; }
    public bool IsActive { get { return lease != null; } }

    public FishingTestLog(string directory)
    {
        this.directory = Path.GetFullPath(directory);
        PrivateLogPath = Path.Combine(this.directory, "session-key.csv");
        ActionsLogPath = Path.Combine(this.directory, "session-actions.csv");
        leasePath = Path.Combine(this.directory, "session.lock");
    }

    public void Start(bool automatic, DateTimeOffset now)
    {
        if (IsActive) throw new InvalidOperationException("A test session is already running.");
        Directory.CreateDirectory(directory);
        // Windows releases the lease on process exit, including an unexpected exit.
        FileStream newLease = new FileStream(leasePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try {
            List<string> rows = ReadPrivateRows();
            string row = Timestamp(now) + ",," + (automatic ? "automatic" : "manual");
            rows.Add(row);
            WriteCsv(PrivateLogPath, PrivateHeader, rows);
            started = now;
            openRow = row;
            lease = newLease;
        } catch {
            newLease.Dispose();
            throw;
        }
    }

    public void Stop(DateTimeOffset now)
    {
        if (!IsActive) return;
        if (now < started) throw new InvalidOperationException("The stop time precedes the start. Check the system clock.");
        List<string> rows = ReadPrivateRows();
        int last = rows.Count - 1;
        if (last < 0 || rows[last] != openRow)
            throw new InvalidDataException("The active session has changed in the private log.");
        rows[last] = openRow.Replace(",,", "," + Timestamp(now) + ",");
        WriteCsv(PrivateLogPath, PrivateHeader, rows);
        Dispose();
    }

    public void ExportTimes(string path)
    {
        string destination = Path.GetFullPath(path);
        if (String.Equals(destination, PrivateLogPath, StringComparison.OrdinalIgnoreCase)
            || String.Equals(destination, leasePath, StringComparison.OrdinalIgnoreCase) || ContainsPrivateHeader(destination))
            throw new IOException("Choose a different file for the times-only export.");

        List<string> completed = new List<string>();
        foreach (string row in ReadPrivateRows()) {
            string[] fields = row.Split(',');
            if (fields[1].Length > 0) completed.Add(fields[0] + "," + fields[1]);
        }
        // Every stored timestamp has the same UTC format and fractional precision.
        completed.Sort(StringComparer.Ordinal);
        WriteCsv(destination, TimesHeader, completed);
    }

    public void RecordAction(DateTimeOffset now, string key, int targetHoldMs, int actualHoldMs, string reason)
    {
        if (!IsActive) return;
        if (targetHoldMs < 0 || actualHoldMs < 0) throw new ArgumentOutOfRangeException("holdMs");
        Directory.CreateDirectory(directory);
        bool writeHeader = !File.Exists(ActionsLogPath) || new FileInfo(ActionsLogPath).Length == 0;
        using (FileStream file = new FileStream(ActionsLogPath, FileMode.Append, FileAccess.Write, FileShare.Read))
        using (StreamWriter writer = new StreamWriter(file, new UTF8Encoding(false))) {
            if (writeHeader) writer.WriteLine(ActionsHeader);
            writer.WriteLine(Csv(Timestamp(started)) + "," + Csv(Timestamp(now)) + "," + Csv(key)
                + "," + targetHoldMs.ToString(CultureInfo.InvariantCulture)
                + "," + actualHoldMs.ToString(CultureInfo.InvariantCulture) + "," + Csv(reason));
        }
    }

    public void ExportActions(string path)
    {
        string destination = Path.GetFullPath(path);
        if (String.Equals(destination, PrivateLogPath, StringComparison.OrdinalIgnoreCase)
            || String.Equals(destination, ActionsLogPath, StringComparison.OrdinalIgnoreCase)
            || String.Equals(destination, leasePath, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a different file for the keypress export.");
        List<string> rows = new List<string>();
        if (File.Exists(ActionsLogPath)) {
            using (FileStream file = new FileStream(ActionsLogPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            using (StreamReader reader = new StreamReader(file, Encoding.UTF8)) {
                if (reader.ReadLine() != ActionsHeader) throw new InvalidDataException("Unexpected keypress log header.");
                string row;
                while ((row = reader.ReadLine()) != null) rows.Add(row);
            }
        }
        WriteCsv(destination, ActionsHeader, rows);
    }

    public string ExportAll(DateTimeOffset now, string hardwareLogPath)
    {
        string stamp = now.UtcDateTime.ToString("yyyy-MM-dd_HHmmssfff", CultureInfo.InvariantCulture);
        string timesPath = Path.Combine(directory, "session-times-" + stamp + ".csv");
        string actionsPath = Path.Combine(directory, "session-actions-" + stamp + ".csv");
        ExportTimes(timesPath);
        ExportActions(actionsPath);
        string paths = timesPath + Environment.NewLine + actionsPath;
        if (!String.IsNullOrEmpty(hardwareLogPath) && File.Exists(hardwareLogPath))
        {
            string hardwarePath = Path.Combine(directory, "session-hardware-" + stamp + ".log");
            File.Copy(hardwareLogPath, hardwarePath, false);
            paths += Environment.NewLine + hardwarePath;
        }
        return paths;
    }

    // Also guard an existing private key reached through an alternate Windows path.
    private static bool ContainsPrivateHeader(string path)
    {
        if (!File.Exists(path)) return false;
        using (FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        using (StreamReader reader = new StreamReader(file, Encoding.UTF8)) {
            char[] prefix = new char[PrivateHeader.Length];
            return reader.ReadBlock(prefix, 0, prefix.Length) == prefix.Length && new String(prefix) == PrivateHeader;
        }
    }

    private static string Csv(string value)
    {
        if (value == null) return "";
        return value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0
            ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }

    private List<string> ReadPrivateRows()
    {
        List<string> rows = new List<string>();
        FileStream file;
        try {
            file = new FileStream(PrivateLogPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        } catch (FileNotFoundException) {
            return rows;
        } catch (DirectoryNotFoundException) {
            return rows;
        }
        using (file)
        using (StreamReader reader = new StreamReader(file, Encoding.UTF8)) {
            if (reader.ReadLine() != PrivateHeader) throw new InvalidDataException("Unexpected private session log header.");
            string row;
            while ((row = reader.ReadLine()) != null) {
                string[] fields = row.Split(',');
                if (fields.Length != 3 || !IsTimestamp(fields[0]) || (fields[1].Length > 0 && !IsTimestamp(fields[1]))
                    || (fields[2] != "manual" && fields[2] != "automatic"))
                    throw new InvalidDataException("Invalid entry in the private session log.");
                rows.Add(row);
            }
        }
        return rows;
    }

    private static string Timestamp(DateTimeOffset time)
    {
        return time.UtcDateTime.ToString("o", CultureInfo.InvariantCulture);
    }

    private static bool IsTimestamp(string value)
    {
        DateTime time;
        return DateTime.TryParseExact(value, "o", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out time)
            && time.Kind == DateTimeKind.Utc;
    }

    private static void WriteCsv(string destination, string header, List<string> rows)
    {
        string temp = Path.Combine(Path.GetDirectoryName(destination), Guid.NewGuid().ToString("N") + ".tmp");
        try {
            using (FileStream file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (StreamWriter writer = new StreamWriter(file, new UTF8Encoding(false))) {
                writer.WriteLine(header);
                foreach (string row in rows) writer.WriteLine(row);
                writer.Flush();
                file.Flush(true);
            }
            if (File.Exists(destination)) File.Replace(temp, destination, null);
            else File.Move(temp, destination);
        } finally {
            File.Delete(temp);
        }
    }

    public void Dispose()
    {
        if (lease == null) return;
        lease.Dispose();
        lease = null;
        openRow = null;
    }
}
