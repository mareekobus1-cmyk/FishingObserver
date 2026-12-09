using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed class KeyTimingPreview : Form
{
    private readonly CheckBox enabled = new CheckBox { Text = "Enable timing simulation", AutoSize = true };
    private readonly NumericUpDown minimum = new NumericUpDown();
    private readonly NumericUpDown maximum = new NumericUpDown();
    private readonly Button sample = new Button { Text = "Generate samples", AutoSize = true };
    private readonly ListView samples = new ListView {
        View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, AccessibleName = "Simulated keypress samples"
    };
    private readonly Random random = new Random();

    internal KeyTimingPreview() : this(null) { }

    internal KeyTimingPreview(Func<bool> confirmLocalUse)
    {
        Text = "Keypress timing preview";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(460, 342);
        MinimumSize = new Size(448, 340);
        ShowInTaskbar = false;
        var layout = new TableLayoutPanel {
            ColumnCount = 1, RowCount = 6, Dock = DockStyle.Fill, Padding = new Padding(10)
        };
        for (int i = 0; i < 5; i++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(layout);
        layout.Controls.Add(enabled, 0, 0);
        var warning = new Label {
            Text = "Local simulation only. The values below are examples. Each sample starts at zero and sends no key.",
            AutoSize = true, Dock = DockStyle.Fill, ForeColor = SystemColors.HotTrack, MaximumSize = new Size(420, 0)
        };
        layout.Controls.Add(warning, 0, 1);
        layout.Controls.Add(DurationRow("Minimum hold (ms)", minimum), 0, 2);
        layout.Controls.Add(DurationRow("Maximum hold (ms)", maximum), 0, 3);
        layout.Controls.Add(sample, 0, 4);
        samples.Columns.Add("Sample", 62);
        samples.Columns.Add("Key down (ms)", 99);
        samples.Columns.Add("Key up (ms)", 96);
        samples.Columns.Add("Held (ms)", 82);
        layout.Controls.Add(samples, 0, 5);

        minimum.ValueChanged += delegate {
            if (minimum.Value > maximum.Value) maximum.Value = minimum.Value;
            samples.Items.Clear();
        };
        maximum.ValueChanged += delegate {
            if (maximum.Value < minimum.Value) minimum.Value = maximum.Value;
            samples.Items.Clear();
        };
        enabled.CheckedChanged += delegate {
            if (enabled.Checked && !(confirmLocalUse ?? ConfirmLocalUse)()) {
                enabled.Checked = false;
                return;
            }
            minimum.Enabled = maximum.Enabled = sample.Enabled = enabled.Checked;
            samples.Items.Clear();
        };
        minimum.Enabled = maximum.Enabled = sample.Enabled = false;
        sample.Click += delegate { GenerateSamples(); };
    }

    private bool ConfirmLocalUse()
    {
        return MessageBox.Show(this, "For local testing only. This preview displays simulated key holds on screen. Enable it?",
            "Local timing simulation", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2) == DialogResult.OK;
    }

    private static Control DurationRow(string label, NumericUpDown value)
    {
        value.Minimum = 0;
        value.Maximum = 60000;
        value.Width = 82;
        value.AccessibleName = label;
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        row.Controls.Add(new Label { Text = label, Width = 120, Anchor = AnchorStyles.Left });
        row.Controls.Add(value);
        return row;
    }

    private void GenerateSamples()
    {
        samples.Items.Clear();
        if (!enabled.Checked) return;
        for (int i = 1; i <= 5; i++) {
            int held = random.Next((int)minimum.Value, (int)maximum.Value + 1);
            samples.Items.Add(new ListViewItem(new string[] { i.ToString(), "0", held.ToString(), held.ToString() }));
        }
    }
}
