using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

// Reads the shared mix on the selected Windows render endpoint. The capture
// worker owns its COM references and delivers new mono arrays to its callback.
internal sealed class FishingPlayback : IDisposable
{
    private readonly Thread worker;
    private readonly Action<float[], int> samples;
    private readonly string outputId;
    private volatile bool stopping;
    private volatile string error;
    private volatile string outputName;
    public string Error { get { return error; } }
    public string OutputName { get { return outputName; } }

    public sealed class Output
    {
        public string Id { get; private set; }
        public string Name { get; private set; }
        public Output(string id, string name) { Id = id; Name = name; }
        public override string ToString() { return Name; }
    }

    // Only enumerates render endpoints and reads their names. No stream is opened.
    public static Output[] GetOutputs()
    {
        IDeviceEnumerator enumerator = null;
        IDeviceCollection collection = null;
        try {
            enumerator = (IDeviceEnumerator)new DeviceEnumerator();
            Check(enumerator.EnumAudioEndpoints(0, 1, out collection)); // eRender, DEVICE_STATE_ACTIVE
            uint count;
            Check(collection.GetCount(out count));
            var outputs = new List<Output>();
            for (uint index = 0; index < count; index++) {
                IDevice item = null;
                IntPtr idPointer = IntPtr.Zero;
                try {
                    // A listed endpoint can disappear between enumeration and lookup.
                    if (collection.Item(index, out item) < 0 || item.GetId(out idPointer) < 0) continue;
                    string id = Marshal.PtrToStringUni(idPointer);
                    if (!String.IsNullOrEmpty(id)) outputs.Add(new Output(id, ReadOutputName(item) ?? id));
                } finally {
                    if (idPointer != IntPtr.Zero) Marshal.FreeCoTaskMem(idPointer);
                    Release(item);
                }
            }
            return outputs.ToArray();
        } finally {
            Release(collection);
            Release(enumerator);
        }
    }

    public FishingPlayback(Action<float[], int> onSamples) : this(onSamples, null) { }

    public FishingPlayback(Action<float[], int> onSamples, string outputId)
    {
        if (onSamples == null) throw new ArgumentNullException("onSamples");
        samples = onSamples;
        this.outputId = String.IsNullOrEmpty(outputId) ? null : outputId;
        worker = new Thread(Run) { IsBackground = true, Name = "Fishing playback audio" };
        worker.SetApartmentState(ApartmentState.MTA);
        worker.Start();
    }

    public void Dispose()
    {
        stopping = true;
        if (Thread.CurrentThread != worker) worker.Join();
    }

    private void Run()
    {
        try { Capture(); }
        catch (Exception ex) {
            if (!stopping) error = "Playback capture stopped. Check the " +
                (outputId == null ? "default Windows output" : "selected Windows output") +
                ", then restart sound mode. " + ex.Message;
        }
    }

    private void Capture()
    {
        IDeviceEnumerator enumerator = null;
        IDevice device = null;
        IAudioClient client = null;
        ICaptureClient capture = null;
        IntPtr formatPointer = IntPtr.Zero;
        bool started = false;
        try {
            enumerator = (IDeviceEnumerator)new DeviceEnumerator();
            OpenOutput(enumerator, outputId, out device);
            outputName = ReadOutputName(device);
            Guid clientId = typeof(IAudioClient).GUID;
            Check(device.Activate(ref clientId, 23, IntPtr.Zero, out client)); // CLSCTX_ALL
            Check(client.GetMixFormat(out formatPointer));
            var format = new MixFormat(formatPointer);
            // Shared, loopback, 100 ms buffer. Polling also works with older drivers.
            Check(client.Initialize(0, 0x20000, 1000000, 0, formatPointer, IntPtr.Zero));
            Guid captureId = typeof(ICaptureClient).GUID;
            Check(client.GetService(ref captureId, out capture));
            if (stopping) return;
            Check(client.Start());
            started = true;
            ReadPackets(capture, format);
        }
        finally {
            if (started) client.Stop();
            if (formatPointer != IntPtr.Zero) Marshal.FreeCoTaskMem(formatPointer);
            Release(capture);
            Release(client);
            Release(device);
            Release(enumerator);
        }
    }

