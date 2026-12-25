using System.Diagnostics;

namespace HapticForSteamController;

// At 48 kHz, remove subsonic drift, then smooth twice around 190 Hz.
// Use 10 ms energy windows and compare them to the recent background.
sealed class Detector
{
    sealed class Channel
    {
        float dc, low1, low2, bass, full, bed, prior, lowerMid, mid, treble;
        readonly Selective selective=new();
        public float Level, Output;
        public void Add(float v)
        {
            dc += .0033f * (v - dc);
            v -= dc;
            low1 += .0246f * (v - low1);
            low2 += .0246f * (low1 - low2);
            lowerMid += .168f*(v-lowerMid);
            mid += (lowerMid-low2)*(lowerMid-low2);
            treble += (v-lowerMid)*(v-lowerMid);
            bass += low2 * low2;
            full += v * v;
        }
        public void Finish(int mode, float gain, Motion motion)
        {
            float body = MathF.Sqrt(bass / 480);
            Level = MathF.Sqrt(full / 480);
            float center=MathF.Sqrt(mid/480), edge=MathF.Sqrt(treble/480);
            bass=full=mid=treble=0;
            if (mode>=3)
            {
                Output=selective.Step(body,center,edge,gain,motion,mode==4);
                return;
            }
            float energy = body + Level * (mode == 2 ? .28f : .12f);
            float onset = Math.Max(0, energy - prior);
            float excess = Math.Max(0, energy - bed * (mode == 0 ? 1.65f : 1.18f));
            bed += (energy - bed) * (energy > bed ? .085f : .032f);
            prior = energy;
            float drive = mode switch {
                0 => .8f * excess + 1.4f * onset,
                1 => .9f * excess + .8f * onset + .15f * body,
                _ => .65f * excess + .6f * onset + .36f * energy
            };
            float target = Math.Clamp((drive * gain - .0025f) * 40, 0, 1);
            Output = Math.Max(target, Output * (mode == 0 ? .80f : .87f));
            if (Output < .035f) Output = 0;
        }
    }
    readonly Channel l = new(), r = new();
    public Motion Movement;
    int samples;
    public float Left => .84f * l.Output + .16f * r.Output;
    public float Right => .84f * r.Output + .16f * l.Output;
    public float Level => Math.Max(l.Level, r.Level);
    public void Feed(ReadOnlySpan<short> frames, int profile, float sensitivity)
    {
        for (int i=0; i<frames.Length; i+=2)
        {
            l.Add(frames[i] / 32768f);
            r.Add(frames[i+1] / 32768f);
            if (++samples != 480) continue;
            samples = 0;
            l.Finish(profile, sensitivity,Movement);
            r.Finish(profile, sensitivity,Movement);
        }
    }
}

record Signal(float Left=0, float Right=0, float Level=0, long At=0);

