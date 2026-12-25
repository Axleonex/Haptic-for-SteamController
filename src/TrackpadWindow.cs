namespace HapticForSteamController;

sealed partial class Dashboard
{
    TrackpadWindow? trackpadWindow;
    void OpenTrackpads(Form parent)
    {
        using var view=new TrackpadWindow(engine);
        trackpadWindow=view;
        try
        {
            if (view.ShowDialog(parent)!=DialogResult.OK) return;
            engine.Trackpads=view.Route;
            SaveSettings();
        }
        finally { trackpadWindow=null; UpdateState(); }
    }

    sealed class TrackpadWindow : Form
    {
        static readonly Color Warn=Color.FromArgb(255,212,122);
        readonly Engine engine;
        readonly ComboBox mode,side;
        readonly Label description,connection,warning,leftState,rightState;
        readonly Surface pad;
        readonly System.Windows.Forms.Timer timer=new(){Interval=33};
        readonly bool example;
        readonly bool remapper;
        internal Action<PadPair,long> Receive { get; }
        PadPair current;
        long received;
        Point previous;
        bool tracking,overlap;
        string? path;
        public PadRoute Route=>mode.SelectedIndex switch {
            1=>PadRoute.Split, 2=>side.SelectedIndex==0 ? PadRoute.Left : PadRoute.Right,
            _=>PadRoute.Steam };

        public TrackpadWindow(Engine engine,bool example=false)
        {
            this.engine=engine;
            Receive=OnReport;
            this.example=example;
            remapper=!example && QuadAudio.Remappers().StartsWith("Possible",StringComparison.Ordinal);
            Text="Haptic for SteamController   /   Trackpads";
            BackColor=Bg; ForeColor=Ink; Font=new Font("Segoe UI",10);
            AutoScaleDimensions=new(96,96); AutoScaleMode=AutoScaleMode.Dpi;
            FormBorderStyle=FormBorderStyle.FixedDialog;
            StartPosition=FormStartPosition.CenterParent; MaximizeBox=MinimizeBox=false;
            ClientSize=new(568,608);
            LabelAt(this,"Trackpads",24,12,260,44,18,Ink,true);
            LabelAt(this,"FFXIV   /   DUALSENSE BETA",284,20,260,28,9,Mint,true).TextAlign=ContentAlignment.MiddleRight;
            LabelAt(this,"Choose which pads also send touches to the virtual DualSense.",24,56,520,28,10,Muted);
            mode=Choices(this,24,96,252);
            mode.AccessibleName="Trackpad mode";
            mode.Items.AddRange(["Steam Input","Split DualSense Touchpad","Hybrid"]);
            side=Choices(this,292,96,252);
            side.AccessibleName="Pad sent to DualSense";
            side.Items.AddRange(["Left pad to DualSense","Right pad to DualSense"]);
            side.SelectedIndex=engine.Trackpads==PadRoute.Right?1:0;
            mode.SelectedIndex=engine.Trackpads switch {PadRoute.Steam=>0,PadRoute.Split=>1,_=>2};
            description=LabelAt(this,"",24,132,520,52,10,Ink);
            description.TextAlign=ContentAlignment.TopLeft;
            LabelAt(this,"TOUCH TEST",24,188,136,28,9,Blue,true);
            connection=LabelAt(this,"",160,188,384,28,9,Muted);
            connection.TextAlign=ContentAlignment.MiddleRight;
            pad=new Surface {Bounds=new(24,224,520,168),BackColor=PanelColor,AccessibleName="Physical pad touch positions"};
            Controls.Add(pad);
            leftState=LabelAt(this,"",24,396,256,32,10,Ink,true);
            rightState=LabelAt(this,"",288,396,256,32,10,Ink,true);
            leftState.TextAlign=rightState.TextAlign=ContentAlignment.MiddleCenter;
            LabelAt(this,"Touch both pads, then press each one. A ring marks a click.",24,432,520,28,10,Muted);
            warning=LabelAt(this,"",24,472,520,68,10,Warn);
            warning.TextAlign=ContentAlignment.TopLeft;
            var reset=ActionAt(this,"Use Steam Input",24,548,176,40,false);
            var cancel=ActionAt(this,"Cancel",296,548,104,40,false);
            var save=ActionAt(this,"Save",412,548,132,40,true);
            reset.Click+=(_,_)=>mode.SelectedIndex=0;
            cancel.DialogResult=DialogResult.Cancel; CancelButton=cancel;
            save.DialogResult=DialogResult.OK; AcceptButton=save;
            mode.SelectedIndexChanged+=(_,_)=>Configure();
            side.SelectedIndexChanged+=(_,_)=>Configure();
            Configure();
            timer.Tick+=(_,_)=>RefreshPads();
            Shown+=(_,_)=>{ if(!example) timer.Start(); };
            Deactivate+=(_,_)=>{current=default; received=0; tracking=false;};
        }

        void Configure()
        {
            tracking=overlap=false;
            side.Visible=mode.SelectedIndex==2;
            description.Text=Route switch {
                PadRoute.Steam=>"Steam handles both pads. Haptic sends no virtual touches. Your existing Steam layout stays in place.",
                PadRoute.Split=>"Each pad controls its own half. Both can touch at once. The DualSense has one shared click button.",
                PadRoute.Left=>"The left pad controls the left half of the DualSense. The right pad stays with Steam.",
                _=>"The right pad controls the right half of the DualSense. The left pad stays with Steam." };
            RefreshPads();
        }

        void OnReport(PadPair pads,long now)
        {
            current=pads;
            received=now;
        }

        internal static bool PossibleOverlap(PadPair routed,bool moved,bool pressed)=>
            ((routed.Left.Down || routed.Right.Down) && moved) ||
            ((routed.Left.Click || routed.Right.Click) && pressed);

