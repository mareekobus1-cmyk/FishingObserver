using System;
using System.IO;
using System.Windows.Forms;

internal sealed class FishingSoundController
{
    private readonly string referencePath;

    internal FishingSound Sound { get; private set; }

    internal FishingSoundController(string referencePath)
    {
        this.referencePath = referencePath;
        Sound = new FishingSound();
        Sound.LoadBuiltIns();
        Sound.LoadExtraPatterns();
        if (referencePath != null && File.Exists(referencePath))
        {
            try { Sound.SetPersonal(SoundPattern.Read(File.OpenRead(referencePath))); }
            catch (Exception ex) { LoadError = "Could not load your custom splash. " + ex.Message; }
        }
    }

    internal string LoadError { get; private set; }

    internal FishingPlayback OpenPlayback(ComboBox playbackOutput)
    {
        var output = playbackOutput.SelectedItem as FishingPlayback.Output;
        return new FishingPlayback(Sound.Feed, output == null ? null : output.Id);
    }

    internal void RefreshOutputs(ComboBox playbackOutput, Action<string> setStatus)
    {
        var previous = playbackOutput.SelectedItem as FishingPlayback.Output;
        FishingPlayback.Output[] available;
        try { available = FishingPlayback.GetOutputs(); }
        catch (Exception ex) { setStatus("Could not list Windows outputs. " + ex.Message); return; }
        playbackOutput.BeginUpdate();
        try
        {
            playbackOutput.Items.Clear();
            playbackOutput.Items.Add("Windows default");
            int selected = 0;
            foreach (var output in available)
            {
                int index = playbackOutput.Items.Add(output);
                if (previous != null && output.Id == previous.Id) selected = index;
            }
            if (previous != null && selected == 0) selected = playbackOutput.Items.Add(previous);
            playbackOutput.SelectedIndex = selected;
        }
        finally { playbackOutput.EndUpdate(); }
    }

    internal void ImportReference(string path, Action updateGuide, Action<string> setStatus)
    {
        try
        {
            SoundPattern pattern = SplashReference.Load(path).CreateMatcher().Personal;
            if (referencePath != null) pattern.Save(referencePath);
            Sound.SetPersonal(pattern);
            updateGuide();
            setStatus("Custom splash saved. Click Test sound to check it.");
        }
        catch (Exception ex) { setStatus("Could not import this reference. " + ex.Message); }
    }
}
