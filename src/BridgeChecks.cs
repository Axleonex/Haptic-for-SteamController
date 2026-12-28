using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace HapticForSteamController;

static class BridgeChecks
{
    static void MixedPads(Action<bool,string> check)
    {
        var old=PadMapping.Restore(["trackpads=Left","rightDpad=Swipe"]);
        check(old.Switch==PadSwitch.Always && old.Direction==RightMode.Swipe && old.Touches==PadRoute.Left,
            "existing profiles still use full-time swipes");
        foreach (string bad in new[]{"padGrip=0","padGrip=R3","padGrip=128","padGrip=R4,L4",""})
            check(PadMapping.Restore(["trackpads=Split","rightDpad=Hold","padSwitch=HoldSteam",bad]) is
                { Direction:RightMode.Off,Touches:PadRoute.Left },"invalid modifier leaves right with Steam: "+bad);
        check(PadMapping.Restore(["rightDpad=Swipe","padSwitch=2","padGrip=R4"]).Direction==RightMode.Off,
            "unknown switch preference cannot enable the D-pad");
        var left=new PadPoint(true,true,200,340);
        var center=new PadPoint(true,false,480,540);
        var edge=new PadPoint(true,true,860,540);
        foreach (Grip button in Enum.GetValues<Grip>())
        foreach (var mode in new[]{RightMode.Hold,RightMode.Swipe})
        foreach (var gate in new[]{PadSwitch.HoldDpad,PadSwitch.HoldSteam,PadSwitch.Toggle})
        {
            var map=new PadMapping(PadRoute.Left,PadRoute.Split,mode,gate,button);
            string name=$"{button} {mode} {gate}";
            check(PadMapping.Restore(map.Lines())==map,"save and restore "+name);
            bool inverse=gate==PadSwitch.HoldSteam;
            var router=new RightPadRouter();
            uint bit=(uint)button,other=button==Grip.L4 ? (uint)Grip.R5 : (uint)Grip.L4;
            void Feed(PadPoint p,uint flags,long at)=>router.Update(new(left,p,flags),map,at);
            Feed(default,other,100);
            check(router.Active(map)==inverse,"unrelated grip ignored "+name);
            Feed(default,inverse?bit:0,110);
            Feed(center,inverse?bit:0,120);
            Feed(edge,inverse?bit:0,130);
            check(!router.Active(map) && router.Read(130)==0 && new PadPair(left,edge).Routed(map)==new PadPair(left,default),
                "Steam mouse or wheel motion is silent and left click survives "+name);
            Feed(edge,inverse?0:bit,140);
            check(router.Active(map) && router.WaitForLift && router.Read(140)==0,"no mid-drag direction "+name);
            Feed(default,inverse?0:bit,150);
            Feed(center,inverse?0:bit,160);
            Feed(edge,inverse?0:bit,170);
            check(router.Active(map) && router.Read(170)==8,"fresh gesture works "+name);
            if (gate==PadSwitch.Toggle)
            {
                Feed(edge,0,175);
                check(router.Read(175)==8,"toggle follows the press edge only "+name);
            }
            Feed(edge,gate==PadSwitch.HoldDpad ? 0 : bit,180);
            check(!router.Active(map) && router.Read(180)==0,"return to Steam immediately cancels pulses and holds "+name);
        }
        var toggle=new PadMapping(PadRoute.Steam,PadRoute.Split,RightMode.Hold,PadSwitch.Toggle,Grip.R4);
        var state=new RightPadRouter();
        var pressed=new PadPair(default,edge,0x80);
        state.Update(pressed,toggle,100);
        state.Suspend();
        state.Update(pressed,toggle,300);
        check(state.Active(toggle) && state.Read(300)==0 && state.WaitForLift,
            "interruption cancels direction and held button cannot toggle twice");
        state.Update(default,toggle,310);
        state.Update(new(default,edge),toggle,320);
        check(state.Read(320)==8,"toggle survives a focus gap and accepts a fresh touch");
        state.Update(pressed,toggle,330);
        check(!state.Active(toggle) && state.Read(330)==0,"tap returns to mouse after a gap");
        foreach (byte id in new byte[]{0x42,0x45,0x47})
        foreach (var (button,flag) in new[]{(Grip.L4,0x20000u),(Grip.L5,0x40000u),(Grip.R4,0x80u),(Grip.R5,0x100u)})
        {
            byte[] packet=new byte[64],frame=new byte[33];
            packet[0]=id;
            BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(2),flag|0x00600000);
            BinaryPrimitives.WriteInt16LittleEndian(packet.AsSpan(id==0x47?26:24),30000);
            var map=toggle with {Button=button,Switch=PadSwitch.HoldDpad};
            if (!PadPair.TryRead(packet,out var pads) || !DualSenseBridge.Encode(packet,frame)) throw new Exception("grip packet");
            state=default;
            state.Update(pads,map,100);
            check(state.Read(100)==8 && pads.Routed(map)==default && frame[4..9].All(x=>x==0),
                $"grip {button} on {id:X2} selects only right direction without View or touch");
        }
    }

    static void Directions(Action<bool,string> check)
    {
        MixedPads(check);
        check(PadMapping.Restore(["trackpads=Right","rightDpad=Unknown"]).Direction==RightMode.Off &&
            PadMapping.Restore(["trackpads=Split","rightDpad=Hold"]).Touches==PadRoute.Left,
            "unrecognized directional settings stay off and a right pad cannot route both ways");
        var center=new PadPoint(true,false,480,540);
        foreach (RightMode mode in new[]{RightMode.Hold,RightMode.Swipe})
        {
            foreach (PadRoute left in new[]{PadRoute.Steam,PadRoute.Left})
            foreach (PadRoute clicks in Enum.GetValues<PadRoute>())
            {
                var map=new PadMapping(left,clicks,mode);
                check(PadMapping.Restore(map.Lines())==map,$"restore {mode} with left route {left} and clicks {clicks}");
            }
            var dir=new RightDpad();
            dir.Update(center,mode,false,100);
            dir.Update(new(true,true,530,575),mode,false,111);
            check(dir.Read(111)==0,$"{mode} ignores a center press and slight drift");
            dir.Update(new(true,true,959,0,true),mode,false,112);
            check(dir.Read(112)==0,$"{mode} needs real coordinates, never a click alone");
            foreach (byte id in new byte[]{0x42,0x45,0x47})
            foreach (var (x,y,expected) in new[]{(0,30000,1),(0,-30000,2),(-30000,0,4),(30000,0,8)})
            {
                byte[] raw=new byte[64],frame=new byte[33];
                raw[0]=id;
                BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(2),0x00600001); // right touch, click and A
                int offset=id==0x47?26:24;
                BinaryPrimitives.WriteInt16LittleEndian(raw.AsSpan(offset),(short)x);
                BinaryPrimitives.WriteInt16LittleEndian(raw.AsSpan(offset+2),(short)y);
                var map=new PadMapping(PadRoute.Split,PadRoute.Split,mode);
                if (!PadPair.TryRead(raw,out var pads) || !DualSenseBridge.Encode(raw,frame)) throw new Exception("direction packet");
                var touch=new TouchMapper();
                touch.Apply(pads.Routed(map),frame);
                dir=default;
                dir.Update(center,mode,false,200);
                dir.Update(pads.Right,mode,false,210);
                check(dir.Read(210)==expected && frame[4]==32 && frame[5]==0 && frame[6]==0 &&
                    frame[11..21].All(v=>v==0),$"{id:X2} {mode} direction {expected} preserves A without View, touch or click");
                dir.Update(default,mode,false,211);
                check(dir.Read(212)==(mode==RightMode.Swipe ? expected : 0) && dir.Read(275)==0,
                    $"{id:X2} {mode} release {expected} has bounded duration");
            }
        }
        var d=new RightDpad();
        d.Update(new(true,false,710,540),RightMode.Hold,false,50);
        d.Update(new(true,false,625,540),RightMode.Hold,false,60);
        check(d.Read(60)==8,"hold resists edge jitter");
        d.Update(new(true,false,700,822),RightMode.Hold,false,70);
        check(d.Read(70)==8,"near-diagonal movement keeps the existing direction");
        d.Update(new(true,false,680,980),RightMode.Hold,false,80);
        check(d.Read(80)==2,"hold switches axes without diagonal output");
        d.Update(center,RightMode.Hold,false,90);
        check(d.Read(90)==0,"moving to center releases hold");
        d=default;
        var right=new PadPoint(true,true,890,550);
        d.Update(center,RightMode.Swipe,false,200);
        d.Update(right,RightMode.Swipe,false,215);
        d.Update(center,RightMode.Swipe,false,330);
        d.Update(right,RightMode.Swipe,false,370);
        check(d.Read(370)==0,"one swipe cannot repeat until lift");
        d.Update(default,RightMode.Swipe,false,380);
        d.Update(right,RightMode.Swipe,false,400);
        d.Update(center,RightMode.Swipe,false,410);
        check(d.Read(410)==4,"swipe follows relative motion even away from center");
        d.Update(center,RightMode.Swipe,true,420);
        d.Update(right,RightMode.Swipe,false,430);
        check(d.Read(430)==0,"physical D-pad cancels a swipe without replaying it");
    }

    static void Trackpads(Action<bool,string> check)
    {
        Directions(check);
        check(PadPair.Preference([])==PadRoute.Steam &&
            PadPair.Preference(["trackpads=invalid"])==PadRoute.Steam,
            "missing and invalid pad preferences default to Steam Input");
        foreach (PadRoute mode in Enum.GetValues<PadRoute>())
            check(PadPair.Preference(["1|game.exe","trackpads="+mode])==mode,"save and restore "+mode+" routing");
        check(PadMapping.Restore(["trackpads=Split"])==new PadMapping(PadRoute.Split,PadRoute.Split),
            "legacy split profiles keep both clicks");
        check(PadMapping.Restore(["trackpads=Split","padClicks=invalid"]).Clicks==PadRoute.Steam,
            "invalid click preference keeps touches without adding a click");
        foreach (var touches in Enum.GetValues<PadRoute>())
        foreach (var clicks in Enum.GetValues<PadRoute>())
        {
            var map=new PadMapping(touches,clicks);
            check(PadMapping.Restore(map.Lines())==map,"save and restore touches "+touches+" and click mask "+clicks);
        }
        byte[] raw=new byte[64],frame=new byte[33];
        foreach (byte id in new byte[]{0x42,0x45,0x47})
        {
            Array.Clear(raw);
            raw[0]=id;
            BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(2),0x02600001);
            int offset=id==0x47 ? 20 : 18;
            if (id==0x47) raw[19]=123;
            BinaryPrimitives.WriteInt16LittleEndian(raw.AsSpan(offset),short.MinValue);
            BinaryPrimitives.WriteInt16LittleEndian(raw.AsSpan(offset+2),short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(raw.AsSpan(offset+6),short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(raw.AsSpan(offset+8),short.MinValue);
            check(!PadPair.TryRead(raw.AsSpan(0,offset+11),out _),$"reject partial pad report {id:X2}");
            check(PadPair.TryRead(raw,out var pads) && pads.Left==new PadPoint(true,false,0,0) &&
                pads.Right==new PadPoint(true,true,959,1079),$"read both touch positions and right click {id:X2}");
            var mapper=new TouchMapper();
            DualSenseBridge.Encode(raw,frame);
            mapper.Apply(pads.Routed(PadRoute.Steam),frame);
            check(frame[11..21].All(b=>b==0) && frame[6]==0,"Steam sends no contacts or clicks");
            mapper.Apply(pads.Routed(PadRoute.Split),frame);
            check(Convert.ToHexString(frame,11,10)=="00000000017F07370401" && frame[6]==2 && frame[4]==32,
                "two contacts at opposite corners preserve cross and share one click");
            mapper.Apply(pads.Routed(PadRoute.Left),frame);
            check(frame[15]==1 && frame[20]==0 && frame[6]==0,"hybrid left drops right touch and click");
            mapper.Apply(default,frame);
            mapper.Apply(pads.Routed(PadRoute.Right),frame);
            check(frame[15]==1 && frame[20]==0 && frame[6]==2 && frame[11]==127 && frame[12]==7,
                "hybrid right alone uses the primary contact on the right half");
            mapper.Apply(pads,frame);
            check(frame[15]==1 && frame[20]==1 && frame[11]==127,"adding a finger keeps the first contact stable");
            mapper.Apply(default,frame);
            check(frame[11..21].All(x=>x==0) && frame[6]==0,"lifting both pads clears all touch fields");
            int verified=0;
            foreach (PadRoute touches in Enum.GetValues<PadRoute>())
            foreach (PadRoute clicks in Enum.GetValues<PadRoute>())
            foreach (PadRoute pressed in Enum.GetValues<PadRoute>())
            {
                uint flags=0x02200041u | ((pressed&PadRoute.Left)!=0?0x04000000u:0u)
                    | ((pressed&PadRoute.Right)!=0?0x00400000u:0u);
                BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(2),flags);
                if (!PadPair.TryRead(raw,out var both) || !DualSenseBridge.Encode(raw,frame)) throw new Exception("pad packet");
                var filtered=both.Routed(new PadMapping(touches,clicks));
                mapper=default;
                mapper.Apply(filtered,frame);
                if (both.Buttons!=0x41 || frame[4]!=32 || frame[5]!=0x10 ||
                    frame[6]!=((touches&clicks&pressed)!=0?2:0) ||
                    filtered.Left.Down!=((touches&PadRoute.Left)!=0) || filtered.Right.Down!=((touches&PadRoute.Right)!=0) ||
                    filtered.Left.Click!=((touches&clicks&pressed&PadRoute.Left)!=0) ||
                    filtered.Right.Click!=((touches&clicks&pressed&PadRoute.Right)!=0))
                    throw new Exception($"routing mismatch {id:X2} {touches} {clicks} {pressed}");
                verified++;
            }
            check(verified==64,$"all 64 touch, click and press combinations preserve View and A for {id:X2}");
        }
        Array.Clear(raw);
        raw[0]=0x42; raw[5]=4;
        check(PadPair.TryRead(raw,out var press) && press.Left==new PadPoint(true,true,480,540,true) &&
            !press.Right.Down,"left physical click alone supplies a centered left contact");
        check(press.Routed(new PadMapping(PadRoute.Split,PadRoute.Steam))==default,
            "Touch Only never creates a touch from a click-only packet");
        check(press.Buttons==0 && PadPair.ButtonNames(0x40)=="View / Select" && PadPair.ButtonNames(0)=="None",
            "ordinary View input distinguished from trackpad clicks");
        raw[0]=0x43;
        check(!PadPair.TryRead(raw,out _),"battery packets cannot create touches");
    }

    public static void Run(Engine engine,Action<bool> focus,Action<bool,string> check)
    {
        Trackpads(check);
        QuadAudio.CheckWindows(check);
        check(QuadAudio.Layout(4,0x33,48000).StartsWith("Quadraphonic"),"recognize front and rear stereo pairs");
        check(QuadAudio.Layout(2,3,48000).StartsWith("Stereo") &&
            !QuadAudio.Layout(4,0xf,48000).StartsWith("Quadraphonic") &&
            !QuadAudio.Layout(4,0,48000).StartsWith("Quadraphonic"),"reject stereo and ambiguous four-channel layouts");
        byte[] raw=new byte[64],state=new byte[33];
        raw[0]=0x42;
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(2),0x82905); // A, X, up-right, L1 and rear R5
        BinaryPrimitives.WriteInt16LittleEndian(raw.AsSpan(6),32767);
        BinaryPrimitives.WriteInt16LittleEndian(raw.AsSpan(10),short.MinValue);
        BinaryPrimitives.WriteInt16LittleEndian(raw.AsSpan(12),short.MaxValue);
        BinaryPrimitives.WriteInt16LittleEndian(raw.AsSpan(14),short.MaxValue);
        BinaryPrimitives.WriteInt16LittleEndian(raw.AsSpan(16),short.MinValue);
        check(DualSenseBridge.Encode(raw,state) && Convert.ToHexString(state,0,11)=="80807F7F3005000009FF00",
            "virtual pad axes, diagonal, cross, square, shoulder and analog trigger");
        check(state[11..31].All(x=>x==0) && state[32]==0xe0,"no virtual touchpad or gyro input");
        raw[0]=0x43;
        check(!DualSenseBridge.Encode(raw,state),"ignore battery reports");
        raw[0]=0x47;
        check(!DualSenseBridge.Encode(raw.AsSpan(0,15),state),"reject truncated controller input");
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(2),0xC66A);
        BinaryPrimitives.WriteInt16LittleEndian(raw.AsSpan(8),16384);
        check(DualSenseBridge.Encode(raw,state) && Convert.ToHexString(state,4,7)=="C0FE000002FF80",
            "circle, triangle, R1, sticks, create, options and both triggers");
        byte[] pcm=new byte[480*8];
        for (int i=0;i<pcm.Length;i+=8)
        {
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i),32767);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i+2),-32768);
        }
        check(DualSenseBridge.Haptics(pcm,30,out var seen)==new Signal(At:30) &&
            seen==(Observed.Frames|Observed.Front),"front channels detected without grip output");
        check(DualSenseBridge.Haptics([0,0,0,0,2,0,255,255],31,out seen).Level==0 && seen==Observed.Frames,
            "silent audio frames and low-level dither cannot indicate haptic activity");
        check(DualSenseBridge.Haptics([0,0,0,0,0,32,0,0],32,out seen)==new Signal(.25f,0,.25f,32)
            && seen==(Observed.Frames|Observed.Left),"isolated rear left maps to left grip");
        check(DualSenseBridge.Haptics([0,0,0,0,0,0,0,32],33,out seen)==new Signal(0,.25f,.25f,33)
            && seen==(Observed.Frames|Observed.Right),"isolated rear right maps to right grip");
        for (int i=0;i<pcm.Length;i+=8)
        {
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i+4),-8192);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i+6),-32768);
        }
        check(DualSenseBridge.Haptics(pcm,40,out seen)==new Signal(.25f,1,1,40),"left/right PCM energy up to full scale");
        CheckTuning(check);
        var cues=new TriggerCues();
        var effects=new byte[37];
        effects[0]=8;
        effects[20]=0x21;
        effects[9]=0x25;
        check(cues.Configure(effects)==Observed.L2,"ignore trigger effects without an update flag");
        cues.Pull(255,0,1000);
        check(cues.Mix(new(),1001).Left==0,"already held trigger stays silent");
        cues.Pull(0,0,1010);
        cues.Pull(240,240,1020);
        check(cues.Mix(new(),1025) is {Left:.45f,Right:0},"only a configured trigger gives a grip cue");
        cues.Pull(240,240,1080);
        check(cues.Mix(new(),1080)==new Signal(),"held trigger does not repeat");
        effects[0]=12;
        effects[20]=5;
        check(cues.Configure(effects)==Observed.R2,"disable L2 and enable R2 independently");
        cues.Pull(0,0,1090);
        cues.Pull(220,220,1100);
        check(cues.Mix(new(),1105) is {Left:0,Right:.45f},"R2 effect maps to right grip");
        cues.Clear();
        check(cues.Mix(new(),1106)==new Signal(),"focus reset clears trigger state");
        check(DualSenseBridge.Rumble([12,4,0,255,255],41)==null,"ignore trigger and LED commands");
        check(DualSenseBridge.Rumble([0,0,4,255,0],42)==new Signal(0,1,1,42),"improved rumble uses small motor on right");
        Exercise(engine,focus,raw,state,pcm,check).GetAwaiter().GetResult();
    }

    static void CheckDetail(Action<bool,string> check)
    {
        var t=new Tuning();
        t.Restore(["rearGain=100","clean=1"]);
        check(!t.Enhanced,"upgrades keep the previous response until the player opts in");
        // Same RMS on both sides. A 2.5 ms pulse on the left, steady on the right.
        byte[] packet=new byte[480*8];
        for (int i=0;i<480;i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(packet.AsSpan(i*8+4),i<120 ? (short)-4096 : (short)0);
            BinaryPrimitives.WriteInt16LittleEndian(packet.AsSpan(i*8+6),2048);
        }
        var sample=DualSenseBridge.Haptics(packet,100,out var flags);
        var motor=new Signal(1,.5f,1,100);
        var original=t.Select(sample,motor,110,true);
        check(flags==(Observed.Frames|Observed.Left|Observed.Right) && original==new Signal(.125f,.125f,.0625f,100),
            "equal-energy steady and burst samples keep original response by default");
        t.Texture=100;
        var textured=t.Select(sample,motor,110,true);
        check(textured.Left>original.Left && textured.Right==original.Right && textured.Level==sample.Level,
            "texture accents only the brief side and preserves raw meter");
        t.FineDetail=100;
        t.WideRange=true;
        var enhanced=t.Select(sample,motor,110,true);
        check(enhanced.Left>textured.Left && enhanced.Right>textured.Right && enhanced.Left>enhanced.Right,
            "fine detail lifts quiet signals and keeps their order");
        t.RearFloor=7;
        check(t.Select(sample,motor,110,false) is {Left:0,Right:0},"texture cannot bypass noise floor or expose fallback");
        t.RearFloor=0;
        check(t.Select(sample,motor,132,true)==new Signal() && t.Select(sample,motor,132,false)==motor with {At=132},
            "all enhancements leave rumble fallback and clean expiry unchanged");
        var saved=new Tuning();
        saved.Restore(t.Lines());
        check(saved.Lines().SequenceEqual(t.Lines()),"rear enhancements persist across launches");
        saved.Restore(["fineDetail=130","texture=-10","wideRange=2"]);
        check(saved.FineDetail==100 && saved.Texture==0 && !saved.WideRange,"detail preferences are bounded");
        bool legacy=true,quiet=true,ordered=true,bounded=true;
        foreach (float gain in new[]{.25f,.5f,.51f,1,1.5f,3})
        {
            float last=-1;
            for (int i=0;i<=32768;i++)
            {
                float x=i/32768f;
                float drive=x*gain*2,delta=drive-.5f;
                float prior=drive<=.5f ? drive : Math.Min(1,.5f+delta/(1+delta*(4f/3)));
                legacy &= Tuning.Shape(x,gain,0,true)==prior;
                float boosted=Tuning.Shape(x,gain,0,true,detail:1);
                quiet &= drive>=.4f ? boosted==prior : boosted>=prior;
                float wide=Tuning.Shape(x,gain,0,true,detail:1,wide:true);
                ordered &= wide>last;
                bounded &= wide>=0 && wide<=1;
                last=wide;
            }
        }
        check(legacy,"legacy curve matches every 16-bit magnitude across six gain settings");
        check(quiet,"fine detail alone leaves strong hits unchanged across six gain settings");
        check(ordered && bounded,"wide range with full detail stays ordered and capped at all tested gains");
        check(Tuning.Shape(.95f,3,0,true,wide:true)>Tuning.Shape(.75f,3,0,true,wide:true)
            && Tuning.Shape(.95f,3,0,true)==Tuning.Shape(.75f,3,0,true),
            "wide range separates previously clipped loud impacts at maximum sensitivity");
        var history=new RearHistory().Add(sample).Add(new Signal(.03f,.08f,.08f,300)).Add(new Signal(At:500));
        check(history==new RearHistory(.0625f,.08f,300) && history.Activity(1299).Contains("last second") &&
            history.Activity(3300).Contains("3s ago") && history.Activity(60300).Contains("1 min ago"),
            "diagnostics keep per-side maxima and age out without refreshing on silence");
        check(history.Peaks(8).Contains("All filtered") && history.Peaks(7).Contains("Left filtered") &&
            history.Peaks(6).Contains("Before tuning") &&
            new RearHistory().Activity(100).StartsWith("Waiting"),"diagnostics explain filtered peaks and empty history");
        Array.Clear(packet);
        for (int i=0;i<480;i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(packet.AsSpan(i*8),short.MinValue);
            packet[i*8+6]=2;
        }
        t.RearGain=300;
        var silent=DualSenseBridge.Haptics(packet,140,out flags);
        check(flags==(Observed.Frames|Observed.Front) && t.Select(silent,motor,140,true)==new Signal(),
            "maximum enhancements ignore speaker activity and dither in Clean signal");
    }

    static void CheckTuning(Action<bool,string> check)
    {
        CheckDetail(check);
        var t=new Tuning();
        check(!t.Clean && !t.Shortcuts && t.AudioFloor==0 && t.RearFloor==0 && t.RearGain==100,
            "existing installations keep game tuning and default to automatic source selection");
        Signal rear=new(.01f,.75f,.75f,100), motor=new(1,.5f,1,100);
        check(t.Select(rear,motor,101,false) is {Left:.02f,Right:>.9f and <1},"quiet cues preserved beside loud PCM");
        check(t.Select(rear,motor,132,false).Left==1 && t.Select(rear,motor,132,true)==new Signal(),
            "clean signal excludes rumble when rear packets expire");
        check(t.Select(rear,motor,350,false)==new Signal(),"expired fallback is silent");
        float last=0;
        bool ordered=true, bounded=true;
        for (int i=1;i<=32768;i++)
        {
            float x=i/32768f;
            float v=Tuning.Shape(x,1,0,true);
            ordered &= v>last;
            bounded &= Tuning.Shape(x,3,0,true)<=1 && Tuning.Shape(x,3,0,false)<=1;
            last=v;
        }
        check(ordered && last==1,"all positive 16-bit levels remain ordered through the soft knee at default gain");
        check(bounded,"maximum sensitivity cannot exceed the grip strength cap");
        t.RearFloor=1;
        t.RearGain=300;
        check(t.Select(rear,motor,101,false) is {Left:0,Right:1},"gate precedes gain and does not leak fallback on the quiet side");
        check(t.Select(new(.01f,.01f,.01f,101),motor,101,false) is {Left:0,Right:0},"fully gated rear packet suppresses rumble");
        t.RearGain=25;
        check(t.Select(rear,motor,101,true).Right==.375f && t.Select(rear,motor,140,false).Left==.25f,
            "bridge sensitivity scales both fresh rear and fallback packets");
        t.Clean=t.Shortcuts=true;
        t.AudioFloor=4;
        var saved=new Tuning();
        saved.Restore(t.Lines());
        check(saved.Lines().SequenceEqual(t.Lines()),"both noise floors, rear sensitivity, clean and shortcut settings round-trip");
        saved.Restore(["audioFloor=-2","rearFloor=99","rearGain=600","clean=2","shortcuts=0"]);
        check(saved.AudioFloor==0 && saved.RearFloor==20 && saved.RearGain==300 && !saved.Clean && !saved.Shortcuts,
            "invalid settings cannot exceed tuning limits");
        var d=new Detector {Floor=.05f};
        d.Peaks(.04f,.04f,3,3);
        check(d.Left==0 && d.Right==0,"Windows 10 meter noise floor works before sensitivity");
        d.Peaks(.3f,0,3,3);
        check(d.Left>d.Right,"meter still responds to a larger hit");
        short[] data=new short[960];
        for (int i=0;i<100;i++) data[i*2]=2400;
        foreach (int profile in new[]{0,1,2,3,4})
        {
            d=new Detector {Floor=.05f};
            d.Feed(data,profile,3);
            check(d.Left==0 && d.Right==0 && d.Level>0,"quiet PCM gated without hiding meter for profile "+profile);
        }
    }

    // Only an ephemeral loopback simulator. Never connects to the real API or a USB driver.
    static async Task Exercise(Engine engine,Action<bool> focus,byte[] raw,byte[] state,byte[] pcm,Action<bool,string> check)
    {
        using var timeout=new CancellationTokenSource(8000);
        var token=timeout.Token;
        using var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        int port=((IPEndPoint)server.LocalEndpoint).Port;
        async Task<string> Command(NetworkStream stream)
        {
            var bytes=new byte[512];
            for (int i=0;i<bytes.Length;i++)
            {
                await stream.ReadExactlyAsync(bytes.AsMemory(i,1),token);
                if (bytes[i]==0) return Encoding.UTF8.GetString(bytes,0,i);
            }
            throw new IOException("Missing command terminator");
        }
        async Task<string> Reply(string response,Action<string>? before=null)
        {
            using var client=await server.AcceptTcpClientAsync(token);
            var stream=client.GetStream();
            var command=await Command(stream);
            before?.Invoke(command);
            await stream.WriteAsync(Encoding.UTF8.GetBytes(response+"\n"),token);
            return command;
        }
        void Expect(Func<bool> condition,string name,int ms=1600) =>
            check(SpinWait.SpinUntil(condition,ms),name);
        const string identity="{\"server\":\"VIIPER\",\"version\":\"v0.10.1\"}";
        var ping=DualSenseBridge.Probe(port,token);
        check(await Reply(identity)=="ping" && (await ping).Supported && !server.Pending(),"software check only pings the local simulator");
        var wrong=DualSenseBridge.Probe(port,token);
        check(await Reply(identity.Replace("0.10.1","0.9.0"))=="ping" && !(await wrong).Supported,
            "setup rejects a different server version");
        using var alternate=new TcpListener(IPAddress.Loopback,0);
        alternate.Start();
        int alt=((IPEndPoint)alternate.LocalEndpoint).Port;
        var preferred=DualSenseBridge.Discover(token,port,alt);
        check(await Reply(identity.Replace("v0.10.1","0.10.2"))=="ping" &&
            (await preferred)==new ViiperServer(port,"0.10.2") && !alternate.Pending(),
            "prefer a compatible guided server and skip the default port");
        const string updated="{\"server\":\"VIIPER\",\"version\":\"v0.10.3\"}";
        var discovery=DualSenseBridge.Discover(token,alt,port);
        using (var invalid=await alternate.AcceptTcpClientAsync(token))
        {
            var stream=invalid.GetStream();
            check(await Command(stream)=="ping","only ping the primary server during discovery");
            await stream.WriteAsync("[]"u8.ToArray(),token);
        }
        check(await Reply(updated)=="ping" && (await discovery)==new ViiperServer(port,"0.10.3"),
            "recognize 0.10.3 on the alternate port after an invalid primary response");
        alternate.Stop();
        var fallback=DualSenseBridge.Discover(token,alt,port);
        check(await Reply(updated)=="ping" && (await fallback).Port==port,
            "discover an existing server when the guided port is closed");
        foreach (string bad in new[]{"0.10.4","0.10.3-dev","vv0.10.3","0.10.30"})
            check(!ViiperServer.Identify(port,JsonSerializer.Deserialize<JsonElement>(
                identity.Replace("v0.10.1",bad))).Supported,"reject unverified version "+bad);
        engine.ToggleBridge(port);
        check(engine.Bridge==null,"virtual pad restricted to FFXIV scope");
        engine.Rules=GameRules.Default;
        engine.ToggleBridge((await discovery).Port);
        var bridge=engine.Bridge!;
        check(await Reply(updated)=="ping","recheck the selected server before creating devices");
        check(await Reply("{\"busId\":7}")=="bus/create","request an independent bus");
        TcpListener? audioServer=null;
        await Reply("{\"busId\":7,\"devId\":\"5\",\"type\":\"dualsense_full\"}",command=>{
            const string prefix="bus/7/add ";
            var body=JsonSerializer.Deserialize<JsonElement>(command[prefix.Length..]);
            check(command.StartsWith(prefix) && body.GetProperty("type").GetString()=="dualsense_full",
                "request full DualSense with audio endpoint");
            int audioPort=body.GetProperty("deviceSpecific").GetProperty("audio_port").GetInt32();
            audioServer=new TcpListener(IPAddress.Loopback,audioPort);
            audioServer.Start();
        });
        using var listener=audioServer!;
        using var pad=await server.AcceptTcpClientAsync(token);
        var control=pad.GetStream();
        check(await Command(control)=="bus/7/5","connect only to allocated device");
        using var speakers=await listener.AcceptTcpClientAsync(token);
        Expect(()=>bridge.Connected && engine.GamePid==43 && engine.Output==new Signal(),"bridge replaces game mix");
        byte[] frame=new byte[33];
        async Task Until(bool neutral)
        {
            do { await control.ReadExactlyAsync(frame,token); }
            while (neutral ? frame[4]!=0 : frame[4]==0);
        }
        await Until(true);
        check(frame.Take(31).All(b=>b==0),"virtual controller starts neutral");
        bridge.Submit(raw,Environment.TickCount64);
        await Until(false);
        check(frame.SequenceEqual(state),"selected physical input reaches virtual stream");
        await Until(true);
        check(frame.Take(31).All(b=>b==0),"stalled controller releases virtual buttons");
        var touching=(byte[])raw.Clone();
        touching[5]=0x06; // Left touch + click.
        touching[4]|=0x20; // Right touch.
        bridge.Submit(touching,Environment.TickCount64);
        await Until(false);
        check(frame[6]==0 && frame[15]==0 && frame[20]==0,"default bridge does not forward trackpads");
        engine.Trackpads=PadRoute.Split;
        bridge.Submit(touching,Environment.TickCount64);
        do { await control.ReadExactlyAsync(frame,token); } while (frame[15]==0);
        check(frame[6]==2 && frame[20]==1 && BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(16))==1440,
            "live bridge sends a click and two independent touch coordinates");
        engine.Mapping=new(PadRoute.Split,PadRoute.Steam);
        bridge.Submit(touching,Environment.TickCount64);
        do { await control.ReadExactlyAsync(frame,token); } while (frame[6]!=0 || frame[20]==0);
        check(frame[15]==1 && frame[4]==state[4],"Touch Only releases a held click while retaining both contacts and face buttons");
        engine.Mapping=new(PadRoute.Split,PadRoute.Right);
        touching[4]|=0x40;
        bridge.Submit(touching,Environment.TickCount64);
        do { await control.ReadExactlyAsync(frame,token); } while (frame[6]!=2);
        check(frame[15]==1 && frame[20]==1,"right click allowed with left click disabled");
        touching[4]&=0xbf;
        bridge.Submit(touching,Environment.TickCount64);
        do { await control.ReadExactlyAsync(frame,token); } while (frame[6]!=0 || frame[20]==0);
        check(frame[15]==1,"release right click while left pad remains pressed");
        engine.Mapping=new(PadRoute.Split,PadRoute.Split);
        engine.Trackpads=PadRoute.Right;
        bridge.Submit(touching,Environment.TickCount64);
        do { await control.ReadExactlyAsync(frame,token); } while (frame[6]!=0 || frame[15]==0);
        check(frame[20]==0 && BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(11))==1440,
            "changing to hybrid clears the left click and sends only the right pad");
        var edge=new byte[64];
        edge[0]=0x47;
        edge[4]=0x60;
        BinaryPrimitives.WriteInt16LittleEndian(edge.AsSpan(26),30000);
        engine.Mapping=new(PadRoute.Steam,PadRoute.Split,RightMode.Hold);
        async Task DirectionFrame(int expected)
        {
            do { await control.ReadExactlyAsync(frame,token); } while (frame[8]!=expected);
        }
        bridge.Submit(edge,Environment.TickCount64);
        await DirectionFrame(8);
        check(frame[4..8].All(b=>b==0) && frame[11..21].All(b=>b==0),
            "real bridge sends only Right for a right edge press with no Select or click");
        edge[3]=0x20;
        bridge.Submit(edge,Environment.TickCount64);
        await DirectionFrame(1);
        check(frame[6]==0,"physical Up overrides virtual Right");
        edge[3]=0;
        engine.Mapping=new(PadRoute.Left,PadRoute.Left,RightMode.Hold);
        edge[5]=6;
        edge[2]=0x40;
        bridge.Submit(edge,Environment.TickCount64);
        await DirectionFrame(8);
        check(frame[15]==1 && frame[20]==0 && frame[6]==2 && frame[5]==0x10,
            "independent left click and actual View survive right direction");
        engine.Mapping=new(PadRoute.Steam,PadRoute.Split,RightMode.Swipe);
        await DirectionFrame(0);
        edge[5]=edge[2]=0;
        var start=(byte[])edge.Clone();
        start[26]=start[27]=0;
        bridge.Submit(start,Environment.TickCount64);
        bridge.Submit(edge,Environment.TickCount64);
        start[4]=0;
        bridge.Submit(start,Environment.TickCount64);
        await DirectionFrame(8);
        check(frame[5]==0 && frame[6]==0 && frame[15]==0,"fast swipe and lift in one batch still deliver a D-pad tap");
        await DirectionFrame(0);
        check(frame[8]==0,"timed swipe releases without further reports");
        engine.Mapping=new(PadRoute.Steam,PadRoute.Split,RightMode.Hold);
        bridge.Submit(edge,Environment.TickCount64);
        await DirectionFrame(8);
        await DirectionFrame(0);
        check(frame.Take(31).All(b=>b==0),"stalled right-pad hold returns to neutral");
        engine.Mapping=new(PadRoute.Steam,PadRoute.Split,RightMode.Hold,PadSwitch.HoldDpad,Grip.R4);
        edge[2]=1;
        bridge.Submit(edge,Environment.TickCount64);
        await Until(false);
        check(!bridge.RightPadActive && frame[8]==0 && frame[5]==0 && frame[6]==0 && frame[15]==0,
            "bridge leaves mouse drag alone without grip");
        edge[4]=0;
        edge[2]=0x80;
        bridge.Submit(edge,Environment.TickCount64);
        edge[4]=0x60;
        bridge.Submit(edge,Environment.TickCount64);
        await DirectionFrame(8);
        check(bridge.RightPadActive && frame[4..8].All(b=>b==0),"holding R4 sends only the mapped direction");
        edge[2]=1;
        bridge.Submit(edge,Environment.TickCount64);
        await Until(false);
        check(!bridge.RightPadActive && frame[8]==0 && frame[4]==32,"grip release cancels direction and preserves A");
        edge[2]=0;
        engine.Mapping=new(PadRoute.Steam,PadRoute.Split,RightMode.Hold);
        bridge.Submit(edge,Environment.TickCount64);
        await DirectionFrame(8);
        focus(false);
        await DirectionFrame(0);
        check(frame[11..21].All(x=>x==0) && frame[6]==0,"focus loss releases all trackpad contacts and directions");
        focus(true);
        engine.Mapping=new(PadRoute.Steam,PadRoute.Split);
        byte[] rumble=new byte[37];
        rumble[0]=1;
        rumble[4]=255;
        await control.WriteAsync(rumble.AsMemory(0,8),token);
        await Task.Delay(30,token);
        check(!bridge.SawRumble,"partial feedback packet held until complete");
        await control.WriteAsync(rumble.AsMemory(8),token);
        Expect(()=>bridge.SawRumble && engine.Output is { Left:.4f,Right:0 },"rumble reaches the grip through strength control");
        engine.Tune.Clean=true;
        Expect(()=>engine.Output==new Signal(),"switch to clean signal stops active fallback");
        await control.WriteAsync(rumble,token);
        await Task.Delay(70,token);
        check(engine.Output==new Signal() && bridge.SawRumble,"clean mode keeps rumble diagnostics without vibration");
        engine.Tune.Clean=false;
        await control.WriteAsync(rumble,token);
        Expect(()=>engine.Output.Left>0,"restore automatic source selection without reconnecting");
        Expect(()=>engine.Output==new Signal(),"rumble watchdog stops stale output");
        var audio=speakers.GetStream();
        await audio.WriteAsync(pcm.AsMemory(0,5),token);
        for (int i=0;i<10;i++)
        {
            await audio.WriteAsync(pcm.AsMemory(i==0?5:0),token);
            await Task.Delay(10,token);
            if (engine.Output.Right>0) break;
        }
        Expect(()=>bridge.SawHaptics && engine.Output is { Left:.2f,Right:.4f },"fragmented PCM reaches independent grips");
        check(bridge.Seen==(Observed.Frames|Observed.Front|Observed.Left|Observed.Right|Observed.Rumble),
            "diagnostics retain independent streams after feedback");
        check(bridge.History is {Left:.25f,Right:1},"diagnostic peaks retain full input before strength scaling");
        bridge.ResetIndicators();
        check(bridge.Seen==0 && bridge.History==default && bridge.SawInput,"clear one action and peak levels without dropping controller");
        Expect(()=>engine.Output==new Signal(),"expired haptic audio stops both grips");
        engine.Tune.Clean=true;
        engine.Tune.RearGain=50;
        for (int i=0;i<15 && engine.Output.Left==0;i++)
        {
            await audio.WriteAsync(pcm,token);
            await Task.Delay(10,token);
        }
        check(engine.Output is {Left:.1f,Right:>.31f and <.33f},"live clean PCM gain change reaches independent grip outputs");
        engine.Tune.RearGain=100;
        engine.Tune.Clean=false;
        Expect(()=>engine.Output==new Signal(),"live tuning still honors stale audio cutoff");
        engine.Tune.Texture=100;
        engine.Tune.FineDetail=100;
        engine.Tune.WideRange=true;
        var pulse=new byte[480*8];
        for (int i=0;i<120;i++) BinaryPrimitives.WriteInt16LittleEndian(pulse.AsSpan(8*i+6),4096);
        for (int i=0;i<15 && engine.Output.Right==0;i++)
        {
            await audio.WriteAsync(pulse,token);
            await Task.Delay(10,token);
        }
        check(engine.Output is {Left:0,Right:>.09f and <.4f},"enhanced rear burst reaches only the right grip through live workers");
        Expect(()=>engine.Output==new Signal(),"enhancement has no lingering vibration after packet expiry");
        engine.Tune.Texture=engine.Tune.FineDetail=0;
        engine.Tune.WideRange=false;
        bridge.ConfirmDevice();
        check(bridge.DeviceConfirmed && !bridge.SawInput && !bridge.SawHaptics,
            "device selection requires fresh in-game evidence");
        bridge.ResetGame();
        check(!bridge.DeviceConfirmed,"restarting the game clears device confirmation");
        byte[] effect=new byte[37];
        effect[0]=4;
        effect[9]=0x25;
        await control.WriteAsync(effect,token);
        Expect(()=>bridge.Seen==Observed.R2 && engine.Output==new Signal() && !bridge.TriggerTaps,
            "R2 command detected without synthetic feedback by default");
        bridge.TriggerTaps=true;
        byte[] idle=new byte[64];
        idle[0]=0x42;
        byte[] pull=(byte[])idle.Clone();
        pull[9]=100;
        engine.Tune.Clean=true;
        bridge.Submit(idle,Environment.TickCount64);
        bridge.Submit(pull,Environment.TickCount64);
        check(bridge.Feedback(Environment.TickCount64,engine.Tune)==new Signal(),"clean mode excludes optional trigger cues");
        engine.Tune.Clean=false;
        bridge.Submit(idle,Environment.TickCount64);
        bridge.Submit(pull,Environment.TickCount64);
        Expect(()=>engine.Output is { Left:0,Right:>.17f and <.19f },"native trigger cue follows the grip strength limit");
        Expect(()=>engine.Output==new Signal(),"native trigger tap ends automatically");
        bridge.TriggerTaps=false;
        await control.WriteAsync(rumble,token);
        Expect(()=>engine.Output.Left>0,"resume with a new motor command");
        focus(false);
        bridge.ResetIndicators();
        await control.WriteAsync(rumble,token);
        await audio.WriteAsync(pcm,token);
        Expect(()=>engine.Output==new Signal(),"loss of game focus silences bridge");
        bridge.Submit(raw,Environment.TickCount64);
        await Task.Delay(80,token);
        check(engine.Output==new Signal() && bridge.Feedback(Environment.TickCount64,engine.Tune)==new Signal()
            && bridge.Seen==0,"background feedback and indicators suppressed");
        focus(true);
        engine.Enabled=false;
        bridge.Submit(raw,Environment.TickCount64);
        do { await control.ReadExactlyAsync(frame,token); } while (!frame.SequenceEqual(state));
        check(frame.SequenceEqual(state) && engine.Output==new Signal(),"pause preserves gamepad controls");
        speakers.Close();
        check(await Reply("{}")=="bus/7/remove 5","stream failure removes only the session device");
        check(await Reply("{\"devices\":[{}]}")=="bus/7/list","inspect bus before cleanup");
        Expect(()=>!bridge.Connected,"disconnected bridge stops forwarding");
        engine.ToggleBridge(port);
        check(!server.Pending(),"leave a bus with other devices intact");
        engine.Enabled=true;
        Expect(()=>engine.Output.Left>0,"return to regular game audio");
        engine.ToggleBridge(port);
        check(await Reply("{\"server\":\"other\",\"version\":\"0.10.1\"}")=="ping","probe unexpected local service");
        Expect(()=>engine.Bridge!.Status.StartsWith("Unexpected reply"),"reject unexpected local service");
        engine.ToggleBridge(port);
        check(!server.Pending(),"no controller created on wrong server");
        engine.ToggleBridge(port);
        await Reply(identity);
        await Reply("{\"busId\":9}");
        await Reply("{\"status\":409}");
        check(await Reply("{\"devices\":[]}")=="bus/9/list","check for devices after failed USB attachment");
        check(await Reply("{}")=="bus/remove 9","clean up only the empty bus after attachment failure");
        Expect(()=>engine.Bridge!.Status.Contains("USB/IP") && engine.Output==new Signal(),"report attachment failure without simulated feedback");
        engine.ToggleBridge(port);
    }
}
