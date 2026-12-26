using System.Buffers.Binary;

namespace HapticForSteamController;

// The flags describe what Haptic adds. Steam still owns the physical layout.
[Flags]
enum PadRoute { Steam=0, Left=1, Right=2, Split=Left|Right }

// Clicks are a permission mask. A pad must also be routed to send a click.
readonly record struct PadMapping(PadRoute Touches,PadRoute Clicks)
{
    public static PadMapping Restore(IEnumerable<string> lines)
    {
        var clicks=lines.FirstOrDefault(x=>x.StartsWith("padClicks=",StringComparison.Ordinal)) switch {
            null or "padClicks=Both"=>PadRoute.Split, // pre-1.10 profiles forwarded all routed presses
            "padClicks=Left"=>PadRoute.Left, "padClicks=Right"=>PadRoute.Right,
            _=>PadRoute.Steam
        };
        return new(PadPair.Preference(lines),clicks);
    }
    public string[] Lines()=>["trackpads="+Touches,"padClicks="+(Clicks switch {
        PadRoute.Split=>"Both",PadRoute.Left=>"Left",PadRoute.Right=>"Right",_=>"None"})];
}

readonly record struct PadPoint(bool Down,bool Click,int X,int Y,bool ClickOnly=false)
{
    internal static PadPoint Read(ReadOnlySpan<byte> data,uint flags,uint touch,uint click)
    {
        if ((flags & (touch|click))==0) return default;
        int x=BinaryPrimitives.ReadInt16LittleEndian(data);
        int y=BinaryPrimitives.ReadInt16LittleEndian(data[2..]);
        return new(true,(flags&click)!=0,(x+32768)*960 >> 16,Math.Min(1079,(32768-y)*1080 >> 16),(flags&touch)==0);
    }

    public PadPoint Filter(PadMapping map,PadRoute side)
    {
        if ((map.Touches&side)==0) return default;
        if ((map.Clicks&side)!=0) return this;
        return ClickOnly ? default : this with {Click=false};
    }

    public void Write(Span<byte> slot,int origin)
    {
        if (!Down) return;
        BinaryPrimitives.WriteUInt16LittleEndian(slot,(ushort)(X+origin));
        BinaryPrimitives.WriteUInt16LittleEndian(slot[2..],(ushort)Y);
        slot[4]=1;
    }
}

readonly record struct PadPair(PadPoint Left,PadPoint Right,uint Buttons=0)
{
    // Triton 0x47 inserts a 16-bit sampling timestamp before the pad fields.
    public static bool TryRead(ReadOnlySpan<byte> raw,out PadPair pads)
    {
        pads=default;
        if (raw.IsEmpty || raw[0] is not (0x42 or 0x45 or 0x47)) return false;
        int offset=raw[0]==0x47 ? 20 : 18;
        if (raw.Length<offset+12) return false;
        uint flags=BinaryPrimitives.ReadUInt32LittleEndian(raw[2..]);
        pads=new(PadPoint.Read(raw[offset..],flags,0x02000000,0x04000000),
                 PadPoint.Read(raw[(offset+6)..],flags,0x00200000,0x00400000),
                 flags & 0x088fffff); // digital buttons only, excluding pad and grip touch flags
        return true;
    }

    public PadPair Routed(PadMapping map)=>new(Left.Filter(map,PadRoute.Left),Right.Filter(map,PadRoute.Right));
    public PadPair Routed(PadRoute route)=>Routed(new PadMapping(route,PadRoute.Split));

    // Names match the raw Valve input report, before Steam layout processing.
    static readonly (uint bit,string name)[] names=[
        (0x40,"View / Select"),(0x4000,"Menu"),(1,"A"),(2,"B"),(4,"X"),(8,"Y"),
        (0x80000,"LB"),(0x200,"RB"),(0x8000,"L3"),(0x20,"R3"),
        (0x2000,"Up"),(0x400,"Down"),(0x1000,"Left"),(0x800,"Right"),
        (0x20000,"L4"),(0x40000,"L5"),(0x80,"R4"),(0x100,"R5"),
        (0x10000,"Steam"),(0x10,"Quick access"),(0x08000000,"LT"),(0x00800000,"RT")];
    public static string ButtonNames(uint buttons)=>buttons==0 ? "None" :
        string.Join(" + ",names.Where(x=>(buttons&x.bit)!=0).Select(x=>x.name));

    public static PadRoute Preference(IEnumerable<string> lines)
    {
        return lines.FirstOrDefault(x=>x.StartsWith("trackpads=",StringComparison.Ordinal)) switch {
            "trackpads=Left"=>PadRoute.Left, "trackpads=Right"=>PadRoute.Right,
            "trackpads=Split"=>PadRoute.Split, _=>PadRoute.Steam };
    }
}

// VIIPER's 33-byte input report has two independent contacts and one click bit.
// The first finger uses slot 1. Keep its identity stable until the gesture ends.
struct TouchMapper
{
    bool active,rightFirst;
    public void Apply(PadPair pair,Span<byte> frame)
    {
        var (l,r,_)=pair;
        frame[11..21].Clear();
        frame[6]&=0xfd; // ButtonTouchpad = 0x00020000, buttons start at offset 4.
        if (!active) rightFirst=r.Down && !l.Down;
        active=l.Down || r.Down;
        l.Write(frame[(rightFirst ? 16 : 11)..],0);
        r.Write(frame[(rightFirst ? 11 : 16)..],960);
        if (l.Click || r.Click) frame[6]|=2;
    }
}
