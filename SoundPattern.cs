using System;
using System.IO;

// The saved comparison contains a duration and four normalized spectral slices.
internal sealed class SoundPattern
{
    private const uint FileHeader = 0x31505346; // FSP1
    private const uint BankHeader = 0x31425346; // FSB1
    internal const int Dimension = 56;
    internal readonly int Frames;
    internal readonly double[] Bands;

    internal SoundPattern(int frames, double[] bands)
    {
        Frames = frames;
        Bands = bands;
    }

    internal static SoundPattern Read(Stream stream)
    {
        using (var input = new BinaryReader(stream)) {
            if (input.ReadUInt32() != FileHeader) throw new InvalidDataException("Unrecognized splash reference.");
            SoundPattern pattern = ReadBody(input);
            if (stream.ReadByte() != -1) throw new InvalidDataException("Unexpected data after splash reference.");
            return pattern;
        }
    }

    // Each built-in sound has a few comparisons offset within its 16 ms FFT window.
    internal static SoundPattern[] ReadBuiltIn(Stream stream)
    {
        using (var input = new BinaryReader(stream)) {
            uint header = input.ReadUInt32();
            if (header != BankHeader && header != FileHeader) throw new InvalidDataException("Unrecognized built-in splash.");
            int count = header == FileHeader ? 1 : input.ReadInt32();
            if (count < 1 || count > 16) throw new InvalidDataException("Invalid built-in splash pattern count.");
            var patterns = new SoundPattern[count];
            for (int i = 0; i < count; i++) patterns[i] = ReadBody(input);
            if (stream.ReadByte() != -1) throw new InvalidDataException("Unexpected data after built-in splash.");
            return patterns;
        }
    }

    private static SoundPattern ReadBody(BinaryReader input)
    {
        int frames = input.ReadInt32();
        if (frames < 4 || frames > 12) throw new InvalidDataException("Invalid splash duration.");
        var bands = new double[Dimension];
        double energy = 0;
        for (int i = 0; i < bands.Length; i++) {
            double value = input.ReadDouble();
            if (!(value >= 0 && value <= 1.000001)) throw new InvalidDataException("Invalid splash signature.");
            bands[i] = value;
            energy += value * value;
        }
        if (Math.Abs(energy - 1) > 0.00001) throw new InvalidDataException("Damaged splash reference.");
        return new SoundPattern(frames, bands);
    }

    internal void Save(string path)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(path));
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, Path.GetRandomFileName());
        try {
            using (var output = new BinaryWriter(new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))) {
                output.Write(FileHeader);
                output.Write(Frames);
                foreach (double band in Bands) output.Write(band);
            }
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        } finally {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