sealed class Engine : IDisposable
{
    public volatile bool Enabled = true;
    public volatile int Profile=3, Strength = 40, Sensitivity = 100, GamePid;
    public volatile bool TriggerClicks;
    public readonly ControlHints Hints=new();
    public volatile Endpoint? Selected;
    public volatile string Game = "Looking for FFXIV", Device = "Looking for controller";
    public volatile Signal Input = new(), Output = new();
    public volatile List<Endpoint> Devices = new();
    long testUntil, previewUntil;
    public volatile Endpoint? Opened;
    public sealed class GripTest
    {
        public volatile bool Left,Right,Complete;
    }
    public volatile GripTest? LastTest;
    readonly ManualResetEvent quit = new(false);
    readonly AutoResetEvent rescan=new(false);
    public void Rescan()=>rescan.Set();
    readonly Thread audio, motors, scan;
    readonly Func<Endpoint,Controller> open;
    readonly Func<int>? findGame;
    readonly Func<int,bool> inFocus;
    readonly GameSelection games=new();
    public volatile GameRules Rules=GameRules.Default;
    public volatile DualSenseBridge? Bridge;
    volatile int bridgePid;
    public volatile string LastGame="";
    readonly Func<List<Endpoint>> discover;
    readonly Func<int,IAudioFeed> listen;
    public Engine() : this(e=>new Controller(e), null, Controller.Scan, pid=>new GameAudio(pid)) {}
    internal Engine(Func<Endpoint,Controller> open, Func<int>? findGame,
        Func<List<Endpoint>> discover, Func<int,IAudioFeed> listen, Func<int,bool>? inFocus=null)
    {
        this.open=open;
        this.findGame=findGame;
        this.inFocus=inFocus ?? InputMonitor.Foreground;
        this.discover=discover;
        this.listen=listen;
        audio = new Thread(Capture) { IsBackground=true };
        motors = new Thread(Drive) { IsBackground=true };
        scan = new Thread(Discover) { IsBackground=true };
        audio.Start(); motors.Start(); scan.Start();
    }
    public void Test() { CancelTest(); LastTest=new(); Interlocked.Exchange(ref testUntil, Environment.TickCount64 + 850); }
    public void Preview() { CancelTest(); Interlocked.Exchange(ref previewUntil,Environment.TickCount64+3200); }
    public void ToggleBridge(int port=43242)
    {
        CancelTest();
        Hints.Clear();
        Input=new();
        if (Bridge is {} active)
        {
            active.Dispose();
            Bridge=null;
        }
        else if (Rules.Scope==GameScope.Ffxiv)
            Bridge=new DualSenseBridge(()=>Selected!=null && Rules.Scope==GameScope.Ffxiv &&
                bridgePid>0 && inFocus(bridgePid),port);
    }
    public void CancelTest()
    {
        LastTest=null;
        Interlocked.Exchange(ref testUntil, 0);
        Interlocked.Exchange(ref previewUntil,0);
    }
    internal static Signal Mix(Signal input,long now,long remaining,bool enabled,int strength)
    {
        float l=0, r=0;
        if (remaining>0)
        {
            if (remaining>550) l=.8f;
            if (remaining<=300) r=.8f;
        }
        else if (enabled && now-input.At<85) { l=input.Left; r=input.Right; }
        float scale=strength/100f;
        return new(l*scale,r*scale);
    }
    public static int GameId()
    {
        foreach (string name in new[] { "ffxiv_dx11", "ffxiv" })
        {
            var games = Process.GetProcessesByName(name);
            try { if (games.Length > 0) return games.Min(x => x.Id); }
            finally { foreach (var p in games) p.Dispose(); }
        }
        return 0;
    }
    void Capture()
    {
        while (!quit.WaitOne(0))
        {
            try
            {
                var rules=Rules;
                if (Bridge is {} bridge)
                {
                    // Keep buttons working during Pause feedback. Never mix speaker
                    // audio, trigger previews or synthesized impacts into this stream.
                    long next=0;
                    while (Bridge==bridge && !quit.WaitOne(0))
                    {
                        long now=Environment.TickCount64;
                        if (now>=next)
                        {
                            int current=findGame?.Invoke() ?? GameId();
                            if (bridgePid!=current) bridge.ResetGame();
                            GamePid=bridgePid=current;
                            next=now+750;
                        }
                        Input=Enabled ? bridge.Feedback(now) : new();
                        quit.WaitOne(bridgePid>0 && bridge.Connected ? 10 : 100);
                    }
                    continue;
                }
                bool focused=rules.Scope!=GameScope.Ffxiv;
                (int pid,string name)=Enabled && Selected!=null
                    ? findGame!=null ? (findGame(),"FFXIV") : games.Find(rules)
                    : (0,"");
                if (pid == 0)
                {
                    Game = !Enabled ? "Audio paused" : Selected==null ?
                        "Waiting for a controller" : rules.Waiting;
                    quit.WaitOne(focused && Enabled && Selected!=null ? 400 : 800);
                    continue;
                }
                if (Bridge!=null || !ReferenceEquals(rules,Rules) || !Enabled || Selected==null) continue;
                if (focused && !inFocus(pid)) { quit.WaitOne(100); continue; }
                Game = "Connecting to "+name;
                using var capture = listen(pid);
                if (focused && !inFocus(pid)) continue;
                LastGame=name;
                GamePid=pid;
                long check = 0, nextDisplay=0;
                while (Bridge==null && Enabled && Selected!=null && ReferenceEquals(rules,Rules) && !quit.WaitOne(0))
                {
                    long now = Environment.TickCount64;
                    if (focused)
                    {
                        if (!inFocus(pid)) break;
                    }
                    else if (now >= check)
                    {
                        if ((findGame?.Invoke() ?? GameId()) != pid) break;
                        check = now + 1000;
                    }
                    capture.Detector.Movement=Hints.State(now);
                    if (capture.Pump(Profile, Sensitivity / 100f))
                    {
                        if (Bridge!=null || !ReferenceEquals(rules,Rules) || !Enabled || Selected==null ||
                            (focused && !inFocus(pid))) break;
                        var d = capture.Detector;
                        Input = new(d.Left, d.Right, d.Level, Environment.TickCount64);
                    }
                    if (now>=nextDisplay)
                    {
                        Game = now - Input.At < 120 && Input.Level > .0001f
                            ? "Listening • "+name : "Waiting for sound • "+name;
                        nextDisplay=now+200;
                    }
                }
            }
            catch (Exception ex)
            {
                GamePid=0;
                Input = new();
                Game = $"Audio error 0x{ex.HResult:X8} • retrying";
                quit.WaitOne(2200);
            }
            finally { GamePid=bridgePid=0; Input = new(); }
        }
    }
    void Discover()
    {
        WaitHandle[] signals=[quit,rescan];
        do
        {
            try { Devices = discover(); }
            catch { Devices = new(); }
        } while (WaitHandle.WaitAny(signals,2200)!=0);
    }
    void Drive()
    {
        Controller? controller = null;
        try
        {
            while (!quit.WaitOne(0))
            {
                try
                {
                    var endpoint = Selected;
                    long now = Environment.TickCount64;
                    var trial=LastTest;
                    long remaining = Interlocked.Read(ref testUntil) - now;
                    long preview=Interlocked.Read(ref previewUntil)-now;
                    bool testing = remaining > 0 || preview>0;
                    if (controller?.Endpoint != endpoint || (!Enabled && !testing))
                    {
                        Opened=null;
                        controller?.Dispose();
                        controller = null;
                        Output = new();
                    }
                    if (endpoint == null || (!Enabled && !testing))
                    {
                        Device = endpoint == null ? "Connect the controller by USB or wake it on the Puck" : "Vibration paused";
                        quit.WaitOne(60);
                        continue;
                    }
                    controller ??= open(endpoint);
                    var output=Mix(Input,now,remaining,Enabled,Strength);
                    int elapsed=(int)Math.Clamp(3200-preview,0,3199);
                    if (preview>0) output=Feel.Preview(elapsed,Strength/100f);
                    else if (Bridge==null && !testing && Enabled && TriggerClicks && GamePid>0 && now-Input.At<85)
                        output=Hints.AddClick(output,now,Strength/100f);
                    controller.Set((ushort)(output.Left*65535), (ushort)(output.Right*65535));
                    Opened=endpoint;
                    if (trial!=null && trial==LastTest && !trial.Complete)
                    {
                        if (remaining>550 && output.Left>0) trial.Left=true;
                        if (remaining is >0 and <=300 && output.Right>0) trial.Right=true;
                        if (remaining<=0 && trial.Left && trial.Right) trial.Complete=true;
                    }
                    Output = output;
                    Device = preview>0 ? (elapsed/800) switch {
                        0=>"1 / 4   Soft step",1=>"2 / 4   Hollow step",
                        2=>"3 / 4   Sharp tap",_=>"4 / 4   Heavy impact"
                    } : testing ? "Testing • left grip, then right grip" :
                        endpoint.Label.StartsWith("USB") ? "USB output open • test both grips" : "Wireless output open • test this slot";
                    quit.WaitOne(!testing && Input.At==0 && Bridge==null ? 50 : 12);
                }
                catch (Exception ex)
                {
                    Device = $"Output failed 0x{ex.HResult:X8} • retrying, try USB";
                    Opened=null;
                    Output = new();
                    controller?.Dispose();
                    controller = null;
                    CancelTest();
                    quit.WaitOne(1600);
                }
            }
        }
        finally { controller?.Dispose(); }
    }
    public void Dispose()
    {
        quit.Set();
        Bridge?.Dispose();
        if (motors.Join(450) && audio.Join(350) && scan.Join(250)) { quit.Dispose(); rescan.Dispose(); }
    }
}
