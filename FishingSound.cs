using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;

// Spectral template matching on 16 ms windows of downmixed playback.
// The history contains band energies only, and all state is local to this instance.
internal sealed class FishingSound
{
    private const int TargetRate = 16000, Size = 256, History = 144;
    private const int Baseline = 20, Groups = 4, MaxEvent = 12, MinEvent = 4;
    private static readonly int[] BandEnd = { 3, 4, 6, 8, 11, 15, 20, 27, 36, 48, 62, 79, 99, 128 };
    private readonly object gate = new object();
    private readonly double[] samples = new double[Size], real = new double[Size], imag = new double[Size];
    private readonly int[] reversed = new int[Size];
    private readonly double[] hann = new double[Size], cosine = new double[Size/2], sine = new double[Size/2];
    private readonly Frame[] frames = new Frame[History];
    private readonly double[] background = new double[BandEnd.Length];
    private readonly double[] candidate = new double[BandEnd.Length*Groups];
    private SoundPattern personal;
    private SoundPattern[] builtIns = new SoundPattern[0];
    private int builtInCount;
    private int sampleRate, fill, bucketTime;
    private double bucketSum;
    private double peakSinceRead;
    private long count, nextAllowed, consumedUntil, pendingTimestamp, pendingFrame;
    private bool pending;

    private sealed class Frame
    {
        internal double Rms;
        internal readonly double[] Bands = new double[BandEnd.Length];
    }

    public FishingSound()
    {
        for (int i=0; i<History; i++) frames[i] = new Frame();
        for (int i=0; i<Size; i++) {
            int n = i, rev = 0;
            for (int bit=1; bit<Size; bit<<=1) { rev = (rev<<1) | (n&1); n >>= 1; }
            reversed[i] = rev;
            hann[i] = 0.5 - 0.5*Math.Cos(2*Math.PI*i/(Size-1));
            if (i < Size/2) { cosine[i] = Math.Cos(2*Math.PI*i/Size); sine[i] = -Math.Sin(2*Math.PI*i/Size); }
        }
    }

    public bool HasTemplate { get { lock (gate) return personal != null || builtIns.Length != 0; } }
    internal SoundPattern Personal { get { lock (gate) return personal; } }
    internal int BuiltInCount { get { lock (gate) return builtInCount; } }

    internal void SetPersonal(SoundPattern value)
    {
        lock (gate) { personal = value; ClearHistory(); }
    }

    internal void LoadBuiltIns()
    {
        Assembly assembly = typeof(FishingSound).Assembly;
        var patterns = new List<SoundPattern>();
        int soundCount = 0;
        foreach (string name in assembly.GetManifestResourceNames()) {
            if (name.StartsWith("FishBite.", StringComparison.Ordinal) && name.EndsWith(".pattern", StringComparison.Ordinal)) {
                patterns.AddRange(SoundPattern.ReadBuiltIn(assembly.GetManifestResourceStream(name)));
                soundCount++;
            }
        }
        lock (gate) { builtIns = patterns.ToArray(); builtInCount = soundCount; ClearHistory(); }
    }

    internal double ReadPeak()
    {
        lock (gate) {
            double peak = peakSinceRead;
            peakSinceRead = 0;
            return peak;
        }
    }

    public void ResetListening()
    {
        lock (gate) ClearHistory();
    }

    internal void RearmAfterCast()
    {
        lock (gate) {
            long remaining = Math.Max(0, consumedUntil - count);
            ClearHistory();
            nextAllowed = consumedUntil = remaining;
        }
    }

    private void ClearHistory()
    {
        count = nextAllowed = consumedUntil = 0;
        fill = bucketTime = 0;
        bucketSum = 0;
        peakSinceRead = 0;
        pending = false;
    }

    public bool TakeBite()
    {
        lock (gate) {
            if (!pending) return false;
            pending = false;
            if (count - pendingFrame > 30 || Stopwatch.GetTimestamp() - pendingTimestamp > Stopwatch.Frequency / 2)
                return false;
            consumedUntil = nextAllowed;
            return true;
        }
    }

    public void Feed(float[] mono, int rate)
    {
        if (mono == null || rate < 1000 || rate > 768000) return;
        lock (gate) {
            if (sampleRate != rate) { ClearHistory(); sampleRate = rate; }
            // Average the covered part of each input sample into a 16 kHz bucket.
            // Fractional boundaries preserve timing at rates such as 44.1 kHz.
            for (int i=0; i<mono.Length; i++) {
                float sample = mono[i];
                if (float.IsNaN(sample) || float.IsInfinity(sample)) sample = 0;
                peakSinceRead = Math.Max(peakSinceRead, Math.Abs(sample));
                int left = TargetRate;
                while (left > 0) {
                    int take = Math.Min(left,rate-bucketTime);
                    bucketSum += sample*take;
                    left -= take;
                    bucketTime += take;
                    if (bucketTime == rate) {
                        samples[fill++] = bucketSum/rate;
                        bucketSum = 0;
                        bucketTime = 0;
                        if (fill == Size) { Analyze(); fill = 0; }
                    }
                }
            }
        }
    }

    private Frame At(long index) { return frames[(int)(index % History)]; }

