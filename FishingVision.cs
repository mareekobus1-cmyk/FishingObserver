using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// All points and rectangles use pixel coordinates within the captured game client.
public sealed class FishingVision
{
    private struct Feature
    {
        public int X, Y, B, G, R, Contrast;
    }

    private readonly Size frameSize;
    private readonly Rectangle searchBounds, searchArea;
    private readonly int searchStep, gridWidth, gridHeight;
    private int[] beforeCounts;
    public bool AmbiguousArrival { get; private set; }
    private readonly int patchRadius;
    private readonly int featureRadius;
    private readonly List<Feature> features = new List<Feature>();
    private readonly List<Feature> water = new List<Feature>();
    private readonly int errorLimit;
    private Point watched;
    private byte[] previous, current, searchPixels;
    private int seen;
    private double average, spread;

    public FishingVision(Bitmap firstFrame, Point initialBobber)
    {
        if (firstFrame == null) throw new ArgumentNullException("firstFrame");
        frameSize = firstFrame.Size;
        patchRadius = Math.Max(14, Math.Min(54, frameSize.Height / 40));
        featureRadius = Math.Max(6, Math.Min(25, frameSize.Height / 90));
        int margin = Math.Max(patchRadius + 1, (int)Math.Ceiling(patchRadius * 1.25));
        searchBounds = Rectangle.FromLTRB(
            Math.Max(margin, initialBobber.X - frameSize.Width / 3), Math.Max(margin, initialBobber.Y - frameSize.Height / 4),
            Math.Min(frameSize.Width - margin, initialBobber.X + frameSize.Width / 3 + 1),
            Math.Min(frameSize.Height - margin, initialBobber.Y + frameSize.Height / 4 + 1));
        searchArea = Rectangle.Inflate(searchBounds, margin, margin);
        searchStep = Math.Max(1, Math.Min(3, featureRadius / 4));
        gridWidth = Math.Max(0, (searchBounds.Width + searchStep - 1) / searchStep);
        gridHeight = Math.Max(0, (searchBounds.Height + searchStep - 1) / searchStep);
        SetBobber(initialBobber);
        int side = 2 * patchRadius + 1;
        byte[] pixels = null;
        ReadPixels(firstFrame, Around(initialBobber, patchRadius), ref pixels);
        int outer = Math.Max(featureRadius + 3, patchRadius - 2);
        foreach (Point offset in new Point[] { new Point(-outer,0), new Point(outer,0),
            new Point(0,-outer), new Point(0,outer), new Point(-outer,-outer),
            new Point(-outer,outer), new Point(outer,-outer), new Point(outer,outer) })
        {
            water.Add(ReadFeature(pixels,side,offset.X,offset.Y,patchRadius));
        }
        List<int> blues = new List<int>(), greens = new List<int>(), reds = new List<int>();
        foreach (Feature f in water) { blues.Add(f.B); greens.Add(f.G); reds.Add(f.R); }
        blues.Sort(); greens.Sort(); reds.Sort();
        int bgB = (blues[3] + blues[4]) / 2, bgG = (greens[3] + greens[4]) / 2, bgR = (reds[3] + reds[4]) / 2;
        List<Feature> pool = new List<Feature>();
        int step = Math.Max(1, featureRadius / 8);
        for (int y = -featureRadius; y <= featureRadius; y += step)
        for (int x = -featureRadius; x <= featureRadius; x += step)
        {
            Feature f = ReadFeature(pixels, side, x, y, patchRadius);
            f.Contrast = Difference(f.B, f.G, f.R, bgB, bgG, bgR);
            // Favor details near the mark over equally bright reflections at its edge.
            f.Contrast -= (Math.Abs(x) + Math.Abs(y)) * 5 / featureRadius;
            if (f.Contrast >= 28) pool.Add(f);
        }
        pool.Sort(delegate(Feature a, Feature b) { return b.Contrast.CompareTo(a.Contrast); });
        int spacing = Math.Max(2, featureRadius / 3);
        foreach (Feature f in pool)
        {
            bool close = false;
            foreach (Feature chosen in features)
            {
                int dx = chosen.X - f.X, dy = chosen.Y - f.Y;
                if (dx * dx + dy * dy < spacing * spacing) { close = true; break; }
            }
            if (!close) features.Add(f);
            if (features.Count >= 14) break;
        }
        if (features.Count < 3)
            throw new ArgumentException("Aim at the bobber's colored feather or body while it floats, then start again.");
        errorLimit = Math.Min(45, Math.Max(17, features[features.Count / 2].Contrast / 3));
    }

