using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

internal sealed class FishingHardwareMonitorForm : Form
{
    private readonly Action queryDevice;
    private readonly TextBox transcript = new TextBox();
    private readonly List<string> entries = new List<string>();

    internal FishingHardwareMonitorForm(Action queryDevice)
    {
        this.queryDevice = queryDevice;
        Text = "Fishing hardware monitor";
        Width = 760;
        Height = 440;
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(520, 300);

        transcript.Multiline = true;
        transcript.ReadOnly = true;
        transcript.ScrollBars = ScrollBars.Both;
        transcript.WordWrap = false;
        transcript.Dock = DockStyle.Fill;
        transcript.Font = new Font(FontFamily.GenericMonospace, 9.0F);

        var query = new Button { Text = "Send ?", AutoSize = true };
        query.Click += delegate { if (this.queryDevice != null) this.queryDevice(); };
        var export = new Button { Text = "Export…", AutoSize = true };
        export.Click += delegate { Export(); };
        var clear = new Button { Text = "Clear", AutoSize = true };
        clear.Click += delegate { Clear(); };

        var actions = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Bottom,
            Padding = new Padding(6)
        };
        actions.Controls.Add(query);
        actions.Controls.Add(export);
        actions.Controls.Add(clear);

        Controls.Add(transcript);
        Controls.Add(actions);
    }

    internal void AppendTrace(string message)
    {
        try
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action<string>(AppendTrace), message);
                return;
            }
            string entry = DateTime.UtcNow.ToString("o") + " " + message;
            entries.Add(entry);
            transcript.AppendText(entry + Environment.NewLine);
        }
        catch { }
    }

    private void Clear()
    {
        entries.Clear();
        transcript.Clear();
    }

    private void Export()
    {
        using (var dialog = new SaveFileDialog
        {
            Title = "Export hardware protocol trace",
            Filter = "Log files (*.log)|*.log|Text files (*.txt)|*.txt|All files (*.*)|*.*",
            FileName = "fishing-hardware-trace.log",
            DefaultExt = "log"
        })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                File.WriteAllLines(dialog.FileName, entries, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not export the hardware trace. " + ex.Message,
                    "Hardware monitor", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
