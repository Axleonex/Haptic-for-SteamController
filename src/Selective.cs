using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace HapticForSteamController;

enum Texture { Soft, Hollow, Sharp, Heavy }
enum Motion { Unknown, Still, Moving }

// Shapes are amplitudes at 10 ms intervals. No samples are sent to speakers.
static class Feel
{
    static readonly float[][] shapes = [
        [.24f,.33f,.33f,.23f,.15f,.09f],
        [.64f,.64f,.38f,.14f,.08f,.29f,.29f,.12f],
        [.90f,.90f,.57f,.18f],
        [1,1,.95f,.81f,.69f,.60f,.47f,.36f,.28f,.22f,.16f,.12f,.08f]
    ];
    public static float Sample(Texture kind,int frame)
    {
        var shape=shapes[(int)kind];
        return (uint)frame < shape.Length ? shape[frame] : 0;
    }
    public static Signal Preview(int elapsed,float strength)
    {
        if (elapsed<0 || elapsed>=3200) return new();
        float v=Sample((Texture)(elapsed/800),elapsed%800/10)*strength;
        return new(v,v);
    }
}

// A sound's attack and frequency distribution describe how to shape a tap.
// This is a heuristic, with no access to game state or material identifiers.
sealed class Selective
{
    struct Band
    {
        float previous, background;
        public float Rise(float value)
        {
            float rise=value-Math.Max(1.34f*previous,1.55f*background);
            previous=value;
            background+=(value-background)*(value>background ? .11f : .025f);
            return Math.Max(0,rise);
        }
    }
    Band low, middle, high;
    int age=100;
    float amplitude;
    public Texture Kind {get;private set;}
    public float Step(float body,float mid,float edge,float gain,Motion movement,bool flight)
    {
        float b=low.Rise(body), m=middle.Rise(mid), h=high.Rise(edge);
        float attack=(b+.8f*m+.48f*h)*gain;
        float threshold=flight ? .014f : movement switch {
            Motion.Still=>.009f, Motion.Moving=>.0015f, _=>.0032f };
        // A broadband onset is more useful than a steady note, hiss or rumble.
        bool broad=(m+.5f*h)*gain>.00045f && (b+.4f*m)*gain>.00040f;
        bool heavy=b*gain>.012f && (m+h)*gain>.002f;
        if (age >= (flight ? 26 : 12) && attack>threshold && broad &&
            (!flight || heavy || (b*gain>.003f && attack>.024f)))
        {
            age=0;
            Kind=heavy ? Texture.Heavy :
                 h>m*.75f && b<m*.40f ? Texture.Soft :
                 h>m*.35f ? Texture.Sharp : Texture.Hollow;
            amplitude=Math.Clamp(.36f+MathF.Sqrt(attack)*3.6f,.38f,1);
        }
        float output=Feel.Sample(Kind,age)*amplitude;
        if (age<100) age++;
        return output;
    }
}

