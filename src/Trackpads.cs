using System.Buffers.Binary;

namespace HapticForSteamController;

// The flags describe what Haptic adds. Steam still owns the physical layout.
[Flags]
enum PadRoute { Steam=0, Left=1, Right=2, Split=Left|Right }

readonly record struct PadPoint(bool Down,bool Click,int X,int Y)
{
    internal static PadPoint Read(ReadOnlySpan<byte> data,uint flags,uint touch,uint click)
    {
        if ((flags & (touch|click))==0) return default;
        int x=BinaryPrimitives.ReadInt16LittleEndian(data);
        int y=BinaryPrimitives.ReadInt16LittleEndian(data[2..]);
        return new(true,(flags&click)!=0,(x+32768)*960 >> 16,Math.Min(1079,(32768-y)*1080 >> 16));
    }

    public void Write(Span<byte> slot,int origin)
    {
        if (!Down) return;
        BinaryPrimitives.WriteUInt16LittleEndian(slot,(ushort)(X+origin));
        BinaryPrimitives.WriteUInt16LittleEndian(slot[2..],(ushort)Y);
        slot[4]=1;
    }
}

readonly record struct PadPair(PadPoint Left,PadPoint Right)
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
                 PadPoint.Read(raw[(offset+6)..],flags,0x00200000,0x00400000));
        return true;
    }

    public PadPair Routed(PadRoute route)=>new((route&PadRoute.Left)!=0 ? Left : default,
                                              (route&PadRoute.Right)!=0 ? Right : default);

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
        var (l,r)=pair;
        frame[11..21].Clear();
        frame[6]&=0xfd; // ButtonTouchpad = 0x00020000, buttons start at offset 4.
        if (!active) rightFirst=r.Down && !l.Down;
        active=l.Down || r.Down;
        l.Write(frame[(rightFirst ? 16 : 11)..],0);
        r.Write(frame[(rightFirst ? 11 : 16)..],960);
        if (l.Click || r.Click) frame[6]|=2;
    }
}
