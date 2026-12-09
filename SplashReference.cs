using System;
using System.IO;

// A user-selected, isolated sound. All excerpts use the matcher's 16 kHz clock.
internal sealed class SplashReference
{
    private const int Rate = 16000, Window = 256, Lead = 20, Tail = 12;
    private readonly float[] excerpt;

    private SplashReference(float[] samples) { excerpt = samples; }

    internal static SplashReference Load(string wavPath)
    {
        using (var wave = new CueAuditWave(wavPath))
        {
            int rate = wave.SampleRate;
            if (wave.FrameCount <= 0 || wave.FrameCount > 30L * rate)
                throw new InvalidDataException("Choose a nonempty clip up to 30 seconds long containing one isolated splash.");
            var samples = new float[(int)(wave.FrameCount * Rate / rate)];
            int index = 0, used = 0;
            double sum = 0;
            float[] block;
            // Downmixing happens in the WAV reader. Preserve fractional sample
            // boundaries across blocks when converting to the matcher's clock.
            while ((block = wave.ReadMono(16384)).Length > 0)
            {
                foreach (float sample in block)
                {
                    int left = Rate;
                    while (left > 0)
                    {
                        int n = Math.Min(left, rate - used);
                        sum += sample * (double)n;
                        left -= n;
                        used += n;
                        if (used == rate)
                        {
                            samples[index++] = (float)(sum / rate);
                            used = 0;
                            sum = 0;
                        }
                    }
                }
            }
            return Isolate(samples);
        }
    }

    private static SplashReference Isolate(float[] samples)
    {
        // A long silent tail is common in exported game effects. Locate the
        // largest rise anywhere in the clip before invoking the short-window matcher.
        int frames = (samples.Length + Window - 1) / Window;
        var rms = new double[frames + 1];
        for (int i = 0; i < samples.Length; i++) rms[i / Window] += (double)samples[i] * samples[i];
        for (int i = 0; i < frames; i++) rms[i] = Math.Sqrt(rms[i] / Window);

        int onset = 0;
        double best = 0, background = 0;
        for (int i = 0; i < frames; i++)
        {
            double previous = 0;
            for (int j = 1; j <= 3 && i >= j; j++) previous += rms[i - j] / 3;
            double mean = background / Lead;
            double peak = Math.Max(rms[i], rms[i + 1]);
            double excess = peak - mean;
            if (excess >= 0.0015 && peak >= 1.85 * mean && peak >= 1.45 * previous)
            {
                double strength = excess * Math.Min(6, peak / Math.Max(mean, 0.001)) * Math.Min(3, peak / Math.Max(previous, 0.001));
                if (strength > best) { best = strength; onset = i; }
            }
            background += rms[i];
            if (i >= Lead) background -= rms[i - Lead];
        }

        int start = (onset - Lead) * Window;
        var excerpt = new float[(Lead + Tail) * Window];
        int source = Math.Max(0, start), target = Math.Max(0, -start);
        int count = Math.Min(samples.Length - source, excerpt.Length - target);
        if (count > 0) Array.Copy(samples, source, excerpt, target, count);
        return new SplashReference(excerpt);
    }

    internal FishingSound CreateMatcher()
    {
        var matcher = new FishingSound();
        matcher.Feed(excerpt, Rate);
        string feedback;
        if (!matcher.TryLearn(out feedback))
            throw new InvalidDataException("No clear sound onset in this reference. Choose a WAV with one audible splash and little background sound.");
        return matcher;
    }

}