// Read only the chosen Triton device's left stick and analog trigger fields.
// A shared Raw Input subscription leaves Steam's button mapping intact.
sealed class ControlHints
{
    long last, moved, leftUntil, rightUntil;
    bool leftDown, rightDown;
    public bool Recent(long now)
    {
        long seen=Volatile.Read(ref last);
        return seen!=0 && now-seen<300;
    }
    public Motion State(long now) => !Recent(now) ? Motion.Unknown :
        moved!=0 && now-moved<190 ? Motion.Moving : Motion.Still;
    public void Clear()
    {
        Volatile.Write(ref last,0);
        moved=leftUntil=rightUntil=0;
        leftDown=rightDown=false;
    }
    public void Read(ReadOnlySpan<byte> packet,long now)
    {
        if (packet.Length<14 || packet[0] is not (0x42 or 0x45 or 0x47)) return;
        int lt=BinaryPrimitives.ReadInt16LittleEndian(packet[6..]);
        int rt=BinaryPrimitives.ReadInt16LittleEndian(packet[8..]);
        if (lt<0 || rt<0) return;
        int x=BinaryPrimitives.ReadInt16LittleEndian(packet[10..]);
        int y=BinaryPrimitives.ReadInt16LittleEndian(packet[12..]);
        if ((long)x*x+(long)y*y>6500L*6500) moved=now;
        // No pulse for a trigger already held on connect. Re-arm below 25%.
        if (!Recent(now)) { leftDown=lt>=8192; rightDown=rt>=8192; }
        if (!leftDown && lt>=18000) { leftUntil=now+48; leftDown=true; }
        if (!rightDown && rt>=18000) { rightUntil=now+48; rightDown=true; }
        if (lt<8192) leftDown=false;
        if (rt<8192) rightDown=false;
        Volatile.Write(ref last,now);
    }
    public Signal AddClick(Signal value,long now,float scale)
    {
        if (!Recent(now) || (now>=leftUntil && now>=rightUntil)) return value;
        return new(Math.Max(value.Left,now<leftUntil ? scale*.55f : 0),
                   Math.Max(value.Right,now<rightUntil ? scale*.55f : 0));
    }
}

sealed class InputMonitor
{
    [StructLayout(LayoutKind.Sequential)]
    struct Registration { public ushort Page,Usage; public uint Flags; public nint Window; }
    [DllImport("user32.dll")] static extern bool RegisterRawInputDevices(ref Registration device,uint count,uint size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(nint h,uint action,[Out] byte[] buffer,ref uint size,uint headerSize);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint GetRawInputDeviceInfoW(nint h,uint action,StringBuilder text,ref uint length);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint w,out uint pid);
    readonly byte[] data=new byte[4096];
    readonly Dictionary<long,string> paths=new();
    string? path;
    public bool Active => path!=null;
    public static int ForegroundPid()
    {
        GetWindowThreadProcessId(GetForegroundWindow(),out uint pid);
        return (int)pid;
    }
    public static bool Foreground(int game) => game>0 && ForegroundPid()==game;
    public void Watch(nint hwnd,string? target,ControlHints hints)
    {
        if (target==path) return;
        hints.Clear();
        paths.Clear();
        var reg=new Registration { Page=0xff00,Usage=1,Flags=target==null?1u:0x100u,Window=target==null?0:hwnd };
        path=RegisterRawInputDevices(ref reg,1,(uint)Marshal.SizeOf<Registration>()) ? target : null;
    }
    public void Read(nint handle,ControlHints hints,DualSenseBridge? bridge,Action<PadPair,long>? preview=null)
    {
        // win-x64 RAWINPUTHEADER = 24 bytes, followed by RAWHID size and count.
        uint size=(uint)data.Length;
        uint n=GetRawInputData(handle,0x10000003,data,ref size,24);
        if (n<32 || n>data.Length || BitConverter.ToInt32(data,0)!=2) return;
        long device=BitConverter.ToInt64(data,8);
        if (!paths.TryGetValue(device,out string? name))
        {
            uint chars=1024;
            var text=new StringBuilder((int)chars);
            if (GetRawInputDeviceInfoW((nint)device,0x20000007,text,ref chars)==uint.MaxValue) return;
            paths[device]=name=text.ToString();
        }
        if (!string.Equals(name,path,StringComparison.OrdinalIgnoreCase)) return;
        int bytes=BitConverter.ToInt32(data,24),count=BitConverter.ToInt32(data,28);
        if (bytes<14 || count<=0 || (long)bytes*count>n-32) return;
        long now=Environment.TickCount64;
        for (int i=0;i<count;i++)
        {
            var packet=data.AsSpan(32+i*bytes,bytes);
            if (preview!=null)
            {
                if (PadPair.TryRead(packet,out var pads)) preview(pads,now);
            }
            else if (bridge!=null) bridge.Submit(packet,now);
            else hints.Read(packet,now);
        }
    }
}
