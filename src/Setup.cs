using Microsoft.Win32;
using System.Diagnostics;
using System.Security.Cryptography;

namespace HapticForSteamController;

enum SetupAction { Wait, Resume, Strength, Test, Confirm, Install, Start, Connect, Retry, Sound, Game, SelectDevice, Done }
enum Light { Pending, Good, Warn, Bad }
record SetupRow(string Name,string Value,Light Light);
record Instruction(SetupAction Action,string Title,string Detail,string Button,string Help);
record SetupFacts
{
    public bool Beta,Paused,Zero,Open,TestRunning,TestSent,Confirmed,TryExisting;
    public bool? Driver;
    public ViiperServer? Server;
    public bool DeviceConfirmed;
    public string? Controller,Error;
    public bool Linking,Linked,Sony,Game,Input,Left,Right,AudioFailed;
    public Playback? Playback;
}

static class SetupGuide
{
    internal const string DriverUrl="https://github.com/vadimgrn/usbip-win2/releases/latest";
    internal const string ServerUrl="https://github.com/Alia5/VIIPER/releases/tag/v0.10.3";
    internal static bool? DriverInstalled()
    {
        try
        {
            using var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\usbip2_ude");
            return key==null ? false : key.GetValue("Start") is int start && start==4 ? null : true;
        }
        catch (Exception) { return null; }
    }

    internal static void Check(Action<bool,string> check)
    {
        List<SetupRow> rows=[];
        SetupAction Step(SetupFacts s)=>Assess(s,rows).Action;
        var usb=new SetupFacts{Controller="USB cable",Open=true};
        check(Step(new())==SetupAction.Wait && rows[0].Light==Light.Bad,"wizard reports missing controller");
        check(Step(usb with {Paused=true})==SetupAction.Resume,"wizard can resume paused feedback");
        check(Step(usb with {Zero=true})==SetupAction.Strength,"wizard explains zero strength");
        check(Step(usb)==SetupAction.Test && Step(usb with {TestRunning=true})==SetupAction.Wait,
            "wizard waits for grip test completion");
        check(Step(usb with {TestSent=true})==SetupAction.Confirm,"hardware writes alone cannot pass setup");
        var normal=usb with {Confirmed=true};
        check(Step(normal)==SetupAction.Done && rows.Count==3,"game audio needs no extra software");
        check(Step(normal with {AudioFailed=true})!=SetupAction.Done && Step(normal with {Open=false})!=SetupAction.Done,
            "lost device or audio failure prevents false readiness");
        var found=new ViiperServer(3242,"0.10.3");
        var beta=normal with {Beta=true,Driver=false,Server=new(3242)};
        check(Step(beta)==SetupAction.Install && rows.Count==7,"driver comes before server in beta");
        check(Step(beta with {Server=found})==SetupAction.Install &&
            Step(beta with {Server=found,TryExisting=true})==SetupAction.Connect,
            "allow an existing alternate USB client only on request");
        check(Step(beta with {Driver=true})==SetupAction.Start,"guide user to missing local server");
        check(Step(beta with {Driver=true,Server=new(3242,"0.9.0")})==SetupAction.Start &&
            rows[3].Value.Contains("0.9.0"),"show unsupported version instead of a missing server");
        beta=beta with {Driver=true,Server=found};
        check(Step(beta)==SetupAction.Connect && rows[3].Value.Contains("0.10.3") && rows[3].Value.Contains("3242"),
            "display the compatible server version and selected port");
        check(Step(beta)==SetupAction.Connect && Step(beta with {Sony=true})==SetupAction.Wait,
            "require explicit connection and prevent a second virtual device");
        check(Step(beta with {Error="Test failure"})==SetupAction.Retry,"bridge failure provides recovery");
        beta=beta with {Linked=true,Sony=true,Game=true,Input=true,Left=true};
        var unconfirmed=Assess(beta with {Playback=new("Test",PlaybackState.Quad)},rows);
        check(unconfirmed.Action==SetupAction.SelectDevice && unconfirmed.Detail.Contains("Wireless Controller")
            && rows[6].Light!=Light.Good,"input and haptics alone cannot confirm the FFXIV device");
        beta=beta with {DeviceConfirmed=true};
        foreach (var state in new[]{ PlaybackState.WrongLayout, PlaybackState.Disabled, PlaybackState.Muted,
            PlaybackState.Missing,PlaybackState.RearSilent,PlaybackState.Unknown })
            check(Step(beta with {Playback=new("Test",state)})==SetupAction.Sound,"playback recovery for "+state);
        var hidden=beta with {Playback=new("Test",PlaybackState.LevelsUnknown)};
        check(Step(hidden)!=SetupAction.Done && Step(hidden with {Right=true})==SetupAction.Done,
            "hidden volume controls require both observed channels");
        beta=beta with {Playback=new("Test",PlaybackState.Quad)};
        check(Step(beta with {Game=false})==SetupAction.Game && Step(beta with {Input=false})!=SetupAction.Done &&
            Step(beta with {Left=false})!=SetupAction.Done,"beta requires game, physical input and haptic activity");
        check(Step(beta)==SetupAction.Done && rows.All(x=>x.Light==Light.Good),"confirmed beta signal path reaches ready");
    }

