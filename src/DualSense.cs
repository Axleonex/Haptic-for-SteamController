using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace HapticForSteamController;

[Flags]
enum Observed { Frames=1, Front=2, Left=4, Right=8, L2=16, R2=32, Rumble=64 }

// Only a fresh pull with an active effect can generate a short grip cue.
// A trigger configuration packet by itself must never drive a motor.
sealed class TriggerCues
{
    volatile bool left,right;
    bool heldL,heldR;
    long untilL,untilR,last;
    internal Observed Configure(ReadOnlySpan<byte> packet)
    {
        static bool Active(byte mode)=>mode is 1 or 2 or 6 or 0x11 or 0x12 or 0x21 or 0x22 or 0x23 or 0x25 or 0x26 or 0x27;
        Observed flags=0;
        if ((packet[0]&8)!=0 && (left=Active(packet[20]))) flags|=Observed.L2;
        if ((packet[0]&4)!=0 && (right=Active(packet[9]))) flags|=Observed.R2;
        return flags;
    }
    internal void Pull(byte lt,byte rt,long now)
    {
        if (last==0 || now-last>120) { heldL=lt>=55; heldR=rt>=55; }
        if (lt<55) heldL=false;
        if (rt<55) heldR=false;
        if (lt>=135 && !heldL) { heldL=true; if (left) untilL=now+52; }
        if (rt>=135 && !heldR) { heldR=true; if (right) untilR=now+52; }
        last=now;
    }
    internal void Clear() { left=right=false; untilL=untilR=last=0; }
    internal Signal Mix(Signal input,long now)
    {
        float l=left && now<untilL ? .45f : 0,r=right && now<untilR ? .45f : 0;
        return l+r==0 ? input : new(Math.Max(l,input.Left),Math.Max(r,input.Right),input.Level,now);
    }
}

// VIIPER 0.10.1 dualsense_full TCP protocol. All connections stay on this PC.
sealed class DualSenseBridge : IDisposable
{
    const int InputSize=33, FeedbackSize=37;
    readonly int port;
    readonly Func<bool> focused;
    readonly CancellationTokenSource stop=new();
    readonly Task session;
    readonly byte[] latest=new byte[InputSize];
    readonly SemaphoreSlim changed=new(0,1);
    long lastInput;
    volatile Signal pcm=new(), rumble=new();
    public volatile string Status="Connecting to local VIIPER…";
    public volatile bool Connected, SawInput, TriggerTaps;
    readonly TriggerCues cues=new();
    int seen;
    public Observed Seen=>(Observed)Volatile.Read(ref seen);
    public bool SawHaptics=>(Seen&(Observed.Left|Observed.Right))!=0;
    public bool SawRumble=>(Seen&Observed.Rumble)!=0;
    public void ResetIndicators()=>Interlocked.Exchange(ref seen,0);
    public void ResetGame() { ResetIndicators(); SawInput=false; pcm=rumble=new(); }
    internal bool Finished=>session.IsCompleted;

    public DualSenseBridge(Func<bool> focused,int port=43242)
    {
        this.port=port;
        this.focused=focused;
        session=Task.Run(Run);
    }

    static void Neutral(Span<byte> state)
    {
        state.Clear();
        BinaryPrimitives.WriteInt16LittleEndian(state[31..],-8192); // stationary Z
    }

    // Physical Triton layout. Steam retains the trackpads, rear buttons and overlay.
    internal static bool Encode(ReadOnlySpan<byte> raw,Span<byte> state)
    {
        Neutral(state);
        if (raw.Length<18 || raw[0] is not (0x42 or 0x45 or 0x47)) return false;
        int lt=BinaryPrimitives.ReadInt16LittleEndian(raw[6..]);
        int rt=BinaryPrimitives.ReadInt16LittleEndian(raw[8..]);
        if (lt<0 || rt<0) return false;
        for (int i=0;i<4;i++)
        {
            int v=BinaryPrimitives.ReadInt16LittleEndian(raw[(10+i*2)..]);
            if ((i&1)!=0) v=-v;
            state[i]=unchecked((byte)Math.Clamp(v>>8,-128,127));
        }
        uint b=BinaryPrimitives.ReadUInt32LittleEndian(raw[2..]);
        int Map(uint mask,int value) => (b&mask)!=0 ? value : 0;
        int buttons=Map(1,0x20)|Map(2,0x40)|Map(4,0x10)|Map(8,0x80)|
            Map(0x80000,0x100)|Map(0x200,0x200)|Map(0x40,0x1000)|Map(0x4000,0x2000)|
            Map(0x8000,0x4000)|Map(0x20,0x8000);
        state[8]=(byte)(Map(0x2000,1)|Map(0x400,2)|Map(0x1000,4)|Map(0x800,8));
        state[9]=(byte)(lt>>7);
        state[10]=(byte)(rt>>7);
        if (state[9]>=30) buttons|=0x400;
        if (state[10]>=30) buttons|=0x800;
        BinaryPrimitives.WriteUInt32LittleEndian(state[4..],(uint)buttons);
        return true;
    }

