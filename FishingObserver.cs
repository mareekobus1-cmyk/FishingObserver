using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

internal sealed class FishingObserver : Form
{
    private readonly Button keyButton = new Button();
    private readonly Button stopButton = new Button();
    private readonly Button learnButton = new Button();
    private readonly FlowLayoutPanel soundActions = new FlowLayoutPanel();
    private readonly ComboBox playbackOutput = new ComboBox();
    private readonly ComboBox cue = new ComboBox();
    private readonly ComboBox testMode = new ComboBox();
    private readonly FlowLayoutPanel testActions = new FlowLayoutPanel();
    private readonly FishingTestLog testLog;
    private readonly FishingTestActions testActionsController;
    private readonly FishingConfiguration configuration;
    private DateTimeOffset? pendingTestStop;
    private bool ManualTest { get { return testMode.SelectedIndex == 1; } }
    private readonly Label guide = new Label();
    private readonly TableLayoutPanel settings = new TableLayoutPanel();
    private readonly NumericUpDown recastDelay = new NumericUpDown();
    private readonly NumericUpDown recastMax = new NumericUpDown();
    private readonly NumericUpDown reactionDelay = new NumericUpDown();
    private readonly NumericUpDown reactionMax = new NumericUpDown();
    private readonly NumericUpDown skipPercent = new NumericUpDown();
    private readonly NumericUpDown recoveryAfter = new NumericUpDown();
    private readonly NumericUpDown recoverySpread = new NumericUpDown();
    private readonly NumericUpDown maxCastGap = new NumericUpDown();
    private readonly NumericUpDown keyHoldMin = new NumericUpDown();
    private readonly NumericUpDown keyHoldMax = new NumericUpDown();
    private readonly NumericUpDown timingJitter = new NumericUpDown();
    private readonly CheckBox retryWithoutBite = new CheckBox();
    private readonly CheckBox fixedSeed = new CheckBox();
    private readonly NumericUpDown seedValue = new NumericUpDown();
    private readonly CheckBox autoLure = new CheckBox();
    private readonly CheckBox exitEnabled = new CheckBox();
    private readonly DateTimePicker exitDuration = new DateTimePicker();
    private readonly NumericUpDown lureWait = new NumericUpDown();
    private Random random = new Random();
    private readonly FishingInputTiming inputTiming;
    private readonly FishingSessionController sessionController;
    private readonly FishingObserverView view;
    private readonly Label status = new Label();
    private readonly Label counts = new Label();
    private readonly FishingKeypressHistory keypressHistory = new FishingKeypressHistory();
    private readonly Button historyButton = new Button();
    private long sessionStart;
    private string nextReelReason;
    private readonly Timer timer = new Timer();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private bool recordingKey;
    private bool toggleRegistered;
    private Keys fishingKey = Keys.F8;
    private FishingCycle cycle;
    private FishingVision vision;
    private readonly FishingSoundController soundController;
    private FishingSound sound { get { return soundController.Sound; } }
    private bool castKeyReleased;
    private FishingPlayback playback;
    private FishingServoPresser servoPresser;
    private FishingHardwareMonitorForm hardwareMonitor;
    private bool learning;
    private bool testingSound, waitingForGame;
    private bool exitRequested;
    private bool exportOnStopRequested;
    private long lastCastSentAt;
    private bool hasCastSentAt;
    private const int CastInFlightMs = 800;
    private long focusDeadline, lastMatch;
    private int matches;
    private double testPeak;
    private readonly string referencePath;
    private bool SoundMode { get { return cue.SelectedIndex == 1; } }
    private IntPtr game;
    private Rectangle client;

    private long lastWaitMs;
    private long lastActionTime;
    private int residualTensionCasts;
    private int residualTensionBonus;
    private FishingSessionLog sessionLog;
    private long nextMouseJitterAt;



