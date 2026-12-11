using System;

public sealed class FishingConfiguration
{
    public int SettleMs { get; set; } = 1200;
    public int ConfirmLocationMs { get; set; } = 75;
    public int LocationTolerance { get; set; } = 12;
    public int FishingChannelMs { get; set; } = 30000;
    public int EarliestSafeRetryExtraMs { get; set; } = 1000;
    public int MarkedAcquisitionMs { get; set; } = 5000;
    public int ReelFreshnessMs { get; set; } = 500;

    public int LureMinimumIntervalMs { get; set; } = 5 * 60000;
    public int LureBaseMinimumIntervalMs { get; set; } = 7 * 60000;
    public int LureBaseMaximumIntervalMs { get; set; } = 13 * 60000;
    public int LureIntervalJitterMs { get; set; } = 45000;
    public int LureExtensionChancePercent { get; set; } = 8;
    public int LureExtensionMinimumMs { get; set; } = 4 * 60000;
    public int LureExtensionMaximumMs { get; set; } = 8 * 60000;

    public double EarlyReelChance { get; set; } = 0.07;
    public double EarlyReelMinimumMultiplier { get; set; } = 0.70;
    public double EarlyReelMultiplierRange { get; set; } = 0.15;
    public double DelayCorrelationMinimum { get; set; } = 0.18;
    public double DelayCorrelationRange { get; set; } = 0.08;
    public double TempoBiasSmoothing { get; set; } = 0.92;
    public double TempoBiasRange { get; set; } = 0.06;
    public double TempoBiasLimit { get; set; } = 0.15;
    public double HumanDelaySigma { get; set; } = 0.34;
    public double HumanHoldSigma { get; set; } = 0.33;
    public double AlertSampleChance { get; set; } = 0.70;
    public int AttentionUpdateIntervalMs { get; set; } = 8000;
    public double AttentionSmoothing { get; set; } = 0.80;
    public double AttentionDriftRange { get; set; } = 0.18;
    public double AttentionDriftLimit { get; set; } = 0.25;

    public double SessionArcMaximum { get; set; } = 0.35;
    public double SessionArcDurationMs { get; set; } = 3600000.0;
    public int WaitBiasThresholdMs { get; set; } = 2800;
    public double WaitBiasMaximum { get; set; } = 0.22;
    public double WaitBiasDurationMs { get; set; } = 14000.0;
    public double ReelMinimumMultiplier { get; set; } = 1.08;
    public double ReelMaximumMultiplier { get; set; } = 1.18;
    public double LureMinimumMultiplier { get; set; } = 1.15;
    public double LureMaximumMultiplier { get; set; } = 1.25;
    public double RecastMinimumMultiplier { get; set; } = 1.05;
    public double RecastMaximumMultiplier { get; set; } = 1.22;
    public double MicroHesitationChance { get; set; } = 0.16;
    public int MicroHesitationMinimumMs { get; set; } = 70;
    public int MicroHesitationMaximumMs { get; set; } = 420;
    public double DoubleTapChance { get; set; } = 0.03;
    public int DoubleTapGapMinimumMs { get; set; } = 40;
    public int DoubleTapGapMaximumMs { get; set; } = 90;
    public int DoubleTapHoldMinimumMs { get; set; } = 30;
    public int DoubleTapHoldMaximumMs { get; set; } = 70;

    public bool EnableSoftwareInputFallback { get; set; } = false;
    public bool EnableMouseJitter { get; set; } = false;
    public int MouseJitterIntervalMinMs { get; set; } = 12000;
    public int MouseJitterIntervalMaxMs { get; set; } = 40000;
    public int MouseJitterPixels { get; set; } = 8;

    public double DistractionPauseChance { get; set; } = 0.03;
    public int DistractionPauseMinMs { get; set; } = 800;
    public int DistractionPauseMaxMs { get; set; } = 2800;
    public double RealisedMissChance { get; set; } = 0.40;
    public int PostTimeoutDelayMinMs { get; set; } = 400;
    public int PostTimeoutDelayMaxMs { get; set; } = 3800;
    public int EmptyReelPauseMinMs { get; set; } = 180;
    public int EmptyReelPauseMaxMs { get; set; } = 420;
    public double WalkedAwayChance { get; set; } = 0.008;
    public int WalkedAwayMinMs { get; set; } = 8000;
    public int WalkedAwayMaxMs { get; set; } = 20000;
    public double FocusLossChance { get; set; } = 0.003;
    public int FocusLossMinMs { get; set; } = 2500;
    public int FocusLossMaxMs { get; set; } = 7000;

    public double LongHoldChance { get; set; } = 0.035;
    public double LongHoldMultiplier { get; set; } = 1.8;
}
