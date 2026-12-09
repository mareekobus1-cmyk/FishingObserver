using System;
using System.Drawing;

public enum FishingPhase
{
    Stopped, Watching, WaitingToRecast, Settling, Locating, WaitingToReel, SkippedBite, ApplyingLure, WaitingForCast, WaitingForRetry
}

public sealed class FishingCycle
{
    private const int SettleMs = 1200;
    private const int ConfirmLocationMs = 75;
    private const int LocationTolerance = 12;
    private const int FishingChannelMs = 30000;
    private const int EarliestSafeRetryMs = FishingChannelMs + 1000;
    private const int MarkedAcquisitionMs = 5000;
    private const int ReelFreshnessMs = 500;

    private enum CastReason { Normal, MissedCue, MaximumGap, Skipped, MaximumGapAfterSkip, MaximumGapAfterReel }

    private readonly int minReactionMs, maxReactionMs, minRecastMs, maxRecastMs;
    private readonly bool guardSoundRecovery, allowSilentRetry;
    private readonly int timingJitterMs;
    private int skipPercent;
    private readonly Random random;
    private readonly int minExpiryMs, maxExpiryMs, maxCastGapMs;

    private int reactionDelayMs, recastDelayMs, castExpiryMs;
    private bool skippedCurrentCast;
    private long castStarted;
    private long biteAt;
    private long reeledAt;
    private long candidateSince;
    private Point? candidate;
    private Func<bool> pressLureKey;
    private Func<bool> pressExitKey;
    private long sessionDurationMs;
    private long? firstCastForExit;
    private Action beforeMarkedCast;
    private int lureWaitMs, lureIntervalMs;
    private long lureTimerStart;
    private CastReason deferredCast;

    private int lastReactionMs;
    private int lastRecastMs;
    private double tempoBias;

    private int residualReactionBonusMs;
    private int residualCastsRemaining;

    public FishingPhase Phase { get; private set; }
    public int Reels { get; private set; }
    public int Casts { get; private set; }
    public int TimeoutRecasts { get; private set; }
    public int MaxGapRecasts { get; private set; }
    public int SkippedBites { get; private set; }
    public int LurePresses { get; private set; }
    public string StopReason { get; private set; }
    public event Action<long, string> InputSent;

    private bool GuardChannel { get { return guardSoundRecovery || beforeMarkedCast != null; } }

    public FishingCycle(int minReactionMs, int maxReactionMs, int minRecastMs, int maxRecastMs,
                        int skipPercent, Random random = null, int castTimeoutMs = 32000,
                        int castVariationMs = 0, int maxCastGapMs = int.MaxValue,
                        bool guardSoundRecovery = false, bool allowSilentRetry = true,
                        int timingJitterMs = 0)
    {
        if (minReactionMs < 0) throw new ArgumentOutOfRangeException("minReactionMs");
        if (maxReactionMs < minReactionMs) throw new ArgumentOutOfRangeException("maxReactionMs");
        if (minRecastMs < 0) throw new ArgumentOutOfRangeException("minRecastMs");
        if (maxRecastMs < minRecastMs) throw new ArgumentOutOfRangeException("maxRecastMs");
        if (skipPercent < 0 || skipPercent > 100) throw new ArgumentOutOfRangeException("skipPercent");
        if (castTimeoutMs <= SettleMs + ConfirmLocationMs)
            throw new ArgumentOutOfRangeException("castTimeoutMs");
        if (castVariationMs < 0 || (long)castTimeoutMs - castVariationMs <= SettleMs + ConfirmLocationMs
            || (long)castTimeoutMs + castVariationMs > int.MaxValue)
            throw new ArgumentOutOfRangeException("castVariationMs");
        if (maxCastGapMs <= SettleMs + ConfirmLocationMs)
            throw new ArgumentOutOfRangeException("maxCastGapMs");
        if (timingJitterMs < 0) throw new ArgumentOutOfRangeException("timingJitterMs");

        this.minReactionMs = minReactionMs;
        this.maxReactionMs = maxReactionMs;
        this.minRecastMs = minRecastMs;
        this.maxRecastMs = maxRecastMs;
        this.skipPercent = skipPercent;
        this.random = random ?? new Random();
        minExpiryMs = castTimeoutMs - castVariationMs;
        maxExpiryMs = castTimeoutMs + castVariationMs;
        this.maxCastGapMs = maxCastGapMs;
        this.guardSoundRecovery = guardSoundRecovery;
        this.allowSilentRetry = allowSilentRetry;
        this.timingJitterMs = timingJitterMs;
        Stop();
    }

