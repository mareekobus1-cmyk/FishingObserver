using System;
using System.Collections.Generic;
using System.Windows.Forms;

internal sealed class FishingInputTiming
{
    private readonly FishingConfiguration configuration;
    private readonly Func<Random> random;
    private double attentionDrift;
    private long lastAttentionUpdate;
    private readonly Queue<int> recentHolds = new Queue<int>();
    private FishingServoPresser servoPresser;
    internal double AttentionDrift { get { return attentionDrift; } }

    internal void SetServoPresser(FishingServoPresser presser)
    {
        servoPresser = presser;
    }

    internal FishingInputTiming(FishingConfiguration configuration, Func<Random> random)
    {
        this.configuration = configuration ?? throw new ArgumentNullException("configuration");
        this.random = random ?? throw new ArgumentNullException("random");
    }

    internal void ResetAttention(long now)
    {
        attentionDrift = 0;
        lastAttentionUpdate = now;
        recentHolds.Clear();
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
        int minimum, int maximum, long sessionElapsedMs, long lastWaitMs, Action<string, string> log)
    {
        Random source = random();
        double arc = 1.0 + Math.Min(configuration.SessionArcMaximum,
            sessionElapsedMs / configuration.SessionArcDurationMs);
        int fatMin = (int)(minimum * arc);
        int fatMax = (int)(maximum * arc);
        if (fatMin > fatMax) fatMax = fatMin;

        bool isReel = key == fishingKey &&
            (phase == FishingPhase.WaitingToReel || phase == FishingPhase.SkippedBite);
        bool isLure = key == Keys.F4;
        bool isRecast = key == fishingKey && phase == FishingPhase.WaitingToRecast;
        bool isExit = key == Keys.F12;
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

        // Higher-order correlation
        if (recentHolds.Count >= 2)
        {
            int[] arr = recentHolds.ToArray();
            int prev = arr[arr.Length - 1];
            int prev2 = arr[arr.Length - 2];
            holdMs = (int)(holdMs * 0.70 + prev * 0.20 + prev2 * 0.10);
            holdMs = Math.Max(fatMin, Math.Min(fatMax, holdMs));
        }
        if (recentHolds.Count == 5) recentHolds.Dequeue();
        recentHolds.Enqueue(holdMs);

        if (isReel && source.NextDouble() < configuration.MicroHesitationChance)
        {
            int micro = source.Next(configuration.MicroHesitationMinimumMs, configuration.MicroHesitationMaximumMs + 1);
            System.Threading.Thread.Sleep(micro);
            if (log != null) log("micro_hesitation", micro.ToString());
        }

        if (isReel && source.NextDouble() < configuration.DistractionPauseChance)
        {
            int pause = source.Next(configuration.DistractionPauseMinMs, configuration.DistractionPauseMaxMs + 1);
            System.Threading.Thread.Sleep(pause);
            if (log != null) log("distraction_pause", pause.ToString());
        }

        if (source.NextDouble() < configuration.LongHoldChance)
        {
            holdMs = (int)(holdMs * configuration.LongHoldMultiplier);
            if (log != null) log("long_hold", holdMs.ToString());
        }

        int actualHoldMs;
        bool sent;
        if (servoPresser != null && IsServoKey(key))
            sent = servoPresser.Press(key, holdMs, out actualHoldMs);
        else if (configuration.EnableSoftwareInputFallback)
            sent = FishingWindows.PressKey(game, key, holdMs, out actualHoldMs);
        else
        {
            actualHoldMs = 0;
            sent = false;
            if (log != null) log("software_input_disabled", key.ToString());
        }
        if (sent)
        {
            string kind = isReel ? "reel" : isLure ? "lure" : isRecast ? "recast" : isExit ? "exit" : "other";
            if (log != null) log("keypress", key + "," + holdMs + "," + actualHoldMs + "," + kind);

            if (key != fishingKey && source.NextDouble() < configuration.DoubleTapChance)
            {
                int gap = source.Next(configuration.DoubleTapGapMinimumMs, configuration.DoubleTapGapMaximumMs + 1);
                System.Threading.Thread.Sleep(gap);
                int dummy;
                int doubleTapHold = source.Next(configuration.DoubleTapHoldMinimumMs,
                    configuration.DoubleTapHoldMaximumMs + 1);
                if (servoPresser != null && IsServoKey(key))
                    servoPresser.Press(key, doubleTapHold, out dummy);
                else
                    FishingWindows.PressKey(game, key, doubleTapHold, out dummy);
                if (log != null) log("double_tap", gap.ToString());
            }
        }
        return new FishingInputResult(sent, key, holdMs, actualHoldMs);
    }

    private static bool IsServoKey(Keys key)
    {
        return key == Keys.F4 || key == Keys.F8 || key == Keys.F12;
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