    private void Analyze()
    {
        double power = 0;
        for (int i=0; i<Size; i++) {
            double x = samples[i]; power += x*x;
            real[reversed[i]] = x*hann[i];
            imag[reversed[i]] = 0;
        }
        for (int span=2; span<=Size; span*=2) {
            int half=span/2, step=Size/span;
            for (int block=0; block<Size; block+=span) {
                for (int j=0; j<half; j++) {
                    int a=block+j, b=a+half, k=j*step;
                    double r=real[b]*cosine[k]-imag[b]*sine[k];
                    double s=real[b]*sine[k]+imag[b]*cosine[k];
                    real[b]=real[a]-r; imag[b]=imag[a]-s;
                    real[a]+=r; imag[a]+=s;
                }
            }
        }
        Frame f = At(count);
        f.Rms = Math.Sqrt(power/Size);
        int bin=2;   // Drop DC and low rumble.
        for (int b=0; b<BandEnd.Length; b++) {
            double energy=0;
            for (; bin<BandEnd[b]; bin++) energy += real[bin]*real[bin]+imag[bin]*imag[bin];
            f.Bands[b] = Math.Sqrt(energy)/Size;
        }
        count++;
        if (count < nextAllowed) return;
        int previousLength = 0;
        bool haveSignature = false;
        for (int i = -1; i < builtIns.Length; i++) {
            SoundPattern pattern = i < 0 ? personal : builtIns[i];
            if (pattern == null || count < Baseline + pattern.Frames) continue;
            if (previousLength != pattern.Frames) {
                previousLength = pattern.Frames;
                long start = count - pattern.Frames;
                haveSignature = OnsetStrength(start, false) > 0 && Signature(start, pattern.Frames, candidate);
            }
            if (!haveSignature) continue;
            double similarity = 0;
            for (int k = 0; k < candidate.Length; k++) similarity += candidate[k] * pattern.Bands[k];
            // Several analysis-window offsets allow a closer match for stock audio.
            double threshold = i < 0 ? 0.89 : 0.965;
            if (similarity >= threshold) {
                pending = true; pendingFrame = count; pendingTimestamp = Stopwatch.GetTimestamp();
                // One stock effect can have several distinct splashes over 3.49 s.
                nextAllowed = count + (builtIns.Length > 0 ? 220 : 45);
                break;
            }
        }
    }

    // Compare the onset to both the preceding third-second and the immediate lead-in.
    private double OnsetStrength(long start, bool teaching)
    {
        double mean=0;
        for (int i=1; i<=Baseline; i++) mean += At(start-i).Rms;
        mean /= Baseline;
        double lead = (At(start-1).Rms + At(start-2).Rms + At(start-3).Rms)/3;
        double peak = Math.Max(At(start).Rms,At(start+1).Rms);
        double excess = peak-mean;
        if (excess < (teaching ? 0.0015 : 0.00065)
            || peak < mean*(teaching ? 1.85 : 1.45)
            || peak < lead*(teaching ? 1.45 : 1.20)) return 0;
        return excess*Math.Min(6,peak/Math.Max(mean,0.001))*Math.Min(3,peak/Math.Max(lead,0.001));
    }

    // Four slices retain the spectral evolution of the transient. Removing its
    // local background, then normalizing the whole signature, allows gain changes.
    private bool Signature(long start, int frameCount, double[] result)
    {
        Array.Clear(background,0,background.Length);
        Array.Clear(result,0,result.Length);
        for (int i=1; i<=Baseline; i++) {
            Frame f=At(start-i);
            for (int b=0; b<background.Length; b++) background[b]+=f.Bands[b]/Baseline;
        }
        for (int i=0; i<frameCount; i++) {
            Frame f=At(start+i);
            int offset = (i*Groups/frameCount)*BandEnd.Length;
            for (int b=0; b<background.Length; b++) result[offset+b]+=Math.Max(0,f.Bands[b]-background[b]);
        }
        double norm=0;
        for (int i=0; i<result.Length; i++) norm+=result[i]*result[i];
        if (norm < 1e-8) return false;
        norm=Math.Sqrt(norm);
        for (int i=0; i<result.Length; i++) result[i]/=norm;
        return true;
    }

    public bool TryLearn(out string feedback)
    {
        lock (gate) {
            pending=false;
            if (count < Baseline+MinEvent) {
                feedback="Need more playback. Keep game sound playing, then mark the next splash.";
                return false;
            }
            long first = Math.Max(Baseline,Math.Max(count-History+Baseline,count-75));
            long best=-1;
            double bestStrength=0;
            for (long start=first; start<=count-MinEvent; start++) {
                double strength=OnsetStrength(start,true);
                if (strength > bestStrength) { bestStrength=strength; best=start; }
            }
            if (best >= 0) {
                int duration=(int)Math.Min(MaxEvent,count-best);
                double[] learned=new double[candidate.Length];
                if (Signature(best,duration,learned)) {
                    personal = new SoundPattern(duration, learned);
                    ClearHistory();
                    feedback="Splash learned.";
                    return true;
                }
            }
            feedback="No distinct splash found. Lower other audio, keep WoW sound effects audible, and mark the next bite as soon as you hear it.";
            return false;
        }
    }
}