    public void SetSkipPercent(int value)
    {
        skipPercent = Math.Max(0, Math.Min(40, value));
    }

    public void ApplyResidualTension(int extraReactionMs, int casts)
    {
        residualReactionBonusMs = extraReactionMs;
        residualCastsRemaining = casts;
    }

    public void ConfigureLure(Func<bool> pressLureKey, int waitMs = 6000)
    {
        if (Phase != FishingPhase.Stopped) throw new InvalidOperationException("Stop fishing before changing the lure setting.");
        if (waitMs <= 0) throw new ArgumentOutOfRangeException("waitMs");
        this.pressLureKey = pressLureKey;
        lureWaitMs = waitMs;
    }

    public void ConfigureMarkedBobber(Action beforeCast)
    {
        if (Phase != FishingPhase.Stopped) throw new InvalidOperationException("Stop fishing before changing bobber tracking.");
        if (beforeCast == null) throw new ArgumentNullException("beforeCast");
        beforeMarkedCast = beforeCast;
    }

    public void ConfigureSessionExit(Func<bool> pressExitKey)
    {
        ConfigureSessionExit(pressExitKey, TimeSpan.FromHours(3));
    }

    public void ConfigureSessionExit(Func<bool> pressExitKey, TimeSpan duration)
    {
        if (Phase != FishingPhase.Stopped) throw new InvalidOperationException("Stop fishing before changing the exit timer.");
        if (duration.Ticks <= 0 || duration.Ticks % TimeSpan.TicksPerMillisecond != 0)
            throw new ArgumentOutOfRangeException("duration", "Choose a positive duration in whole milliseconds.");
        sessionDurationMs = duration.Ticks / TimeSpan.TicksPerMillisecond;
        this.pressExitKey = pressExitKey;
    }

    public long? ExitRemainingMs(long nowMs)
    {
        if (!firstCastForExit.HasValue) return null;
        return Math.Max(0L, sessionDurationMs - (nowMs - firstCastForExit.Value));
    }

    public bool TryExitSession(long nowMs)
    {
        if (!firstCastForExit.HasValue || nowMs - firstCastForExit.Value < sessionDurationMs) return false;
        Stop();
        try
        {
            if (!pressExitKey())
            {
                StopReason = "Session timer elapsed. Fishing stopped. F10 could not be sent to WoW.";
                return true;
            }
        }
        catch (Exception ex)
        {
            StopReason = "Session timer elapsed. Fishing stopped. F10 could not be sent. " + ex.Message;
            return true;
        }
        StopReason = "Session timer elapsed. Fishing stopped and F10 was sent to WoW.";
        ReportInput(nowMs, "Exit macro (F10)");
        return true;
    }

    private void StopForNewMark(string reason)
    {
        Stop();
        StopReason = reason + " Point at your bobber and press F8 after your next manual cast.";
    }

    private void ScheduleNextLure(long nowMs)
    {
        lureTimerStart = nowMs;
        int baseInterval = random.Next(7 * 60000, 13 * 60000 + 1);
        int jitter = random.Next(-45000, 45001);
        lureIntervalMs = Math.Max(5 * 60000, baseInterval + jitter);
        if (random.NextDouble() < 0.08)
            lureIntervalMs += random.Next(4 * 60000, 8 * 60000);
    }

    public void Start(long nowMs)
    {
        StartAwaitingCast(nowMs);
        ConfirmManualCast(nowMs);
        Phase = FishingPhase.Watching;
    }

