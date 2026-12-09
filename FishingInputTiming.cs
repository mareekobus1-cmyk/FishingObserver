using System;
using System.Windows.Forms;

internal sealed class FishingInputTiming
{
    private readonly FishingConfiguration configuration;
    private readonly Func<Random> random;
    private double attentionDrift;
    private long lastAttentionUpdate;
    internal double AttentionDrift { get { return attentionDrift; } }

    internal FishingInputTiming(FishingConfiguration configuration, Func<Random> random)
    {
        this.configuration = configuration ?? throw new ArgumentNullException("configuration");
        this.random = random ?? throw new ArgumentNullException("random");
    }

    internal void ResetAttention(long now)
    {
        attentionDrift = 0;
        lastAttentionUpdate = now;
    }

    internal void UpdateAttention(long now)
    {
        if (now - lastAttentionUpdate < configuration.AttentionUpdateIntervalMs) return;
        lastAttentionUpdate = now;
        attentionDrift = attentionDrift * configuration.AttentionSmoothing
            + (random().NextDouble() - 0.5) * configuration.AttentionDriftRange;
        attentionDrift = Math.Max(-configuration.AttentionDriftLimit,
            Math.Min(configuration.AttentionDriftLimit, attentionDrift));
    }

    internal FishingInputResult Press(Keys key, IntPtr game, Keys fishingKey, FishingPhase phase,
        int minimum, int maximum, long sessionElapsedMs, long lastWaitMs)
    {
        Random source = random();
        double arc = 1.0 + Math.Min(configuration.SessionArcMaximum,
            sessionElapsedMs / configuration.SessionArcDurationMs);
        int fatMin = (int)(minimum * arc);
        int fatMax = (int)(maximum * arc);
        if (fatMin > fatMax) fatMax = fatMin;

        bool isReel = key == fishingKey &&
            (phase == FishingPhase.WaitingToReel || phase == FishingPhase.SkippedBite);
        bool isLure = key == Keys.F7;
        bool isRecast = key == fishingKey && phase == FishingPhase.WaitingToRecast;
        if (isReel)
        {
            fatMin = (int)(fatMin * configuration.ReelMinimumMultiplier);
            fatMax = (int)(fatMax * configuration.ReelMaximumMultiplier);
        }
        else if (isLure)
        {
            fatMin = (int)(fatMin * configuration.LureMinimumMultiplier);
            fatMax = (int)(fatMax * configuration.LureMaximumMultiplier);
        }
        else if (isRecast)
        {
            fatMin = (int)(fatMin * configuration.RecastMinimumMultiplier);
            fatMax = (int)(fatMax * configuration.RecastMaximumMultiplier);
        }

        double waitBias = 0.0;
        if (lastWaitMs > configuration.WaitBiasThresholdMs)
            waitBias = Math.Min(configuration.WaitBiasMaximum,
                (lastWaitMs - configuration.WaitBiasThresholdMs) / configuration.WaitBiasDurationMs);

        int holdMs = SampleHumanHold(fatMin, fatMax);
        holdMs = (int)(holdMs * (1.0 + waitBias));
        holdMs = Math.Max(fatMin, Math.Min(fatMax, holdMs));

        if (isReel && source.NextDouble() < configuration.MicroHesitationChance)
            System.Threading.Thread.Sleep(source.Next(configuration.MicroHesitationMinimumMs,
                configuration.MicroHesitationMaximumMs + 1));

        int actualHoldMs;
        bool sent = FishingWindows.PressKey(game, key, holdMs, out actualHoldMs);
        if (sent && key == fishingKey && source.NextDouble() < configuration.DoubleTapChance)
        {
            System.Threading.Thread.Sleep(source.Next(configuration.DoubleTapGapMinimumMs,
                configuration.DoubleTapGapMaximumMs + 1));
            int dummy;
            FishingWindows.PressKey(game, key, source.Next(configuration.DoubleTapHoldMinimumMs,
                configuration.DoubleTapHoldMaximumMs + 1), out dummy);
        }
        return new FishingInputResult(sent, key, holdMs, actualHoldMs);
    }

    private int SampleHumanHold(int minimum, int maximum)
    {
        if (minimum >= maximum) return minimum;
        Random source = random();
        double mean = Math.Log((minimum + maximum) * 0.5);
        double sample;
        int guard = 0;
        do
        {
            double u1 = 1.0 - source.NextDouble();
            double u2 = 1.0 - source.NextDouble();
            double z = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
            sample = Math.Exp(mean + configuration.HumanHoldSigma * z);
            guard++;
        } while ((sample < minimum || sample > maximum) && guard < 30);
        if (guard >= 30) return source.Next(minimum, maximum + 1);
        return (int)Math.Round(sample);
    }
}

internal sealed class FishingInputResult
{
    internal bool Sent { get; private set; }
    internal Keys Key { get; private set; }
    internal int TargetHoldMs { get; private set; }
    internal int ActualHoldMs { get; private set; }

    internal FishingInputResult(bool sent, Keys key, int targetHoldMs, int actualHoldMs)
    {
        Sent = sent;
        Key = key;
        TargetHoldMs = targetHoldMs;
        ActualHoldMs = actualHoldMs;
    }
}