    internal static Instruction Assess(SetupFacts s,List<SetupRow> rows)
    {
        rows.Clear();
        bool controller=s.Controller!=null && s.Open;
        bool grips=controller && !s.Zero && !s.Paused && s.Confirmed;
        bool live=s.Linked && s.Sony;
        bool quad=live && (s.Playback?.State==PlaybackState.Quad ||
            s.Playback?.State==PlaybackState.LevelsUnknown && s.Game && s.Left && s.Right);
        bool game=live && s.Game && s.DeviceConfirmed && s.Input && (s.Left || s.Right);
        bool conflict=s.Sony && !s.Linked && !s.Linking;
        rows.Add(new("Steam Controller",s.Controller==null?"Not detected":s.Paused?"Paused":
            controller?s.Controller:"Cannot open",controller && !s.Paused ? Light.Good : s.Paused ? Light.Warn : Light.Bad));
        rows.Add(new("Grip vibration",grips?"Both confirmed":s.Zero?"Strength at zero":
            s.TestRunning?"Testing…":s.TestSent?"Confirm both grips":"Test needed",
            grips?Light.Good:s.Zero?Light.Bad:controller?Light.Warn:Light.Pending));
        if (s.Beta)
        {
            rows.Add(new("USB/IP driver",s.Driver==true?"Installed":live?"In use":s.Driver==false?"Not detected":s.Server==null?"Checking…":"Unconfirmed",
                s.Driver==true || live ? Light.Good : s.Driver==false ? Light.Bad : Light.Warn));
            rows.Add(new("VIIPER server",s.Server?.Label ?? "Checking…",
                s.Server?.Supported==true || s.Linked?Light.Good:s.Server!=null?Light.Bad:Light.Warn));
            rows.Add(new("Virtual DualSense",live?"Detected":s.Error!=null?"Connection failed":conflict?"Already present":
                s.Linking || s.Linked?"Waiting for USB":"Not connected",
                live?Light.Good:s.Error!=null || conflict?Light.Bad:s.Linking || s.Linked?Light.Warn:Light.Pending));
            rows.Add(new("Controller audio",quad?"Quadraphonic":!live?"Waiting for pad":s.Playback==null?"Checking…":
                s.Playback.State switch { PlaybackState.Disabled=>"Disabled",PlaybackState.Muted=>"Muted",
                    PlaybackState.RearSilent=>"Rear volume at zero",PlaybackState.LevelsUnknown=>"Rear levels hidden",
                    PlaybackState.WrongLayout=>"Check layout",_=>"Check playback" },
                quad?Light.Good:!live?Light.Pending:s.Playback==null || s.Playback.State==PlaybackState.LevelsUnknown?Light.Warn:Light.Bad));
            rows.Add(new("FFXIV signals",!live?"Waiting for pad":!s.Game?"Waiting for game":!s.DeviceConfirmed?"Confirm game device":!s.Input?"Waiting for input":
                !game?"Waiting for haptics":"Input and haptics",game?Light.Good:live?Light.Warn:Light.Pending));
        }
        else rows.Add(new("Game audio",s.AudioFailed?"Audio unavailable":s.Game?"Game detected":"Starts with your game",
            s.AudioFailed?Light.Bad:s.Game?Light.Good:Light.Pending));

        const string usb="Try a USB data cable directly to the PC. Keep Steam open with a Gamepad layout. For a Puck, wake the controller and choose its slot on the main window. Close other controller utilities if access fails.";
        const string driver="Open the official USB/IP page and choose the Windows x64 installer under Assets. It installs a system driver and may request administrator access. Restart Windows if prompted. Then reopen this guide. Leave security protections on.";
        const string server="Haptic checks local API ports 43242 and 3242 for VIIPER 0.10.1, 0.10.2 or 0.10.3. Exit any unused copy from the tray. Choose Start server and select the official viiper-windows-amd64.exe or viiper.exe. Keep it running while playing.";
        const string sound="Open Windows Sound. Under Playback, enable the virtual controller. Select it and choose Configure, then Quadraphonic if available. Check Properties, Levels and Balance. Both rear channels should be above zero. Keep your usual speakers as default.";
        const string routing="In FFXIV, open System Configuration → Gamepad Settings → Device. Select Wireless Controller or DualSense, enable DualSense / DUALSHOCK 4 functionality and apply. Gamepad Type only changes icons.\n\nOnly Xbox listed? Restart FFXIV with Haptic connected. Check Steam's PlayStation controller settings and any remappers. Keep Steam Input for the Valve controller. If needed, temporarily turn off the Steam Overlay for FFXIV, restart and retest. Restore it afterwards and test both trackpads.";
        if (s.Controller==null) return new(SetupAction.Wait,"Connect your controller",
            "Plug in your two-stick Steam Controller with a USB data cable, or wake it on the Puck. Keep Steam open. This page checks automatically.","Check again",usb);
        if (s.Paused) return new(SetupAction.Resume,"Resume feedback","Automatic vibration is paused. Resume to continue the test.","Resume feedback",usb);
        if (s.Zero) return new(SetupAction.Strength,"Raise grip strength","Strength is at zero. Use 40% for the test, or adjust the strength slider on the main window.","Use 40% strength",usb);
        if (!s.Open) return new(SetupAction.Wait,"Waiting for grip access","Windows sees the controller. The app is trying to open its vibration output.","Check again",usb);
        if (!grips)
        {
            if (s.TestSent) return new(SetupAction.Confirm,"Did both grips vibrate?",
                "Confirm only if you felt the left grip, a pause, then the right grip. If one was missing, try again or choose Fix problems.","I felt both",usb);
            if (s.TestRunning) return new(SetupAction.Wait,"Testing both grips…","Hold the controller. Feel for the left side first and the right side second.","",usb);
            return new(SetupAction.Test,"Test both grips","Hold the controller. The left grip should vibrate first, followed by the right. You can change strength on the main window.","Test grips",usb);
        }
        if (!s.Beta)
        {
            if (s.AudioFailed) return new(SetupAction.Wait,"Check game audio","Windows could not open the game audio stream. Turn on game sound and try reopening the game.","Check again","Check your regular Windows playback device. Restart the game and let the app reconnect. Regular mode needs no virtual controller.");
            return new(SetupAction.Done,"Ready to play","Both grips are confirmed. Choose your game under Active for on the main window. Launch the game and minimize Haptic. Feedback starts with game audio.","Finish","If a game is missed, select Any game, open Game list and add the game's EXE. Keep the game in focus. Adjust sensitivity if the audio meter moves but the grip meters stay low.");
        }
        if (s.Error!=null) return new(SetupAction.Retry,"Reconnect the bridge",s.Error+". Reset the connection to check the driver and server again.","Reset connection",server+" "+driver);
        if (conflict) return new(SetupAction.Wait,"A DualSense is already present","Disconnect any physical DualSense or end the previous virtual session first. Keep your Valve controller connected.","Check again",routing);
        if (s.Linking) return new(SetupAction.Wait,"Connecting to VIIPER…","Waiting for the local server to create a virtual USB controller.","",server);
        if (!s.Linked)
        {
            if (s.Driver==false && !(s.Server?.Supported==true && s.TryExisting)) return new(SetupAction.Install,"Install the USB/IP driver",
                "Choose the x64 installer under Assets. Follow its prompts and restart if asked. This is optional system software. Game audio works without it.","Open driver page",driver);
            if (s.Server==null) return new(SetupAction.Wait,"Checking local software…","Looking for the USB/IP driver and a compatible VIIPER server on this PC.","",driver);
            if (!s.Server.Supported) return new(SetupAction.Start,s.Server.Version!=null?"Update the VIIPER server":"Start the local server",
                "Use VIIPER 0.10.1, 0.10.2 or 0.10.3. Exit the old tray copy first. Choose Start server and select viiper-windows-amd64.exe or viiper.exe.","Start server",server);
            return new(SetupAction.Connect,"Connect a virtual DualSense",
                (s.Driver!=true?"Driver unconfirmed. Check USB/IP first. ":"")+"Connect adds a controller and audio device across Windows for this session. Open Trackpads to test or change pad controls.","Connect",driver+" "+server);
        }
        if (!s.Sony) return new(SetupAction.Wait,"Waiting for Windows USB/IP","Waiting for Windows to attach the controller. If stuck, check USB/IP and use Start server in Haptic to enable automatic attachment.","Check again",driver+" "+server);
        if (s.Playback==null) return new(SetupAction.Wait,"Checking controller audio…","Reading the speaker layout and volume without changing your settings.","",sound);
        if (!quad && s.Playback.State!=PlaybackState.LevelsUnknown)
        {
            var reason=s.Playback.State switch {
                PlaybackState.Muted=>"Unmute the controller and raise its playback volume above zero.",
                PlaybackState.RearSilent=>"One or both rear channels are silent. In Levels, open Balance and raise both rear channels above zero.",
                PlaybackState.Disabled=>"The virtual playback device is disabled. In Sound, right-click the controller and choose Enable.",
                PlaybackState.WrongLayout=>"Windows has not confirmed the rear pair. Select the controller, then Configure and Quadraphonic if available.",
                _=>s.Playback.Text.Split('\r')[0]+". Keep your usual speakers as default."
            };
            return new(SetupAction.Sound,"Check controller playback",reason,"Windows Sound",sound);
        }
        if (!s.Game) return new(SetupAction.Game,"Launch Final Fantasy XIV","Use Play FFXIV or open your usual launcher. In Gamepad Settings, select Wireless Controller or DualSense under Device.","Play FFXIV","Choose Launcher for XIVLauncher or a separate Steam shortcut. Haptic waits for the game client after sign-in. "+routing);
        if (!s.DeviceConfirmed) return new(SetupAction.SelectDevice,"Select Wireless Controller",
            "In FFXIV, open System Configuration → Gamepad Settings → Device. Choose Wireless Controller or DualSense. Enable DualSense / DUALSHOCK 4 functionality and apply.","I selected it",routing);
        if (!quad || !game) return new(SetupAction.Wait,"Try a step or landing",
            !s.Input?"Switch to FFXIV and move with the controller. Come back here after testing both trackpads.":!quad?
            "Windows hides rear levels. Try movement and combat until both rear channels register.":"Controller input arrived. Walk or jump in FFXIV to check for dedicated vibration signals.","Check again",routing+" "+sound);
        return new(SetupAction.Done,"Ready to play","You confirmed the game device. Input and haptic audio arrived with FFXIV in focus. Open Trackpads to test both sides, then check for double inputs in the game.","Finish",routing);
    }
}