    private void ReadPackets(ICaptureClient capture, MixFormat format)
    {
        byte[] raw = new byte[0];
        var sinceOutput = Stopwatch.StartNew();
        ulong? previousEnd = null;
        ulong silenceAdded = 0;
        while (!stopping) {
            uint next;
            Check(capture.GetNextPacketSize(out next));
            if (next == 0) {
                // A suspended render engine can produce no packets during silence.
                // Advance the reference window so it cannot retain an old splash.
                long ms = sinceOutput.ElapsedMilliseconds;
                if (ms >= 120) {
                    int frames = (int)(Math.Min(ms, 2000) * format.Rate / 1000);
                    samples(new float[frames], format.Rate);
                    silenceAdded += (uint)frames;
                    sinceOutput.Restart();
                }
                Thread.Sleep(8);
                continue;
            }
            IntPtr data;
            uint framesRead, flags;
            ulong position, qpc;
            int result = capture.GetBuffer(out data, out framesRead, out flags, out position, out qpc);
            Check(result);
            if (result != 0 && framesRead == 0) continue; // AUDCLNT_S_BUFFER_EMPTY
            float[] mono;
            try {
                mono = format.Decode(data, checked((int)framesRead), (flags & 2) != 0, ref raw);
            }
            finally { Check(capture.ReleaseBuffer(framesRead)); }
            if (stopping) return;
            // A discontinuity can otherwise join two unrelated parts of sounds.
            if ((flags & 1) != 0 && (flags & 4) == 0 && previousEnd.HasValue && position > previousEnd.Value) {
                ulong missing = position - previousEnd.Value;
                if (missing > silenceAdded) {
                    int pad = (int)Math.Min((ulong)format.Rate * 2, missing - silenceAdded);
                    samples(new float[pad], format.Rate);
                }
            }
            previousEnd = (flags & 4) == 0 ? (ulong?)(position + framesRead) : null;
            silenceAdded = 0;
            if (mono.Length > 0) samples(mono, format.Rate);
            sinceOutput.Restart();
        }
    }

    private static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
    private static void Release(object rcw) { if (rcw != null) Marshal.ReleaseComObject(rcw); }

    private static void OpenOutput(IDeviceEnumerator enumerator, string id, out IDevice device)
    {
        if (id == null) {
            Check(enumerator.GetDefaultAudioEndpoint(0, 0, out device)); // eRender + eConsole
            return;
        }
        uint state;
        if (enumerator.GetDevice(id, out device) < 0 || device.GetState(out state) < 0 || state != 1)
            throw new InvalidOperationException("The selected output is unavailable. Reconnect it or choose another output.");
    }