    public void Submit(ReadOnlySpan<byte> raw,long now)
    {
        if (!Connected || !focused()) return;
        Span<byte> state=stackalloc byte[InputSize];
        if (!Encode(raw,state)) return;
        lock (latest)
        {
            bool update=now-lastInput>=120 || !state.SequenceEqual(latest);
            state.CopyTo(latest);
            if (TriggerTaps) cues.Pull(state[9],state[10],now);
            lastInput=now;
            SawInput=true;
            if (update && changed.CurrentCount==0) changed.Release();
        }
    }

    async Task Send(NetworkStream stream,CancellationToken token)
    {
        byte[] frame=new byte[InputSize];
        try
        {
            while (!token.IsCancellationRequested)
            {
                bool active=focused();
                lock (latest)
                {
                    if (!active || Environment.TickCount64-lastInput>=120)
                    {
                        Neutral(latest);
                        lastInput=0;
                    }
                    latest.CopyTo(frame,0);
                }
                await stream.WriteAsync(frame,token);
                await changed.WaitAsync(25,token);
            }
        }
        finally
        {
            Neutral(frame);
            using var timeout=new CancellationTokenSource(150);
            try { await stream.WriteAsync(frame,timeout.Token); }
            catch (Exception) { /* Lost server. Its stream timeout also removes the device. */ }
        }
    }