    public void StartAwaitingCast(long nowMs)
    {
        Reels = Casts = TimeoutRecasts = MaxGapRecasts = SkippedBites = LurePresses = 0;
        firstCastForExit = null;
        lureIntervalMs = 0;
        lastReactionMs = 0;
        lastRecastMs = 0;
        tempoBias = 0;
        residualReactionBonusMs = 0;
        residualCastsRemaining = 0;
        StopReason = "";
        Phase = FishingPhase.WaitingForCast;
    }

    public void ConfirmManualCast(long nowMs)
    {
        if (Phase != FishingPhase.WaitingForCast) return;
        BeginCast(nowMs);
        if (pressExitKey != null && !firstCastForExit.HasValue) firstCastForExit = nowMs;
        if (pressLureKey != null && lureIntervalMs == 0) ScheduleNextLure(nowMs);
        Phase = FishingPhase.Settling;
    }

    public void Stop()
    {
        Phase = FishingPhase.Stopped;
        firstCastForExit = null;
        StopReason = "";
        candidate = null;
    }

    public long? RemainingDelayMs(long nowMs)
    {
        if (Phase == FishingPhase.WaitingToReel) return Math.Max(0L, reactionDelayMs - (nowMs - biteAt));
        if (Phase == FishingPhase.WaitingToRecast) return Math.Max(0L, recastDelayMs - (nowMs - reeledAt));
        if (Phase == FishingPhase.ApplyingLure) return Math.Max(0L, lureWaitMs - (nowMs - lureTimerStart));
        return null;
    }

    public void Tick(long nowMs, Func<bool> hearsBite, Func<bool> pressKey)
    {
        Tick(nowMs, hearsBite, null, null, pressKey);
    }

    public void Tick(long nowMs, Func<bool> seesBite, Func<Point?> locateBobber,
                     Action<Point> armBobber, Func<bool> pressKey)
    {
        if (Phase == FishingPhase.Stopped || TryExitSession(nowMs) || Phase == FishingPhase.WaitingForCast) return;
        long castAge = nowMs - castStarted;
        if (beforeMarkedCast != null)
        {
            if (locateBobber == null || armBobber == null)
            {
                StopForNewMark("Bobber tracking needs a visible bobber.");
                return;
            }
            if ((Phase == FishingPhase.Settling || Phase == FishingPhase.Locating) && castAge >= MarkedAcquisitionMs)
            {
                StopForNewMark("Could not confirm the new bobber within five seconds.");
                return;
            }
        }
        if (Phase == FishingPhase.ApplyingLure)
        {
            if (nowMs - lureTimerStart >= lureWaitMs) Cast(nowMs, pressKey, deferredCast);
            return;
        }
        if (GuardChannel && Phase != FishingPhase.WaitingToRecast && castAge >= FishingChannelMs)
        {
            if (beforeMarkedCast != null && !allowSilentRetry)
            {
                StopForNewMark("The marked cast has ended.");
                return;
            }
            Phase = allowSilentRetry ? FishingPhase.WaitingForRetry : FishingPhase.WaitingForCast;
            if (allowSilentRetry && castAge >= EarliestSafeRetryMs) TryCastWhenDue(nowMs, pressKey);
            return;
        }
        bool afterReel = Phase == FishingPhase.WaitingToRecast;
        if ((!GuardChannel || afterReel) && TryCastWhenDue(nowMs, pressKey)) return;
        if (afterReel || Phase == FishingPhase.SkippedBite) return;

        if (Phase == FishingPhase.Watching)
        {
            if (!seesBite() || Phase == FishingPhase.Stopped) return;
            if (skipPercent != 0 && random.Next(100) < skipPercent)
            {
                SkippedBites++;
                skippedCurrentCast = true;
                Phase = FishingPhase.SkippedBite;
                return;
            }
            biteAt = nowMs;
            Phase = FishingPhase.WaitingToReel;
        }
        if (Phase == FishingPhase.WaitingToReel)
        {
            if (GuardChannel && nowMs - biteAt - reactionDelayMs > ReelFreshnessMs)
            {
                Phase = FishingPhase.Watching;
                return;
            }
            if (nowMs - biteAt >= reactionDelayMs && Send(pressKey))
            {
                Reels++;
                reeledAt = nowMs;
                Phase = FishingPhase.WaitingToRecast;
                ReportInput(nowMs, "Reel after cue");
            }
            return;
        }

        if (nowMs - castStarted < SettleMs) return;
        if (locateBobber == null)
        {
            Phase = FishingPhase.Watching;
            return;
        }
        Phase = FishingPhase.Locating;
        Point? found = locateBobber();
        if (Phase == FishingPhase.Stopped) return;
        if (!found.HasValue)
        {
            candidate = null;
            return;
        }
        if (!candidate.HasValue ||
            Math.Abs(found.Value.X - candidate.Value.X) > LocationTolerance ||
            Math.Abs(found.Value.Y - candidate.Value.Y) > LocationTolerance)
        {
            candidate = found;
            candidateSince = nowMs;
            return;
        }
        if (nowMs - candidateSince < ConfirmLocationMs) return;
        armBobber(found.Value);
        if (Phase == FishingPhase.Stopped) return;
        candidate = null;
        Phase = FishingPhase.Watching;
    }