sealed partial class Dashboard
{
    internal static void SetupPreviews(string folder)
    {
        Directory.CreateDirectory(folder);
        using var engine=new Engine(_=>throw new IOException(),()=>0,()=>[],_=>throw new IOException());
        using var parent=new Dashboard(true,engine);
        using var view=new SetupWindow(parent,false,true);
        view.Show();
        void Save(string name,SetupFacts facts)
        {
            view.Choose(facts.Beta);
            view.Render(facts);
            using var image=new Bitmap(view.Width,view.Height);
            view.DrawToBitmap(image,new(0,0,image.Width,image.Height));
            image.Save(Path.Combine(folder,name+".png"),System.Drawing.Imaging.ImageFormat.Png);
        }
        var example=new SetupFacts { Controller="USB cable   /   1",Open=true };
        Save("setup",new());
        Save("test",example);
        Save("confirm",example with {TestSent=true});
        Save("ready",example with {Confirmed=true});
        var beta=example with {Beta=true,Confirmed=true,Driver=true,Server=new(3242)};
        Save("driver",beta with {Driver=false});
        Save("server",beta);
        Save("unsupported",beta with {Server=new(3242,"0.9.0")});
        beta=beta with {Server=new(3242,"0.10.3"),Linked=true,Sony=true};
        Save("sound",beta with {Playback=new("Stereo • choose Quadraphonic if available  (48000 Hz)",PlaybackState.WrongLayout)});
        parent.launcher=new(LaunchMode.SteamShortcut);
        Save("launch",beta with {Playback=new("Quadraphonic",PlaybackState.Quad)});
        using var launcherDialog=new LauncherWindow(parent.launcher);
        launcherDialog.Show();
        using (var image=new Bitmap(launcherDialog.Width,launcherDialog.Height))
        {
            launcherDialog.DrawToBitmap(image,new(0,0,image.Width,image.Height));
            image.Save(Path.Combine(folder,"launcher.png"),System.Drawing.Imaging.ImageFormat.Png);
        }
        launcherDialog.Close();
        beta=beta with {Input=true,Game=true,Left=true,Right=true,Playback=new("Quadraphonic",PlaybackState.Quad)};
        Save("select",beta);
        Save("verified",beta with {DeviceConfirmed=true});
        using var pads=new TrackpadWindow(engine,true);
        pads.Preview(Path.Combine(folder,"trackpads.png"));
        using var dpad=new TrackpadWindow(engine,true);
        dpad.Preview(Path.Combine(folder,"dpad.png"),true);
        using var mixed=new TrackpadWindow(engine,true);
        mixed.Preview(Path.Combine(folder,"mixed.png"),true,true);
    }
    SetupWindow? wizard;
    void OpenSetup(bool beta)
    {
        if (wizard==null || wizard.IsDisposed)
        {
            wizard=new SetupWindow(this,beta);
            wizard.Show(this);
        }
        else { wizard.Choose(beta); wizard.WindowState=FormWindowState.Normal; wizard.Activate(); }
    }