    // Four-channel s16le. Only the rear pair contributes to grip output.
    internal static Signal Haptics(ReadOnlySpan<byte> data,long now,out Observed flags)
    {
        long l=0,r=0;
        flags=Observed.Frames;
        for (int i=4;i<data.Length;i+=8)
        {
            if ((flags&Observed.Front)==0 &&
                (Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(data[(i-4)..]))>2 ||
                 Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(data[(i-2)..]))>2))
                flags|=Observed.Front;
            int a=BinaryPrimitives.ReadInt16LittleEndian(data[i..]);
            int b=BinaryPrimitives.ReadInt16LittleEndian(data[(i+2)..]);
            l+=a*a;
            r+=b*b;
        }
        int frames=data.Length/8;
        // Ignore digital silence with a couple of bits of dither.
        float Level(long sum)=>sum<=4*frames ? 0 : Math.Min(1,MathF.Sqrt((float)sum/frames)/16384f);
        float left=Level(l),right=Level(r);
        if (left>0) flags|=Observed.Left;
        if (right>0) flags|=Observed.Right;
        return new(left,right,Math.Max(left,right),now);
    }

    internal static Signal? Rumble(ReadOnlySpan<byte> data,long now)
    {
        if ((data[0]&1)==0 && (data[2]&4)==0) return null;
        float left=data[4]/255f,right=data[3]/255f;
        return new(left,right,Math.Max(left,right),now);
    }

    async Task Receive(NetworkStream stream,bool audio,CancellationToken token)
    {
        byte[] buffer=new byte[audio ? 480*8 : FeedbackSize];
        while (true)
        {
            await stream.ReadExactlyAsync(buffer,token);
            long now=Environment.TickCount64;
            if (!focused()) continue;
            if (audio)
            {
                Signal sample=Haptics(buffer,now,out var flags);
                Interlocked.Or(ref seen,(int)flags);
                if (sample.Level>0) pcm=sample;
            }
            else
            {
                var flags=cues.Configure(buffer);
                if (Rumble(buffer,now) is {} motor)
                {
                    if (motor.Level>0) flags|=Observed.Rumble;
                    rumble=motor;
                }
                Interlocked.Or(ref seen,(int)flags);
            }
        }
    }

    public Signal Feedback(long now)
    {
        if (!Connected || !focused())
        {
            pcm=rumble=new();
            lock (latest) cues.Clear();
            return new();
        }
        Signal sample=pcm,motor=rumble;
        Signal result=now-sample.At<32 && sample.Level>0 ? sample :
            now-motor.At<250 && motor.Level>0 ? motor with { At=now } : new();
        if (!TriggerTaps) return result;
        lock (latest) return cues.Mix(result,now);
    }

    Task<JsonElement> Request(string command,CancellationToken token)=>Request(port,command,token);
    internal static bool Compatible(JsonElement ping)=>
        string.Equals(ping.GetProperty("server").GetString(),"VIIPER",StringComparison.OrdinalIgnoreCase)
        && ping.GetProperty("version").GetString()?.TrimStart('v')=="0.10.1";

    internal static async Task<bool> Probe(int port,CancellationToken token)
    {
        try { return Compatible(await Request(port,"ping",token)); }
        catch (Exception) { return false; }
    }

    static async Task<JsonElement> Request(int port,string command,CancellationToken token)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(2500);
        using var client=new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback,port,timeout.Token);
        var stream=client.GetStream();
        await stream.WriteAsync(Encoding.UTF8.GetBytes(command+"\0"),timeout.Token);
        byte[] buffer=new byte[16384];
        int count=0,n;
        while ((n=await stream.ReadAsync(buffer.AsMemory(count),timeout.Token))>0)
        {
            count+=n;
            if (count==buffer.Length) throw new InvalidDataException();
        }
        var result=JsonSerializer.Deserialize<JsonElement>(buffer.AsSpan(0,count));
        if (result.TryGetProperty("status",out _)) throw new InvalidDataException();
        return result;
    }

    static int AudioPort()
    {
        using var probe=new TcpListener(IPAddress.Loopback,0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    async Task Run()
    {
        uint? bus=null,device=null;
        var token=stop.Token;
        string failure="Start VIIPER 0.10.1 on local port 43242";
        try
        {
            var ping=await Request("ping",token);
            if (!Compatible(ping))
                throw new InvalidDataException();
            failure="Virtual pad failed • check USB/IP and VIIPER";
            bus=(await Request("bus/create",token)).GetProperty("busId").GetUInt32();
            int audioPort=AudioPort();
            var options=new { type="dualsense_full",deviceSpecific=new { audio_port=audioPort } };
            var pad=await Request($"bus/{bus}/add "+JsonSerializer.Serialize(options),token);
            if (pad.GetProperty("busId").GetUInt32()!=bus ||
                pad.GetProperty("type").GetString()!="dualsense_full" ||
                !uint.TryParse(pad.GetProperty("devId").ToString(),out uint id)) throw new InvalidDataException();
            device=id;
            failure="VIIPER streams unavailable • check server";
            using var control=new TcpClient { NoDelay=true };
            using var audio=new TcpClient();
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(3000);
            await control.ConnectAsync(IPAddress.Loopback,port,timeout.Token);
            var stream=control.GetStream();
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"bus/{bus}/{device}\0"),timeout.Token);
            await audio.ConnectAsync(IPAddress.Loopback,audioPort,timeout.Token);
            Connected=true;
            Status="VIIPER linked";
            failure="VIIPER disconnected • return to audio";
            Task[] workers=[Send(stream,token),Receive(stream,false,token),Receive(audio.GetStream(),true,token)];
            await Task.WhenAny(workers);
            Connected=false;
            stop.Cancel();
            await Task.WhenAll(workers);
        }
        catch (Exception) { Status=failure; }
        finally
        {
            Connected=false;
            using var cleanup=new CancellationTokenSource(800);
            try
            {
                if (device!=null) await Request($"bus/{bus}/remove {device}",cleanup.Token);
                if (bus!=null && (await Request($"bus/{bus}/list",cleanup.Token)).GetProperty("devices").GetArrayLength()==0)
                    await Request($"bus/remove {bus}",cleanup.Token);
            }
            catch (Exception) { /* VIIPER also expires disconnected devices. */ }
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        if (session.Wait(1300))
        {
            changed.Dispose();
            stop.Dispose();
        }
    }
}