    private static Feature ReadFeature(byte[] pixels, int width, int x, int y, int radius)
    {
        int i = ((y + radius) * width + x + radius) * 3;
        return new Feature { X=x, Y=y, B=pixels[i], G=pixels[i+1], R=pixels[i+2] };
    }

    // Average and maximum channel error each contribute, so saturated feathers
    // remain distinctive even if only one channel differs from the water.
    private static int Difference(int b1, int g1, int r1, int b2, int g2, int r2)
    {
        int b = Math.Abs(b1-b2), g = Math.Abs(g1-g2), r = Math.Abs(r1-r2);
        return (b + g + r + 3 * Math.Max(b,Math.Max(g,r))) / 6;
    }

    private static Rectangle Around(Point p, int radius)
    {
        return new Rectangle(p.X-radius, p.Y-radius, 2*radius+1, 2*radius+1);
    }

    private void CheckFrame(Bitmap frame)
    {
        if (frame == null || frame.Size != frameSize)
            throw new ArgumentException("The game view changed size. Calibrate the bobber again.");
    }

    private static void ReadPixels(Bitmap image, Rectangle region, ref byte[] target)
    {
        int rowBytes = region.Width * 3, count = rowBytes * region.Height;
        if (target == null || target.Length != count) target = new byte[count];
        BitmapData bits = image.LockBits(region, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            if (bits.Stride == rowBytes)
                Marshal.Copy(bits.Scan0,target,0,count);
            else
                for (int row = 0; row < region.Height; row++)
                    Marshal.Copy(IntPtr.Add(bits.Scan0,row*bits.Stride), target, row*rowBytes, rowBytes);
        }
        finally { image.UnlockBits(bits); }
    }

    public void SetBobber(Point bobber)
    {
        if (!new Rectangle(Point.Empty, frameSize).Contains(Around(bobber,patchRadius)))
            throw new ArgumentException("Choose a bobber farther from the edge of the game view.");
        watched = bobber;
        seen = 0;
        average = spread = 0;
    }

    public bool IsBite(Bitmap frame)
    {
        CheckFrame(frame);
        Rectangle area = Around(watched,patchRadius);
        ReadPixels(frame,area,ref current);
        double score = 0;
        if (seen > 0)
        {
            int inner = 0, ring = 0, innerCount = 0;
            int half = Math.Max(5,patchRadius / 2);
            int pixel = 0;
            for (int y = -patchRadius; y <= patchRadius; y++)
            for (int x = -patchRadius; x <= patchRadius; x++, pixel += 3)
            {
                bool central = Math.Abs(x) <= half && Math.Abs(y) <= half;
                if (central) innerCount++;
                int delta = Math.Max(Math.Abs(current[pixel]-previous[pixel]),
                    Math.Max(Math.Abs(current[pixel+1]-previous[pixel+1]),Math.Abs(current[pixel+2]-previous[pixel+2])));
                if (delta >= 24) { if (central) inner++; else ring++; }
            }
            score = (double)inner / innerCount - (double)ring / (area.Width*area.Height-innerCount);
        }
        byte[] swap = previous; previous = current; current = swap;
        bool bite = seen >= 7 && score > Math.Max(0.07, average + 4*spread + 0.025);
        score = Math.Max(0,score);
        double deviation = Math.Abs(score-average);
        average += 0.15*(score-average);
        spread += 0.15*(deviation-spread);
        if (seen < 8) seen++;
        return bite;
    }

    private struct Match
    {
        public int X, Y;
        public double Cost;
    }

    // Retain a map of floats present before the cast. A wider color tolerance
    // also excludes a neighboring float whose shading changes when it bobs.
    public void BeforeCast(Bitmap frame)
    {
        int stride = gridWidth + 1;
        if (beforeCounts == null) beforeCounts = new int[stride * (gridHeight + 1)];
        else Array.Clear(beforeCounts, 0, beforeCounts.Length);
        AmbiguousArrival = false;
        foreach (Match match in FindMatches(frame, Math.Min(60, errorLimit + 8)))
        {
            int x = (match.X - searchBounds.Left) / searchStep;
            int y = (match.Y - searchBounds.Top) / searchStep;
            beforeCounts[(y + 1) * stride + x + 1] = 1;
        }
        // A summed-area table makes each subsequent neighborhood check constant time.
        for (int y = 1; y <= gridHeight; y++)
        {
            int rowSum = 0;
            for (int x = 1; x <= gridWidth; x++)
            {
                int i = y * stride + x;
                rowSum += beforeCounts[i];
                beforeCounts[i] = rowSum + beforeCounts[i - stride];
            }
        }
    }

