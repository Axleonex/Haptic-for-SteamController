using System.Diagnostics;

namespace HapticForSteamController;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (args is ["--check", var report])
        {
            var lines = new List<string>();
            bool ok = false;
            var thread = new Thread(() =>
            {
                try { Check(lines); ok = true; }
                catch (Exception e) { lines.Add(e.ToString()); }
            });
            thread.Start();
            thread.Join();
            if (ok)
            {
                try { Dashboard.CheckBackground(lines); }
                catch (Exception e) { lines.Add(e.ToString()); ok=false; }
            }
            File.WriteAllLines(report, lines);
            return ok ? 0 : 1;
        }
        using var mutex = new Mutex(true, @"Local\RiftPulse.FFXIV", out bool first);
        if (!first) { MessageBox.Show("Haptic for SteamController or RiftPulse is already running. Check your taskbar.", "Haptic for SteamController"); return 0; }
        if (args is ["--preview", var path]) { using var preview = new Dashboard(true); preview.SavePreview(path); return 0; }
        if (args is ["--preview-audio", var file]) { using var demo=new Dashboard(true); demo.CheckAudio(file); return 0; }
        Application.Run(new Dashboard());
        return 0;
    }
    static void Check(List<string> lines)
    {
        void Assert(bool pass, string name)
        {
            if (!pass) throw new Exception(name);
            lines.Add("PASS  " + name);
        }
        byte[] report = new byte[64];
        Controller.Pack(report,0x1234,0x5678);
        Assert(Convert.ToHexString(report,0,10) == "80000000341200785600" && report.Skip(10).All(v=>v==0), "Triton HID channel layout");
        Controller.Pack(report,0,0);
        Assert(report[0]==128 && report.Skip(1).All(v=>v==0), "zero command");
        var hit=new Signal(1,.5f,1,1000);
        Assert(Engine.Mix(hit,1030,0,true,40)==new Signal(.4f,.2f), "strength scaling");
        Assert(Engine.Mix(hit,1085,0,true,100)==new Signal(), "stale input stops motors");
        Assert(Engine.Mix(hit,1020,0,false,100)==new Signal(), "pause stops motors");
        Assert(Engine.Mix(hit,1020,700,true,100)==new Signal(.8f,0)
            && Engine.Mix(hit,1020,450,true,100)==new Signal()
            && Engine.Mix(hit,1020,150,true,100)==new Signal(0,.8f), "grip test sequence overrides game");
        short[] silent = new short[960];
        for (int mode=0;mode<3;mode++)
        {
            var d = new Detector();
            d.Feed(silent,mode,1);
            Assert(d.Left==0 && d.Right==0, $"profile {mode} silence");
            short[] left = new short[960];
            for (int i=0; i<100; i++) left[2*i]=2800;
            d.Feed(left.AsSpan(0,256),mode,1);
            d.Feed(left.AsSpan(256),mode,1);
            Assert(d.Left > .2 && d.Left>d.Right*3 && d.Left<=1, $"profile {mode} split packet left impact");
            for (int i=0; i<40;i++) d.Feed(silent,mode,1);
            Assert(d.Left==0 && d.Right==0, $"profile {mode} release");
            Array.Reverse(left);
            d.Feed(left,mode,1);
            Assert(d.Right>d.Left*3 && d.Right<=1, $"profile {mode} right impact");
            for (int i=0; i<100;i++) d.Feed(left,mode,1);
            if (mode==0) Assert(d.Left==0 && d.Right==0,"steady background suppression");
        }
        lines.Add($"Steam Controller interfaces found: {Controller.Scan().Count}. Game PID: {Engine.GameId()}");
        using var audio = new GameAudio(Environment.ProcessId);
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 600) audio.Pump(0,1);
        lines.Add($"Process loopback started for self. Frames: {audio.Frames} RMS: {audio.Detector.Level} Drive: {audio.Detector.Left}");
        Assert(audio.Frames > 0 && audio.Detector.Level < .0001f && audio.Detector.Left == 0 && audio.Detector.Right == 0, "live loopback silence below PCM noise floor and zero motor drive");
        Checks.ExerciseEngine(Assert);
    }
}




