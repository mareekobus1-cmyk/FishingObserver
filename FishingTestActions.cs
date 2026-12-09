using System;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

internal sealed class FishingTestActions
{
    private readonly Form owner;
    private readonly FishingTestLog testLog;
    private readonly FishingKeypressHistory keypressHistory;
    private readonly Action<string> setStatus;
    private readonly Label counts;
    private readonly Button historyButton;

    public FishingTestActions(Form owner, FishingTestLog testLog, FishingKeypressHistory keypressHistory,
        Action<string> setStatus, Label counts, Button historyButton)
    {
        this.owner = owner;
        this.testLog = testLog;
        this.keypressHistory = keypressHistory;
        this.setStatus = setStatus;
        this.counts = counts;
        this.historyButton = historyButton;
    }

    public void ExportTimingStatistics()
    {
        int minimum;
        int maximum;
        double average;
        double standardDeviation;
        if (!keypressHistory.TryGetStatistics(out minimum, out maximum, out average, out standardDeviation))
        {
            setStatus("There are no measured keypresses to export yet.");
            return;
        }
        using (var dialog = new SaveFileDialog
        {
            Title = "Export keypress timing statistics (UTC)",
            Filter = "CSV files (*.csv)|*.csv",
            FileName = "keypress-statistics.csv",
            DefaultExt = "csv"
        })
        {
            if (dialog.ShowDialog(owner) != DialogResult.OK) return;
            try
            {
                using (StreamWriter writer = new StreamWriter(dialog.FileName, false, new System.Text.UTF8Encoding(false)))
                {
                    writer.WriteLine("keypress_count,min_actual_hold_ms,max_actual_hold_ms,average_actual_hold_ms,standard_deviation_ms");
                    writer.WriteLine(keypressHistory.Count.ToString(CultureInfo.InvariantCulture) + ","
                        + minimum.ToString(CultureInfo.InvariantCulture) + ","
                        + maximum.ToString(CultureInfo.InvariantCulture) + ","
                        + average.ToString("0.00", CultureInfo.InvariantCulture) + ","
                        + standardDeviation.ToString("0.00", CultureInfo.InvariantCulture));
                }
                setStatus("Exported keypress timing statistics.");
            }
            catch (Exception ex) { setStatus("Could not export timing statistics. " + ex.Message); }
        }
    }

    public void ReplayKeypresses()
    {
        using (var dialog = new OpenFileDialog
        {
            Title = "Choose a Fishing Observer keypress export",
            Filter = "CSV files (*.csv)|*.csv",
            CheckFileExists = true,
            Multiselect = false
        })
        {
            if (dialog.ShowDialog(owner) != DialogResult.OK) return;
            try
            {
                var records = FishingReplayRecord.Load(dialog.FileName);
                keypressHistory.LoadReplay(records);
                historyButton.Enabled = true;
                counts.Text = "Replayed keypresses  " + keypressHistory.AutomatedKeypresses
                    + "     ·     Average hold  " + (keypressHistory.TotalHoldMs / (double)keypressHistory.AutomatedKeypresses).ToString("0") + " ms";
                setStatus("Replay complete.");
            }
            catch (Exception ex) { setStatus("Could not replay keypresses. " + ex.Message); }
        }
    }

    public void ExportKeypresses()
    {
        using (var dialog = new SaveFileDialog
        {
            Title = "Export automated keypresses (UTC)",
            Filter = "CSV files (*.csv)|*.csv",
            FileName = "session-keypresses.csv",
            DefaultExt = "csv"
        })
        {
            if (dialog.ShowDialog(owner) != DialogResult.OK) return;
            try
            {
                testLog.ExportActions(dialog.FileName);
                setStatus("Exported automated keypresses with target and actual hold durations.");
            }
            catch (Exception ex) { setStatus("Could not export keypresses. " + ex.Message); }
        }
    }
}