    private bool TryCastWhenDue(long nowMs, Func<bool> pressKey)
    {
        bool afterReel = Phase == FishingPhase.WaitingToRecast;
        long plannedAge = afterReel ? reeledAt - castStarted + recastDelayMs : castExpiryMs;
        bool maxGapFirst = (!GuardChannel || !afterReel) && maxCastGapMs < plannedAge;
        long dueAge = maxGapFirst ? maxCastGapMs : plannedAge;
        if (nowMs - castStarted < dueAge) return false;

        CastReason reason;
        if (afterReel) reason = maxGapFirst ? CastReason.MaximumGapAfterReel : CastReason.Normal;
        else if (skippedCurrentCast) reason = maxGapFirst ? CastReason.MaximumGapAfterSkip : CastReason.Skipped;
        else reason = maxGapFirst ? CastReason.MaximumGap : CastReason.MissedCue;
        bool betweenCasts = afterReel || nowMs - castStarted >= FishingChannelMs;
        if (betweenCasts && pressLureKey != null && nowMs - lureTimerStart >= lureIntervalMs)
        {
            if (!pressLureKey())
            {
                Stop();
                StopReason = "The lure key could not be sent to the active game window.";
                return true;
            }
            LurePresses++;
            deferredCast = reason;
            ScheduleNextLure(nowMs);
            Phase = FishingPhase.ApplyingLure;
            ReportInput(nowMs, "Apply lure");
        }
        else Cast(nowMs, pressKey, reason);
        return true;
    }

    private void Cast(long nowMs, Func<bool> pressKey, CastReason reason)
    {
        if (beforeMarkedCast != null)
        {
            try { beforeMarkedCast(); }
            catch (Exception ex) { StopForNewMark("Could not capture the water before casting. " + ex.Message); return; }
            if (Phase == FishingPhase.Stopped) return;
        }
        if (!Send(pressKey)) return;
        Casts++;
        string action;
        switch (reason)
        {
            case CastReason.MaximumGap: MaxGapRecasts++; action = "Retry at maximum cast gap"; break;
            case CastReason.MaximumGapAfterSkip: MaxGapRecasts++; action = "Retry at maximum cast gap after skipped bite"; break;
            case CastReason.MaximumGapAfterReel: MaxGapRecasts++; action = "Recast at maximum cast gap after reel"; break;
            case CastReason.MissedCue: TimeoutRecasts++; action = "Retry after missed-cast timeout"; break;
            case CastReason.Skipped: action = "Retry after skipped bite expired"; break;
            default: action = "Recast after reel"; break;
        }
        BeginCast(nowMs);
        Phase = FishingPhase.Settling;
        ReportInput(nowMs, action);
    }

