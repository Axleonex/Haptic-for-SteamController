using System.Runtime.InteropServices;

namespace HapticForSteamController;

// Process loopback runs on a background MTA. Never switch to desktop capture.
interface IAudioFeed : IDisposable
{
    Detector Detector { get; }
    string? Status => null;
    bool Pump(int profile,float sensitivity);
}

sealed class GameAudio : IAudioFeed
{
    IClient? client;
    ICapture? capture;
    readonly AutoResetEvent ready = new(false);
    readonly short[] pcm = new short[48000 * 2];
    public int Frames { get; private set; }
    public Detector Detector { get; } = new();

    public static IAudioFeed Open(int pid) =>
        Open(pid,Environment.OSVersion.Version.Build,id=>new GameAudio(id));

    internal static IAudioFeed Open(int pid,int build,Func<int,IAudioFeed> start)
    {
        if (pid<=0) throw new ArgumentOutOfRangeException(nameof(pid));
        try { return start(pid); }
        catch (Exception e) when (build is >=19045 and <22000 &&
            e is COMException or TimeoutException or ArgumentException or NotSupportedException
                or FileNotFoundException or InvalidCastException)
        {
            return new QuadAudio.GameMeter(pid);
        }
    }

    public GameAudio(int pid)
    {
        nint data = Marshal.AllocHGlobal(12);
        try
        {
            Marshal.Copy(new[] { 1, pid, 0 }, 0, data, 3); // INCLUDE_TARGET_PROCESS_TREE
            var variant = new Blob { Type=65, Size=12, Pointer=data };
            var done = new Completion();
            Guid iid = typeof(IClient).GUID;
            Check(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback", ref iid, ref variant, done, out var op));
            try
            {
                if (!done.Signal.Wait(TimeSpan.FromSeconds(4))) throw new TimeoutException("Audio activation timed out");
                Check(op.GetActivateResult(out int hr, out object instance));
                Check(hr);
                client = (IClient)instance;
            }
            finally { Marshal.ReleaseComObject(op); }

            var fmt = new WaveFormat { Tag=1, Channels=2, Rate=48000, Bytes=192000, Align=4, Bits=16 };
            Check(client.Initialize(0, 0x80060000, 0, 0, ref fmt, 0)); // auto-convert, event, loopback
            Check(client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()));
            var service = typeof(ICapture).GUID;
            Check(client.GetService(ref service, out object reader));
            capture = (ICapture)reader;
            Check(client.Start());
        }
        catch { Dispose(); throw; }
        finally { Marshal.FreeHGlobal(data); }
    }

    public bool Pump(int profile, float sensitivity)
    {
        if (!ready.WaitOne(20)) return false;
        bool got = false;
        for (int packet=0; packet<20; packet++)
        {
            Check(capture!.GetNextPacketSize(out int size));
            if (size == 0) break;
            Check(capture.GetBuffer(out var ptr, out int n, out int flags, 0, 0));
            try
            {
                if (n <= 0 || n > pcm.Length/2) throw new IOException("Unexpected audio buffer length");
                if ((flags & 2) != 0) Array.Clear(pcm, 0, n*2);
                else Marshal.Copy(ptr, pcm, 0, n*2);
                Detector.Feed(pcm.AsSpan(0,n*2), profile, sensitivity);
                Frames += n;
                got = true;
            }
            finally { Check(capture.ReleaseBuffer(n)); }
        }
        return got;
    }
    static void Check(int hr) => Marshal.ThrowExceptionForHR(hr);
    public void Dispose()
    {
        client?.Stop();
        if (capture != null) Marshal.ReleaseComObject(capture);
        if (client != null) Marshal.ReleaseComObject(client);
        ready.Dispose();
    }

    [StructLayout(LayoutKind.Explicit, Size=24)]
    struct Blob
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public int Size;
        [FieldOffset(16)] public nint Pointer;
    }
    [StructLayout(LayoutKind.Sequential, Pack=2)]
    internal struct WaveFormat { public ushort Tag, Channels; public int Rate, Bytes; public ushort Align, Bits, Extra; }

    [DllImport("Mmdevapi.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern int ActivateAudioInterfaceAsync(string device, ref Guid iid, ref Blob args,
        ICompletion callback, out IOperation operation);

    [ComVisible(true), InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("41D949AB-9862-444A-80F6-C261334DA5EB")]
    public interface ICompletion { [PreserveSig] int ActivateCompleted(IOperation op); }
    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class Completion : ICompletion
    {
        public readonly ManualResetEventSlim Signal = new(false);
        public int ActivateCompleted(IOperation op) { Signal.Set(); return 0; }
    }
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D")]
    public interface IOperation
    {
        [PreserveSig] int GetActivateResult(out int hr, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
    }
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2")]
    internal interface IClient
    {
        [PreserveSig] int Initialize(int mode, uint flags, long duration, long period, ref WaveFormat fmt, nint session);
        void GetBufferSize(); void GetStreamLatency(); void GetCurrentPadding(); void IsFormatSupported();
        void GetMixFormat(out nint format); void GetDevicePeriod();
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        void Reset();
        [PreserveSig] int SetEventHandle(nint handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
    }
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317")]
    interface ICapture
    {
        [PreserveSig] int GetBuffer(out nint data, out int frames, out int flags, nint position, nint time);
        [PreserveSig] int ReleaseBuffer(int frames);
        [PreserveSig] int GetNextPacketSize(out int frames);
    }
}
