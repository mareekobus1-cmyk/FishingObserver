using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal static class FishingWindows
{
    public const int ToggleId = 0x4648;
    private const uint KeyboardInputType = 1;
    private const uint ExtendedKey = 0x0001;
    private const uint KeyUp = 0x0002;
    private const uint ScanCode = 0x0008;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey, Scan;
        public uint Flags, Time;
        public UIntPtr ExtraInfo;
    }

    // The largest member of the Win32 INPUT union sets its native size/alignment.
    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)] public KeyboardInput Keyboard;
        [FieldOffset(0)] public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputData Data;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref NativePoint point);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint threadId);
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyExW(uint code, uint mapType, IntPtr layout);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, [In] Input[] input, int size);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("shcore.dll")] private static extern int SetProcessDpiAwareness(int awareness);
    [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();

    public static void EnableDpiAwareness()
    {
        try
        {
            // Per-monitor v2, or an existing process setting supplied by a manifest.
            if (SetProcessDpiAwarenessContext(new IntPtr(-4)) || Marshal.GetLastWin32Error() == 5)
                return;
        }
        catch (EntryPointNotFoundException) { }
        try
        {
            int result = SetProcessDpiAwareness(2);
            if (result == 0 || result == unchecked((int)0x80070005)) return;
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        SetProcessDPIAware();
    }

    public static bool RegisterToggle(IntPtr hwnd)
    {
        return hwnd != IntPtr.Zero && RegisterHotKey(hwnd, ToggleId, 0x4000, (uint)Keys.F8);
    }

    public static void UnregisterToggle(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero) UnregisterHotKey(hwnd, ToggleId);
    }

    private static bool IsGameProcess(uint pid)
    {
        try
        {
            using (Process process = Process.GetProcessById((int)pid))
            {
                switch (process.ProcessName.ToLowerInvariant())
                {
                    case "wow": case "wowclassic": case "wowb": case "wowt":
                    case "wowclassicb": case "wowclassict": case "wows":
                    case "wow-64": case "wowclassic-64":
                        return true;
                    default: return false;
                }
            }
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch (Win32Exception) { return false; }
    }

    public static bool TryGetGame(out IntPtr hwnd, out Rectangle screenClientArea)
    {
        hwnd = IntPtr.Zero;
        screenClientArea = Rectangle.Empty;
        IntPtr foreground = GetForegroundWindow();
        uint pid;
        if (foreground == IntPtr.Zero || GetWindowThreadProcessId(foreground, out pid) == 0 || !IsGameProcess(pid))
            return false;
        NativeRect rect;
        if (!GetClientRect(foreground, out rect) || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
            return false;
        NativePoint origin = new NativePoint { X = rect.Left, Y = rect.Top };
        if (!ClientToScreen(foreground, ref origin) || GetForegroundWindow() != foreground)
            return false;
        screenClientArea = new Rectangle(origin.X, origin.Y, rect.Right - rect.Left, rect.Bottom - rect.Top);
        hwnd = foreground;
        return true;
    }

    public static Bitmap Capture(Rectangle screenArea)
    {
        Bitmap bitmap = new Bitmap(screenArea.Width, screenArea.Height, PixelFormat.Format24bppRgb);
        try
        {
            using (Graphics graphics = Graphics.FromImage(bitmap))
                graphics.CopyFromScreen(screenArea.Location, Point.Empty, bitmap.Size, CopyPixelOperation.SourceCopy);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    public static bool IsSupportedKey(Keys key)
    {
        return (key >= Keys.A && key <= Keys.Z) || (key >= Keys.D0 && key <= Keys.D9)
            || (key >= Keys.F1 && key <= Keys.F24 && key != Keys.F8)
            || (key >= Keys.NumPad0 && key <= Keys.Divide)
            || (key >= Keys.Oem1 && key <= Keys.Oem3) || (key >= Keys.Oem4 && key <= Keys.Oem8)
            || key == Keys.Oem102 || key == Keys.Space;
    }

    private static bool Held(Keys key)
    {
        return (GetAsyncKeyState((int)key) & 0x8000) != 0;
    }

    internal static bool TryReadFishingKey(IntPtr game, Keys key, out bool down)
    {
        down = false;
        if (game == IntPtr.Zero || GetForegroundWindow() != game || !IsSupportedKey(key)) return false;
        if (Held(Keys.ShiftKey) || Held(Keys.ControlKey) || Held(Keys.Menu) || Held(Keys.LWin) || Held(Keys.RWin))
            return false;
        down = Held(key);
        return GetForegroundWindow() == game;
    }

    public static bool PressKey(IntPtr expectedWindow, Keys key)
    {
        return PressKey(expectedWindow, key, 0);
    }

    public static bool PressKey(IntPtr expectedWindow, Keys key, int holdMs)
    {
        int actualHoldMs;
        return PressKey(expectedWindow, key, holdMs, out actualHoldMs);
    }

    public static bool PressKey(IntPtr expectedWindow, Keys key, int holdMs, out int actualHoldMs)
    {
        actualHoldMs = 0;
        if (holdMs < 0) throw new ArgumentOutOfRangeException("holdMs");
        IntPtr hwnd;
        Rectangle client;
        if (!IsSupportedKey(key) || expectedWindow == IntPtr.Zero || !TryGetGame(out hwnd, out client)
            || hwnd != expectedWindow) return false;
        uint pid;
        uint thread = GetWindowThreadProcessId(hwnd, out pid);
        if (thread == 0) return false;
        uint scan = MapVirtualKeyExW((uint)key, 4, GetKeyboardLayout(thread));
        Input down = new Input { Type = KeyboardInputType };
        if (scan != 0)
        {
            down.Data.Keyboard.Scan = (ushort)(scan & 0xFF);
            down.Data.Keyboard.Flags = ScanCode | ((scan & 0xFF00) == 0xE000 ? ExtendedKey : 0);
        }
        else
        {
            down.Data.Keyboard.VirtualKey = (ushort)key;
        }
        Input up = down;
        up.Data.Keyboard.Flags |= KeyUp;
        int size = Marshal.SizeOf(typeof(Input));
        if (Held(key) || Held(Keys.ShiftKey) || Held(Keys.ControlKey) || Held(Keys.Menu)
            || Held(Keys.LWin) || Held(Keys.RWin) || GetForegroundWindow() != expectedWindow)
            return false;
        uint sent = SendInput(1, new Input[] { down }, size);
        if (sent != 1) return false;
        long start = Stopwatch.GetTimestamp();
        if (holdMs > 0) Thread.Sleep(holdMs);
        bool released = SendInput(1, new Input[] { up }, size) == 1;
        actualHoldMs = (int)Math.Max(0L, (Stopwatch.GetTimestamp() - start) * 1000L / Stopwatch.Frequency);
        return released;
    }
}
