using System;
using System.IO;
using System.Text;

// Reads interleaved samples from one RIFF/WAVE data chunk and averages its channels.
internal sealed class CueAuditWave : IDisposable
{
    private readonly BinaryReader reader;
    private int channels, bytesPerSample, frameBytes;
    private bool floatingPoint;
    private long framesLeft;
    private byte[] buffer = new byte[0];

    public int SampleRate { get; private set; }
    public long FrameCount { get; private set; }

    public CueAuditWave(string path)
    {
        reader = new BinaryReader(File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read));
        try { ReadHeader(); }
        catch { reader.Dispose(); throw; }
    }

    private string Tag() { return Encoding.ASCII.GetString(reader.ReadBytes(4)); }

    private void ReadHeader()
    {
        Stream file = reader.BaseStream;
        if (file.Length < 12 || Tag() != "RIFF") throw new InvalidDataException("Expected a RIFF/WAVE audio file.");
        long end = 8L + reader.ReadUInt32();
        if (Tag() != "WAVE" || end < 12 || end > file.Length) throw new InvalidDataException("Invalid or truncated WAVE header.");
        long dataStart = -1, dataSize = 0;
        while (file.Position < end)
        {
            if (end - file.Position < 8) throw new InvalidDataException("Incomplete WAVE chunk header.");
            string tag = Tag();
            long size = reader.ReadUInt32(), start = file.Position;
            if (size > end - start) throw new InvalidDataException("WAVE chunk exceeds the declared file length.");
            if (tag == "fmt ")
            {
                if (frameBytes != 0) throw new InvalidDataException("Multiple WAVE format chunks.");
                ReadFormat(size);
            }
            else if (tag == "data")
            {
                if (dataStart != -1) throw new InvalidDataException("Multiple WAVE data chunks.");
                dataStart = start;
                dataSize = size;
            }
            // Some writers omit the trailing pad on the final chunk.
            long next = start + size;
            file.Position = next < end ? next + (size & 1) : next;
        }
        if (frameBytes == 0 || dataStart == -1) throw new InvalidDataException("Missing WAVE format or data chunk.");
        if (dataSize % frameBytes != 0) throw new InvalidDataException("Partial sample frame at the end of WAVE data.");
        FrameCount = framesLeft = dataSize / frameBytes;
        file.Position = dataStart;
    }

    private void ReadFormat(long size)
    {
        if (size < 16) throw new InvalidDataException("Incomplete WAVE format chunk.");
        int encoding = reader.ReadUInt16();
        channels = reader.ReadUInt16();
        uint rate = reader.ReadUInt32(), byteRate = reader.ReadUInt32();
        frameBytes = reader.ReadUInt16();
        int bits = reader.ReadUInt16();
        if (encoding == 0xfffe)
        {
            if (size < 40) throw new InvalidDataException("Incomplete extensible WAVE format.");
            int extraSize = reader.ReadUInt16(), validBits = reader.ReadUInt16();
            if (extraSize < 22 || 18L + extraSize > size || validBits > bits)
                throw new InvalidDataException("Invalid extensible WAVE format.");
            reader.ReadUInt32(); // Channel mask. Each channel contributes equally to mono.
            Guid subtype = new Guid(reader.ReadBytes(16));
            if (subtype == new Guid("00000001-0000-0010-8000-00aa00389b71")) encoding = 1;
            if (subtype == new Guid("00000003-0000-0010-8000-00aa00389b71")) encoding = 3;
        }
        floatingPoint = encoding == 3;
        if (!((encoding == 1 && (bits == 16 || bits == 24 || bits == 32)) || (floatingPoint && bits == 32)))
            throw new InvalidDataException("Use a 16-, 24-, or 32-bit PCM WAV, or a 32-bit IEEE float WAV.");
        bytesPerSample = bits / 8;
        if (channels < 1 || channels > 32 || rate < 1000 || rate > 768000 ||
            frameBytes != channels * bytesPerSample || byteRate != rate * (uint)frameBytes)
            throw new InvalidDataException("Invalid or unsupported WAVE sample rate or channel layout.");
        SampleRate = (int)rate;
    }

    // Returns at most maxFrames, using bounded blocks even for long recordings.
    public float[] ReadMono(int maxFrames)
    {
        if (maxFrames <= 0) throw new ArgumentOutOfRangeException("maxFrames");
        int count = (int)Math.Min(framesLeft, Math.Min(maxFrames, 16384));
        if (count == 0) return new float[0];
        int byteCount = count * frameBytes;
        if (buffer.Length < byteCount) buffer = new byte[byteCount];
        int filled = 0;
        while (filled < byteCount)
        {
            int n = reader.Read(buffer, filled, byteCount - filled);
            if (n == 0) throw new EndOfStreamException("WAVE data ended before the declared frame count.");
            filled += n;
        }
        float[] samples = new float[count];
        int p = 0;
        for (int i = 0; i < count; i++)
        {
            double sum = 0;
            for (int c = 0; c < channels; c++, p += bytesPerSample)
            {
                if (floatingPoint)
                {
                    float value = BitConverter.ToSingle(buffer, p);
                    if (!float.IsNaN(value) && !float.IsInfinity(value)) sum += value;
                }
                else if (bytesPerSample == 2) sum += BitConverter.ToInt16(buffer, p) / 32768.0;
                else if (bytesPerSample == 3)
                {
                    int extended = (buffer[p] << 8) | (buffer[p+1] << 16) | (buffer[p+2] << 24);
                    sum += extended / 2147483648.0;
                }
                else sum += BitConverter.ToInt32(buffer, p) / 2147483648.0;
            }
            samples[i] = (float)Math.Max(-1, Math.Min(1, sum / channels));
        }
        framesLeft -= count;
        return samples;
    }

    public void Dispose() { reader.Dispose(); }
}