        void RefreshPads()
        {
            var selected=engine.Selected?.Path;
            if(!example && (path!=selected || selected==null || Environment.TickCount64-received>=180))
            {
                current=default; received=0; tracking=false;
            }
            path=selected;
            var route=Route;
            var routed=current.Routed(route);
            if(!example && ContainsFocus && (routed.Left.Down || routed.Right.Down))
            {
                var point=MousePosition;
                bool moved=tracking && (Math.Abs(point.X-previous.X)>3 || Math.Abs(point.Y-previous.Y)>3);
                overlap|=PossibleOverlap(routed,moved,MouseButtons!=MouseButtons.None);
                previous=point; tracking=true;
            }
            else tracking=false;
            string State(PadPoint p)=>p.Click?"Pressed":p.Down?"Touching":"Idle";
            if (pad.Set(current,route))
            {
                leftState.Text="Left  ·  "+((route&PadRoute.Left)!=0?"DualSense":"Steam")+"  ·  "+State(current.Left);
                rightState.Text="Right  ·  "+((route&PadRoute.Right)!=0?"DualSense":"Steam")+"  ·  "+State(current.Right);
            }
            connection.Text=example?"Example input":selected==null?"Connect your Steam Controller":
                !ContainsFocus?"Focus this window to test":received==0?"Waiting for pad reports":"Live preview   ·   No game input";
            warning.ForeColor=route==PadRoute.Steam ? Muted : Warn;
            warning.Text=route==PadRoute.Steam ? "Save applies this choice to the FFXIV beta. Game audio mode always leaves both pads with Steam." :
                (overlap?"Mouse activity during a touch. ":remapper?"A remapping app is running. ":"Steam can still send the same action. ")+
                "To avoid double input, clear Steam bindings on the pad or pads sent to DualSense. Haptic leaves your Steam layout unchanged.";
        }

        internal static void Check(Engine engine,List<string> log)
        {
            engine.Trackpads=PadRoute.Steam;
            using var view=new TrackpadWindow(engine,true);
            void Require(bool value,string message)
            {
                if (!value) throw new Exception(message);
                log.Add("PASS  "+message);
            }
            Require(view.Route==PadRoute.Steam,"trackpad tester starts with Steam Input");
            view.mode.SelectedIndex=1;
            Require(view.Route==PadRoute.Split,"split mode routes both pads");
            view.mode.SelectedIndex=2;
            Require(view.Route==PadRoute.Left,"hybrid left only");
            view.side.SelectedIndex=1;
            Require(view.Route==PadRoute.Right && engine.Trackpads==PadRoute.Steam,
                "hybrid right preview leaves saved mode unchanged");
            var sample=new PadPair(new(true,true,100,150),default);
            Require(PossibleOverlap(sample,true,false) && PossibleOverlap(sample,false,true)
                && !PossibleOverlap(sample.Routed(PadRoute.Right),true,true),
                "flag mouse overlap only on the routed side");
        }
        internal void Preview(string file)
        {
            mode.SelectedIndex=1;
            Receive(new(new(true,false,348,380),new(true,true,574,662)),Environment.TickCount64);
            RefreshPads();
            Show();
            using var image=new Bitmap(Width,Height);
            DrawToBitmap(image,new(0,0,Width,Height));
            image.Save(file,System.Drawing.Imaging.ImageFormat.Png);
            Close();
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }

        sealed class Surface : Control
        {
            static readonly Color ToDualSense=Color.FromArgb(27,162,131),ToSteam=Color.FromArgb(84,134,222);
            PadPair pair;
            PadRoute route=(PadRoute)(-1);
            public Surface() { DoubleBuffered=true; ResizeRedraw=true; }
            public bool Set(PadPair value,PadRoute mode)
            {
                if (pair==value && route==mode) return false;
                bool relabel=mode!=route || pair.Left.Down!=value.Left.Down || pair.Right.Down!=value.Right.Down ||
                    pair.Left.Click!=value.Left.Click || pair.Right.Click!=value.Right.Click;
                pair=value; route=mode; Invalidate();
                return relabel;
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;
                g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                int w=Width/2,h=Height;
                float s=Width/520f;
                using var grid=new Pen(Color.FromArgb(53,72,96),s);
                using var line=new Pen(Muted,s){DashStyle=System.Drawing.Drawing2D.DashStyle.Dash};
                g.DrawLine(line,w,0,w,h);
                void Half(PadPoint p,PadRoute bit,int origin)
                {
                    bool virtualPad=(route&bit)!=0;
                    var color=virtualPad?ToDualSense:ToSteam;
                    for (int i=1;i<8;i++)
                        for (int j=1;j<5;j++) g.DrawEllipse(grid,origin+w*i/8,h*j/5,2*s,2*s);
                    if(!p.Down)
                    {
                        TextRenderer.DrawText(g,bit==PadRoute.Left?"Touch left pad":"Touch right pad",Font,
                            new Rectangle(origin,0,w,h),Muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                        return;
                    }
                    float r=19*s;
                    float x=origin+r+(w-2*r)*p.X/959f,y=r+(h-2*r)*p.Y/1079f;
                    using var fill=new SolidBrush(color);
                    using var glow=new SolidBrush(Color.FromArgb(40,color));
                    using var pen=new Pen(color,2.5f*s);
                    g.FillEllipse(glow,x-r,y-r,2*r,2*r);
                    g.FillEllipse(fill,x-6*s,y-6*s,12*s,12*s);
                    if(p.Click) g.DrawEllipse(pen,x-r+2*s,y-r+2*s,2*r-4*s,2*r-4*s);
                }
                Half(pair.Left,PadRoute.Left,0);
                Half(pair.Right,PadRoute.Right,w);
            }
        }
    }
}