sealed class Dashboard : Form
{
    static readonly Color Bg = Color.FromArgb(13,20,32), PanelColor = Color.FromArgb(24,35,52),
        Ink = Color.FromArgb(241,247,255), Muted = Color.FromArgb(174,192,214),
        Mint = Color.FromArgb(103,234,204), Blue = Color.FromArgb(126,176,255);
    readonly Engine engine;
    readonly System.Windows.Forms.Timer tick = new() { Interval=55 };
    readonly ComboBox devices, mode, scope;
    readonly Button gameButton, bridgeButton;
    string audioTip="";
    readonly Label source, status, info, strengthValue, sensitivityValue;
    readonly Button test, pause, sample;
    readonly CheckBox clicks;
    readonly InputMonitor monitor=new();
    readonly Label linked;
    static readonly int[] modes=[3,4,0,1,2];
    readonly Bar level, left, right, strength, sensitivity;
    readonly string prefs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Haptic for SteamController","preferences.txt");
    List<Endpoint> known = new();
    string preferred = "";
    bool busy;
    readonly bool preview;
    public Dashboard(bool preview=false, Engine? offline=null)
    {
        engine=offline ?? new Engine();
        this.preview=preview;
        if (preview) engine.Enabled=false;
        SuspendLayout();
        Text="Haptic for SteamController 1.4";
        BackColor=Bg;
        ForeColor=Ink;
        ClientSize=new(544,696);
        AutoScaleDimensions=new(96,96);
        AutoScaleMode=AutoScaleMode.Dpi;
        FormBorderStyle=FormBorderStyle.FixedSingle;
        MaximizeBox=false;
        StartPosition=FormStartPosition.CenterScreen;
        Font=new Font("Segoe UI",10f);
        LabelAt(this,"Haptic for SteamController",21,11,366,42,18,Ink,true);
        LabelAt(this,"STEAM CONTROLLER    /    GRIP FEEDBACK",26,52,360,21,9,Mint,true);
        var setup=ActionAt(this,"Setup guide",390,25,130,38,false);
        setup.Click+=(_,_)=>MessageBox.Show(this,
            "1. Connect your Steam Controller by USB first. Keep Steam open with Steam Input enabled and a Gamepad layout. For a Puck, try each slot until you feel left then right.\n\n" +
            "2. Choose Final Fantasy XIV only for the original behavior. Any game and PlayStation PC only follow the game in focus. Switch back to the game after using this window.\n\n" +
            "3. Steam and Epic installs are detected from local manifests. For another store or a missed game, use Game list to add the actual game EXE. Check a game to include it in PlayStation PC only.\n\n" +
            "4. Start with Selective. Flight filters out lighter sounds. Optional trigger clicks pulse the matching grip. Only games that play local audio can drive these effects.\n\n" +
            "DualSense beta is optional for FFXIV. Read DualSense setup.txt first. Minimize to keep playing. Close the app to stop.",
            "Haptic for SteamController",MessageBoxButtons.OK,MessageBoxIcon.Information);
        var connection=Card(86,212);
        LabelAt(connection,"01   /   ACTIVE FOR",18,6,290,21,9,Blue,true);
        scope=Choices(connection,18,30,294);
        scope.Items.AddRange(["Final Fantasy XIV only","Any game","PlayStation PC only"]);
        gameButton=ActionAt(connection,"Play FFXIV",325,25,152,36,false);
        gameButton.BackColor=Color.FromArgb(44,59,80);
        scope.SelectedIndexChanged+=(_,_)=>{
            if (scope.SelectedIndex<0) return;
            engine.Rules=engine.Rules with { Scope=(GameScope)scope.SelectedIndex };
            engine.LastGame="";
            engine.CancelTest();
            gameButton.Text=scope.SelectedIndex==0?"Play FFXIV":"Game list...";
        };
        gameButton.Click+=(_,_)=>{
            if (scope.SelectedIndex!=0) { EditGames(); return; }
            try
            {
                if (Engine.GameId()!=0) { MessageBox.Show(this,"FFXIV is already running.",Text); return; }
                Process.Start(new ProcessStartInfo("steam://rungameid/39210") { UseShellExecute=true });
            }
            catch (Exception) { MessageBox.Show(this,"Open FFXIV from your usual launcher. The app will detect the game.",Text); }
        };
        source=LabelAt(connection,"Waiting for a controller",18,64,460,24,10,Ink);
        level=new Bar(connection,19,94,457,6,Blue);
        LabelAt(connection,"02   /   CONTROLLER",18,111,300,21,9,Blue,true);
        devices=Choices(connection,18,138,294);
        devices.Items.Add("No controller detected");
        devices.SelectedIndex=0;
        devices.Enabled=false;
        devices.SelectedIndexChanged+=(_,_)=>{
            if (busy) return;
            engine.CancelTest();
            engine.Selected=devices.SelectedItem as Endpoint;
            preferred=engine.Selected?.Label ?? "";
        };
        test=ActionAt(connection,"Test grips",325,134,152,35,true);
        test.Enabled=false;
        test.Click+=(_,_)=>engine.Test();
        status=LabelAt(connection,"Connect the controller by USB or wake it on the Puck",18,174,460,26,9.5f,Muted);

        var tuning=Card(310,278);
        LabelAt(tuning,"03   /   RESPONSE",18,16,215,23,9,Blue,true);
        mode=Choices(tuning,251,14,226);
        mode.Items.AddRange(["Selective","Flight","Impacts only","Balanced","Immersive"]);
        info=LabelAt(tuning,"",18,51,460,26,9.5f,Muted);
        mode.SelectedIndexChanged+=(_,_)=>{
            if (mode.SelectedIndex<0) return;
            engine.Profile=modes[mode.SelectedIndex];
            audioTip=info.Text=engine.Profile switch {
                3=>"Short pulses for steps and impacts. Steady sounds fade out.",
                4=>"Only strong bursts. Switch back to Selective after landing.",
                0=>"Favors sudden hits and reduces continuous vibration.",
                1=>"Adds a soft rumble for sustained low sounds.",
                _=>"Picks up quieter effects, ambience and more music."
            };
        };
        LabelAt(tuning,"Grip strength",18,88,161,28,10,Ink,true);
        strengthValue=LabelAt(tuning,"",416,88,63,28,10,Mint,true);
        strengthValue.TextAlign=ContentAlignment.MiddleRight;
        strength=new Bar(tuning,169,88,243,28,Mint,0,100,"Grip strength");
        LabelAt(tuning,"Sensitivity",18,128,159,28,10,Ink,true);
        sensitivityValue=LabelAt(tuning,"",416,128,63,28,10,Mint,true);
        sensitivityValue.TextAlign=ContentAlignment.MiddleRight;
        sensitivity=new Bar(tuning,169,128,243,28,Mint,25,300,"Sensitivity");
        sensitivity.Change=v=>{ engine.Sensitivity=v; sensitivityValue.Text=v+"%"; };
        LabelAt(tuning,"L",18,177,25,30,10,Muted,true);
        LabelAt(tuning,"R",259,177,25,30,10,Muted,true);
        left=new Bar(tuning,43,187,191,10,Mint);
        right=new Bar(tuning,285,187,191,10,Mint);
        clicks=new CheckBox { Text="Grip pulse on trigger pull", Bounds=new(20,211,276,28),
            ForeColor=Ink,Cursor=Cursors.Hand };
        clicks.CheckedChanged+=(_,_)=>engine.TriggerClicks=clicks.Checked;
        tuning.Controls.Add(clicks);
        linked=LabelAt(tuning,"Waiting for game input",18,239,303,25,9,Muted);
        sample=ActionAt(tuning,"Try 4 effects",325,217,152,39,false);
        sample.BackColor=Color.FromArgb(44,59,80);
        sample.Enabled=false;
        sample.Click+=(_,_)=>engine.Preview();
        strength.Change=v=>{ engine.Strength=v; strengthValue.Text=v+"%"; test.Enabled=sample.Enabled=engine.Selected!=null && v>0; };
        pause=ActionAt(this,"Pause feedback",24,606,168,43,true);
        pause.Click+=(_,_)=>{
            engine.CancelTest();
            engine.Enabled=!engine.Enabled;
            pause.Text=engine.Enabled ? "Pause feedback" : "Resume feedback";
        };
        var audioCheck=ActionAt(this,"Check audio",202,606,128,43,false);
        audioCheck.Click+=(_,_)=>CheckAudio();
        bridgeButton=ActionAt(this,"DualSense beta…",340,606,180,43,false);
        bridgeButton.Click+=(_,_)=>ToggleBridge();
        LabelAt(this,"Minimize to keep playing. Close to stop.    •    No recording",24,658,496,23,9,Muted);
        RestoreSettings();
        tick.Tick+=(_,_)=>UpdateState();
        if (!preview || offline!=null) tick.Start();
        ResumeLayout();
    }
    internal void CheckAudio(string? previewFile=null)
    {
        using var dialog=new Form { Text="FFXIV  /  DualSense diagnostics",BackColor=Bg,ForeColor=Ink,Font=Font,
            ClientSize=new(556,575),StartPosition=FormStartPosition.CenterParent,
            FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false };
        LabelAt(dialog,"Controller audio",20,10,345,44,17,Ink,true);
        var refresh=ActionAt(dialog,"Refresh",410,14,122,38,false);
        LabelAt(dialog,"01   /   WINDOWS PLAYBACK",23,63,500,22,9,Blue,true);
        var playback=LabelAt(dialog,"",23,89,510,78,10,Ink);
        var mapper=LabelAt(dialog,"",23,171,510,26,9.5f,Muted);
        LabelAt(dialog,"02   /   SIGNALS WHILE FFXIV HAS FOCUS",23,214,490,22,9,Blue,true);
        var signals=LabelAt(dialog,"",23,242,510,76,10,Mint);
        var taps=new CheckBox { Text="Tap the matching grip on a game-enabled trigger pull",
            ForeColor=Ink, Bounds=new(23,327,510,30),Checked=engine.Bridge?.TriggerTaps==true };
        dialog.Controls.Add(taps);
        var triggerHint=LabelAt(dialog,"Connect the bridge to test optional trigger cues.",23,327,510,30,9.5f,Muted);
        taps.CheckedChanged+=(_,_)=>{ if (engine.Bridge is {} b) b.TriggerTaps=taps.Checked; };
        LabelAt(dialog,"Keep your normal speakers as default. Enable the controller playback device. Choose Quadraphonic if offered and check rear balance. Let FFXIV see the Sony device directly. Keep Steam Input for the Valve controller.",23,365,506,100,9.5f,Muted);
        var reset=ActionAt(dialog,"Clear signals",23,479,155,39,false);
        var sound=ActionAt(dialog,"Windows Sound",189,479,178,39,false);
        var done=ActionAt(dialog,"Done",378,479,154,39,true);
        var note=LabelAt(dialog,"Clear signals, try one action in FFXIV, then check here again.",23,526,510,30,9,Muted);
        done.DialogResult=DialogResult.OK;
        dialog.CancelButton=done;
        void ShowSignals()
        {
            var b=engine.Bridge;
            bool connected=b?.Connected==true;
            triggerHint.Visible=!connected;
            taps.Visible=reset.Visible=connected;
            if (b?.Connected!=true)
            {
                signals.Text=b?.Status ?? "Choose Final Fantasy XIV only and connect DualSense beta.\r\nRegular audio mode uses the stereo game mix.";
                return;
            }
            var seen=b.Seen;
            string Mark(Observed flag)=>(seen&flag)!=0 ? "yes" : "—";
            signals.Text=$"Audio stream   {Mark(Observed.Frames)}      Speaker audio   {Mark(Observed.Front)}\r\n"+
                $"Rear left   {Mark(Observed.Left)}      Rear right   {Mark(Observed.Right)}      Rumble   {Mark(Observed.Rumble)}\r\n"+
                $"Trigger effects      L2   {Mark(Observed.L2)}      R2   {Mark(Observed.R2)}";
        }
        async void Scan(object? sender,EventArgs e)
        {
            refresh.Enabled=false;
            playback.Text="Checking controller playback…";
            int pid=engine.GamePid;
            if (engine.Rules.Scope!=GameScope.Ffxiv) pid=0;
            try
            {
                var result=await Task.Run(()=>(QuadAudio.Scan(pid),QuadAudio.Remappers()));
                if (dialog.IsDisposed) return;
                playback.Text=result.Item1;
                mapper.Text=result.Item2;
            }
            catch (Exception) { if (!dialog.IsDisposed) playback.Text="Check devices in Windows Sound."; }
            finally { if (!dialog.IsDisposed) refresh.Enabled=true; }
        }
        sound.Click+=(_,_)=>{
            try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"control.exe"),
                "mmsys.cpl,,0") { UseShellExecute=false }); }
            catch (Exception) { note.Text="Open Sound in Windows Control Panel and select Playback."; }
        };
        reset.Click+=(_,_)=>{ engine.Bridge?.ResetIndicators(); ShowSignals(); };
        using var ticker=new System.Windows.Forms.Timer { Interval=250 };
        ticker.Tick+=(_,_)=>ShowSignals();
        refresh.Click+=Scan;
        ShowSignals();
        if (previewFile!=null)
        {
            playback.Text=QuadAudio.Scan(0);
            mapper.Text=QuadAudio.Remappers();
            dialog.Show();
            using var image=new Bitmap(dialog.Width,dialog.Height);
            dialog.DrawToBitmap(image,new(0,0,image.Width,image.Height));
            image.Save(previewFile,System.Drawing.Imaging.ImageFormat.Png);
            dialog.Close();
            engine.Dispose();
            return;
        }
        dialog.Shown+=Scan;
        ticker.Start();
        dialog.ShowDialog(this);
    }

    void ToggleBridge()
    {
        if (engine.Bridge==null)
        {
            if (engine.Rules.Scope!=GameScope.Ffxiv)
            {
                MessageBox.Show(this,"Choose Final Fantasy XIV only to try the DualSense beta.",Text);
                return;
            }
            using var dialog=new Form { Text="DualSense beta", BackColor=Bg, ForeColor=Ink, Font=Font,
                ClientSize=new(542,365), StartPosition=FormStartPosition.CenterParent,
                FormBorderStyle=FormBorderStyle.FixedDialog, MaximizeBox=false, MinimizeBox=false };
            LabelAt(dialog,"Try FFXIV’s own feedback",20,12,500,39,16,Ink,true);
            LabelAt(dialog,"This experiment needs VIIPER 0.10.1 and a Windows USB/IP driver. Read the setup steps first. This app installs neither.",22,52,495,62,10,Mint);
            LabelAt(dialog,"Connecting adds a system-wide virtual controller and audio device for this session. Steam keeps both trackpads. The virtual pad copies the physical sticks, triggers and standard buttons.",22,118,495,78,10,Ink);
            LabelAt(dialog,"Select the new device in FFXIV. Enable DualSense functionality and use Check audio to verify the rear channels.",22,199,495,60,10,Ink);
            var hint=LabelAt(dialog,"",22,257,497,32,9.5f,Muted);
            var guideButton=ActionAt(dialog,"Setup steps",22,304,148,40,false);
            var cancel=ActionAt(dialog,"Cancel",252,304,112,40,false);
            var connect=ActionAt(dialog,"Connect",374,304,145,40,true);
            cancel.DialogResult=DialogResult.Cancel;
            dialog.CancelButton=cancel;
            guideButton.Click+=(_,_)=>{
                using var help=new Form { Text="DualSense setup", BackColor=Bg, Font=Font,
                    ClientSize=new(710,550),StartPosition=FormStartPosition.CenterParent, MinimizeBox=false };
                using var reader=new StreamReader(typeof(Dashboard).Assembly.GetManifestResourceStream("DualSenseGuide")!);
                var text=new TextBox { Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,
                    Dock=DockStyle.Fill,BackColor=PanelColor,ForeColor=Ink,Text=reader.ReadToEnd().ReplaceLineEndings() };
                text.Select(0,0);
                help.Controls.Add(text);
                help.ShowDialog(dialog);
            };
            connect.Click+=(_,_)=>{
                if (Controller.SonyHid) hint.Text="Disconnect the existing DualSense before testing.";
                else if (engine.Selected==null) hint.Text="Connect your Steam Controller and test both grips first.";
                else dialog.DialogResult=DialogResult.OK;
            };
            if (dialog.ShowDialog(this)!=DialogResult.OK) return;
            if (engine.Selected==null || Controller.SonyHid)
            {
                MessageBox.Show(this,"The connected controllers changed. Check the selected device and try again.",Text);
                return;
            }
        }
        engine.ToggleBridge();
        UpdateState();
    }
    internal static void CheckBackground(List<string> log)
    {
        var endpoint=new Endpoint("offline","USB cable   /   1",10);
        using var form=new Dashboard(true,new Engine(_=>throw new IOException("Offline check"),()=>0,
            ()=>[endpoint],_=>throw new InvalidOperationException()));
        form.StartPosition=FormStartPosition.Manual;
        form.Location=new Point(-30000,-30000);
        form.ShowInTaskbar=false;
        form.Show();
        form.WindowState=FormWindowState.Minimized;
        var wait=Stopwatch.StartNew();
        while (form.engine.Selected==null && wait.ElapsedMilliseconds<2500)
        {
            Application.DoEvents();
            Thread.Sleep(15);
        }
        if (form.WindowState!=FormWindowState.Minimized || form.engine.Selected!=endpoint)
            throw new Exception("Minimized device detection failed");
        log.Add("PASS  minimized dashboard still processes simulated controller discovery");
        if (form.engine.Bridge!=null || !form.scope.Enabled || !form.mode.Enabled)
            throw new Exception("Bridge must start disabled");
        log.Add("PASS  bridge is opt-in even with stored preferences");
        using var guide=new StreamReader(typeof(Dashboard).Assembly.GetManifestResourceStream("DualSenseGuide")!);
        string steps=guide.ReadToEnd();
        if (!steps.Contains("127.0.0.1:43242") || !steps.Contains("Return to audio"))
            throw new Exception("Embedded setup guide missing");
        log.Add("PASS  embedded guide includes local connection and rollback instructions");
        form.scope.SelectedIndex=1;
        if (form.engine.Rules.Scope!=GameScope.Any || !form.gameButton.Text.StartsWith("Game list"))
            throw new Exception("Any game selection not applied");
        form.scope.SelectedIndex=2;
        if (form.engine.Rules.Scope!=GameScope.PlayStation) throw new Exception("PlayStation selection not applied");
        form.scope.SelectedIndex=0;
        if (form.engine.Rules.Scope!=GameScope.Ffxiv || form.gameButton.Text!="Play FFXIV")
            throw new Exception("FFXIV launch button not restored");
        log.Add("PASS  all three UI choices switch the active filter");
        form.monitor.Watch(form.Handle,endpoint.Path,form.engine.Hints);
        if (!form.monitor.Active) throw new Exception("Raw Input registration failed");
        form.monitor.Watch(0,null,form.engine.Hints);
        log.Add("PASS  Windows accepted shared game controller input registration");
        form.engine.Devices=[];
        form.UpdateState();
        if (form.engine.Selected!=null || form.test.Enabled || form.sample.Enabled)
            throw new Exception("Disconnect did not clear selection");
        log.Add("PASS  disconnect clears target and disables manual test");
        form.Close();
    }
    void EditGames()
    {
        using var dialog=new Form { Text="Game list", BackColor=Bg,ForeColor=Ink,Font=Font,
            ClientSize=new(570,380),StartPosition=FormStartPosition.CenterParent,
            FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false };
        LabelAt(dialog,"Additional games",18,12,535,32,15,Ink,true);
        LabelAt(dialog,"Steam and Epic games are detected automatically. Add missed games here.\nCheck a box to include that game in PlayStation PC only, too.",18,48,535,50,10,Muted);
        var list=new CheckedListBox { Bounds=new(20,109,530,191),CheckOnClick=true,
            BackColor=PanelColor,ForeColor=Ink,HorizontalScrollbar=true,BorderStyle=BorderStyle.None,
            IntegralHeight=false,AccessibleName="Game paths. Checked games are included in PlayStation PC only." };
        dialog.Controls.Add(list);
        foreach (var game in engine.Rules.Extra) list.Items.Add(game.Exe,game.PlayStation);
        var add=ActionAt(dialog,"Add game...",20,320,132,39,false);
        var remove=ActionAt(dialog,"Remove",162,320,110,39,false);
        var cancel=ActionAt(dialog,"Cancel",309,320,108,39,false);
        var save=ActionAt(dialog,"Save",427,320,123,39,true);
        cancel.DialogResult=DialogResult.Cancel;
        save.DialogResult=DialogResult.OK;
        dialog.CancelButton=cancel;
        dialog.AcceptButton=save;
        add.Click+=(_,_)=>{
            using var picker=new OpenFileDialog { Title="Choose the game executable, not its launcher",
                Filter="Game executable (*.exe)|*.exe",Multiselect=true,CheckFileExists=true };
            if (picker.ShowDialog(dialog)!=DialogResult.OK) return;
            foreach (string file in picker.FileNames)
            {
                if (!GameSelection.Candidate(file))
                {
                    MessageBox.Show(dialog,"Choose a local game executable. Launchers and browser apps are excluded.","Game list");
                    continue;
                }
                if (!list.Items.Cast<string>().Contains(file,StringComparer.OrdinalIgnoreCase))
                    list.Items.Add(file,engine.Rules.Scope==GameScope.PlayStation);
            }
        };
        remove.Click+=(_,_)=>{ if (list.SelectedIndex>=0) list.Items.RemoveAt(list.SelectedIndex); };
        if (dialog.ShowDialog(this)!=DialogResult.OK) return;
        engine.Rules=engine.Rules with { Extra=list.Items.Cast<string>()
            .Select((s,i)=>new AddedGame(s,list.GetItemChecked(i))).ToArray() };
        SaveSettings();
    }
    void RestoreSettings()
    {
        string[] saved=[];
        bool migrated=false;
        try
        {
            if (File.Exists(prefs)) saved=File.ReadAllLines(prefs);
            else
            {
                var old=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RiftPulse");
                var prior=Path.Combine(old,"preferences-1.1.txt");
                if (File.Exists(prior)) saved=File.ReadAllLines(prior);
                else
                {
                    prior=Path.Combine(old,"preferences.txt");
                    if (File.Exists(prior)) { saved=File.ReadAllLines(prior); migrated=true; }
                }
            }
        }
        catch (Exception) { }
        int Read(int index,int fallback,int min,int max) =>
            index<saved.Length && int.TryParse(saved[index],out int n) ? Math.Clamp(n,min,max) : fallback;
        mode.SelectedIndex=migrated ? 0 : Array.IndexOf(modes,Read(0,3,0,4));
        strength.Set(Read(1,40,0,100));
        sensitivity.Set(Read(2,100,25,300));
        if (saved.Length>3) preferred=saved[3];
        clicks.Checked=saved.Length>4 && saved[4]=="1";
        engine.Rules=ReadRules(saved);
        scope.SelectedIndex=(int)engine.Rules.Scope;
    }
    internal static GameRules ReadRules(string[] settings)
    {
        if (settings.Length<6 || !int.TryParse(settings[5],out int value) || value is <0 or >2)
            return GameRules.Default;
        return new((GameScope)value,settings.Skip(6)
            .Where(x=>x.Length>2 && x[1]=='|' && x[0] is '0' or '1' && GameSelection.Candidate(x[2..]))
            .Select(x=>new AddedGame(x[2..],x[0]=='1')).ToArray());
    }
    internal static IEnumerable<string> RuleLines(GameRules rules) =>
        rules.Extra.Select(x=>(x.PlayStation?"1|":"0|")+x.Exe).Prepend(((int)rules.Scope).ToString());
    void SaveSettings()
    {
        if (preview) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(prefs)!);
            string[] values=[engine.Profile.ToString(),engine.Strength.ToString(),engine.Sensitivity.ToString(),preferred,clicks.Checked?"1":"0"];
            File.WriteAllLines(prefs,values.Concat(RuleLines(engine.Rules)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this,"Windows could not save your game list and settings.",Text);
        }
    }
    void UpdateState()
    {
        var found=engine.Devices;
        if (!ReferenceEquals(found,known))
        {
            if (!found.SequenceEqual(known))
            {
                busy=true;
                engine.CancelTest();
                devices.Items.Clear();
                foreach (var d in found) devices.Items.Add(d);
                if (found.Count==0) devices.Items.Add("No controller detected");
                devices.Enabled=found.Count>0;
                devices.SelectedIndex=Math.Max(0,found.FindIndex(x=>x.Label==preferred));
                var selected=devices.SelectedItem as Endpoint;
                if (engine.Bridge!=null && engine.Selected!=null && engine.Selected!=selected)
                    engine.ToggleBridge();
                engine.Selected=selected;
                test.Enabled=sample.Enabled=engine.Selected!=null && engine.Strength>0;
                busy=false;
            }
            known=found;
        }
        var bridge=engine.Bridge;
        bool normal=bridge==null;
        scope.Enabled=mode.Enabled=clicks.Enabled=sensitivity.Enabled=normal;
        devices.Enabled=normal && found.Count>0;
        bridgeButton.Text=normal ? "DualSense beta…" : "Return to audio";
        bool wantInput=engine.Selected!=null && (!normal || engine.Enabled && (engine.Profile==3 || clicks.Checked));
        bool inGame=wantInput && InputMonitor.Foreground(engine.GamePid);
        monitor.Watch(Handle,inGame?engine.Selected?.Path:null,engine.Hints);
        status.Text=engine.Strength==0 ? "Raise grip strength to feel vibration" : engine.Device;
        if (bridge!=null)
        {
            source.Text=!bridge.Connected ? bridge.Status : Controller.SonyHid ?
                "DualSense detected  •  Select it in FFXIV" : "VIIPER linked  •  Waiting for Windows USB/IP";
            info.Text="This session    •    Haptic audio "+(bridge.SawHaptics?"received":"—")+
                "    /    Rumble "+(bridge.SawRumble?"received":"—");
            linked.Text=bridge.SawInput ? "Steam Controller input received" :
                engine.GamePid==0 ? "Waiting for FFXIV" : !inGame ? "Focus FFXIV for controller input" : "Waiting for controller input";
        }
        else
        {
            info.Text=audioTip;
            source.Text=engine.Game==engine.Rules.Waiting && engine.LastGame.Length>0 && engine.Rules.Scope!=GameScope.Ffxiv ?
                "Waiting for game focus • Last: "+engine.LastGame : engine.Game;
            linked.Text=!engine.Enabled ? "Paused" : !wantInput && engine.Selected!=null ? "Audio only" :
                engine.GamePid==0 ? "Waiting for game input" :
                !inGame ? "Focus the game for controller input" :
                engine.Hints.Recent(Environment.TickCount64) ? "Controller input linked" : "Audio only • waiting for input";
        }
        Signal input=engine.Input, output=engine.Output;
        level.Set(Environment.TickCount64-input.At < 120 && input.Level>.0001f ?
            (int)Math.Clamp(100+25*Math.Log10(input.Level),0,100) : 0);
        left.Set((int)(output.Left*100));
        right.Set((int)(output.Right*100));
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg==0x00ff && monitor?.Active==true) monitor.Read(m.LParam,engine.Hints,engine.Bridge);
        base.WndProc(ref m);
    }
    Panel Card(int y,int height)
    {
        var panel=new Panel{ BackColor=PanelColor, Bounds=new(24,y,496,height) };
        Controls.Add(panel);
        return panel;
    }
    static Label LabelAt(Control parent,string text,int x,int y,int w,int h,float size,Color color,bool bold=false)
    {
        var label=new Label { Text=text, Bounds=new(x,y,w,h), ForeColor=color, AutoEllipsis=true,
            TextAlign=ContentAlignment.MiddleLeft, Font=new("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular) };
        parent.Controls.Add(label);
        return label;
    }
    static ComboBox Choices(Control parent,int x,int y,int width)
    {
        var combo=new ComboBox { Bounds=new(x,y,width,29), FlatStyle=FlatStyle.Flat,
            DropDownStyle=ComboBoxStyle.DropDownList, BackColor=Color.FromArgb(44,59,80), ForeColor=Ink };
        parent.Controls.Add(combo);
        return combo;
    }
    static Button ActionAt(Control parent,string text,int x,int y,int width,int height,bool primary)
    {
        var button=new Button { Text=text, Bounds=new(x,y,width,height), FlatStyle=FlatStyle.Flat,
            BackColor=primary?Mint:PanelColor, ForeColor=primary?Bg:Ink, Cursor=Cursors.Hand,
            Font=new("Segoe UI",10,FontStyle.Bold), UseVisualStyleBackColor=false };
        button.FlatAppearance.BorderSize=0;
        parent.Controls.Add(button);
        return button;
    }
    sealed class Bar : Control
    {
        readonly int min, max;
        readonly bool interactive;
        int value=-1;
        public Action<int>? Change;
        public Bar(Control parent,int x,int y,int w,int h,Color color,int min=0,int max=100,string? label=null)
        {
            Bounds=new(x,y,w,h);
            DoubleBuffered=true;
            ForeColor=color;
            this.min=min; this.max=max;
            interactive=TabStop=label!=null;
            AccessibleName=label;
            AccessibleRole=interactive ? AccessibleRole.Slider : AccessibleRole.ProgressBar;
            if (interactive) Cursor=Cursors.Hand;
            parent.Controls.Add(this);
        }
        public void Set(int number)
        {
            number=Math.Clamp(number,min,max);
            if (value==number) return;
            value=number;
            Change?.Invoke(number);
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            int pad=interactive?Height/3:0, h=interactive?Height/5:Height;
            int width=Width-2*pad, pos=width*(Math.Max(min,value)-min)/(max-min);
            using var track=new SolidBrush(Color.FromArgb(56,74,97));
            using var fill=new SolidBrush(ForeColor);
            g.FillRectangle(track,pad,(Height-h)/2,width,h);
            g.FillRectangle(fill,pad,(Height-h)/2,pos,h);
            if (!interactive) return;
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.FillEllipse(fill,pos,Height/2-pad,pad*2,pad*2);
            if (Focused) ControlPaint.DrawFocusRectangle(g,ClientRectangle,Ink,PanelColor);
        }
        protected override void OnMouseDown(MouseEventArgs e) { if (interactive) { Focus(); OnMouseMove(e); } }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (interactive && e.Button==MouseButtons.Left)
                Set(min+(int)Math.Round((max-min)*(e.X-Height/3.0)/(Width-2*Height/3.0)));
        }
        protected override bool IsInputKey(Keys key) => interactive && key is Keys.Left or Keys.Right || base.IsInputKey(key);
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (interactive && e.KeyCode is Keys.Left or Keys.Right) Set(value+(e.KeyCode==Keys.Right?1:-1));
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    }
    public void SavePreview(string path)
    {
        Show();
        using var bmp = new Bitmap(Width,Height);
        DrawToBitmap(bmp,new(0,0,Width,Height));
        bmp.Save(path,System.Drawing.Imaging.ImageFormat.Png);
        Close();
    }
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        tick.Dispose();
        monitor.Watch(0,null,engine.Hints);
        engine.Dispose();
        SaveSettings();
        base.OnFormClosed(e);
    }
}
