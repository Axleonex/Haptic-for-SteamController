using System.Diagnostics;

namespace RiftPulse;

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
        if (!first) { MessageBox.Show("RiftPulse is already running. Check your taskbar.", "RiftPulse"); return 0; }
        if (args is ["--preview", var path]) { using var preview = new Dashboard(true); preview.SavePreview(path); return 0; }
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
    readonly ComboBox devices, mode;
    readonly Label source, status, info, strengthValue, sensitivityValue;
    readonly Button test, pause, sample;
    readonly CheckBox clicks;
    readonly InputMonitor monitor=new();
    readonly Label linked;
    static readonly int[] modes=[3,4,0,1,2];
    readonly Bar level, left, right, strength, sensitivity;
    readonly string prefs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RiftPulse","preferences-1.1.txt");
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
        Text="RiftPulse 1.1  |  FFXIV";
        BackColor=Bg;
        ForeColor=Ink;
        ClientSize=new(544,675);
        AutoScaleDimensions=new(96,96);
        AutoScaleMode=AutoScaleMode.Dpi;
        FormBorderStyle=FormBorderStyle.FixedSingle;
        MaximizeBox=false;
        StartPosition=FormStartPosition.CenterScreen;
        Font=new Font("Segoe UI",10f);
        LabelAt(this,"RiftPulse",24,14,220,43,23,Ink,true);
        LabelAt(this,"FINAL FANTASY XIV    /    STEAM CONTROLLER",26,59,360,21,9,Mint,true);
        var setup=ActionAt(this,"Setup guide",390,25,130,38,false);
        setup.Click+=(_,_)=>MessageBox.Show(this,
            "1. Connect your Steam Controller by USB first. Keep Steam open with Steam Input enabled and a Gamepad layout. For a Puck, try each slot until you feel left then right.\n\n" +
            "2. Launch FFXIV. In Character Configuration, switch to Gamepad Mode for the cross hotbar. In System Configuration → Gamepad Settings, enable the gamepad and choose ✕○□△ + Touch Pad (Type 3) for PS5 icons. Apply and restart FFXIV.\n\n" +
            "3. Use Selective for short steps and impacts. Flight filters out lighter sounds. Switch back manually after landing. Lower music in FFXIV if beats trigger pulses.\n\n" +
            "4. While FFXIV is in focus, stick movement can help pick out softer taps. Optional trigger clicks pulse the matching grip during a pull. Audio-only fallback works if Steam hides controller input.\n\n" +
            "RiftPulse estimates the feel from sound. It cannot read terrain, reproduce the dedicated DualSense track or change trigger resistance.",
            "PlayStation-style controls",MessageBoxButtons.OK,MessageBoxIcon.Information);
        var connection=Card(96,181);
        LabelAt(connection,"01   /   GAME AUDIO",18,11,290,22,9,Blue,true);
        var play=ActionAt(connection,"Play via Steam",325,12,152,39,false);
        play.BackColor=Color.FromArgb(44,59,80);
        play.Click+=(_,_)=>{
            try
            {
                if (Engine.GameId()!=0) { MessageBox.Show(this,"FFXIV is already running.","RiftPulse"); return; }
                Process.Start(new ProcessStartInfo("steam://rungameid/39210") { UseShellExecute=true });
            }
            catch (Exception) { MessageBox.Show(this,"Open FFXIV from your usual launcher. RiftPulse will detect the game.","RiftPulse"); }
        };
        source=LabelAt(connection,"Waiting for a controller",18,34,302,24,10,Ink);
        level=new Bar(connection,19,63,457,6,Blue);
        LabelAt(connection,"02   /   CONTROLLER",18,80,300,21,9,Blue,true);
        devices=Choices(connection,18,107,294);
        devices.Items.Add("No controller detected");
        devices.SelectedIndex=0;
        devices.Enabled=false;
        devices.SelectedIndexChanged+=(_,_)=>{
            if (busy) return;
            engine.CancelTest();
            engine.Selected=devices.SelectedItem as Endpoint;
            preferred=engine.Selected?.Label ?? "";
        };
        test=ActionAt(connection,"Test grips",325,103,152,35,true);
        test.Enabled=false;
        test.Click+=(_,_)=>engine.Test();
        status=LabelAt(connection,"Connect the controller by USB or wake it on the Puck",18,143,460,26,9.5f,Muted);

        var tuning=Card(289,278);
        LabelAt(tuning,"03   /   RESPONSE",18,16,215,23,9,Blue,true);
        mode=Choices(tuning,251,14,226);
        mode.Items.AddRange(["Selective","Flight","Impacts only","Balanced","Immersive"]);
        info=LabelAt(tuning,"",18,51,460,26,9.5f,Muted);
        mode.SelectedIndexChanged+=(_,_)=>{
            if (mode.SelectedIndex<0) return;
            engine.Profile=modes[mode.SelectedIndex];
            info.Text=engine.Profile switch {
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
        linked=LabelAt(tuning,"Stick and trigger input waits for FFXIV",18,239,303,25,9,Muted);
        sample=ActionAt(tuning,"Try 4 effects",325,217,152,39,false);
        sample.BackColor=Color.FromArgb(44,59,80);
        sample.Enabled=false;
        sample.Click+=(_,_)=>engine.Preview();
        strength.Change=v=>{ engine.Strength=v; strengthValue.Text=v+"%"; test.Enabled=sample.Enabled=engine.Selected!=null && v>0; };
        pause=ActionAt(this,"Pause feedback",24,585,168,43,true);
        pause.Click+=(_,_)=>{
            engine.CancelTest();
            engine.Enabled=!engine.Enabled;
            pause.Text=engine.Enabled ? "Pause feedback" : "Resume feedback";
        };
        LabelAt(this,"Minimize to keep playing. Close to stop.",206,590,317,33,9.5f,Muted);
        LabelAt(this,"Game audio only    •    No microphone    •    No recording",24,637,496,23,9,Muted);
        RestoreSettings();
        tick.Tick+=(_,_)=>UpdateState();
        if (!preview || offline!=null) tick.Start();
        ResumeLayout();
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
    void RestoreSettings()
    {
        string[] saved=[];
        bool migrated=false;
        try
        {
            if (File.Exists(prefs)) saved=File.ReadAllLines(prefs);
            else
            {
                var prior=Path.Combine(Path.GetDirectoryName(prefs)!,"preferences.txt");
                if (File.Exists(prior)) { saved=File.ReadAllLines(prior); migrated=true; }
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
                engine.Selected=devices.SelectedItem as Endpoint;
                test.Enabled=sample.Enabled=engine.Selected!=null && engine.Strength>0;
                busy=false;
            }
            known=found;
        }
        bool wantInput=engine.Enabled && engine.Selected!=null && (engine.Profile==3 || clicks.Checked);
        bool inGame=wantInput && InputMonitor.Foreground(engine.GamePid);
        monitor.Watch(Handle,inGame?engine.Selected?.Path:null,engine.Hints);
        linked.Text=!engine.Enabled ? "Paused" : !wantInput && engine.Selected!=null ? "Audio only" :
            engine.GamePid==0 ? "Stick and trigger input waits for FFXIV" :
            !inGame ? "Switch to FFXIV for controller input" :
            engine.Hints.Recent(Environment.TickCount64) ? "Controller input linked" : "Audio only • waiting for input";
        status.Text=engine.Strength==0 ? "Raise grip strength to feel vibration" : engine.Device;
        source.Text=engine.Game;
        Signal input=engine.Input, output=engine.Output;
        level.Set(Environment.TickCount64-input.At < 120 && input.Level>.0001f ?
            (int)Math.Clamp(100+25*Math.Log10(input.Level),0,100) : 0);
        left.Set((int)(output.Left*100));
        right.Set((int)(output.Right*100));
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg==0x00ff && monitor?.Active==true) monitor.Read(m.LParam,engine.Hints);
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
        if (!preview)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(prefs)!);
                File.WriteAllLines(prefs,[engine.Profile.ToString(),engine.Strength.ToString(),engine.Sensitivity.ToString(),preferred,clicks.Checked?"1":"0"]);
            }
            catch (Exception) { /* Settings are optional on a read-only profile. */ }
        }
        base.OnFormClosed(e);
    }
}
