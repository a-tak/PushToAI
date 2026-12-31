using System;
using System.Runtime.InteropServices;

namespace PushToAI;

internal sealed class PriorityMic : IDisposable
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Caps
    {
        public ushort manufacturer, product;
        public uint version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name;
        public uint formats;
        public ushort channels, reserved;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    struct Format
    {
        public ushort tag, channels;
        public uint rate, bytesPerSecond;
        public ushort align, bits, extra;
    }

    [DllImport("winmm")] static extern uint waveInGetNumDevs();
    [DllImport("winmm")] static extern int waveInGetDevCapsW(nuint id, out Caps caps, int size);
    [DllImport("winmm")] static extern int waveInOpen(out IntPtr handle, uint id, ref Format format, IntPtr callback, IntPtr data, uint flags);
    [DllImport("winmm")] static extern int waveInStart(IntPtr handle);
    [DllImport("winmm")] static extern int waveInReset(IntPtr handle);
    [DllImport("winmm")] static extern int waveInClose(IntPtr handle);
    [DllImport("winmm")] static extern int waveInPrepareHeader(IntPtr handle, IntPtr header, int size);
    [DllImport("winmm")] static extern int waveInAddBuffer(IntPtr handle, IntPtr header, int size);
    [DllImport("winmm")] static extern int waveInUnprepareHeader(IntPtr handle, IntPtr header, int size);
    // WAVEHDR on Windows x64. Each block holds 100 ms of mono PCM.
    const int HeaderSize = 48, FlagsOffset = 24, Done = 1;
    static readonly byte[] Empty = new byte[3200];
    readonly IntPtr[] blocks = new IntPtr[4];
    int prepared;
    IntPtr handle;

    static bool IsLoop(nuint id) =>
        waveInGetDevCapsW(id, out var caps, Marshal.SizeOf<Caps>()) == 0 &&
        caps.name.Contains("Loop120", StringComparison.OrdinalIgnoreCase);

    public PriorityMic()
    {
        uint? device = null;
        for (uint i = 0; i < waveInGetNumDevs(); i++)
        {
            if (!IsLoop(i)) continue;
            if (device != null) throw new InvalidOperationException();
            device = i;
        }
        var pcm = new Format { tag = 1, channels = 1, rate = 16000, bytesPerSecond = 32000, align = 2, bits = 16 };
        if (device == null || waveInOpen(out handle, device.Value, ref pcm, IntPtr.Zero, IntPtr.Zero, 0) != 0)
            throw new InvalidOperationException();
        try
        {
            // Recheck the opened device in case the endpoint order changed.
            if (!IsLoop((nuint)handle)) throw new InvalidOperationException();
            for (int i = 0; i < blocks.Length; i++)
            {
                var p = blocks[i] = Marshal.AllocHGlobal(HeaderSize + Empty.Length);
                Marshal.Copy(Empty, 0, p, HeaderSize);
                Marshal.WriteIntPtr(p, p + HeaderSize);
                Marshal.WriteInt32(p, IntPtr.Size, Empty.Length);
                if (waveInPrepareHeader(handle, p, HeaderSize) != 0) throw new InvalidOperationException();
                prepared++;
                Queue(p);
            }
            if (waveInStart(handle) != 0) throw new InvalidOperationException();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    void Queue(IntPtr p)
    {
        Marshal.Copy(Empty, 0, p + HeaderSize, Empty.Length);
        if (waveInAddBuffer(handle, p, HeaderSize) != 0) throw new InvalidOperationException();
    }

    public void DiscardInput()
    {
        foreach (var p in blocks)
            if ((Marshal.ReadInt32(p, FlagsOffset) & Done) != 0) Queue(p);
    }

    public void Dispose()
    {
        if (handle == IntPtr.Zero) return;
        waveInReset(handle);
        for (int i = 0; i < blocks.Length; i++)
        {
            var p = blocks[i];
            if (p == IntPtr.Zero) continue;
            // Never free memory while the driver still owns the buffer.
            if (i < prepared && waveInUnprepareHeader(handle, p, HeaderSize) != 0) continue;
            Marshal.Copy(Empty, 0, p + HeaderSize, Empty.Length);
            Marshal.FreeHGlobal(p);
        }
        waveInClose(handle);
        handle = IntPtr.Zero;
    }
}