    private void ReportInput(long nowMs, string action)
    {
        var handler = InputSent;
        if (handler != null) handler(nowMs, action);
    }

    private void BeginCast(long nowMs)
    {
        candidate = null;
        skippedCurrentCast = false;
        castStarted = nowMs;

        int reaction = SampleCorrelated(minReactionMs, maxReactionMs, ref lastReactionMs);
        int recast = SampleCorrelated(minRecastMs, maxRecastMs, ref lastRecastMs);

        if (residualCastsRemaining > 0)
        {
            reaction += residualReactionBonusMs;
            residualCastsRemaining--;
        }

        if (random.NextDouble() < 0.04)
            reaction = (int)(reaction * (0.70 + random.NextDouble() * 0.15));

        reactionDelayMs = Jitter(Math.Max(minReactionMs, reaction), 0);
        recastDelayMs = Jitter(recast, 0);

        int expiry = minExpiryMs == maxExpiryMs ? minExpiryMs : random.Next(minExpiryMs - 1, maxExpiryMs) + 1;
        castExpiryMs = Jitter(expiry, SettleMs + ConfirmLocationMs + 1);
    }

    private int SampleCorrelated(int minimum, int maximum, ref int lastValue)
    {
        if (minimum >= maximum) return minimum;
        int raw = SampleHumanDelay(minimum, maximum);
        if (lastValue > 0)
        {
            double stick = 0.18 + random.NextDouble() * 0.08;
            raw = (int)Math.Round(raw * (1.0 - stick) + lastValue * stick);
        }
        raw = (int)Math.Round(raw * (1.0 + tempoBias));
        raw = Math.Max(minimum, Math.Min(maximum, raw));
        lastValue = raw;
        tempoBias = tempoBias * 0.92 + (random.NextDouble() - 0.5) * 0.06;
        tempoBias = Math.Max(-0.15, Math.Min(0.15, tempoBias));
        return raw;
    }

    private int SampleHumanDelay(int minimum, int maximum)
    {
        if (minimum >= maximum) return minimum;
        double mean = Math.Log((minimum + maximum) * 0.5);
        const double sigma = 0.34;
        double sample;
        int guard = 0;
        do
        {
            double u1 = 1.0 - random.NextDouble();
            double u2 = 1.0 - random.NextDouble();
            double z = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
            sample = Math.Exp(mean + sigma * z);
            guard++;
        } while ((sample < minimum || sample > maximum) && guard < 40);
        if (guard >= 40) return SampleHumanDelayMixture(minimum, maximum);
        return (int)Math.Round(sample);
    }

    private int SampleHumanDelayMixture(int minimum, int maximum)
    {
        if (minimum >= maximum) return minimum;
        double mid = (minimum + maximum) * 0.5;
        bool alert = random.NextDouble() < 0.70;
        double centre = alert ? minimum + (mid - minimum) * 0.55 : mid + (maximum - mid) * 0.40;
        double spread = alert ? (mid - minimum) * 0.35 : (maximum - mid) * 0.45;
        int sample;
        int guard = 0;
        do
        {
            double u1 = 1.0 - random.NextDouble();
            double u2 = 1.0 - random.NextDouble();
            double z = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
            sample = (int)Math.Round(centre + z * spread);
            guard++;
        } while ((sample < minimum || sample > maximum) && guard < 40);
        if (guard >= 40) return random.Next(minimum, maximum + 1);
        return sample;
    }

    private int Jitter(int value, int minimum)
    {
        if (timingJitterMs == 0) return value;
        long jitter = random.Next(-timingJitterMs, timingJitterMs + 1);
        long result = value + jitter;
        return (int)Math.Max(minimum, Math.Min(int.MaxValue, result));
    }

    private bool Send(Func<bool> pressKey)
    {
        if (pressKey()) return true;
        Stop();
        StopReason = "The fishing key could not be sent to the active game window.";
        return false;
    }
}