    sealed class SetupWindow : Form
    {
        static readonly Color Good=Color.FromArgb(129,231,160), Warn=Color.FromArgb(255,212,122),
            Bad=Color.FromArgb(255,150,150);
        readonly Dashboard owner;
        readonly Engine engine;
        readonly Button regular,betaButton,main,alternative;
        readonly Label title,detail,caption;
        readonly Panel checklist,action;
        readonly Label[] names=new Label[7],values=new Label[7];
        readonly List<SetupRow> rows=[];
        readonly System.Windows.Forms.Timer timer=new(){ Interval=250 };
        readonly CancellationTokenSource closing=new();
        bool beta,scanning,launching,tryExisting;
        ViiperServer? server;
        bool? driver;
        long nextScan,started;
        Endpoint? confirmed;
        Engine.GripTest? testing;
        DualSenseBridge? inspected;
        Playback? playback;
        Instruction? step;
        int epoch;
        readonly bool demo;

        internal SetupWindow(Dashboard parent,bool beta,bool demo=false)
        {
            owner=parent;
            engine=owner.engine;
            this.demo=demo;
            Text="Haptic for SteamController   /   Guided setup";
            BackColor=Bg; ForeColor=Ink; Font=parent.Font;
            AutoScaleDimensions=new(96,96);
            AutoScaleMode=AutoScaleMode.Dpi;
            FormBorderStyle=FormBorderStyle.FixedDialog;
            StartPosition=FormStartPosition.CenterScreen;
            MaximizeBox=false;
            ClientSize=new(560,620);
            LabelAt(this,"Guided setup",24,12,246,44,18,Ink,true);
            var pads=ActionAt(this,"Trackpads",292,16,132,36,false);
            pads.Click+=(_,_)=>owner.OpenTrackpads(this);
            var close=ActionAt(this,"Close",436,16,100,36,false);
            close.Click+=(_,_)=>Close();
            CancelButton=close;
            regular=ActionAt(this,"Game audio",24,68,248,44,false);
            betaButton=ActionAt(this,"FFXIV DualSense beta",280,68,256,44,false);
            regular.Click+=(_,_)=>Choose(false);
            betaButton.Click+=(_,_)=>Choose(true);
            caption=LabelAt(this,"",24,120,512,32,10,Muted);
            checklist=new Panel{Bounds=new(24,160,512,236),BackColor=PanelColor};
            Controls.Add(checklist);
            for (int i=0;i<7;i++)
            {
                names[i]=LabelAt(checklist,"",16,8+32*i,240,28,10,Ink);
                values[i]=LabelAt(checklist,"",260,8+32*i,236,28,10,Muted,true);
                values[i].TextAlign=ContentAlignment.MiddleRight;
            }
            action=new Panel{Bounds=new(24,408,512,208)};
            Controls.Add(action);
            title=LabelAt(action,"",0,0,512,40,15,Ink,true);
            detail=LabelAt(action,"",0,44,512,80,10.5f,Muted);
            detail.TextAlign=ContentAlignment.TopLeft;
            main=ActionAt(action,"",324,140,188,44,true);
            alternative=ActionAt(action,"",152,140,164,44,false);
            var fix=ActionAt(action,"Fix problems",0,140,144,44,false);
            fix.Click+=(_,_)=>Fix();
            main.Click+=(_,_)=>Act(false);
            alternative.Click+=(_,_)=>Act(true);
            timer.Tick+=(_,_)=>{ if (Visible && WindowState!=FormWindowState.Minimized) RefreshStep(); };
            Shown+=(_,_)=>{ if (!demo) { RefreshStep(); timer.Start(); } };
            Choose(beta);
        }

