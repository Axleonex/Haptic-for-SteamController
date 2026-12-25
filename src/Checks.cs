using Microsoft.Win32.SafeHandles;
using System.Buffers.Binary;
using System.IO.Pipes;

namespace HapticForSteamController;

// Test the production background workers and Windows WriteFile without a game,
// audio playback, a virtual driver, or any output to physical devices.
static class Checks
{
    internal static void Compatibility(Action<bool,string> check)
    {
        static IAudioFeed Fail(int pid)=>throw new NotSupportedException();
        using var legacy=GameAudio.Open(1,19045,Fail);
        check(legacy is QuadAudio.GameMeter,"Windows 10 uses the game meter when loopback is unavailable");
        using var full=GameAudio.Open(1,19045,_=>new Feed());
        check(full is Feed,"Windows 10 prefers full process loopback");
        bool threw=false;
        try { using var win11=GameAudio.Open(1,22000,Fail); }
        catch (NotSupportedException) { threw=true; }
        check(threw,"Windows 11 keeps normal process audio retry behavior");
        check(!QuadAudio.GameMeter.Owns(1,42,42) && !QuadAudio.GameMeter.Owns(0,43,42) &&
            !QuadAudio.GameMeter.Owns(0,0,0) && QuadAudio.GameMeter.Owns(0,42,42),
            "only a single matching game process can supply peaks");
        for (int mode=0;mode<5;mode++)
        {
            var d=new Detector();
            d.Peaks(.4f,0,mode,1);
            check(d.Left>d.Right*3 && d.Left<=1,$"meter profile {mode} left impact");
            for (int i=0;i<35;i++) d.Peaks(.4f,0,mode,1);
            if (mode is 0 or 3 or 4) check(d.Left==0,$"meter profile {mode} ignores steady sound");
            d.Peaks(0,.5f,mode,1);
            check(d.Right>d.Left*3 && d.Right<=1,$"meter profile {mode} right impact");
            for (int i=0;i<30;i++) d.Peaks(0,0,mode,1);
            check(d.Right==0 && d.Left==0,$"meter profile {mode} silence");
        }
        QuadAudio.CheckMeter(check);
    }
    sealed class Feed : IAudioFeed
    {
        public Detector Detector { get; }=new();
        public volatile bool Stall;
        readonly short[] window=new short[960];
        public bool Pump(int profile,float sensitivity)
        {
            Thread.Sleep(10);
            if (Stall) return false;
            Array.Clear(window);
            for (int i=0;i<100;i++) window[2*i]=5200;
            Detector.Feed(window,profile,sensitivity);
            return true;
        }
        public void Dispose() {}
    }
    public static void ExerciseEngine(Action<bool,string> check)
    {
        ExerciseGameSelection(check);
        ExerciseSelective(check);
        Endpoint? Match(ushort vendor=0x28de,ushort product=0x1302,ushort page=0xff00,ushort usage=1,ushort size=10)
            => Controller.Match("offline",vendor,product,page,usage,size);
        check(Match()?.Label=="USB cable" && Match(product:0x1303)?.Label=="Bluetooth"
            && Match(product:0x1304)?.Label=="Steam Puck" && Match(product:0x1305)?.Label=="Nereid receiver",
            "recognized simulated Valve controller descriptors");
        check(Match(vendor:0x054c)==null && Match(product:0x1102)==null && Match(usage:2)==null
            && Match(page:1)==null && Match(size:9)==null && Match(size:513)==null,
            "reject unrelated devices, dock, wrong collection and invalid packet sizes");
        var endpoint=new Endpoint("offline","USB test",10);
        using var server=new AnonymousPipeServerStream(PipeDirection.Out);
        using var reader=new AnonymousPipeClientStream(PipeDirection.In,server.GetClientHandleAsString());
        var receive=Task.Run(() =>
        {
            using var stream=new MemoryStream();
            reader.CopyTo(stream);
            return stream.ToArray();
        });
        int opens=0, polls=0, pid=0, failOnce=0, foreground=0;
        Controller Connect(Endpoint target)
        {
            if (Interlocked.Exchange(ref failOnce,0)==1) throw new IOException("Forced device busy");
            Interlocked.Increment(ref opens);
            return new Controller(target,new SafeFileHandle(server.SafePipeHandle.DangerousGetHandle(),false));
        }
        var feed=new Feed();
        int Find(){ Interlocked.Increment(ref polls); return Volatile.Read(ref pid); }
        void Expect(Func<bool> condition,string name,int ms=3000) =>
            check(SpinWait.SpinUntil(condition,ms),name);
        using (var engine=new Engine(Connect,Find,()=>[endpoint],_=>feed,id=>id==Volatile.Read(ref foreground)))
        {
            engine.Profile=2;
            Expect(()=>engine.Game=="Waiting for a controller" && polls==0,"idle with no controller skips game polling");
            engine.Selected=endpoint;
            Expect(()=>engine.Game=="Waiting for FFXIV to start" && opens>0,"controller ready before game launch");
            engine.Test();
            Expect(()=>engine.Output is { Left: >0, Right: 0 },"worker emits left grip test");
            Expect(()=>engine.Output is { Left: 0, Right: >0 },"worker emits right grip test");
            Expect(()=>engine.Output==new Signal(),"grip test ends in silence");
            Expect(()=>engine.LastTest is {Complete:true,Left:true,Right:true},"wizard requires both successful grip writes");
            engine.Preview();
            check(engine.LastTest==null,"manual preview invalidates an incomplete confirmation");
            Expect(()=>engine.Device.StartsWith("1 / 4"),"four-effect preview starts before game");
            Expect(()=>engine.Device.StartsWith("2 / 4") && engine.Output.Left>0,"preview reaches the hollow pulse");
            engine.CancelTest();
            Expect(()=>engine.Output==new Signal() && !engine.Device.Contains("/ 4"),"preview cancellation stops both grips");
            Volatile.Write(ref pid,42);
            Expect(()=>engine.Output is { Left: >.15f, Right: >0 },"game start routes simulated stereo samples through detector to output");
            feed.Stall=true;
            Expect(()=>engine.Output==new Signal(),"stalled audio stops vibration",500);
            feed.Stall=false;
            Expect(()=>engine.Output.Left>0,"audio recovery resumes vibration");
            engine.Enabled=false;
            Expect(()=>engine.Device=="Vibration paused" && engine.Output==new Signal(),"pause stops active output");
            engine.Enabled=true;
            Expect(()=>engine.Output.Left>0,"resume restores output");
            engine.Strength=0;
            Expect(()=>engine.Output==new Signal(),"zero strength silences live data");
            engine.Strength=40;
            Expect(()=>engine.Output.Left>0,"restoring strength restores output");
            engine.Selected=null;
            Expect(()=>engine.Output==new Signal() && engine.Input.At==0,"unplug stops feedback and releases capture");
            Interlocked.Exchange(ref failOnce,1);
            engine.Selected=endpoint;
            Expect(()=>engine.Device.StartsWith("Output failed") && engine.Output==new Signal(),"busy output is reported and stays silent");
            Expect(()=>engine.Output.Left>0,"automatic retry after simulated reconnect",4500);
            Volatile.Write(ref pid,0);
            Expect(()=>engine.Game=="Waiting for FFXIV to start" && engine.Output==new Signal(),"game exit stops vibration");
            Volatile.Write(ref pid,43);
            Expect(()=>engine.Output.Left>0,"game restart resumes vibration");
            engine.Rules=new GameRules(GameScope.Any,[]);
            Expect(()=>engine.GamePid==0 && engine.Output==new Signal(),"leaving FFXIV-only mode drops the background game");
            Volatile.Write(ref foreground,43);
            Expect(()=>engine.GamePid==43 && engine.Output.Left>0,"Any game follows foreground game");
            BridgeChecks.Run(engine,active=>Volatile.Write(ref foreground,active?43:0),check);
            engine.Rules=new GameRules(GameScope.Any,[]);
            Expect(()=>engine.GamePid==43 && engine.Output.Left>0,"multi-game audio works after bridge test");
            Volatile.Write(ref foreground,0);
            Expect(()=>engine.GamePid==0 && engine.Output==new Signal(),"focus loss stops both grips",550);
            engine.Rules=new GameRules(GameScope.PlayStation,[]);
            Volatile.Write(ref pid,46);
            Volatile.Write(ref foreground,46);
            Expect(()=>engine.GamePid==46 && engine.Output.Left>0,"new foreground game attaches after mode switch");
        }
        server.Dispose();
        check(receive.Wait(2500),"background worker stops and pipe drains");
        byte[] bytes=receive.Result;
        check(bytes.Length>=50 && bytes.Length%10==0,"complete 10-byte HID packets on Windows");
        bool left=false,right=false,gap=false,stereo=false,stopped=false;
        for (int i=0;i<bytes.Length;i+=10)
        {
            var packet=bytes.AsSpan(i,10);
            if (packet[0]!=128 || (packet[1]|packet[2]|packet[3]|packet[6]|packet[9])!=0)
                throw new IOException("Unexpected HID report or gain");
            int l=BinaryPrimitives.ReadUInt16LittleEndian(packet[4..]);
            int r=BinaryPrimitives.ReadUInt16LittleEndian(packet[7..]);
            if (l>26214 || r>26214) throw new IOException("Exceeded configured 40% limit");
            stopped=l==0 && r==0;
            if (l>0 && r==0) left=true;
            if (left && stopped) gap=true;
            if (gap && r>0 && l==0) right=true;
            if (right && l>r && r>0) stereo=true;
        }
        check(stereo,"serialized left, stop, right and stereo sequence within strength limit");
        check(stopped,"closing during active feedback writes final stop");
    }
    static void ExerciseGameSelection(Action<bool,string> check)
    {
        var root=Directory.CreateTempSubdirectory("HapticChecks-");
        try
        {
            string steam=Directory.CreateDirectory(Path.Combine(root.FullName,"steamapps")).FullName;
            string epic=Directory.CreateDirectory(Path.Combine(root.FullName,"epic")).FullName;
            var games=new GameSelection(epic);
            var any=new GameRules(GameScope.Any,[]);
            var ps=new GameRules(GameScope.PlayStation,[]);
            string Fixture(int id,string name)
            {
                File.WriteAllText(Path.Combine(steam,$"appmanifest_{id}.acf"),
                    $"\"name\" \"{name}\"\n\"installdir\" \"{name}\"");
                return Path.Combine(steam,"common",name,"bin","game.exe");
            }
            string sony=Fixture(553850,"Helldivers 2");
            string other=Fixture(1091500,"Cyberpunk 2077");
            check(games.Match(sony,ps)?.PlayStation==true && games.Match(sony,any)!=null,
                "PlayStation-published Steam ID accepted in both multi-game modes");
            check(games.Match(other,any)!=null && games.Match(other,ps)==null,
                "unrelated Steam ID excluded from PlayStation mode");
            check(games.Match(sony,GameRules.Default)==null &&
                games.Match(Path.Combine(root.FullName,"ffxiv_dx11.exe"),GameRules.Default)!=null,
                "FFXIV-only filter preserved");
            check(games.Match(Path.Combine(steam,"common","Helldivers 2 Copy","game.exe"),any)==null,
                "similarly named folders outside the install are excluded");
            string location=Path.Combine(root.FullName,"EpicGame");
            File.WriteAllText(Path.Combine(epic,"bad.item"),"{");
            File.WriteAllText(Path.Combine(epic,"test.item"),System.Text.Json.JsonSerializer.Serialize(
                new {DisplayName="God of War Ragnarök",InstallLocation=location,bIsApplication=true}));
            check(games.Match(Path.Combine(location,"game.exe"),ps)?.PlayStation==true &&
                games.Match(Path.Combine(location+"-other","game.exe"),any)==null,"Epic title and path boundary");
            string custom=Path.Combine(root.FullName,"Standalone","Game.exe");
            var added=new AddedGame(custom,false);
            var manual=new GameRules(GameScope.Any,[added]);
            check(games.Match(custom,any)==null && games.Match(custom,manual)!=null &&
                games.Match(custom,manual with { Scope=GameScope.PlayStation })==null,"manual executable scope");
            var tagged=ps with { Extra=[added with { PlayStation=true }] };
            check(games.Match(custom.ToUpperInvariant(),tagged)!=null &&
                games.Match(Path.Combine(root.FullName,"Game.exe"),tagged)==null,
                "manual PlayStation games match the full path");
            var restored=Dashboard.ReadRules(["3","40","100","","0",.. Dashboard.RuleLines(tagged)]);
            check(restored.Scope==GameScope.PlayStation && restored.Extra.SequenceEqual(tagged.Extra) &&
                Dashboard.ReadRules(["3","40","100","","0","99"])==GameRules.Default,
                "game list round-trip and invalid mode defaults to FFXIV");
            check(!GameSelection.Candidate(Path.Combine(location,"chrome.exe")) &&
                !GameSelection.Candidate(Path.Combine(location,"Discord.exe")) &&
                !GameSelection.Candidate(Path.Combine(location,"GameLauncher.exe")),
                "common browsers, chat and launcher processes excluded");
        }
        finally { root.Delete(true); }
    }
    static void ExerciseSelective(Action<bool,string> check)
    {
        static float Tap(float b,float m,float h,Motion state,bool flight=false) =>
            new Selective().Step(b,m,h,1,state,flight);
        var d=new Selective();
        var soft=d.Step(.001f,.003f,.007f,1,Motion.Moving,false);
        check(soft>0 && d.Kind==Texture.Soft,"light high-frequency burst gives soft texture");
        d=new();
        float hollow=d.Step(.005f,.006f,.001f,1,Motion.Moving,false);
        check(hollow>soft && d.Kind==Texture.Hollow && Feel.Sample(d.Kind,5)>Feel.Sample(d.Kind,4),
            "midrange attack has distinct hollow rebound");
        d=new();
        float sharp=d.Step(.004f,.006f,.005f,1,Motion.Moving,false);
        check(sharp>hollow && d.Kind==Texture.Sharp && Feel.Sample(d.Kind,4)==0,"sharp attack ends in 40 ms");
        d=new();
        float heavy=d.Step(.03f,.008f,.005f,1,Motion.Still,true);
        check(heavy>sharp && d.Kind==Texture.Heavy,"strong landing-like onset passes Flight filter");
        check(Tap(.005f,.006f,.001f,Motion.Moving,true)==0,"Flight rejects normal step");
        check(Tap(.001f,.001f,.001f,Motion.Moving)>0 && Tap(.001f,.001f,.001f,Motion.Still)==0,
            "stick motion lowers quiet step threshold");
        check(Tap(.005f,.006f,.001f,Motion.Unknown)>0,"audio-only fallback detects impact");
        check(Tap(0,0,.08f,Motion.Moving)==0 && Tap(.08f,0,0,Motion.Moving)==0,
            "isolated hiss and low rumble are rejected");
        for (int i=0;i<25;i++) d.Step(0,0,0,1,Motion.Unknown,true);
        bool quiet=true;
        for(int i=0;i<500;i++)
        {
            float a=.0001f*Math.Min(i,200);
            quiet &= d.Step(a*.6f,a,a*.35f,1,Motion.Moving,true)==0;
        }
        check(quiet,"five seconds of rising and sustained broadband ambience stay quiet in Flight");
        foreach(int mode in new[]{3,4})
        {
            short[] block=new short[960], silence=new short[960];
            for (int k=0;k<100;k++) block[2*k]=4500;
            var detector=new Detector();
            detector.Feed(block.AsSpan(0,140),mode,1);
            detector.Feed(block.AsSpan(140),mode,1);
            check(detector.Left>detector.Right*3 && detector.Left>0,$"profile {mode} split stereo onset");
            bool silent=true;
            for (int k=0;k<100;k++)
            {
                detector.Feed(block,mode,1);
                if(k>14 && detector.Left>0) silent=false;
            }
            check(silent,$"profile {mode} sustained samples produce no ongoing vibration");
            for (int k=0;k<35;k++) detector.Feed(silence,mode,1);
            Array.Reverse(block);
            detector.Feed(block,mode,1);
            check(detector.Right>detector.Left*3 && detector.Right>0,$"profile {mode} right side re-arms after silence");
        }
        var hints=new ControlHints();
        byte[] data=new byte[64];
        data[0]=0x43;
        hints.Read(data,1000);
        hints.Read(data.AsSpan(0,5),1000);
        check(!hints.Recent(1000),"ignore non-state and short controller packets");
        foreach(byte report in new byte[]{0x42,0x45,0x47})
        {
            hints.Clear();
            Array.Clear(data);
            data[0]=report;
            hints.Read(data,1000);
            bool still=hints.State(1000)==Motion.Still;
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(10),-21000);
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(6),19500);
            hints.Read(data,1010);
            check(still && hints.State(1010)==Motion.Moving &&
                hints.AddClick(new(),1015,.4f) is { Left: >0 and <=.4f, Right: 0 },
                $"report {report:X2} maps movement and left trigger to left grip");
            hints.Read(data,1080);
            check(hints.AddClick(new(),1080,1)==new Signal(),$"report {report:X2} holding a trigger stays quiet");
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(6),0);
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(8),22000);
            hints.Read(data,1110);
            check(hints.AddClick(new(),1110,1) is {Left:0,Right:>0} && hints.State(1510)==Motion.Unknown,
                $"report {report:X2} right trigger and stale fallback");
            hints.Clear();
            hints.Read(data,1600);
            check(hints.AddClick(new(),1600,1)==new Signal(),$"report {report:X2} no false click on connection");
        }
        check(Enumerable.Range(0,4).All(i=>Feel.Preview(i*800,.4f).Left is >0 and <=.4f &&
            Feel.Preview(i*800+190,.4f)==new Signal()) && Feel.Preview(3200,.4f)==new Signal(),
            "effect preview respects strength and leaves quiet gaps");
    }
}
