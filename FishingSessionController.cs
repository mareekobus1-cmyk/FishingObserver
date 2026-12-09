using System;
using System.Drawing;

internal sealed class FishingSessionController
{
    private readonly FishingConfiguration configuration;
    private readonly Func<Random> random;

    internal FishingSessionController(FishingConfiguration configuration, Func<Random> random)
    {
        this.configuration = configuration ?? throw new ArgumentNullException("configuration");
        this.random = random ?? throw new ArgumentNullException("random");
    }

    internal FishingVision CreateVision(Bitmap frame, Point bobber)
    {
        return new FishingVision(frame, bobber);
    }

    internal FishingCycle CreateCycle(int minReactionMs, int maxReactionMs, int minRecastMs, int maxRecastMs,
        int skipPercent, int castTimeoutMs, int castVariationMs, int maxCastGapMs,
        bool guardSoundRecovery, bool allowSilentRetry, int timingJitterMs)
    {
        return new FishingCycle(minReactionMs, maxReactionMs, minRecastMs, maxRecastMs, skipPercent, random(),
            castTimeoutMs, castVariationMs, maxCastGapMs, guardSoundRecovery, allowSilentRetry,
            timingJitterMs, configuration);
    }
}