    private static string ReadOutputName(IDevice device)
    {
        IPropertyStore store = null;
        var value = new PropVariant();
        try {
            if (device.OpenPropertyStore(0, out store) < 0 || store == null) return null; // STGM_READ
            var key = new PropertyKey { Format = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Id = 14 };
            if (store.GetValue(ref key, ref value) < 0) return null; // PKEY_Device_FriendlyName
            if (value.Type != (ushort)VarEnum.VT_LPWSTR || value.Data == IntPtr.Zero) return null;
            string name = Marshal.PtrToStringUni(value.Data);
            return String.IsNullOrWhiteSpace(name) ? null : name;
        } catch (COMException) {
            return null; // Endpoint metadata is optional for loopback.
        } finally {
            PropVariantClear(ref value);
            Release(store);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid Format; public uint Id; }

    // PROPVARIANT's largest union member spans two pointer-sized fields.
    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort Type, Reserved1, Reserved2, Reserved3;
        public IntPtr Data, Extra;
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int PropVariantClear(ref PropVariant value);

    internal sealed class MixFormat
    {
        public readonly int Rate;
        private readonly int channels, bytesPerSample, alignment;
        private readonly bool floating;
        private static readonly Guid Pcm = new Guid("00000001-0000-0010-8000-00aa00389b71");
        private static readonly Guid IeeeFloat = new Guid("00000003-0000-0010-8000-00aa00389b71");

        internal MixFormat(IntPtr address)
        {
            if (address == IntPtr.Zero) throw new NotSupportedException("No playback format was reported.");
            int tag = (ushort)Marshal.ReadInt16(address, 0);
            channels = (ushort)Marshal.ReadInt16(address, 2);
            Rate = Marshal.ReadInt32(address, 4);
            alignment = (ushort)Marshal.ReadInt16(address, 12);
            int bits = (ushort)Marshal.ReadInt16(address, 14);
            if (tag == 0xFFFE && (ushort)Marshal.ReadInt16(address, 16) >= 22) {
                Guid subtype = (Guid)Marshal.PtrToStructure(IntPtr.Add(address, 24), typeof(Guid));
                tag = subtype == Pcm ? 1 : subtype == IeeeFloat ? 3 : -1;
            }
            floating = tag == 3;
            bytesPerSample = bits / 8;
            bool supported = floating ? bits == 32 || bits == 64
                : tag == 1 && (bits == 8 || bits == 16 || bits == 24 || bits == 32);
            if (!supported || channels < 1 || channels > 32 || Rate < 8000 || Rate > 768000
                || alignment != channels * bytesPerSample)
                throw new NotSupportedException("This playback sample format is unsupported.");
        }

        internal float[] Decode(IntPtr data, int frames, bool silent, ref byte[] raw)
        {
            if (frames < 0 || frames > Rate * 2) throw new InvalidOperationException("Unexpected audio packet size.");
            var mono = new float[frames];
            if (silent || frames == 0) return mono;
            int count = checked(frames * alignment);
            if (data == IntPtr.Zero) throw new InvalidOperationException("Windows returned an empty audio packet.");
            if (raw.Length < count) raw = new byte[count];
            Marshal.Copy(data, raw, 0, count);
            int offset = 0;
            for (int frame = 0; frame < frames; frame++) {
                double sum = 0;
                for (int ch = 0; ch < channels; ch++, offset += bytesPerSample) {
                    double value;
                    if (floating) value = bytesPerSample == 4 ? BitConverter.ToSingle(raw, offset) : BitConverter.ToDouble(raw, offset);
                    else if (bytesPerSample == 1) value = (raw[offset] - 128) / 128.0;
                    else if (bytesPerSample == 2) value = BitConverter.ToInt16(raw, offset) / 32768.0;
                    else if (bytesPerSample == 3) {
                        // Shift the signed little-endian 24-bit value up to a signed int.
                        int sample = raw[offset] << 8 | raw[offset + 1] << 16 | raw[offset + 2] << 24;
                        value = sample / 2147483648.0;
                    }
                    else value = BitConverter.ToInt32(raw, offset) / 2147483648.0;
                    if (!double.IsNaN(value) && !double.IsInfinity(value)) sum += value;
                }
                mono[frame] = (float)Math.Max(-1, Math.Min(1, sum / channels));
            }
            return mono;
        }
    }

    // COM declarations retain native vtable order, including unused slots.
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class DeviceEnumerator { }
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    private interface IDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, uint mask, out IDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
    }
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
    private interface IDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IDevice device);
    }
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    private interface IDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint clsctx, IntPtr parameters, out IAudioClient client);
        [PreserveSig] int OpenPropertyStore(uint access, out IPropertyStore store);
        [PreserveSig] int GetId(out IntPtr id);
        [PreserveSig] int GetState(out uint state);
    }
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, ref PropVariant value);
    }
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2")]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int mode, uint flags, long duration, long periodicity, IntPtr format, IntPtr session);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int mode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long normal, out long minimum);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, out ICaptureClient service);
    }
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317")]
    private interface ICaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpc);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
