using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace HapticForSteamController;

[Flags]
enum Observed { Frames=1, Front=2, Left=4, Right=8, L2=16, R2=32, Rumble=64 }

// Extra energy is separate from the original RMS used for diagnostics and gating.
sealed record RearBurst(float Left,float Right,float Level,long At,float ExtraLeft,float ExtraRight)
    : Signal(Left,Right,Level,At);

readonly record struct RearHistory(float Left,float Right,long Last)
{
    public RearHistory Add(Signal s)=>s.Level<=0 ? this :
        new(Math.Max(Left,s.Left),Math.Max(Right,s.Right),s.At);
    public string Activity(long now)
    {
        if (Left==0 && Right==0) return "Waiting for rear audio";
        long ms=Math.Max(0,now-Last);
        return ms<1000 ? "Rear audio in the last second" :
            ms<60000 ? $"Rear audio {ms/1000}s ago" : $"Rear audio {ms/60000} min ago";
    }
    public string Peaks(int floor)
    {
        static string Percent(float value)=>value==0 ? "—" : value<.001f ? "<0.1%" : $"{value*100:F1}%";
        if (Left==0 && Right==0) return "No rear signal yet. Try walking in FFXIV.";
        float limit=floor/100f;
        string gate=Math.Max(Left,Right)<=limit ? "All filtered by noise floor" :
            Left>0 && Left<=limit ? "Left filtered by noise floor" :
            Right>0 && Right<=limit ? "Right filtered by noise floor" : "Before tuning";
        return $"L   {Percent(Left)}       R   {Percent(Right)}       {gate}";
    }
}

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

// Only these upstream Windows amd64 binaries can be started by Guided setup.
sealed record ViiperServer(int Port,string? Version=null,string? Issue=null)
{
    internal const int GuidedPort=43242, DefaultPort=3242;
    internal static readonly Dictionary<string,string> Releases=new() {
        ["0.10.1"]="813509C17016934E0ED9349C4FF03AB1AD8BA23503AA8C3A9C1B4120F4ABDD7F",
        ["0.10.2"]="BA0607E1064BE9914F67B7A3548183B7981E2310AFCCB28474AD40AAF0D481CB",
        ["0.10.3"]="F5EF497871CFD6CEEE7819964A6759A73EB7C7DE2B4CE6AC471974D5B2B96F81"
    };
    public bool Supported=>Version!=null && Releases.ContainsKey(Version);
    public string Label=>Supported ? $"{Version} on port {Port}" :
        Version!=null ? $"Unsupported {Version}" : Issue ?? "No server on 43242 or 3242";
    internal static ViiperServer Identify(int port,JsonElement ping)
    {
        if (ping.ValueKind==JsonValueKind.Object && ping.TryGetProperty("server",out var server)
            && server.ValueKind==JsonValueKind.String && string.Equals(server.GetString(),"VIIPER",StringComparison.OrdinalIgnoreCase)
            && ping.TryGetProperty("version",out var version) && version.ValueKind==JsonValueKind.String)
        {
            var v=version.GetString()!;
            if (v.StartsWith('v')) v=v[1..];
            if (v.Length is >0 and <=16 && v.All(c=>char.IsAsciiDigit(c) || c=='.')) return new(port,v);
            return new(port,Issue:"Unknown VIIPER build");
        }
        return new(port,Issue:$"Unexpected reply on {port}");
    }
}

// VIIPER dualsense_full TCP protocol. All connections stay on this PC.
sealed class DualSenseBridge : IDisposable
{
    const int InputSize=33, FeedbackSize=37;
    readonly int port;
    readonly Func<bool> focused;
    readonly CancellationTokenSource stop=new();
    readonly Task session;
    readonly byte[] latest=new byte[InputSize];
    TouchMapper mapper;
    RightPadRouter rightPad;
    public bool RightPadActive { get { lock (latest) return rightPad.Active(mapping); } }
    PadMapping mapping=new(PadRoute.Steam,PadRoute.Split);
    public PadMapping Mapping
    {
        set
        {
            lock (latest)
            {
                mapping=value;
                mapper=default;
                rightPad=default;
                mapper.Apply(default,latest);
            }
        }
    }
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
    readonly object indicators=new();
    RearHistory history;
    public RearHistory History { get { lock (indicators) return history; } }
    public void ResetIndicators()
    {
        lock (indicators) { history=default; Interlocked.Exchange(ref seen,0); }
    }
    public volatile bool DeviceConfirmed;
    public void ResetGame()
    {
        DeviceConfirmed=false; ResetIndicators(); SawInput=false; pcm=rumble=new();
        lock (latest) rightPad=default;
    }
    public void ConfirmDevice()
    {
        // Require fresh input and audio after the player applies the in-game selection.
        ResetIndicators();
        SawInput=false;
        DeviceConfirmed=true;
    }
    internal bool Finished=>session.IsCompleted;

    public ViiperServer? Server { get; private set; }
    public DualSenseBridge(Func<bool> focused,int port=ViiperServer.GuidedPort)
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