    [STAThread]
    private static void Main()
    {
        FishingWindows.EnableDpiAwareness();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new FishingObserver());
    }

    internal FishingObserver() : this(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Fishing Observer", "splash.pattern"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Fishing Observer", "Test sessions"), new FishingConfiguration())
    { }

    internal FishingObserver(string referencePath) : this(referencePath, Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fishing Observer", "Test sessions"),
        new FishingConfiguration())
    { }

    internal FishingObserver(string referencePath, string testLogDirectory)
        : this(referencePath, testLogDirectory, new FishingConfiguration())
    { }

    internal FishingObserver(string referencePath, string testLogDirectory, FishingConfiguration configuration)
    {
        this.referencePath = referencePath;
        this.configuration = configuration ?? throw new ArgumentNullException("configuration");
        inputTiming = new FishingInputTiming(configuration, delegate { return random; });
        sessionController = new FishingSessionController(configuration, delegate { return random; });
        view = new FishingObserverView(settings, soundActions);
        testLog = new FishingTestLog(testLogDirectory);
        testActionsController = new FishingTestActions(this, testLog, keypressHistory,
            SetStatus, counts, historyButton);
        soundController = new FishingSoundController(referencePath);
        Text = "Fishing Observer";
        Font = new Font("Segoe UI", 10);
        BackColor = Color.FromArgb(244, 248, 247);
        ForeColor = Color.FromArgb(20, 48, 49);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        var panel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(22, 18, 22, 16),
            Dock = DockStyle.Fill
        };
        Controls.Add(panel);
        var heading = new Label { Text = Text, AutoSize = true, Font = new Font(Font.FontFamily, 21, FontStyle.Bold) };
        panel.Controls.Add(heading);

        testActions.AutoSize = true;
        testActions.Margin = new Padding(0);
        testActions.Controls.Add(new Label { Text = "Test mode", AutoSize = true, Anchor = AnchorStyles.Left });
        testMode.DropDownStyle = ComboBoxStyle.DropDownList;
        testMode.AccessibleName = "Test mode";
        testMode.Width = 110;
        testMode.Items.AddRange(new object[] { "Off", "Manual", "Automatic" });
        testMode.SelectedIndex = 0;
        testActions.Controls.Add(testMode);

        fixedSeed.Text = "Fixed seed";
        fixedSeed.AutoSize = true;
        fixedSeed.AccessibleName = "Use a fixed random seed";
        fixedSeed.CheckedChanged += delegate {
            seedValue.Enabled = fixedSeed.Checked;
            UpdateGuide();
            ReadyStatus();
        };
        testActions.Controls.Add(fixedSeed);
        testActions.Controls.Add(new Label { Text = "Seed", AutoSize = true, Anchor = AnchorStyles.Left });
        seedValue.Minimum = 0M;
        seedValue.Maximum = Int32.MaxValue;
        seedValue.Value = 12345M;
        seedValue.ValueChanged += delegate { if (fixedSeed.Checked) UpdateGuide(); };
        seedValue.Width = 85;
        seedValue.Enabled = false;
        seedValue.AccessibleName = "Random seed";
        testActions.Controls.Add(seedValue);

        var export = new Button { Text = "Export times…", AutoSize = true };
        export.Click += delegate { ExportTestTimes(); };
        testActions.Controls.Add(export);
        var exportActions = new Button { Text = "Export keypresses…", AutoSize = true };
        exportActions.Click += delegate { testActionsController.ExportKeypresses(); };
        testActions.Controls.Add(exportActions);
        var exportStatistics = new Button { Text = "Export statistics…", AutoSize = true };
        exportStatistics.Click += delegate { testActionsController.ExportTimingStatistics(); };
        testActions.Controls.Add(exportStatistics);
        var replayActions = new Button { Text = "Replay keypresses…", AutoSize = true };
        replayActions.Click += delegate { testActionsController.ReplayKeypresses(); };
        testActions.Controls.Add(replayActions);
        var preview = new Button { Text = "Timing preview…", AutoSize = true };
        preview.Click += delegate { using (var dialog = new KeyTimingPreview()) dialog.ShowDialog(this); };
        testActions.Controls.Add(preview);
        panel.Controls.Add(testActions);
        var hardwareMonitorButton = new Button { Text = "Hardware monitor…", AutoSize = true };
        hardwareMonitorButton.Click += delegate { ShowHardwareMonitor(); };
        panel.Controls.Add(hardwareMonitorButton);

        guide.AutoSize = true;
        guide.MaximumSize = new Size(490, 0);
        guide.Margin = new Padding(3, 4, 3, 15);
        panel.Controls.Add(guide);

        settings.ColumnCount = 3;
        settings.RowCount = 17;
        settings.AutoSize = true;
        settings.Margin = new Padding(0);
        panel.Controls.Add(settings);
        settings.Controls.Add(new Label { Text = "Detect bites by", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        cue.DropDownStyle = ComboBoxStyle.DropDownList;
        cue.Items.AddRange(new object[] { "Bobber movement", "Splash sound" });
        cue.Width = 184;
        settings.Controls.Add(cue, 1, 0);
        settings.SetColumnSpan(cue, 2);
        settings.Controls.Add(new Label { Text = "Fishing key", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 5, 20, 5) }, 0, 1);
        keyButton.Text = "F8";
        keyButton.AutoSize = true;
        keyButton.MinimumSize = new Size(140, 30);
        keyButton.Click += delegate {
            recordingKey = true;
            keyButton.Text = "Press your key…";
            SetStatus("Press the single key bound to fishing. Esc cancels.");
        };
        settings.Controls.Add(keyButton, 1, 1);
        settings.SetColumnSpan(keyButton, 2);
        settings.Controls.Add(new Label { Text = "Min", AutoSize = true }, 1, 2);
        settings.Controls.Add(new Label { Text = "Max", AutoSize = true }, 2, 2);
        view.AddDelayRange(3, "Bite to reel (seconds)", reactionDelay, reactionMax, 0M, 2M, 0.25M, 0.50M, 0.05M, 2);
        view.AddDelayRange(4, "Reel to recast (seconds)", recastDelay, recastMax, 0.3M, 8M, 1.0M, 2.0M, 0.1M, 1);
        settings.Controls.Add(new Label { Text = "Skip detected bite (%)", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 5);
        skipPercent.AccessibleName = "Chance to skip a detected bite, percent";
        skipPercent.Maximum = 100M;
        skipPercent.Value = 5M;
        skipPercent.Width = 85;
        settings.Controls.Add(skipPercent, 1, 5);
        settings.Controls.Add(new Label { Text = "After (s)", AutoSize = true }, 1, 6);
        settings.Controls.Add(new Label { Text = "± (s)", AutoSize = true }, 2, 6);
        settings.Controls.Add(new Label { Text = "Retry a missed cast", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 7);
        view.AddTimerField(recoveryAfter, "Missed cast retry, seconds", 2M, 3600M, 32M, 1, 7);
        view.AddTimerField(recoverySpread, "Missed cast retry variation, seconds", 0M, recoveryAfter.Value - 2M, 1M, 2, 7);
        recoveryAfter.ValueChanged += delegate { recoverySpread.Maximum = recoveryAfter.Value - 2M; };
        settings.Controls.Add(new Label { Text = "Maximum gap between casts (s)", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 8);
        view.AddTimerField(maxCastGap, "Maximum time without a cast, seconds", 2M, 3600M, 35M, 1, 8);
        retryWithoutBite.Text = "Retry silent casts after at least 31 seconds";
        retryWithoutBite.AutoSize = true;
        retryWithoutBite.Checked = true;
        retryWithoutBite.CheckedChanged += delegate { UpdateRetryControls(); };
        settings.Controls.Add(retryWithoutBite, 0, 9);
        settings.SetColumnSpan(retryWithoutBite, 3);
        autoLure.Text = "Apply bauble with F4 every 7–13 minutes";
        autoLure.AutoSize = true;
        settings.Controls.Add(autoLure, 0, 10);
        settings.SetColumnSpan(autoLure, 3);
        var lureWaitLabel = new Label { Text = "Wait after F4 (seconds)", AutoSize = true, Anchor = AnchorStyles.Left };
        settings.Controls.Add(lureWaitLabel, 0, 11);
        view.AddTimerField(lureWait, "Lure application wait in seconds", 5M, 60M, 6M, 1, 11);
        lureWaitLabel.Enabled = lureWait.Enabled = false;
        autoLure.CheckedChanged += delegate {
            if (autoLure.Checked && fishingKey == Keys.F4)
            {
                autoLure.Checked = false;
                SetStatus("F4 is your fishing key. Choose a different fishing key before enabling bauble application.");
                return;
            }
            lureWaitLabel.Enabled = lureWait.Enabled = autoLure.Checked;
            if (autoLure.Checked) SetStatus("Bind your bauble macro to F4 in WoW. An early refresh may ask you to confirm replacing the current bauble.");
            else ReadyStatus();
        };
        autoLure.Checked = true;
        exitEnabled.Text = "Exit with F12 after";
        exitEnabled.AutoSize = true;
        settings.Controls.Add(exitEnabled, 0, 12);
        exitDuration.Format = DateTimePickerFormat.Custom;
        exitDuration.CustomFormat = "HH:mm:ss";
        exitDuration.ShowUpDown = true;
        exitDuration.Value = DateTime.Today.AddHours(3);
        exitDuration.Width = 97;
        exitDuration.AccessibleName = "Session duration in hours, minutes and seconds";
        exitDuration.Enabled = false;
        settings.Controls.Add(exitDuration, 1, 12);
        settings.Controls.Add(new Label { Text = "hh:mm:ss", AutoSize = true, Anchor = AnchorStyles.Left }, 2, 12);
        exitEnabled.CheckedChanged += delegate {
            exitDuration.Enabled = exitEnabled.Checked;
            if (exitEnabled.Checked && fishingKey == Keys.F12)
            {
                exitEnabled.Checked = false;
                SetStatus("F12 is your fishing key. Choose a different fishing key before enabling the exit timer.");
            }
            else if (exitEnabled.Checked)
            {
                SetStatus("Set the session length and bind your exit macro to F12 in WoW. The timer starts with the first cast.");
            }
            else ReadyStatus();
        };
        view.AddDelayRange(13, "Key hold duration (ms)", keyHoldMin, keyHoldMax, 0M, 2000M, 50M, 150M, 1M, 0);
        settings.Controls.Add(new Label { Text = "Action timing jitter (± ms)", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 14);
        view.AddTimerField(timingJitter, "Random timing jitter in milliseconds", 0M, 500M, 50M, 1, 14);
        timingJitter.DecimalPlaces = 0;
        timingJitter.Increment = 1M;
        settings.Controls.Add(new Label { Text = "around selected delays", AutoSize = true, Anchor = AnchorStyles.Left }, 2, 14);

        soundActions.AutoSize = true;
        soundActions.Margin = new Padding(0);
        soundActions.WrapContents = true;
        soundActions.MaximumSize = new Size(490, 0);
        panel.Controls.Add(soundActions);
        var outputLabel = new Label { Text = "Playback output", AutoSize = true, Margin = new Padding(3, 7, 6, 3) };
        soundActions.Controls.Add(outputLabel);
        playbackOutput.DropDownStyle = ComboBoxStyle.DropDownList;
        playbackOutput.AccessibleName = outputLabel.Text;
        playbackOutput.Width = 325;
        playbackOutput.DropDownWidth = 420;
        playbackOutput.Items.Add("Windows default");
        playbackOutput.SelectedIndex = 0;
        playbackOutput.DropDown += delegate { RefreshOutputs(); };
        soundActions.Controls.Add(playbackOutput);
        soundActions.SetFlowBreak(playbackOutput, true);
        view.AddSoundAction("Test sound", BeginSoundTest);
        view.AddSoundAction("Start in WoW", ArmSoundStart);
        view.AddSoundAction("Import WAV…", ChooseReference);
        learnButton.Text = "Learn with F2";
        learnButton.AutoSize = true;
        learnButton.Click += delegate { BeginLearning(); };
        soundActions.Controls.Add(learnButton);

        status.AutoSize = true;
        status.MaximumSize = new Size(490, 0);
        status.MinimumSize = new Size(485, 45);
        status.Margin = new Padding(3, 18, 3, 2);
        SetStatus("Choose your fishing key to begin.");
        panel.Controls.Add(status);
        counts.AutoSize = true;
        counts.ForeColor = Color.FromArgb(63, 89, 88);
        counts.MaximumSize = new Size(490, 0);
        counts.Text = "Reel presses  0     ·     Recasts  0     ·     Skipped bites  0     ·     Timeout retries  0     ·     Max-gap retries  0";
        panel.Controls.Add(counts);
        stopButton.Text = "Stop (F2)";
        stopButton.AutoSize = true;
        stopButton.Enabled = false;
        stopButton.Margin = new Padding(3, 12, 3, 4);
        stopButton.Click += delegate { StopFishing("Stopped."); };
        var sessionActions = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0) };
        sessionActions.Controls.Add(stopButton);
        historyButton.Text = "Recent keypresses";
        historyButton.AutoSize = true;
        historyButton.Margin = stopButton.Margin;
        historyButton.Enabled = false;
        historyButton.Click += delegate {
            MessageBox.Show(this, String.Join(Environment.NewLine, keypressHistory.GetEntries()), "Recent keypresses",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        sessionActions.Controls.Add(historyButton);
        panel.Controls.Add(sessionActions);

        timer.Interval = 100;
        timer.Tick += delegate { OnTick(); };
        cue.SelectedIndexChanged += delegate { UpdateGuide(); ReadyStatus(); };
        testMode.SelectedIndexChanged += delegate {
            if (recordingKey) EndKeyChoice();
            UpdateGuide();
            ReadyStatus();
        };
        cue.SelectedIndex = sound.HasTemplate ? 1 : 0;
        if (soundController.LoadError != null) SetStatus(soundController.LoadError);
        Shown += delegate { ShowHardwareMonitor(); };
    }

    private void ChooseReference()
    {
        using (var dialog = new OpenFileDialog
        {
            Title = "Choose a WAV of one isolated splash, up to 30 seconds",
            Filter = "WAV audio (*.wav)|*.wav",
            CheckFileExists = true
        })
        {
            if (dialog.ShowDialog(this) == DialogResult.OK) ImportReference(dialog.FileName);
        }
    }

    private void RefreshOutputs()
    {
        soundController.RefreshOutputs(playbackOutput, SetStatus);
    }

    private FishingPlayback OpenPlayback()
    {
        return soundController.OpenPlayback(playbackOutput);
    }

    private void ImportReference(string path)
    {
        soundController.ImportReference(path, UpdateGuide, SetStatus);
    }

    private void SetStatus(string text)
    {
        if (status.Text != text) status.Text = text;
    }

    private void ExportTestTimes()
    {
        using (var dialog = new SaveFileDialog
        {
            Title = "Export completed test session times (UTC)",
            Filter = "CSV files (*.csv)|*.csv",
            FileName = "session-times.csv",
            DefaultExt = "csv"
        })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                testLog.ExportTimes(dialog.FileName);
                SetStatus("Exported completed sessions in UTC. Your private answer key is at " + testLog.PrivateLogPath);
            }
            catch (Exception ex) { SetStatus("Could not export the session times. " + ex.Message); }
        }
    }

    private void UpdateGuide()
    {
        UpdateRetryControls();
        soundActions.Visible = SoundMode && !ManualTest;
        settings.Visible = counts.Visible = historyButton.Visible = !ManualTest;
        if (ManualTest)
        {
            guide.Text = "In WoW, press F2 when you start fishing by hand. Press F2 again when you finish. Use F8 for casting. Leaving WoW ends the session.";
            return;
        }
        if (!SoundMode)
            guide.Text = "For crowded water, cast with F8 once in windowed or borderless WoW. Point at your own settled bobber and press F2 to mark it. Keep the camera still. If a recast is unclear, the observer will ask you to mark yours again.";
        else if (!sound.HasTemplate)
            guide.Text = "Import a WAV of one isolated splash, or use Learn with F2 to mark a live bite. Cast with F8. Test sound checks the default Windows playback device.";
        else
            guide.Text = (sound.BuiltInCount > 0 ? sound.BuiltInCount + " built-in WoW bite sounds" : "Custom splash reference")
                + (sound.BuiltInCount > 0 && sound.Personal != null ? " plus your saved splash" : "")
                + ". Choose the output you hear WoW through. Click Start in WoW, return to the game and press F8 to cast. F2 stops. Use Bobber movement near other players.";
        if (testMode.SelectedIndex == 2)
            guide.Text += " The test log starts when the observer accepts the first cast.";
        if (fixedSeed.Checked)
            guide.Text += " Fixed random seed: " + ((int)seedValue.Value).ToString(System.Globalization.CultureInfo.InvariantCulture) + ".";
    }

    private void UpdateRetryControls()
    {
        retryWithoutBite.Text = SoundMode ? "Retry silent casts after at least 31 seconds"
            : "Retry after at least 31 seconds if the marked bobber has no bite";
        recoveryAfter.Enabled = recoverySpread.Enabled = maxCastGap.Enabled = retryWithoutBite.Checked;
    }

    private void ReadyStatus()
    {
        if (IsHandleCreated && !toggleRegistered) SetStatus("F2 is unavailable. Free the hotkey and reopen the observer.");
        else if (ManualTest) SetStatus("Ready to log a manual session. F2 in WoW starts the clock; use F8 to cast.");
        else if (fishingKey == Keys.None) SetStatus(SoundMode
            ? "Click Test sound to check a splash, or choose your fishing key to start."
            : "Choose the key that both casts and reels in WoW.");
        else if (!SoundMode) SetStatus("Ready. Cast with F8 in WoW, point at the settled bobber and press F2.");
        else if (!sound.HasTemplate) SetStatus("Import a reference WAV or click Learn with F2.");
        else SetStatus("Ready. Start in WoW works without a timed keypress.");
    }

    private void SetRunningControls(bool busy)
    {
        settings.Enabled = soundActions.Enabled = testActions.Enabled = !busy;
        stopButton.Enabled = busy;
        stopButton.Text = learning ? "Cancel learning" : waitingForGame ? "Cancel start" : testingSound ? "Stop sound test" : "Stop (F2)";
    }

    private void BeginSoundTest()
    {
        if (!SoundMode || timer.Enabled) return;
        try
        {
            sound.ResetListening();
            lastMatch = -1;
            testPeak = 0;
            matches = 0;
            playback = OpenPlayback();
            testingSound = true;
            guide.Text = "Play a bite in WoW chat with /run PlaySoundFile(569816, \"SFX\"). "
                + "Allow four seconds between plays. A level closer to 0 dBFS is louder. If you hear it while the meter stays low, stop the test and choose the headset or speakers WoW uses.";
            SetRunningControls(true);
            ShowSoundTest();
            timer.Start();
        }
        catch (Exception ex) { StopFishing("Could not test playback. " + ex.Message); }
    }

    private void ShowSoundTest()
    {
        long now = clock.ElapsedMilliseconds;
        double peak = sound.ReadPeak();
        testPeak = Math.Max(testPeak, peak);
        if (sound.TakeBite()) { matches++; lastMatch = now; }
        string signal = peak == 0 ? " (digital silence)" : peak < 0.00065 ? " (near silence)" : "";
        string device = playback.OutputName ?? (playbackOutput.SelectedItem as FishingPlayback.Output == null
            ? "Windows default output" : playbackOutput.Text);
        SetStatus("Matches " + matches + "   ·   Level " + Decibels(peak) + signal + "   ·   Test peak " + Decibels(testPeak)
            + Environment.NewLine + "Listening on " + device + (lastMatch >= 0 && now - lastMatch < 1600 ? "   ·   Splash matched" : ""));
    }

    private static string Decibels(double peak)
    {
        return (peak <= 0 ? "−∞" : (20 * Math.Log10(peak)).ToString("0")) + " dBFS";
    }

    private void ArmSoundStart()
    {
        if (!SoundMode || timer.Enabled) return;
        if (fishingKey == Keys.None || !toggleRegistered || !sound.HasTemplate) { ReadyStatus(); return; }
        if (!ValidExitDuration()) return;
        waitingForGame = true;
        focusDeadline = clock.ElapsedMilliseconds + 20000;
        timer.Interval = 15;
        SetRunningControls(true);
        SetStatus("Switch to WoW within 20 seconds, then press F8 to cast. F2 cancels.");
        timer.Start();
    }

    private void BeginLearning()
    {
        if (fishingKey == Keys.None || !toggleRegistered) { ReadyStatus(); return; }
        if (!ValidExitDuration()) return;
        try
        {
            sound.ResetListening();
            playback = OpenPlayback();
            learning = true;
            SetRunningControls(true);
            SetStatus("Listening. Cast in WoW, then press F8 as soon as you hear the bite splash.");
            timer.Start();
        }
        catch (Exception ex) { StopFishing("Could not open playback audio. " + ex.Message); }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        toggleRegistered = FishingWindows.RegisterToggle(Handle);
        if (!toggleRegistered) SetStatus("F2 is in use. Close any other copy or free the hotkey, then reopen the observer.");
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (toggleRegistered) FishingWindows.UnregisterToggle(Handle);
        toggleRegistered = false;
        base.OnHandleDestroyed(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (!recordingKey) return base.ProcessCmdKey(ref msg, keyData);
        if (keyData == Keys.Escape) { EndKeyChoice(); return true; }
            if (autoLure.Checked && keyData == Keys.F4)
        {
                SetStatus("F4 applies your bauble. Choose a different fishing key, or press Esc to cancel.");
            return true;
        }
            if (exitEnabled.Checked && keyData == Keys.F12)
        {
                SetStatus("F12 runs your exit macro. Choose a different fishing key, or press Esc to cancel.");
            return true;
        }
        if (keyData == Keys.F2)
        {
            SetStatus("F2 is reserved for observer control. Choose a different fishing key, or press Esc to cancel.");
            return true;
        }
        if ((keyData & Keys.Modifiers) != Keys.None || !FishingWindows.IsSupportedKey(keyData))
        {
            SetStatus("Choose one letter, number, function, space, punctuation or keypad key. F2 is reserved for observer control.");
            return true;
        }
        fishingKey = keyData;
        EndKeyChoice();
        return true;
    }

    private void EndKeyChoice()
    {
        recordingKey = false;
        keyButton.Text = fishingKey == Keys.None ? "Choose key…" : new KeysConverter().ConvertToString(fishingKey);
        ReadyStatus();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        if (recordingKey) EndKeyChoice();
        base.OnDeactivate(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312 && m.WParam.ToInt32() == FishingWindows.ToggleId)
        {
            if (!Enabled && !timer.Enabled && !pendingTestStop.HasValue) return;
            if (pendingTestStop.HasValue) StopFishing("Stopped.");
            else if (learning) StartFishing();
            else if (timer.Enabled)
            {
                exportOnStopRequested = true;
                StopFishing("Stopped with F2.");
            }
            else if (ManualTest) StartManualTest();
            else if (recordingKey) SetStatus("F2 starts or stops fishing. Choose a different fishing key.");
            else StartFishing();
            return;
        }
        base.WndProc(ref m);
    }

    private void StartManualTest()
    {
        if (!FishingWindows.TryGetGame(out game, out client))
        {
            SetStatus("Switch to WoW and press F2 when you start fishing by hand. Use F8 to cast.");
            return;
        }
        try
        {
            testLog.Start(false, DateTimeOffset.UtcNow);
            SetRunningControls(true);
            SetStatus("Recording a manual session. F2 ends it; use F8 to cast.");
            timer.Start();
        }
        catch (Exception ex) { StopFishing("Could not start the manual test. " + ex.Message); }
    }

    private void LogAutomaticStart()
    {
        if (testMode.SelectedIndex == 2 && !testLog.IsActive) testLog.Start(true, DateTimeOffset.UtcNow);
    }

    private bool ValidExitDuration()
    {
        if (!exitEnabled.Checked || exitDuration.Value.TimeOfDay >= TimeSpan.FromSeconds(1)) return true;
        SetStatus("Set the exit timer to at least one second before starting.");
        return false;
    }

    private void StartFishing(bool waitForCastKey = false)
    {
        if (fishingKey == Keys.None) { SetStatus("Choose your fishing key first."); return; }
        if (!ValidExitDuration()) return;
        if (!FishingWindows.TryGetGame(out game, out client))
        {
            if (learning) StopFishing("Learning canceled. Click Learn with F2 and mark a bite while WoW is in front.");
            else SetStatus("Switch to your WoW game window, cast with F8, then press F2.");
            return;
        }
        try
        {
            bool markedBite = learning;
            if (SoundMode)
            {
                if (learning)
                {
                    if (!String.IsNullOrEmpty(playback.Error)) { StopFishing(playback.Error); return; }
                    string message;
                    SoundPattern previous = sound.Personal;
                    if (!sound.TryLearn(out message))
                    {
                        StopFishing(message + " Click Learn with F2 to try another cast with F8."); return;
                    }
                    try { if (referencePath != null) sound.Personal.Save(referencePath); }
                    catch { sound.SetPersonal(previous); throw; }
                    learning = false;
                    UpdateGuide();
                }
                else if (!sound.HasTemplate) { ReadyStatus(); return; }
                sound.ResetListening();
                if (waitForCastKey) PrepareManualCast();
                if (playback == null) playback = OpenPlayback();
            }
            else
            {
                Point mouse = Cursor.Position;
                if (!client.Contains(mouse)) { SetStatus("Point at the bobber inside the WoW window, then press F2."); return; }
                using (Bitmap frame = FishingWindows.Capture(client))
                    vision = sessionController.CreateVision(frame, new Point(mouse.X - client.Left, mouse.Y - client.Top));
            }
            if (fixedSeed.Checked)
                random = new Random((int)seedValue.Value);
            else
                random = new Random();
            cycle = sessionController.CreateCycle((int)(reactionDelay.Value * 1000), (int)(reactionMax.Value * 1000),
                (int)(recastDelay.Value * 1000), (int)(recastMax.Value * 1000), (int)skipPercent.Value,
                castTimeoutMs: (int)(recoveryAfter.Value * 1000), castVariationMs: (int)(recoverySpread.Value * 1000),
                maxCastGapMs: (int)(maxCastGap.Value * 1000), guardSoundRecovery: SoundMode,
                 allowSilentRetry: retryWithoutBite.Checked, timingJitterMs: (int)timingJitter.Value);
            sessionLog = new FishingSessionLog(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Fishing Observer", "Sessions"));
            hasCastSentAt = false;
            cycle.SetLogger(sessionLog.Write);
            cycle.ConfigureEmptyReel(PressEmptyReelKey);
            try
            {
                if (servoPresser == null)
                    servoPresser = new FishingServoPresser("COM3", TraceHardware);
                inputTiming.SetServoPresser(servoPresser);
                if (sessionLog != null) sessionLog.Write("hardware", "servo presser connected");
            }
            catch (Exception ex)
            {
                SetStatus("Servo presser not available: " + ex.Message);
                servoPresser = null;
                inputTiming.SetServoPresser(null);
            }
            nextMouseJitterAt = clock.ElapsedMilliseconds + random.Next(
                configuration.MouseJitterIntervalMinMs, configuration.MouseJitterIntervalMaxMs + 1);
            if (autoLure.Checked)
                cycle.ConfigureLure(() => PressAutomaticKey(Keys.F4, false), (int)(lureWait.Value * 1000));
            if (exitEnabled.Checked)
                cycle.ConfigureSessionExit(PressExitKey, exitDuration.Value.TimeOfDay);
            if (!SoundMode) cycle.ConfigureMarkedBobber(CaptureBeforeCast);
            keypressHistory.Clear();
            lastWaitMs = 0;
            lastActionTime = clock.ElapsedMilliseconds;
            residualTensionCasts = 0;
            residualTensionBonus = 0;
            inputTiming.ResetAttention(clock.ElapsedMilliseconds);
            historyButton.Enabled = false;
            nextReelReason = markedBite ? "Reel after manually marked bite" : null;
            cycle.InputSent += RecordKeypress;
            sessionStart = clock.ElapsedMilliseconds;
            if (waitForCastKey) cycle.StartAwaitingCast(sessionStart);
            else
            {
                LogAutomaticStart();
                cycle.Start(sessionStart);
            }
            if (markedBite)
            {
                cycle.Tick(clock.ElapsedMilliseconds, () => true, PressFishingKey);
                if (cycle.Phase == FishingPhase.Stopped) { StopFishing(cycle.StopReason); return; }
            }
            SetRunningControls(true);
            timer.Start();
            ShowState();
        }
        catch (Exception ex) { StopFishing("Could not start. " + ex.Message); }
    }

    // The fishing key both casts and reels. Only casts go through the in-flight cast guard:
    // blocking a reel would make the cycle treat it as a failed key and stop the session.
    private bool PressFishingKey()
    {
        bool isReel = cycle != null && cycle.Phase == FishingPhase.WaitingToReel;
        return PressAutomaticKey(fishingKey, !isReel);
    }

    private bool PressEmptyReelKey()
    {
        return PressAutomaticKey(fishingKey, false);
    }

    private bool PressExitKey()
    {
        bool sent = PressAutomaticKey(Keys.F12, false);
        if (sent) exitRequested = true;
        return sent;
    }

    private void ShowHardwareMonitor()
    {
        if (hardwareMonitor == null || hardwareMonitor.IsDisposed)
            hardwareMonitor = new FishingHardwareMonitorForm(QueryHardware);
        hardwareMonitor.Show(this);
        hardwareMonitor.BringToFront();
        QueryHardware();
    }

    private void QueryHardware()
    {
        if (servoPresser == null)
        {
            try
            {
                servoPresser = new FishingServoPresser("COM3", TraceHardware);
                inputTiming.SetServoPresser(servoPresser);
            }
            catch (Exception ex)
            {
                if (hardwareMonitor != null) hardwareMonitor.AppendTrace("ERROR " + ex.Message);
                SetStatus("Servo presser not available: " + ex.Message);
                return;
            }
        }
        bool ok = servoPresser.Query();
        if (!ok) SetStatus("Hardware query failed. Check the servo connection.");
    }

    private void TraceHardware(string message)
    {
        if (sessionLog != null) sessionLog.Write("hardware_protocol", message);
        if (hardwareMonitor != null && !hardwareMonitor.IsDisposed)
            hardwareMonitor.AppendTrace(message);
    }

    private bool PressAutomaticKey(Keys key, bool isCast)
    {
        if (isCast && !CanCastNow()) return false;
        Action<string, string> log = sessionLog == null ? null : new Action<string, string>(sessionLog.Write);
        FishingInputResult result = inputTiming.Press(key, game, fishingKey,
            cycle == null ? FishingPhase.Stopped : cycle.Phase,
            (int)keyHoldMin.Value, (int)keyHoldMax.Value,
            clock.ElapsedMilliseconds - sessionStart, lastWaitMs,
            log);
        if (result.Sent)
        {
            if (isCast)
            {
                lastCastSentAt = clock.ElapsedMilliseconds;
                hasCastSentAt = true;
                if (cycle != null) cycle.NotifyCastSent(lastCastSentAt);
            }
            keypressHistory.RecordMeasurement(result.Key, result.TargetHoldMs, result.ActualHoldMs);
            long now = clock.ElapsedMilliseconds;
            if (lastActionTime > 0) lastWaitMs = now - lastActionTime;
            lastActionTime = now;
        }
        return result.Sent;
    }

    private bool CanCastNow()
    {
        long now = clock.ElapsedMilliseconds;
        if (hasCastSentAt && now - lastCastSentAt < CastInFlightMs)
        {
            if (sessionLog != null)
                sessionLog.Write("double_cast_suppressed", (now - lastCastSentAt).ToString());
            return false;
        }
        return true;
    }

    private void CaptureBeforeCast()
    {
        using (Bitmap water = FishingWindows.Capture(client)) vision.BeforeCast(water);
    }

    private void PrepareManualCast()
    {
        bool down;
        castKeyReleased = FishingWindows.TryReadFishingKey(game, fishingKey, out down) && !down;
    }

    private bool FreshManualCast()
    {
        bool down;
        if (!FishingWindows.TryReadFishingKey(game, fishingKey, out down))
        {
            castKeyReleased = false;
            return false;
        }
        bool pressed = down && castKeyReleased;
        castKeyReleased = !down;
        return pressed;
    }

    private void RecordKeypress(long now, string reason)
    {
        if (reason == "Reel after cue")
            reason = nextReelReason ?? (SoundMode ? "Reel after splash match" : "Reel after bobber movement");
        nextReelReason = null;

        if (reason.Contains("Reel") && random.NextDouble() < 0.22)
        {
            string[] flavours = {
                "Reel after splash match",
                "Reel – thought I heard it",
                "Reel (maybe a bit early)",
                "Reel after bobber dip",
                "Reel – caught it this time"
            };
            reason = flavours[random.Next(flavours.Length)];
        }

        if (reason.Contains("skipped") || reason.Contains("timeout") || reason.Contains("Retry"))
        {
            residualTensionCasts = 2;
            residualTensionBonus = random.Next(5, 11);
            if (cycle != null)
                cycle.ApplyResidualTension(random.Next(80, 220), 2);
        }

        string key = new KeysConverter().ConvertToString(keypressHistory.LastKey);
        string lastKey = ((now - sessionStart) / 1000.0).ToString("0.0") + " s    " + key
            + " held " + keypressHistory.LastActualHoldMs + " ms (target " + keypressHistory.LastTargetHoldMs + " ms)    " + reason;
        testLog.RecordAction(DateTimeOffset.UtcNow, key, keypressHistory.LastTargetHoldMs,
            keypressHistory.LastActualHoldMs, reason);
        keypressHistory.AddEntry(lastKey);
        historyButton.Enabled = true;
    }

    private void OnTick()
    {
        if (playback != null)
        {
            string error = playback.Error;
            if (!String.IsNullOrEmpty(error)) { StopFishing(error); return; }
        }
        if (learning || !timer.Enabled) return;
        if (testingSound) { ShowSoundTest(); return; }
        IntPtr currentGame;
        Rectangle currentClient;
        if (waitingForGame)
        {
            if (clock.ElapsedMilliseconds >= focusDeadline) { StopFishing("Start canceled. WoW did not gain focus within 20 seconds."); return; }
            if (!FishingWindows.TryGetGame(out currentGame, out currentClient)) return;
            timer.Stop();
            waitingForGame = false;
            SetRunningControls(false);
            StartFishing(true);
            return;
        }
        if (!FishingWindows.TryGetGame(out currentGame, out currentClient) || currentGame != game || (!ManualTest && !SoundMode && currentClient != client))
        {
            StopFishing("Stopped because WoW lost focus or its window changed. Start a new cast to resume.");
            return;
        }
        if (ManualTest) return;

        inputTiming.UpdateAttention(clock.ElapsedMilliseconds);

        if (configuration.EnableMouseJitter && cycle != null && cycle.Phase == FishingPhase.Watching)
        {
            long now = clock.ElapsedMilliseconds;
            if (now >= nextMouseJitterAt)
            {
                int dx = random.Next(-configuration.MouseJitterPixels, configuration.MouseJitterPixels + 1);
                int dy = random.Next(-configuration.MouseJitterPixels, configuration.MouseJitterPixels + 1);
                if (dx != 0 || dy != 0)
                {
                    Cursor.Position = new Point(Cursor.Position.X + dx, Cursor.Position.Y + dy);
                    if (sessionLog != null) sessionLog.Write("mouse_jitter", dx + "," + dy);
                }
                nextMouseJitterAt = now + random.Next(configuration.MouseJitterIntervalMinMs,
                    configuration.MouseJitterIntervalMaxMs + 1);
            }
        }

        if (cycle != null)
        {
            long sessionMs = clock.ElapsedMilliseconds - sessionStart;
            int effectiveSkip = (int)skipPercent.Value;
            if (sessionMs > 15 * 60 * 1000)
                effectiveSkip = Math.Min(18, effectiveSkip + (int)((sessionMs - 15 * 60 * 1000) / 300000));
            if (residualTensionCasts > 0)
            {
                effectiveSkip += residualTensionBonus;
                residualTensionCasts--;
            }
            effectiveSkip = (int)(effectiveSkip * (1.0 + inputTiming.AttentionDrift));
            effectiveSkip = Math.Max(0, Math.Min(40, effectiveSkip));
            cycle.SetSkipPercent(effectiveSkip);
        }

        Bitmap frame = null;
        try
        {
            Func<Bitmap> currentFrame = delegate {
                if (frame == null) frame = FishingWindows.Capture(client);
                return frame;
            };
            if (SoundMode)
            {
                FishingPhase before = cycle.Phase;
                bool castHeard = sound.TakeCast();
                bool lootHeard = sound.TakeLoot();
                bool lureHeard = sound.TakeLure();
                if (castHeard)
                {
                    lastCastSentAt = clock.ElapsedMilliseconds;
                    hasCastSentAt = true;
                }
                if (before == FishingPhase.WaitingForCast)
                {
                    if (cycle.TryExitSession(clock.ElapsedMilliseconds)) { StopFishing(cycle.StopReason); return; }
                    if (FreshManualCast() || castHeard)
                    {
                        LogAutomaticStart();
                        long manualCastAt = clock.ElapsedMilliseconds;
                        cycle.ConfirmManualCast(manualCastAt);
                        lastCastSentAt = manualCastAt;
                        hasCastSentAt = true;
                        sound.ResetListening();
                    }
                    ShowState();
                    return;
                }
                cycle.Tick(clock.ElapsedMilliseconds, sound.TakeBite, PressFishingKey,
                    castHeard, lootHeard, lureHeard);
                if (cycle.Phase == FishingPhase.WaitingForCast) PrepareManualCast();
                if (before != FishingPhase.Watching && cycle.Phase == FishingPhase.Watching) sound.RearmAfterCast();
            }
            else
            {
                cycle.Tick(clock.ElapsedMilliseconds,
                    () => vision.IsBite(currentFrame()),
                    delegate { Point spot; return vision.TryRelocate(currentFrame(), out spot) ? (Point?)spot : null; },
                    spot => vision.SetBobber(spot), PressFishingKey);
                if (vision.AmbiguousArrival)
                {
                    StopFishing("Stopped. More than one new float could be yours. Point at your own settled bobber in WoW and press F2 to mark it again.");
                    return;
                }
            }
            if (cycle.Phase == FishingPhase.Stopped) { StopFishing(cycle.StopReason); return; }
            ShowState();
        }
        catch (Exception ex) { StopFishing("Stopped. " + ex.Message); }
        finally { if (frame != null) frame.Dispose(); }
    }

    private void ShowState()
    {
        long? remaining = cycle.RemainingDelayMs(clock.ElapsedMilliseconds);
        int interval = remaining.HasValue ? (int)Math.Max(1L, Math.Min(100L, remaining.Value)) : 100;
        if (cycle.Phase == FishingPhase.WaitingForCast) interval = 15;
        interval += random.Next(-12, 13);
        if (interval < 5) interval = 5;
        if (timer.Interval != interval) timer.Interval = interval;
        switch (cycle.Phase)
        {
            case FishingPhase.WaitingForCast: SetStatus("Press your fishing key in WoW to cast. That press starts the timers."); break;
            case FishingPhase.WaitingForRetry: SetStatus("The cast window ended. Waiting for the configured retry."); break;
            case FishingPhase.Watching: SetStatus(SoundMode ? "Listening for the bite splash. F2 stops fishing." : "Watching the bobber. F2 stops fishing."); break;
            case FishingPhase.WaitingToReel: SetStatus("Bite detected. Waiting to reel…"); break;
            case FishingPhase.SkippedBite: SetStatus("Bite skipped. Waiting for this cast to expire."); break;
            case FishingPhase.WaitingToRecast: SetStatus("Reel key sent. Waiting to recast…"); break;
            case FishingPhase.Settling: SetStatus("Cast sent. Waiting for the bobber to land…"); break;
            case FishingPhase.Locating: SetStatus("Looking for the bobber that appeared after your cast…"); break;
            case FishingPhase.ApplyingLure: SetStatus("F4 pressed. Waiting for the bauble before the next cast…"); break;
            case FishingPhase.WaitingAfterTimeout: SetStatus("Missed cast noticed. Pausing before the next cast…"); break;
        }
        ShowCounts();
    }

    private void ShowCounts()
    {
        string summary = "Reel presses  " + cycle.Reels + "     ·     Recasts  " + cycle.Casts
            + "     ·     Skipped bites  " + cycle.SkippedBites + "     ·     Timeout retries  " + cycle.TimeoutRecasts
            + "     ·     Max-gap retries  " + cycle.MaxGapRecasts;
        if (autoLure.Checked) summary += "     ·     Lure presses  " + cycle.LurePresses;
        int minimum;
        int maximum;
        double average;
        double standardDeviation;
        if (keypressHistory.TryGetStatistics(out minimum, out maximum, out average, out standardDeviation))
            summary += Environment.NewLine + "Automated keypresses  " + keypressHistory.AutomatedKeypresses
                + "     ·     Hold min/max  " + minimum + "/" + maximum + " ms"
                + "     ·     Average  " + average.ToString("0") + " ms"
                + "     ·     Std dev  " + standardDeviation.ToString("0") + " ms";
        if (exitEnabled.Checked && cycle.Phase != FishingPhase.Stopped)
        {
            long? left = cycle.ExitRemainingMs(clock.ElapsedMilliseconds);
            summary += left.HasValue
                ? Environment.NewLine + "F12 exit in " + TimeSpan.FromSeconds(Math.Ceiling(left.Value / 1000.0)).ToString(@"hh\:mm\:ss")
                : Environment.NewLine + "F12 timer starts with your first cast.";
        }
        if (keypressHistory.LastEntry != null) summary += Environment.NewLine + "Last key   " + keypressHistory.LastEntry;
        if (counts.Text != summary) counts.Text = summary;
    }

    private void StopFishing(string reason)
    {
        bool closeAfterStop = exitRequested;
        bool exportAfterStop = closeAfterStop || exportOnStopRequested;
        exitRequested = false;
        exportOnStopRequested = false;
        string hardwareLogPath = sessionLog == null ? null : sessionLog.FilePath;
        timer.Stop();
        if (testLog.IsActive)
        {
            if (!pendingTestStop.HasValue) pendingTestStop = DateTimeOffset.UtcNow;
            try
            {
                testLog.Stop(pendingTestStop.Value);
                pendingTestStop = null;
            }
            catch (Exception ex) { reason = "Fishing stopped. Could not save the stop time. " + ex.Message; }
        }
        timer.Interval = 100;
        learning = testingSound = waitingForGame = false;
        if (playback != null)
        {
            playback.Dispose();
            playback = null;
        }
        if (sessionLog != null) { sessionLog.Dispose(); sessionLog = null; }
        if (exportAfterStop)
        {
            try
            {
                testLog.ExportAll(DateTimeOffset.UtcNow, hardwareLogPath);
                reason = closeAfterStop
                    ? "Exit complete. Logs exported with UTC date and time."
                    : reason + " Logs exported with UTC date and time.";
            }
            catch (Exception ex) { reason = "Log export failed. " + ex.Message; }
        }
        if (servoPresser != null)
        {
            servoPresser.Dispose();
            servoPresser = null;
            inputTiming.SetServoPresser(null);
        }
        castKeyReleased = false;
        sound.ResetListening();
        if (cycle != null) { cycle.Stop(); ShowCounts(); }
        vision = null;
        SetRunningControls(pendingTestStop.HasValue);
        if (pendingTestStop.HasValue) stopButton.Text = "Retry saving stop time";
        UpdateGuide();
        SetStatus(String.IsNullOrEmpty(reason) ? "Stopped." : reason);
        if (closeAfterStop) BeginInvoke(new MethodInvoker(Close));
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        StopFishing("Stopped.");
        if (pendingTestStop.HasValue)
            MessageBox.Show(this, "The stop time could not be saved. This session will be excluded from the times export.",
                "Test session", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        testLog.Dispose();
        if (servoPresser != null)
        {
            servoPresser.Dispose();
            servoPresser = null;
            inputTiming.SetServoPresser(null);
        }
        if (sessionLog != null) { sessionLog.Dispose(); sessionLog = null; }
        if (hardwareMonitor != null && !hardwareMonitor.IsDisposed) hardwareMonitor.Close();
        timer.Dispose();
        base.OnFormClosing(e);
    }
}