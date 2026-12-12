using System;
using System.Drawing;

public enum FishingPhase
{
    Stopped, Watching, WaitingToRecast, Settling, Locating, WaitingToReel, SkippedBite, ApplyingLure,
    WaitingForCast, WaitingForRetry, WaitingAfterTimeout
}

public sealed class FishingCycle
{
    private enum CastReason { Normal, MissedCue, MaximumGap, Skipped, MaximumGapAfterSkip, MaximumGapAfterReel }

    private readonly FishingConfiguration configuration;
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
    private Func<bool> pressEmptyReelKey;
    private Func<bool> pressExitKey;
    private Action<string, string> log;
    private long sessionDurationMs;
    private long? firstCastForExit;
    private Action beforeMarkedCast;
    private int lureWaitMs, lureIntervalMs;
    private long lureTimerStart;
    private CastReason deferredCast;
    private CastReason postTimeoutReason;
    private long postTimeoutUntil;
    private bool postTimeoutReady;
    private bool skipProtectionNextCast;
    private long lastCastSentAt;
    private bool hasCastSentAt;
    private long suppressUntil;
    private const int CastInFlightMs = 800;
    // A watched cast this old with quiet water is treated as a miss without waiting for expiry.
    private const int EmptyCastMs = 28000;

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
        : this(minReactionMs, maxReactionMs, minRecastMs, maxRecastMs, skipPercent, random,
            castTimeoutMs, castVariationMs, maxCastGapMs, guardSoundRecovery, allowSilentRetry,
            timingJitterMs, new FishingConfiguration())
    { }