        internal void Choose(bool useBeta)
        {
            if (!useBeta && engine.Bridge!=null)
            {
                if (MessageBox.Show(this,"Switch back to your original gamepad in FFXIV first. Disconnect the virtual controller and return to game audio?",
                    Text,MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK) return;
                engine.ToggleBridge();
                owner.UpdateState();
            }
            beta=useBeta;
            tryExisting=false;
            epoch++;
            inspected=null; playback=null; server=null; driver=null; nextScan=0;
            regular.BackColor=beta?Bg:PanelColor;
            regular.ForeColor=beta?Muted:Mint;
            betaButton.BackColor=beta?PanelColor:Bg;
            betaButton.ForeColor=beta?Mint:Muted;
            regular.FlatAppearance.BorderSize=beta?0:1;
            betaButton.FlatAppearance.BorderSize=beta?1:0;
            regular.FlatAppearance.BorderColor=betaButton.FlatAppearance.BorderColor=Mint;
            regular.Text=engine.Bridge!=null?"Return to game audio":"Game audio";
            caption.Text=beta?"Optional for FFXIV. Requires a driver and a local server.":
                "Recommended for most players. No extra drivers needed.";
            float scale=DeviceDpi/96f;
            int height=beta?620:492;
            // Keep the short path compact without changing the type or row spacing.
            checklist.Height=(int)Math.Round((beta?236:108)*scale);
            action.Top=(int)Math.Round((beta?408:280)*scale);
            ClientSize=new((int)Math.Round(560*scale),(int)Math.Round(height*scale));
            if (!demo && Visible) RefreshStep();
        }

        SetupFacts Snapshot()
        {
            var selected=engine.Selected;
            var bridge=engine.Bridge;
            if (selected!=confirmed || selected!=engine.Opened || engine.Strength==0) confirmed=null;
            if (testing!=engine.LastTest || Environment.TickCount64-started>2600 && testing?.Complete!=true)
                testing=null;
            if (bridge!=inspected || !Controller.SonyHid) playback=null;
            return new SetupFacts {
                Controller=selected?.Label,Open=selected!=null && engine.Opened==selected,
                Beta=beta,TryExisting=tryExisting,Confirmed=selected!=null && selected==confirmed,Zero=engine.Strength==0,Paused=!engine.Enabled,
                TestRunning=testing is {Complete:false},TestSent=testing?.Complete==true,
                Linked=bridge?.Connected==true,Linking=bridge is {Connected:false,Finished:false},
                Error=bridge?.Finished==true?bridge.Status:null,Sony=Controller.SonyHid,Server=bridge?.Server ?? server,Driver=driver,
                DeviceConfirmed=bridge?.DeviceConfirmed==true,
                Input=bridge?.SawInput==true,Game=engine.GamePid>0,Playback=playback,
                Left=(bridge?.Seen&Observed.Left)==Observed.Left,Right=(bridge?.Seen&Observed.Right)==Observed.Right,
                AudioFailed=engine.Game.StartsWith("Audio error",StringComparison.Ordinal)
            };
        }

        void RefreshStep()
        {
            if (demo || IsDisposed) return;
            if (!beta && engine.Bridge!=null) { Choose(true); return; }
            var b=engine.Bridge;
            regular.Text=b!=null?"Return to game audio":"Game audio";
            if (beta && !scanning && !launching && (b!=inspected || Environment.TickCount64>=nextScan))
                ReadStatus(b);
            Render(Snapshot());
        }

        async void ReadStatus(DualSenseBridge? b)
        {
            scanning=true;
            int stamp=epoch;
            var token=closing.Token;
            try
            {
                var check=await Task.Run(async ()=>{
                    bool? installed=SetupGuide.DriverInstalled();
                    var ok=b?.Server ?? await DualSenseBridge.Discover(token);
                    Playback? info=b?.Connected==true && Controller.SonyHid ? QuadAudio.InspectController(engine.GamePid) : null;
                    return (installed,ok,info);
                },token);
                if (token.IsCancellationRequested || epoch!=stamp || b!=engine.Bridge) return;
                inspected=b; driver=check.installed; server=check.ok; playback=check.info;
                nextScan=Environment.TickCount64+3500;
            }
            catch (OperationCanceledException) { }
            catch (Exception) { nextScan=Environment.TickCount64+3500; server=new(0,Issue:"Server check failed"); }
            finally { scanning=false; }
        }

        internal void Render(SetupFacts state)
        {
            step=SetupGuide.Assess(state,rows);
            for (int i=0;i<rows.Count;i++)
            {
                var row=rows[i];
                names[i].Text=row.Name;
                values[i].Text=row.Value;
                values[i].ForeColor=row.Light switch {Light.Bad=>Bad,Light.Warn=>Warn,Light.Good=>Good,_=>Muted};
            }
            title.Text=step.Title;
            title.ForeColor=step.Action==SetupAction.Done?Good:Ink;
            detail.Text=step.Action==SetupAction.Game ? $"Launcher: {owner.launcher.Name}. "+step.Detail : step.Detail;
            main.Text=step.Button;
            main.Visible=step.Button.Length>0 && !launching;
            alternative.Text=step.Action switch {
                SetupAction.Start=>"Get VIIPER", SetupAction.Confirm=>"Test again",
                SetupAction.Done=>"Test again", SetupAction.Install=>state.Server?.Supported==true?"Try existing driver":"Check again",
                SetupAction.SelectDevice=>"Only Xbox?",
                SetupAction.Game=>"Launcher…",
                _=>state.Beta?"Setup steps":""
            };
            alternative.Visible=alternative.Text.Length>0;
        }

        void Test()
        {
            confirmed=null;
            engine.Test();
            testing=engine.LastTest;
            started=Environment.TickCount64;
        }

        void Act(bool other)
        {
            if (step==null || demo || launching) return;
            var old=step.Action;
            RefreshStep();
            if (old!=step.Action) return; // state changed while the button was being clicked
            try
            {
                if (other)
                {
                    switch (old)
                    {
                        case SetupAction.Confirm: case SetupAction.Done: Test(); break;
                        case SetupAction.Start: Browse(SetupGuide.ServerUrl); break;
                        case SetupAction.Install: tryExisting=server?.Supported==true; nextScan=0; break;
                        case SetupAction.SelectDevice: Fix(); break;
                        case SetupAction.Game: owner.ShowLauncher(this); break;
                        default: ShowGuide(); break;
                    }
                }
                else switch (old)
                {
                    case SetupAction.Resume: owner.pause.PerformClick(); break;
                    case SetupAction.Strength: owner.strength.Set(40); break;
                    case SetupAction.Test: Test(); break;
                    case SetupAction.Confirm: confirmed=engine.Selected; testing=null; break;
                    case SetupAction.Install: Browse(SetupGuide.DriverUrl); break;
                    case SetupAction.Start: Launch(); break;
                    case SetupAction.Connect:
                        if (engine.Bridge!=null || Controller.SonyHid || engine.Selected==null || server?.Supported!=true) return;
                        owner.scope.SelectedIndex=0;
                        engine.ToggleBridge(server.Port);
                        owner.UpdateState();
                        nextScan=0;
                        break;
                    case SetupAction.Retry:
                        if (engine.Bridge?.Finished==true) engine.ToggleBridge();
                        tryExisting=false; server=null; nextScan=0;
                        break;
                    case SetupAction.Sound:
                        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"control.exe"),"mmsys.cpl,,0") {UseShellExecute=false});
                        break;
                    case SetupAction.Game: owner.PlayFfxiv(this); break;
                    case SetupAction.SelectDevice:
                        if (engine.GamePid>0 && engine.Bridge is {Connected:true} bridge) bridge.ConfirmDevice();
                        break;
                    case SetupAction.Done: Close(); return;
                    default: engine.Rescan(); nextScan=0; break;
                }
                RefreshStep();
            }
            catch (Exception) { MessageBox.Show(this,"That action could not be completed. "+step.Help,Text); }
        }

        static void Browse(string url)=>Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
        void Fix()
        {
            if (step==null) return;
            MessageBox.Show(this,step.Help,step.Title+"   /   Fix problems",MessageBoxButtons.OK,MessageBoxIcon.Information);
        }

        internal static void CheckFlow(List<string> log)
        {
            using var pipe=new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.Out);
            using var reader=new System.IO.Pipes.AnonymousPipeClientStream(System.IO.Pipes.PipeDirection.In,pipe.GetClientHandleAsString());
            var drain=Task.Run(()=>reader.CopyTo(Stream.Null));
            var endpoint=new Endpoint("offline","USB simulated",10);
            int present=1;
            var engine=new Engine(e=>new Controller(e,new Microsoft.Win32.SafeHandles.SafeFileHandle(
                pipe.SafePipeHandle.DangerousGetHandle(),false)),()=>0,
                ()=>Volatile.Read(ref present)==1?[endpoint]:[],_=>throw new IOException());
            using var dashboard=new Dashboard(true,engine) {ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new(-30000,-30000)};
            dashboard.Show();
            dashboard.strength.Set(40);
            if (!engine.Enabled) dashboard.pause.PerformClick();
            using var form=new SetupWindow(dashboard,false) {ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new(-30000,-30000)};
            form.Show(dashboard);
            void Wait(SetupAction target,string name)
            {
                var watch=Stopwatch.StartNew();
                while (form.step?.Action!=target && watch.ElapsedMilliseconds<3500)
                {
                    Application.DoEvents();
                    Thread.Sleep(15);
                }
                if (form.step?.Action!=target) throw new Exception(name+" stopped at "+form.step?.Title);
                log.Add("PASS  "+name);
            }
            Wait(SetupAction.Test,"guided setup detects the simulated controller");
            form.main.PerformClick();
            Wait(SetupAction.Confirm,"wizard waits for a completed left and right test");
            form.main.PerformClick();
            Wait(SetupAction.Done,"player confirmation reaches ready for game audio");
            Volatile.Write(ref present,0);
            engine.Rescan();
            Wait(SetupAction.Wait,"unplug invalidates Ready to play");
            Volatile.Write(ref present,1);
            engine.Rescan();
            Wait(SetupAction.Test,"reconnect requires a new grip test");
            dashboard.launcher=new(LaunchMode.SteamShortcut,"12345");
            form.Render(new SetupFacts {Controller="USB simulated",Open=true,Confirmed=true,Beta=true,
                Driver=true,Server=new(3242,"0.10.3"),Linked=true,Sony=true,Playback=new("Quadraphonic",PlaybackState.Quad)});
            if (form.step?.Action!=SetupAction.Game || form.main.Text!="Play FFXIV" ||
                !form.detail.Text.Contains("XIVLauncher via Steam") || !form.alternative.Text.StartsWith("Launcher"))
                throw new Exception("Guided setup lost the preferred launcher");
            log.Add("PASS  Guided setup shows the selected launcher and offers a change before starting the game");
            form.Close();
            dashboard.Close();
            pipe.Dispose();
            if (!drain.Wait(2000)) throw new Exception("Wizard test output did not stop");
        }

        void ShowGuide()
        {
            using var help=new Form { Text="DualSense setup", BackColor=Bg, Font=Font,
                ClientSize=new(710,550),StartPosition=FormStartPosition.CenterParent, MinimizeBox=false };
            using var reader=new StreamReader(typeof(Dashboard).Assembly.GetManifestResourceStream("DualSenseGuide")!);
            var text=new TextBox { Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,
                Dock=DockStyle.Fill,BackColor=PanelColor,ForeColor=Ink,Text=reader.ReadToEnd().ReplaceLineEndings() };
            text.Select(0,0);
            help.Controls.Add(text);
            help.ShowDialog(this);
        }

        // Never search PATH for an executable to run. Only launch a file selected
        // by the user, pinned to the upstream release, with loopback listeners.
        void Launch()
        {
            using var picker=new OpenFileDialog { Title="Select the VIIPER Windows x64 server",
                Filter="VIIPER server|viiper-windows-amd64.exe;viiper.exe|Applications|*.exe",CheckFileExists=true };
            if (picker.ShowDialog(this)!=DialogResult.OK) return;
            using var file=new FileStream(picker.FileName,FileMode.Open,FileAccess.Read,FileShare.Read);
            if (!ViiperServer.Releases.ContainsValue(Convert.ToHexString(SHA256.HashData(file))))
            {
                MessageBox.Show(this,"Choose the official Windows x64 server for VIIPER 0.10.1, 0.10.2 or 0.10.3. This file did not pass verification. Get VIIPER opens the download page.",Text);
                return;
            }
            if (MessageBox.Show(this,"Start the verified VIIPER server on this PC? It stays running after Haptic closes. Exit it from the VIIPER system tray icon when finished.",
                "Start VIIPER",MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK) return;
            launching=true;
            try
            {
                using var process=Process.Start(new ProcessStartInfo(picker.FileName) {
                    WorkingDirectory=Environment.SystemDirectory,UseShellExecute=false,CreateNoWindow=true,
                    ArgumentList={"server","--usb.addr=127.0.0.1:43241",$"--api.addr=127.0.0.1:{ViiperServer.GuidedPort}",
                        "--api.auto-attach-local-client=true","--update-notify=none"}
                });
                server=null;
                nextScan=Environment.TickCount64+800;
            }
            finally { launching=false; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !closing.IsCancellationRequested)
            {
                closing.Cancel();
                timer.Dispose();
                closing.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
