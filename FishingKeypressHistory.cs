using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Forms;

internal sealed class FishingKeypressHistory
{
    private readonly Queue<string> entries = new Queue<string>();
    private readonly List<int> holdSamples = new List<int>();

    public string LastEntry { get; private set; }
    public Keys LastKey { get; private set; }
    public int LastTargetHoldMs { get; private set; }
    public int LastActualHoldMs { get; private set; }
    public int AutomatedKeypresses { get; private set; }
    public long TotalHoldMs { get; private set; }
    public int Count { get { return holdSamples.Count; } }

    public void Clear()
    {
        entries.Clear();
        holdSamples.Clear();
        LastEntry = null;
        LastKey = Keys.None;
        LastTargetHoldMs = 0;
        LastActualHoldMs = 0;
        AutomatedKeypresses = 0;
        TotalHoldMs = 0;
    }

    public void Record(DateTimeOffset actionUtc, DateTimeOffset sessionStartUtc, Keys key,
        int targetHoldMs, int actualHoldMs, string mode, string reason)
    {
        RecordMeasurement(key, targetHoldMs, actualHoldMs);

        string elapsed = (actionUtc - sessionStartUtc).TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture);
        string keyName = new KeysConverter().ConvertToString(key);
        AddEntry(elapsed + " s    " + keyName + " held " + actualHoldMs
            + " ms (target " + targetHoldMs + " ms) [" + mode + "]    " + reason);
    }

    public void RecordMeasurement(Keys key, int targetHoldMs, int actualHoldMs)
    {
        LastKey = key;
        LastTargetHoldMs = targetHoldMs;
        LastActualHoldMs = actualHoldMs;
        AutomatedKeypresses++;
        TotalHoldMs += actualHoldMs;
        holdSamples.Add(actualHoldMs);
    }

    public void AddEntry(string value)
    {
        LastEntry = value;
        if (entries.Count == 12) entries.Dequeue();
        entries.Enqueue(LastEntry);
    }

    public void LoadReplay(IList<FishingReplayRecord> records)
    {
        if (records == null || records.Count == 0) throw new ArgumentException("The replay contains no records.", "records");
        Clear();
        DateTimeOffset firstAction = records[0].ActionUtc;
        foreach (FishingReplayRecord record in records)
            Record(record.ActionUtc, firstAction, record.Key, record.TargetHoldMs, record.ActualHoldMs, record.Mode, record.Reason);
    }

    public string[] GetEntries()
    {
        return entries.ToArray();
    }

    public bool TryGetStatistics(out int minimum, out int maximum, out double average, out double standardDeviation)
    {
        minimum = maximum = 0;
        average = standardDeviation = 0;
        if (holdSamples.Count == 0) return false;

        minimum = maximum = holdSamples[0];
        double total = 0;
        foreach (int sample in holdSamples)
        {
            minimum = Math.Min(minimum, sample);
            maximum = Math.Max(maximum, sample);
            total += sample;
        }
        average = total / holdSamples.Count;
        double variance = 0;
        foreach (int sample in holdSamples)
        {
            double difference = sample - average;
            variance += difference * difference;
        }
        standardDeviation = Math.Sqrt(variance / holdSamples.Count);
        return true;
    }
}