    public FishingCycle(int minReactionMs, int maxReactionMs, int minRecastMs, int maxRecastMs,
                        int skipPercent, Random random, int castTimeoutMs, int castVariationMs,
                        int maxCastGapMs, bool guardSoundRecovery, bool allowSilentRetry,
                        int timingJitterMs, FishingConfiguration configuration)
    {
        if (configuration == null) throw new ArgumentNullException("configuration");
        this.configuration = configuration;
        if (configuration.SettleMs < 0 || configuration.ConfirmLocationMs < 0
            || configuration.LocationTolerance < 0 || configuration.FishingChannelMs <= 0
            || configuration.EarliestSafeRetryExtraMs < 0 || configuration.MarkedAcquisitionMs <= 0
            || configuration.ReelFreshnessMs < 0)
            throw new ArgumentException("Fishing timing configuration contains an invalid value.", "configuration");
        if (minReactionMs < 0) throw new ArgumentOutOfRangeException("minReactionMs");
        if (maxReactionMs < minReactionMs) throw new ArgumentOutOfRangeException("maxReactionMs");
        if (minRecastMs < 0) throw new ArgumentOutOfRangeException("minRecastMs");
        if (maxRecastMs < minRecastMs) throw new ArgumentOutOfRangeException("maxRecastMs");
        if (skipPercent < 0 || skipPercent > 100) throw new ArgumentOutOfRangeException("skipPercent");
        if (castTimeoutMs <= configuration.SettleMs + configuration.ConfirmLocationMs)
            throw new ArgumentOutOfRangeException("castTimeoutMs");
        if (castVariationMs < 0 || (long)castTimeoutMs - castVariationMs <= configuration.SettleMs + configuration.ConfirmLocationMs
            || (long)castTimeoutMs + castVariationMs > int.MaxValue)
            throw new ArgumentOutOfRangeException("castVariationMs");
        if (maxCastGapMs <= configuration.SettleMs + configuration.ConfirmLocationMs)
            throw new ArgumentOutOfRangeException("maxCastGapMs");
        if (timingJitterMs < 0) throw new ArgumentOutOfRangeException("timingJitterMs");
        if (configuration.RealisedMissChance < 0 || configuration.RealisedMissChance > 1
            || configuration.PostTimeoutDelayMinMs < 0
            || configuration.PostTimeoutDelayMaxMs < configuration.PostTimeoutDelayMinMs
            || configuration.EmptyReelPauseMinMs < 0
            || configuration.EmptyReelPauseMaxMs < configuration.EmptyReelPauseMinMs
            || configuration.WalkedAwayChance < 0 || configuration.WalkedAwayChance > 1
            || configuration.WalkedAwayMinMs < 0
            || configuration.WalkedAwayMaxMs < configuration.WalkedAwayMinMs
            || configuration.FocusLossChance < 0 || configuration.FocusLossChance > 1
            || configuration.FocusLossMinMs < 0
            || configuration.FocusLossMaxMs < configuration.FocusLossMinMs)
            throw new ArgumentException("Post-timeout configuration contains an invalid value.", "configuration");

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

    public void ConfigureEmptyReel(Func<bool> pressEmptyReelKey)
    {
        if (Phase != FishingPhase.Stopped) throw new InvalidOperationException("Stop fishing before changing the empty-reel setting.");
        this.pressEmptyReelKey = pressEmptyReelKey;
    }

    public void SetLogger(Action<string, string> logger)
    {
        log = logger;
    }

    public void NotifyCastSent(long nowMs)
    {
        lastCastSentAt = nowMs;
        hasCastSentAt = true;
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
                StopReason = "Session timer elapsed. Fishing stopped. F12 could not be sent to WoW.";
                return true;
            }
        }
        catch (Exception ex)
        {
            StopReason = "Session timer elapsed. Fishing stopped. F12 could not be sent. " + ex.Message;
            return true;
        }
        StopReason = "Session timer elapsed. Fishing stopped and F12 was sent to WoW.";
        ReportInput(nowMs, "Exit macro (F12)");
        return true;
    }

    private void StopForNewMark(string reason)
    {
        Stop();
        StopReason = reason + " Point at your bobber and press F2 after your next manual cast.";
    }

    private void ScheduleNextLure(long nowMs)
    {
        lureTimerStart = nowMs;
        int baseInterval = random.Next(configuration.LureBaseMinimumIntervalMs,
            configuration.LureBaseMaximumIntervalMs + 1);
        int jitter = random.Next(-configuration.LureIntervalJitterMs,
            configuration.LureIntervalJitterMs + 1);
        lureIntervalMs = Math.Max(configuration.LureMinimumIntervalMs, baseInterval + jitter);
        if (random.NextDouble() < configuration.LureExtensionChancePercent / 100.0)
            lureIntervalMs += random.Next(configuration.LureExtensionMinimumMs,
                configuration.LureExtensionMaximumMs + 1);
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
        postTimeoutReady = false;
        skipProtectionNextCast = false;
        hasCastSentAt = false;
        suppressUntil = 0;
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
        postTimeoutReady = false;
        skipProtectionNextCast = false;
        hasCastSentAt = false;
        suppressUntil = 0;
    }

    public long? RemainingDelayMs(long nowMs)
    {
        if (Phase == FishingPhase.WaitingToReel) return Math.Max(0L, reactionDelayMs - (nowMs - biteAt));
        if (Phase == FishingPhase.WaitingToRecast) return Math.Max(0L, recastDelayMs - (nowMs - reeledAt));
        if (Phase == FishingPhase.ApplyingLure) return Math.Max(0L, lureWaitMs - (nowMs - lureTimerStart));
        if (Phase == FishingPhase.WaitingAfterTimeout) return Math.Max(0L, postTimeoutUntil - nowMs);
        return null;
    }

    public void Tick(long nowMs, Func<bool> hearsBite, Func<bool> pressKey)
    {
        Tick(nowMs, hearsBite, null, null, pressKey);
    }

    public void Tick(long nowMs, Func<bool> hearsBite, Func<bool> pressKey, bool castSoundHeard)
    {
        Tick(nowMs, hearsBite, pressKey, castSoundHeard, false, false, false);
    }

    public void Tick(long nowMs, Func<bool> hearsBite, Func<bool> pressKey, bool castSoundHeard,
                     bool lootSoundHeard, bool lureSoundHeard, bool emptyCastConfirmed)
    {
        if (castSoundHeard) ConfirmCastSound(nowMs);
        if (lootSoundHeard) ConfirmLootSound(nowMs);
        if (lureSoundHeard && Phase != FishingPhase.Stopped && log != null)
            log("lure_sound_confirmed", Phase.ToString());
        if (emptyCastConfirmed) ConfirmEmptyCast(nowMs, pressKey);
        Tick(nowMs, hearsBite, null, null, pressKey);
    }

    // Loot means a catch ended the channel, whether or not this cycle sent the reel.
    public void ConfirmLootSound(long nowMs)
    {
        if (Phase == FishingPhase.Stopped) return;
        if (log != null) log("loot_sound_confirmed", Phase.ToString());
        if (Phase == FishingPhase.Watching || Phase == FishingPhase.WaitingToReel
            || Phase == FishingPhase.SkippedBite)
        {
            // Recast on the normal human recast delay instead of waiting out the channel.
            reeledAt = nowMs;
            Phase = FishingPhase.WaitingToRecast;
        }
    }

    // Quiet water late in a watched cast: start the usual post-timeout handling a little early.
    private void ConfirmEmptyCast(long nowMs, Func<bool> pressKey)
    {
        if (Phase != FishingPhase.Watching) return;
        long castAge = nowMs - castStarted;
        if (castAge < EmptyCastMs || castAge >= castExpiryMs) return;
        if (log != null) log("empty_cast_confirmed", castAge.ToString());
        StartPostTimeout(nowMs, pressKey, CastReason.MissedCue);
    }

    // A heard cast sound is hard proof the channel has begun, whatever the cycle believed.
    public void ConfirmCastSound(long nowMs)
    {
        if (Phase == FishingPhase.Stopped) return;
        NotifyCastSent(nowMs);
        if (log != null) log("cast_sound_confirmed", Phase.ToString());
        if (Phase == FishingPhase.WaitingForCast)
        {
            ConfirmManualCast(nowMs);
        }
        else if (Phase == FishingPhase.WaitingForRetry || Phase == FishingPhase.WaitingAfterTimeout)
        {
            // A cast took while a retry was pending: adopt it instead of casting again.
            postTimeoutReady = false;
            BeginCast(nowMs);
            Phase = FishingPhase.Settling;
        }
    }

    public void Tick(long nowMs, Func<bool> seesBite, Func<Point?> locateBobber,
                     Action<Point> armBobber, Func<bool> pressKey)
    {
        if (Phase == FishingPhase.Stopped || TryExitSession(nowMs) || Phase == FishingPhase.WaitingForCast) return;
        long castAge = nowMs - castStarted;
        if (Phase == FishingPhase.WaitingAfterTimeout)
        {
            if (nowMs < postTimeoutUntil) return;
            Phase = FishingPhase.WaitingForRetry;
            postTimeoutReady = true;
            TryCastWhenDue(nowMs, pressKey);
            return;
        }
        if (beforeMarkedCast != null)
        {
            if (locateBobber == null || armBobber == null)
            {
                StopForNewMark("Bobber tracking needs a visible bobber.");
                return;
            }
            if ((Phase == FishingPhase.Settling || Phase == FishingPhase.Locating)
                && castAge >= configuration.MarkedAcquisitionMs)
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
        if (GuardChannel && Phase != FishingPhase.WaitingToRecast
            && castAge >= configuration.FishingChannelMs)
        {
            if (beforeMarkedCast != null && !allowSilentRetry)
            {
                StopForNewMark("The marked cast has ended.");
                return;
            }
            Phase = allowSilentRetry ? FishingPhase.WaitingForRetry : FishingPhase.WaitingForCast;
            if (allowSilentRetry && castAge >= configuration.FishingChannelMs
                + configuration.EarliestSafeRetryExtraMs) TryCastWhenDue(nowMs, pressKey);
            return;
        }
        bool afterReel = Phase == FishingPhase.WaitingToRecast;
        if ((!GuardChannel || afterReel) && TryCastWhenDue(nowMs, pressKey)) return;
        if (afterReel || Phase == FishingPhase.SkippedBite) return;

        if (Phase == FishingPhase.Watching)
        {
            if (!seesBite() || Phase == FishingPhase.Stopped) return;
            if (skipProtectionNextCast)
            {
                skipProtectionNextCast = false;
            }
            else if (skipPercent != 0 && random.Next(100) < skipPercent)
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
            if (GuardChannel && nowMs - biteAt - reactionDelayMs > configuration.ReelFreshnessMs)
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

        if (nowMs - castStarted < configuration.SettleMs) return;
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
            Math.Abs(found.Value.X - candidate.Value.X) > configuration.LocationTolerance ||
            Math.Abs(found.Value.Y - candidate.Value.Y) > configuration.LocationTolerance)
        {
            candidate = found;
            candidateSince = nowMs;
            return;
        }
        if (nowMs - candidateSince < configuration.ConfirmLocationMs) return;
        armBobber(found.Value);
        if (Phase == FishingPhase.Stopped) return;
        candidate = null;
        Phase = FishingPhase.Watching;
    }

    private bool TryCastWhenDue(long nowMs, Func<bool> pressKey)
    {
        if (postTimeoutReady)
        {
            if (!CanCastNow(nowMs)) return true;
            postTimeoutReady = false;
            Cast(nowMs, pressKey, postTimeoutReason);
            return true;
        }
        bool afterReel = Phase == FishingPhase.WaitingToRecast;
        long plannedAge = afterReel ? reeledAt - castStarted + recastDelayMs : castExpiryMs;
        bool maxGapFirst = (!GuardChannel || !afterReel) && maxCastGapMs < plannedAge;
        long dueAge = maxGapFirst ? maxCastGapMs : plannedAge;
        if (nowMs - castStarted < dueAge) return false;

        CastReason reason;
        if (afterReel) reason = maxGapFirst ? CastReason.MaximumGapAfterReel : CastReason.Normal;
        else if (skippedCurrentCast) reason = maxGapFirst ? CastReason.MaximumGapAfterSkip : CastReason.Skipped;
        else reason = maxGapFirst ? CastReason.MaximumGap : CastReason.MissedCue;
        if (IsTimeoutRetry(reason))
        {
            StartPostTimeout(nowMs, pressKey, reason);
            return true;
        }
        bool betweenCasts = afterReel || nowMs - castStarted >= configuration.FishingChannelMs;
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
        if (!CanCastNow(nowMs)) return;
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

    // Missed or abandoned cast: optional empty reel, then the human post-timeout pause.
    private void StartPostTimeout(long nowMs, Func<bool> pressKey, CastReason reason)
    {
        postTimeoutReason = reason;
        bool wasRealisedMiss = false;
        if (random.NextDouble() < configuration.RealisedMissChance)
        {
            if (!Send(pressEmptyReelKey ?? pressKey)) return;
            wasRealisedMiss = true;
            skipProtectionNextCast = true;
            Reels++;
            ReportInput(nowMs, "Reel empty line after missed cast");
            if (log != null) log("realised_miss_reel", "reeled empty line");
            int pause = random.Next(configuration.EmptyReelPauseMinMs,
                configuration.EmptyReelPauseMaxMs + 1);
            postTimeoutUntil = nowMs + pause;
        }
        else
        {
            postTimeoutUntil = nowMs;
        }
        int reaction = SamplePostTimeoutDelay();
        postTimeoutUntil += reaction;
        if (wasRealisedMiss)
            postTimeoutUntil += random.Next(1200, 2801);
        if (log != null) log("post_timeout_delay", reaction.ToString());
        if (random.NextDouble() < configuration.WalkedAwayChance)
        {
            int away = random.Next(configuration.WalkedAwayMinMs,
                configuration.WalkedAwayMaxMs + 1);
            postTimeoutUntil += away;
            if (log != null) log("walked_away", away.ToString());
        }
        if (random.NextDouble() < configuration.FocusLossChance)
        {
            int loss = random.Next(configuration.FocusLossMinMs,
                configuration.FocusLossMaxMs + 1);
            postTimeoutUntil += loss;
            if (log != null) log("focus_loss", loss.ToString());
        }
        Phase = FishingPhase.WaitingAfterTimeout;
    }

    private bool IsTimeoutRetry(CastReason reason)
    {
        return reason == CastReason.MissedCue || reason == CastReason.Skipped
            || reason == CastReason.MaximumGapAfterSkip;
    }

    private int SamplePostTimeoutDelay()
    {
        return SampleHumanDelay(configuration.PostTimeoutDelayMinMs,
            configuration.PostTimeoutDelayMaxMs);
    }

    private bool CanCastNow(long nowMs)
    {
        if (nowMs < suppressUntil) return false;
        if (hasCastSentAt && nowMs - lastCastSentAt < CastInFlightMs)
        {
            suppressUntil = lastCastSentAt + CastInFlightMs + 50;
            if (log != null) log("double_cast_suppressed", (nowMs - lastCastSentAt).ToString());
            return false;
        }
        return true;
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

        // Early reel chance raised to 7 %
        if (random.NextDouble() < configuration.EarlyReelChance)
            reaction = (int)(reaction * (configuration.EarlyReelMinimumMultiplier
                + random.NextDouble() * configuration.EarlyReelMultiplierRange));

        reactionDelayMs = Jitter(Math.Max(minReactionMs, reaction), 0);
        recastDelayMs = Jitter(recast, 0);

        int expiry = minExpiryMs == maxExpiryMs ? minExpiryMs : random.Next(minExpiryMs - 1, maxExpiryMs) + 1;
        castExpiryMs = Jitter(expiry, configuration.SettleMs + configuration.ConfirmLocationMs + 1);
    }

    private int SampleCorrelated(int minimum, int maximum, ref int lastValue)
    {
        if (minimum >= maximum) return minimum;
        int raw = SampleHumanDelay(minimum, maximum);
        if (lastValue > 0)
        {
            double stick = configuration.DelayCorrelationMinimum
                + random.NextDouble() * configuration.DelayCorrelationRange;
            raw = (int)Math.Round(raw * (1.0 - stick) + lastValue * stick);
        }
        raw = (int)Math.Round(raw * (1.0 + tempoBias));
        raw = Math.Max(minimum, Math.Min(maximum, raw));
        lastValue = raw;
        tempoBias = tempoBias * configuration.TempoBiasSmoothing
            + (random.NextDouble() - 0.5) * configuration.TempoBiasRange;
        tempoBias = Math.Max(-configuration.TempoBiasLimit,
            Math.Min(configuration.TempoBiasLimit, tempoBias));
        return raw;
    }

    private int SampleHumanDelay(int minimum, int maximum)
    {
        if (minimum >= maximum) return minimum;
        double mean = Math.Log((minimum + maximum) * 0.5);
        double sample;
        int guard = 0;
        do
        {
            double u1 = 1.0 - random.NextDouble();
            double u2 = 1.0 - random.NextDouble();
            double z = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
            sample = Math.Exp(mean + configuration.HumanDelaySigma * z);
            guard++;
        } while ((sample < minimum || sample > maximum) && guard < 40);
        if (guard >= 40) return SampleHumanDelayMixture(minimum, maximum);
        return (int)Math.Round(sample);
    }

    private int SampleHumanDelayMixture(int minimum, int maximum)
    {
        if (minimum >= maximum) return minimum;
        double mid = (minimum + maximum) * 0.5;
        bool alert = random.NextDouble() < configuration.AlertSampleChance;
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