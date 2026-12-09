using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

internal sealed class FishingReplayRecord
{
    public DateTimeOffset SessionStartUtc { get; private set; }
    public DateTimeOffset ActionUtc { get; private set; }
    public Keys Key { get; private set; }
    public int TargetHoldMs { get; private set; }
    public int ActualHoldMs { get; private set; }
    public string Mode { get; private set; }
    public string Reason { get; private set; }

    private FishingReplayRecord(DateTimeOffset sessionStartUtc, DateTimeOffset actionUtc, Keys key,
        int targetHoldMs, int actualHoldMs, string mode, string reason)
    {
        SessionStartUtc = sessionStartUtc;
        ActionUtc = actionUtc;
        Key = key;
        TargetHoldMs = targetHoldMs;
        ActualHoldMs = actualHoldMs;
        Mode = mode;
        Reason = reason;
    }

    public static List<FishingReplayRecord> Load(string path)
    {
        if (String.IsNullOrEmpty(path)) throw new ArgumentException("Choose a keypress CSV file.", "path");
        List<FishingReplayRecord> records = new List<FishingReplayRecord>();
        using (StreamReader reader = new StreamReader(path, Encoding.UTF8)) {
            if (reader.ReadLine() != "session_start_utc,action_utc,key,target_hold_ms,actual_hold_ms,reason")
                throw new InvalidDataException("This is not a Fishing Observer keypress export.");
            string line;
            int lineNumber = 1;
            while ((line = reader.ReadLine()) != null) {
                lineNumber++;
                if (line.Length == 0) continue;
                string[] fields = ParseCsv(line);
                if (fields.Length != 6) throw new InvalidDataException("Invalid keypress record on line " + lineNumber + ".");
                DateTimeOffset sessionStart = ParseTimestamp(fields[0], lineNumber);
                DateTimeOffset action = ParseTimestamp(fields[1], lineNumber);
                Keys key;
                try { key = (Keys)new KeysConverter().ConvertFromString(fields[2]); }
                catch { throw new InvalidDataException("Invalid key on line " + lineNumber + "."); }
                if (!FishingWindows.IsSupportedKey(key)) throw new InvalidDataException("Unsupported key on line " + lineNumber + ".");
                int target = ParseDuration(fields[3], lineNumber);
                int actual = ParseDuration(fields[4], lineNumber);
                string mode = "legacy";
                string reason = fields[5];
                if (reason.StartsWith("[sandbox] ", StringComparison.OrdinalIgnoreCase)) {
                    mode = "sandbox";
                    reason = reason.Substring(10);
                } else if (reason.StartsWith("[external] ", StringComparison.OrdinalIgnoreCase)) {
                    mode = "external";
                    reason = reason.Substring(11);
                }
                records.Add(new FishingReplayRecord(sessionStart, action, key, target, actual, mode, reason));
            }
        }
        if (records.Count == 0) throw new InvalidDataException("The keypress export contains no records.");
        records.Sort(delegate(FishingReplayRecord left, FishingReplayRecord right) { return left.ActionUtc.CompareTo(right.ActionUtc); });
        return records;
    }

    private static DateTimeOffset ParseTimestamp(string value, int lineNumber)
    {
        DateTimeOffset result;
        if (!DateTimeOffset.TryParseExact(value, "o", CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out result))
            throw new InvalidDataException("Invalid timestamp on line " + lineNumber + ".");
        return result;
    }

    private static int ParseDuration(string value, int lineNumber)
    {
        int result;
        if (!Int32.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result) || result < 0)
            throw new InvalidDataException("Invalid duration on line " + lineNumber + ".");
        return result;
    }

    private static string[] ParseCsv(string line)
    {
        List<string> fields = new List<string>();
        StringBuilder field = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++) {
            char current = line[i];
            if (quoted) {
                if (current == '"' && i + 1 < line.Length && line[i + 1] == '"') { field.Append('"'); i++; }
                else if (current == '"') quoted = false;
                else field.Append(current);
            } else if (current == ',') {
                fields.Add(field.ToString()); field.Length = 0;
            } else if (current == '"' && field.Length == 0) quoted = true;
            else field.Append(current);
        }
        if (quoted) throw new InvalidDataException("Unclosed quoted CSV field.");
        fields.Add(field.ToString());
        return fields.ToArray();
    }
}