    // Standard controls. Submit adds any opted-in trackpad contacts separately.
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
            bool directionChanged=false;
            if (mapping.Touches!=PadRoute.Steam || mapping.Direction!=RightMode.Off)
            {
                if (lastInput!=0 && now-lastInput>=120) { rightPad.Suspend(); mapper=default; }
                bool valid=PadPair.TryRead(raw,out var pads);
                mapper.Apply(pads.Routed(mapping),state);
                byte prior=rightPad.Read(now);
                if (valid) rightPad.Update(pads,mapping,now);
                else rightPad.Suspend();
                directionChanged=rightPad.Read(now)!=prior;
            }
            bool update=directionChanged || now-lastInput>=120 || !state.SequenceEqual(latest);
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
                    long now=Environment.TickCount64;
                    if (!active || now-lastInput>=120)
                    {
                        Neutral(latest);
                        mapper=default;
                        if (lastInput!=0) rightPad.Suspend();
                        lastInput=0;
                    }
                    latest.CopyTo(frame,0);
                    // Keep the physical D-pad in latest. Timed swipes release even if
                    // no more reports arrive. A physical direction always wins.
                    if (frame[8]==0) frame[8]=rightPad.Read(now);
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
        long l=0,r=0,peakL=0,peakR=0;
        flags=Observed.Frames;
        // Four 2.5 ms slices within the same 10 ms frame. No extra buffering.
        const int slice=120;
        for (int start=0;start<data.Length;start+=slice*8)
        {
            long sl=0,sr=0;
            int end=Math.Min(start+slice*8,data.Length);
            for (int i=start+4;i<end;i+=8)
            {
                if ((flags&Observed.Front)==0 &&
                    (Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(data[(i-4)..]))>2 ||
                     Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(data[(i-2)..]))>2))
                    flags|=Observed.Front;
                int a=BinaryPrimitives.ReadInt16LittleEndian(data[i..]);
                int b=BinaryPrimitives.ReadInt16LittleEndian(data[(i+2)..]);
                sl+=a*a;
                sr+=b*b;
            }
            l+=sl;
            r+=sr;
            peakL=Math.Max(peakL,sl);
            peakR=Math.Max(peakR,sr);
        }
        int frames=data.Length/8;
        // Ignore digital silence with a couple of bits of dither.
        // Keep the entire PCM range until gain and the soft knee are applied.
        float Level(long sum)=>sum<=4*frames ? 0 : MathF.Sqrt((float)sum/frames)/32768f;
        float left=Level(l),right=Level(r);
        if (left>0) flags|=Observed.Left;
        if (right>0) flags|=Observed.Right;
        if (frames==4*slice)
        {
            // Ignore small fluctuations. At maximum texture blend in half
            // the excess above 125% of RMS, independently for each grip.
            static float Extra(long peak,float rms)=>rms==0 ? 0 :
                .5f*Math.Max(0,MathF.Sqrt((float)peak/slice)/32768f-1.25f*rms);
            float dl=Extra(peakL,left),dr=Extra(peakR,right);
            if (dl+dr>0) return new RearBurst(left,right,Math.Max(left,right),now,dl,dr);
        }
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
                lock (indicators)
                {
                    history=history.Add(sample);
                    Interlocked.Or(ref seen,(int)flags);
                }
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

    public Signal Feedback(long now,Tuning tune)
    {
        if (!Connected || !focused())
        {
            pcm=rumble=new();
            lock (latest) cues.Clear();
            return new();
        }
        bool clean=tune.Clean;
        Signal result=tune.Select(pcm,rumble,now,clean);
        if (clean || !TriggerTaps) return result;
        lock (latest) return cues.Mix(result,now);
    }

    Task<JsonElement> Request(string command,CancellationToken token)=>Request(port,command,token);
    internal static async Task<ViiperServer> Probe(int port,CancellationToken token)
    {
        try { return ViiperServer.Identify(port,await Request(port,"ping",token)); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return new(port,Issue:$"Timeout on port {port}"); }
        catch (SocketException e) when (e.SocketErrorCode==SocketError.ConnectionRefused) { return new(port); }
        catch (Exception e) when (e is SocketException or IOException or JsonException or InvalidDataException)
        { return new(port,Issue:$"Check API on port {port}"); }
    }

    internal static async Task<ViiperServer> Discover(CancellationToken token,
        int primary=ViiperServer.GuidedPort,int fallback=ViiperServer.DefaultPort)
    {
        var first=await Probe(primary,token);
        if (first.Supported) return first;
        var second=await Probe(fallback,token);
        if (second.Supported || second.Version!=null) return second;
        return first.Version!=null || first.Issue!=null ? first : second;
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
        if (result.ValueKind!=JsonValueKind.Object || result.TryGetProperty("status",out _)) throw new InvalidDataException();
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
        string failure=$"Check VIIPER on port {port}";
        try
        {
            var ping=await Request("ping",token);
            Server=ViiperServer.Identify(port,ping);
            if (!Server.Supported)
            {
                failure=Server.Label;
                throw new InvalidDataException();
            }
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
