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
            engine.Mapping=view.Mapping;
            SaveSettings();
        }
        finally { trackpadWindow=null; UpdateState(); }
    }

    sealed class TrackpadWindow : Form
    {
        static readonly Color Warn=Color.FromArgb(255,212,122);
        readonly Engine engine;
        readonly ComboBox mode,side,gesture,switching,grip;
        readonly CheckBox sendLeft;
        RightPadRouter dpad;
        bool Directional=>mode.SelectedIndex==3;
        RightMode Direction=>!Directional ? RightMode.Off : gesture.SelectedIndex==1 ? RightMode.Swipe : RightMode.Hold;
        readonly Label description,connection,warning,leftState,rightState;
        readonly Label physical,virtualDevice,buttons,output,steamTip,lastPress;
        readonly CheckBox leftClick,rightClick;
        readonly Button touchOnly;
        uint lastButtons=uint.MaxValue;
        Endpoint? lastEndpoint;
        readonly Surface pad;
        static readonly Grip[] grips=[Grip.R4,Grip.R5,Grip.L4,Grip.L5];
        PadSwitch Gate=>Directional ? (PadSwitch)switching.SelectedIndex : PadSwitch.Always;
        public PadMapping Mapping=>new(Route,(leftClick.Checked?PadRoute.Left:0)|(rightClick.Checked?PadRoute.Right:0),
            Direction,Gate,Gate==PadSwitch.Always ? Grip.R4 : grips[grip.SelectedIndex]);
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
            3=>sendLeft.Checked ? PadRoute.Left : PadRoute.Steam,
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
            ClientSize=new(592,656);
            LabelAt(this,"Trackpads",24,10,300,42,18,Ink,true);
            var overlay=ActionAt(this,"Overlay test",414,14,154,36,false);
            overlay.Click+=(_,_)=>OverlayGuide();
            physical=LabelAt(this,"",24,58,270,24,9.5f,Muted);
            virtualDevice=LabelAt(this,"",296,58,272,24,9.5f,Muted);
            virtualDevice.TextAlign=ContentAlignment.MiddleRight;
            mode=Choices(this,24,96,266);
            mode.AccessibleName="Trackpad mode";
            mode.Items.AddRange(["Steam Input","Split DualSense Touchpad","Hybrid","Right pad as D-pad"]);
            side=Choices(this,302,96,266);
            side.AccessibleName="Pad sent to DualSense";
            side.Items.AddRange(["Left pad to DualSense","Right pad to DualSense"]);
            side.SelectedIndex=engine.Trackpads==PadRoute.Right?1:0;
            gesture=Choices(this,302,96,266);
            gesture.AccessibleName="Right pad gesture";
            gesture.Items.AddRange(["Touch and hold","Swipe once"]);
            gesture.SelectedIndex=engine.Mapping.Direction==RightMode.Swipe ? 1 : 0;
            mode.SelectedIndex=engine.Mapping.Direction!=RightMode.Off ? 3 :
                engine.Trackpads switch {PadRoute.Steam=>0,PadRoute.Split=>1,_=>2};
            description=LabelAt(this,"",24,130,544,48,10,Ink);
            switching=Choices(this,24,139,266);
            switching.AccessibleName="When to use the right D-pad";
            switching.Items.AddRange(["Always D-pad","Hold for D-pad","Tap to toggle","Hold for Steam"]);
            switching.SelectedIndex=(int)engine.Mapping.Switch;
            grip=Choices(this,302,139,266);
            grip.AccessibleName="Rear button for switching";
            grip.Items.AddRange(grips.Select(g=>"Rear button   ·   "+g).ToArray());
            grip.SelectedIndex=Array.IndexOf(grips,engine.Mapping.Button);
            CheckBox ClickBox(string text,int x,PadRoute bit)
            {
                var box=new CheckBox {Text=text,Bounds=new(x,182,172,32),ForeColor=Mint,
                    Checked=(engine.Mapping.Clicks&bit)!=0};
                Controls.Add(box);
                box.CheckedChanged+=(_,_)=>Configure();
                return box;
            }
            leftClick=ClickBox("Send left click",24,PadRoute.Left);
            rightClick=ClickBox("Send right click",205,PadRoute.Right);
            sendLeft=new CheckBox {Text="Left to DualSense",Bounds=new(205,182,210,32),
                ForeColor=Mint,Checked=(engine.Trackpads&PadRoute.Left)!=0};
            Controls.Add(sendLeft);
            sendLeft.CheckedChanged+=(_,_)=>{ if (Directional) Configure(); };
            touchOnly=ActionAt(this,"Touch Only",414,181,154,34,false);
            touchOnly.Click+=(_,_)=>DisableClicks();
            steamTip=LabelAt(this,"Haptic adds no touches or clicks. Use your Steam layout.",24,182,544,32,10,Mint);
            LabelAt(this,"PHYSICAL INPUT",24,228,164,24,9,Blue,true);
            connection=LabelAt(this,"",188,228,380,24,9,Muted);
            connection.TextAlign=ContentAlignment.MiddleRight;
            pad=new Surface {Bounds=new(24,258,544,132),BackColor=PanelColor,AccessibleName="Physical pad touch positions"};
            Controls.Add(pad);
            leftState=LabelAt(this,"",24,390,272,32,10,Ink,true);
            rightState=LabelAt(this,"",296,390,272,32,10,Ink,true);
            leftState.TextAlign=rightState.TextAlign=ContentAlignment.MiddleCenter;
            buttons=LabelAt(this,"",24,422,544,28,10,Muted);
            output=LabelAt(this,"",24,454,290,30,9.5f,Mint,true);
            lastPress=LabelAt(this,"",316,454,252,30,9.5f,Muted);
            lastPress.TextAlign=ContentAlignment.MiddleRight;
            warning=LabelAt(this,"",24,497,544,88,10,Warn);
            warning.TextAlign=ContentAlignment.TopLeft;
            var reset=ActionAt(this,"Use Steam Input",24,595,176,40,false);
            var cancel=ActionAt(this,"Cancel",320,595,104,40,false);
            var save=ActionAt(this,"Save",436,595,132,40,true);
            reset.Click+=(_,_)=>mode.SelectedIndex=0;
            cancel.DialogResult=DialogResult.Cancel; CancelButton=cancel;
            save.DialogResult=DialogResult.OK; AcceptButton=save;
            mode.SelectedIndexChanged+=(_,_)=>Configure();
            side.SelectedIndexChanged+=(_,_)=>Configure();
            gesture.SelectedIndexChanged+=(_,_)=>Configure();
            switching.SelectedIndexChanged+=(_,_)=>Configure();
            grip.SelectedIndexChanged+=(_,_)=>Configure();
            Configure();
            timer.Tick+=(_,_)=>RefreshPads();
            Shown+=(_,_)=>{ if(!example) timer.Start(); };
            Deactivate+=(_,_)=>{current=default; dpad.Suspend(); received=0; tracking=false; lastPress.Text="";};
        }

        void DisableClicks() => leftClick.Checked=rightClick.Checked=false;

        // An observation guide only. Haptic does not alter Steam settings or read game bindings.
        void OverlayGuide()
        {
            using var guide=new Form {Text="Steam Overlay comparison",BackColor=Bg,ForeColor=Ink,
                Font=Font,ClientSize=new(550,490),StartPosition=FormStartPosition.CenterParent,
                FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false};
            LabelAt(guide,"Compare Steam Overlay settings",22,14,509,42,16,Ink,true);
            LabelAt(guide,"1   Save your layout",24,67,500,28,10,Blue,true);
            LabelAt(guide,"Note the original Overlay setting. Keep Steam Input on for the Valve controller. Choose Use Steam Input and Save in Haptic. Keep the same connection and Steam Library entry for both runs.",24,96,500,78,10,Ink);
            LabelAt(guide,"2   Test with the Overlay on, then off",24,185,500,28,10,Blue,true);
            LabelAt(guide,"Exit FFXIV before each change. Open the Steam entry you launch, then Properties → General. Change only the Steam Overlay setting. Reopen the game. Try a swipe and a press on each pad. Note any Select action or double input.",24,213,500,98,10,Ink);
            LabelAt(guide,"3   Restore your settings",24,323,500,28,10,Blue,true);
            LabelAt(guide,"Restore the original Overlay setting and restart FFXIV. If Select still happens with both settings, check the Steam layout and FFXIV bindings. For virtual touches without clicks, try Split → Touch Only.",24,353,500,78,10,Ink);
            var done=ActionAt(guide,"Done",390,440,136,36,true);
            done.DialogResult=DialogResult.OK;
            guide.CancelButton=done;
            guide.ShowDialog(this);
        }

        void Configure()
        {
            dpad=default;
            tracking=overlap=false;
            lastPress.Text="";
            side.Visible=mode.SelectedIndex==2;
            if (!Directional) sendLeft.Checked=(Route&PadRoute.Left)!=0;
            sendLeft.Visible=gesture.Visible=Directional;
            description.Visible=!Directional;
            switching.Visible=grip.Visible=Directional;
            grip.Enabled=Gate!=PadSwitch.Always;
            steamTip.Visible=!Directional && Route==PadRoute.Steam;
            leftClick.Visible=(Route&PadRoute.Left)!=0;
            rightClick.Visible=(Route&PadRoute.Right)!=0;
            touchOnly.Visible=!Directional && Route!=PadRoute.Steam;
            touchOnly.BackColor=(Mapping.Clicks&Route)==0?Mint:PanelColor;
            touchOnly.ForeColor=(Mapping.Clicks&Route)==0?Bg:Ink;
            description.Text=Route switch {
                PadRoute.Steam=>"Keep your Steam mouse layout. If swipes act like Select, try Right pad as D-pad in the FFXIV beta.",
                PadRoute.Split=>"Each pad controls its own half. Choose which presses send the shared click. Touch Only turns both clicks off.",
                PadRoute.Left=>"The left pad controls the left half of the DualSense. The right pad stays with Steam.",
                _=>"The right pad controls the right half of the DualSense. The left pad stays with Steam." };
            RefreshPads();
        }

        void OnReport(PadPair pads,long now)
        {
            if (received!=0 && now-received>=120) dpad.Suspend();
            byte before=dpad.Read(now);
            var map=Mapping;
            bool wasActive=dpad.Active(map);
            dpad.Update(pads,map,now);
            byte after=dpad.Read(now);
            // Catch presses shorter than the preview's 33 ms refresh interval.
            bool left=pads.Left.Click && !current.Left.Click;
            bool right=pads.Right.Click && !current.Right.Click;
            if ((Directional || !(left || right)) && (pads.Buttons&0x40)!=0 && (current.Buttons&0x40)==0)
                lastPress.Text="Last: View / Select";
            else if (after!=0 && before!=after)
                lastPress.Text="Last: D-pad "+RightDpad.Name(after);
            else if (wasActive!=dpad.Active(map))
                lastPress.Text=dpad.Active(map) ? "Last: Switched to D-pad" : "Last: Switched to Steam";
            else if (left || (right && (!Directional || after==0)))
            {
                var forwarded=pads.Routed(Mapping);
                bool sent=(left && forwarded.Left.Click) || (right && forwarded.Right.Click);
                lastPress.Text="Last: "+(left && right?"Both":left?"Left":"Right")+(sent?" → click":" → no click");
            }
            current=pads;
            received=now;
        }

        internal static bool PossibleOverlap(PadPair routed,bool moved,bool pressed)=>
            ((routed.Left.Down || routed.Right.Down) && moved) ||
            ((routed.Left.Click || routed.Right.Click) && pressed);

        void RefreshPads()
        {
            var selected=engine.Selected?.Path;
            if (path!=selected) { lastPress.Text=""; dpad=default; }
            long now=Environment.TickCount64;
            if(!example && (path!=selected || selected==null || now-received>=120))
            {
                if (received!=0) dpad.Suspend();
                current=default; received=0; tracking=false;
            }
            path=selected;
            var route=Route;
            var map=Mapping;
            bool active=dpad.Active(map);
            var routed=current.Routed(map);
            var monitored=active && !dpad.WaitForLift ? routed with {Right=current.Right} : routed;
            if(!example && ContainsFocus && (monitored.Left.Down || monitored.Right.Down))
            {
                var point=MousePosition;
                bool moved=tracking && (Math.Abs(point.X-previous.X)>3 || Math.Abs(point.Y-previous.Y)>3);
                overlap|=PossibleOverlap(monitored,moved,MouseButtons!=MouseButtons.None);
                previous=point; tracking=true;
            }
            else tracking=false;
            string State(PadPoint p)=>p.Click?"Pressed":p.Down?"Touching":"Idle";
            if (pad.Set(current,route,active))
            {
                leftState.Text="Left  ·  "+((route&PadRoute.Left)!=0?"DualSense":"Steam")+"  ·  "+State(current.Left);
                rightState.Text="Right  ·  "+(active?"D-pad":(route&PadRoute.Right)!=0?"DualSense":"Steam")+"  ·  "+State(current.Right);
            }
            if (lastButtons!=current.Buttons)
            {
                lastButtons=current.Buttons;
                buttons.Text="Physical buttons   ·   "+PadPair.ButtonNames(current.Buttons);
            }
            output.Text=Directional ? ((current.Buttons&0x3c00)!=0 ? "Physical D-pad has priority" :
                !active ? "Right pad   ·   Steam layout" :
                Gate!=PadSwitch.Always && dpad.WaitForLift ? "Lift to start a new gesture" :
                "D-pad   ·   "+RightDpad.Name(dpad.Read(now))+(routed.Left.Click?"   +   Left click":"")) :
                (routed.Left.Click,routed.Right.Click) switch {
                (true,true)=>"Virtual click preview   ·   Both pads",
                (true,false)=>"Virtual click preview   ·   Left pad",
                (false,true)=>"Virtual click preview   ·   Right pad",
                _=>"Virtual click preview   ·   None" };
            var endpoint=engine.Selected;
            if (lastEndpoint!=endpoint || physical.Text.Length==0)
            {
                lastEndpoint=endpoint;
                physical.Text="Physical   ·   "+(example ? "USB cable   /   1" : endpoint?.Label ?? "No controller");
            }
            var bridge=engine.Bridge;
            virtualDevice.Text=example?"Virtual USB   ·   Wireless Controller":
                bridge==null?"Virtual USB   ·   Off":
                !bridge.Connected?"Virtual USB   ·   Not linked":
                !Controller.SonyHid?"Virtual USB   ·   Waiting for device":"Virtual USB   ·   Wireless Controller";
            connection.Text=example?"Example input  ·  Ring = physical press":selected==null?"Connect your Steam Controller":
                !ContainsFocus?"Focus this window to test":received==0?"Waiting for pad reports":"Live test  ·  Ring = physical press";
            warning.ForeColor=!Directional && route==PadRoute.Steam ? Muted : Warn;
            string action=Gate switch {
                PadSwitch.HoldDpad=>$"Hold {map.Button} for D-pad. Release for your Steam mouse or wheel.",
                PadSwitch.HoldSteam=>$"Hold {map.Button} for Steam mouse or wheel. Release for D-pad.",
                PadSwitch.Toggle=>$"Tap {map.Button} to switch. Starts on Steam. Preview is separate.",
                _=>Direction==RightMode.Hold ? "Touch an edge to hold. Center or lift to release." :
                    "Swipe for one tap. Lift between swipes." };
            warning.Text=Directional ?
                (overlap?"Mouse activity detected. ":"")+action+" "+
                (Gate==PadSwitch.Always ? "FFXIV beta only. For a mouse too, change Always D-pad. Clear competing right pad bindings in Steam." :
                "FFXIV beta only. Match this switch in Steam. Disable right pad actions only in the D-pad layer. Lift between modes.") :
                route==PadRoute.Steam ?
                "If a press acts like Select, check the Steam layout for the entry you launch. Try Overlay test to compare. Wireless Controller is a virtual device name, even when your physical pad uses USB." :
                (overlap?"Mouse activity detected. ":remapper?"A remapping app is running. ":"")+
                "Steam bindings can still fire. Check for duplicate actions. A ring shows a physical press even with Touch Only. Save applies this preview to the FFXIV beta. Game audio leaves both pads with Steam.";
        }

        internal static void Check(Engine engine,List<string> log)
        {
            engine.Mapping=new(PadRoute.Steam,PadRoute.Split);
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
            view.mode.SelectedIndex=1;
            view.rightClick.Checked=false;
            view.Receive(new(new(true,false,100,150),new(true,true,200,250)),Environment.TickCount64);
            view.RefreshPads();
            Require(view.rightState.Text.Contains("Pressed") && view.output.Text.EndsWith("None") &&
                view.buttons.Text.EndsWith("None"),"right press shown separately from virtual click and View");
            view.rightClick.Checked=true;
            Require(view.output.Text.EndsWith("Right pad"),"re-enable the right click in preview");
            view.DisableClicks();
            view.Receive(new(new(true,true,100,150),default,0x40),Environment.TickCount64);
            view.RefreshPads();
            Require(view.output.Text.EndsWith("None") && view.buttons.Text.Contains("View / Select") &&
                view.Mapping.Clicks==PadRoute.Steam,"Touch Only preserves the View button in diagnostics");
            view.Receive(default,Environment.TickCount64);
            view.RefreshPads();
            Require(view.lastPress.Text=="Last: Left → no click","brief blocked presses remain visible after release");
            view.Receive(new(default,default,0x40),Environment.TickCount64);
            view.Receive(default,Environment.TickCount64);
            Require(view.lastPress.Text=="Last: View / Select","brief standalone View press remains distinguishable");
            view.mode.SelectedIndex=3;
            Require(view.Mapping==new PadMapping(PadRoute.Left,PadRoute.Steam,RightMode.Hold),
                "switching from Split retains left touch and previous click setting");
            view.sendLeft.Checked=false;
            view.rightClick.Checked=true;
            long now=Environment.TickCount64;
            view.Receive(new(default,new(true,true,920,530)),now);
            view.RefreshPads();
            Require(view.output.Text.EndsWith("Right") && view.rightState.Text.Contains("D-pad") &&
                view.leftState.Text.Contains("Steam") && view.Mapping.Direction==RightMode.Hold,
                "right edge press previews D-pad Right while left stays with Steam");
            view.gesture.SelectedIndex=1;
            view.Receive(new(default,new(true,false,820,300)),now+1);
            view.Receive(new(default,new(true,true,520,300)),now+2);
            view.Receive(default,now+3);
            Require(view.lastPress.Text=="Last: D-pad Left" && view.Mapping.Direction==RightMode.Swipe,
                "brief right-pad swipe remains in preview after lift");
            view.Receive(new(default,new(true,true,580,300),0x40),now+4);
            Require(view.lastPress.Text=="Last: View / Select","physical View remains identifiable alongside a right pad press");
            view.switching.SelectedIndex=(int)PadSwitch.HoldDpad;
            view.grip.SelectedIndex=2;
            view.Receive(new(default,new(true,false,230,530)),now+5);
            view.RefreshPads();
            Require(view.output.Text.Contains("Steam layout") && view.rightState.Text.Contains("Steam") &&
                view.Mapping.Button==Grip.L4,"mixed preview starts on Steam with the selected button");
            view.Receive(new(default,new(true,false,920,530),(uint)Grip.L4),now+6);
            view.RefreshPads();
            Require(view.output.Text.StartsWith("Lift"),"switching during a drag prompts for a fresh gesture");
            view.Receive(new(default,default,(uint)Grip.L4),now+7);
            view.Receive(new(default,new(true,false,340,530),(uint)Grip.L4),now+8);
            view.Receive(new(default,new(true,false,870,530),(uint)Grip.L4),now+9);
            view.RefreshPads();
            Require(view.lastPress.Text=="Last: D-pad Right" && view.rightState.Text.Contains("D-pad"),
                "live preview captures a swipe while L4 is held");
            view.Receive(default,now+10);
            view.RefreshPads();
            Require(view.output.Text.Contains("Steam layout") && !view.rightState.Text.Contains("D-pad"),
                "releasing L4 restores the Steam side in preview");
            view.mode.SelectedIndex=0;
            Require(view.Mapping.Direction==RightMode.Off && view.Mapping.Touches==PadRoute.Steam,
                "Use Steam Input disables directional output");
            Require(engine.Mapping==new PadMapping(PadRoute.Steam,PadRoute.Split),"preview cannot alter active forwarding before Save");
            var sample=new PadPair(new(true,true,100,150),default);
            Require(PossibleOverlap(sample,true,false) && PossibleOverlap(sample,false,true)
                && !PossibleOverlap(sample.Routed(PadRoute.Right),true,true),
                "flag mouse overlap only on the routed side");
        }
        internal void Preview(string file,bool directional=false,bool mixed=false)
        {
            mode.SelectedIndex=directional?3:1;
            leftClick.Checked=true;
            rightClick.Checked=false;
            if (mixed)
            {
                switching.SelectedIndex=(int)PadSwitch.HoldDpad;
                gesture.SelectedIndex=1;
                Receive(new(default,new(true,false,480,540),(uint)Grip.R4),Environment.TickCount64);
            }
            Receive(directional ? new(default,new(true,true,695,540),mixed?(uint)Grip.R4:0) :
                new(new(true,false,348,380),new(true,true,574,662)),Environment.TickCount64);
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
            bool directional;
            PadRoute route=(PadRoute)(-1);
            public Surface() { DoubleBuffered=true; ResizeRedraw=true; }
            public bool Set(PadPair value,PadRoute mode,bool dpad)
            {
                if (pair==value && route==mode && directional==dpad) return false;
                bool relabel=directional!=dpad || mode!=route || pair.Left.Down!=value.Left.Down || pair.Right.Down!=value.Right.Down ||
                    pair.Left.Click!=value.Left.Click || pair.Right.Click!=value.Right.Click;
                directional=dpad; pair=value; route=mode; Invalidate();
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
                    bool arrows=directional && bit==PadRoute.Right;
                    bool virtualPad=arrows || (route&bit)!=0;
                    var color=virtualPad?ToDualSense:ToSteam;
                    for (int i=1;i<8;i++)
                        for (int j=1;j<5;j++) g.DrawEllipse(grid,origin+w*i/8,h*j/5,2*s,2*s);
                    if (arrows)
                    {
                        void Arrow(string text,int cx,int cy)=>TextRenderer.DrawText(g,text,Font,
                            new Rectangle(origin+cx-15,cy-14,30,28),Muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                        Arrow("▲",w/2,h/6); Arrow("▼",w/2,5*h/6);
                        Arrow("◀",w/6,h/2); Arrow("▶",5*w/6,h/2);
                        if (!p.Down) return;
                    }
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