    private bool WasOccupied(Match match, int radius)
    {
        int x = (match.X - searchBounds.Left) / searchStep;
        int y = (match.Y - searchBounds.Top) / searchStep;
        int cells = (radius + searchStep - 1) / searchStep;
        int left = Math.Max(0, x - cells), right = Math.Min(gridWidth, x + cells + 1);
        int top = Math.Max(0, y - cells), bottom = Math.Min(gridHeight, y + cells + 1);
        int stride = gridWidth + 1;
        return beforeCounts[bottom * stride + right] - beforeCounts[top * stride + right]
             - beforeCounts[bottom * stride + left] + beforeCounts[top * stride + left] > 0;
    }

    // Caller confirms a match on successive frames before calling SetBobber.
    public bool TryRelocate(Bitmap frame, out Point bobber)
    {
        bobber = Point.Empty;
        AmbiguousArrival = false;
        Match best = new Match { Cost = double.MaxValue }, other = best;
        int separation = Math.Max(8, 2 * featureRadius);
        foreach (Match match in FindMatches(frame, errorLimit))
        {
            if (beforeCounts != null && WasOccupied(match, separation)) continue;
            bool separate = Math.Abs(best.X - match.X) > separation || Math.Abs(best.Y - match.Y) > separation;
            if (beforeCounts != null && best.Cost != double.MaxValue && separate)
            {
                AmbiguousArrival = true;
                return false;
            }
            if (match.Cost < best.Cost)
            {
                if (separate) other = best;
                best = match;
            }
            else if (separate && match.Cost < other.Cost) other = match;
        }
        if (best.Cost == double.MaxValue || other.Cost - best.Cost < 5) return false;
        bobber = new Point(best.X, best.Y);
        return true;
    }

    private IEnumerable<Match> FindMatches(Bitmap frame, int limit)
    {
        CheckFrame(frame);
        if (gridWidth == 0 || gridHeight == 0) yield break;
        ReadPixels(frame, searchArea, ref searchPixels);
        int stride = searchArea.Width * 3;
        // Multiple scales tolerate changes in perspective between casts.
        foreach (double scale in new double[] { 1, 0.80, 1.22 })
        {
            int[] detailOffsets = Offsets(features,scale,stride);
            int[] waterOffsets = Offsets(water,scale,stride);
            for (int y = searchBounds.Top; y < searchBounds.Bottom; y += searchStep)
            for (int x = searchBounds.Left; x < searchBounds.Right; x += searchStep)
            {
                int center = (y-searchArea.Top)*stride + (x-searchArea.Left)*3;
                double cost = MatchCost(center,detailOffsets,waterOffsets,limit);
                if (cost <= limit) yield return new Match {X=x,Y=y,Cost=cost};
            }
        }
    }

    private static int[] Offsets(List<Feature> items,double scale,int stride)
    {
        int[] offsets = new int[items.Count];
        for (int i=0; i<items.Count; i++)
            offsets[i] = (int)Math.Round(items[i].Y*scale)*stride + (int)Math.Round(items[i].X*scale)*3;
        return offsets;
    }

    private int ColorError(int i, Feature f)
    {
        return Difference(searchPixels[i],searchPixels[i+1],searchPixels[i+2],f.B,f.G,f.R);
    }

    private double MatchCost(int center, int[] details, int[] ring, int limit)
    {
        // Most centers are water. Discard them before evaluating the full patch.
        int gate = limit + 14;
        if (ColorError(center+details[0],features[0]) > gate &&
            ColorError(center+details[1],features[1]) > gate) return double.MaxValue;
        int objectError = 0, good = 0;
        for (int i=0; i<details.Length; i++)
        {
            int error = ColorError(center+details[i],features[i]);
            if (error <= gate) good++;
            objectError += Math.Min(100,error);
        }
        if (good*5 < details.Length*3 || objectError > limit*details.Length) return double.MaxValue;
        int waterError = 0, separated = 0;
        for (int i=0; i<ring.Length; i++)
        {
            int p = center+ring[i];
            waterError += Math.Min(100,ColorError(p,water[i]));
            if (ColorError(p,features[0]) > Math.Max(24,features[0].Contrast/2)) separated++;
        }
        if (separated < ring.Length/2) return double.MaxValue;
        return 0.82*objectError/details.Length + 0.18*waterError/ring.Length;
    }
}
