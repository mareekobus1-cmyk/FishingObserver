using System;
using System.Windows.Forms;

internal sealed class FishingObserverView
{
    private readonly TableLayoutPanel settings;
    private readonly FlowLayoutPanel soundActions;

    internal FishingObserverView(TableLayoutPanel settings, FlowLayoutPanel soundActions)
    {
        this.settings = settings ?? throw new ArgumentNullException("settings");
        this.soundActions = soundActions ?? throw new ArgumentNullException("soundActions");
    }

    internal void AddTimerField(NumericUpDown field, string name, decimal minimum, decimal maximum,
        decimal value, int column, int row)
    {
        field.AccessibleName = name;
        field.Minimum = minimum;
        field.Maximum = maximum;
        field.DecimalPlaces = 1;
        field.Increment = 0.5M;
        field.Value = value;
        field.Width = 85;
        settings.Controls.Add(field, column, row);
    }

    internal void AddDelayRange(int row, string label, NumericUpDown low, NumericUpDown high,
        decimal limitLow, decimal limitHigh, decimal initialLow, decimal initialHigh, decimal step, int precision)
    {
        settings.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
        foreach (NumericUpDown field in new[] { low, high })
        {
            field.DecimalPlaces = precision;
            field.Increment = step;
            field.Minimum = limitLow;
            field.Maximum = limitHigh;
            field.Width = 85;
        }
        low.Value = initialLow;
        high.Value = initialHigh;
        low.AccessibleName = label + " minimum";
        high.AccessibleName = label + " maximum";
        low.ValueChanged += delegate { if (low.Value > high.Value) high.Value = low.Value; };
        high.ValueChanged += delegate { if (high.Value < low.Value) low.Value = high.Value; };
        settings.Controls.Add(low, 1, row);
        settings.Controls.Add(high, 2, row);
    }

    internal void AddSoundAction(string label, Action action)
    {
        var button = new Button { Text = label, AutoSize = true };
        button.Click += delegate { action(); };
        soundActions.Controls.Add(button);
    }
}
