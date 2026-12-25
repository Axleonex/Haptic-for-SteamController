using System.Runtime.InteropServices;

namespace HapticForSteamController;

sealed class Tuning
{
    public volatile int AudioGain=100, RearGain=100, AudioFloor, RearFloor;
    public volatile bool Clean;
    public bool Shortcuts;

    public void Restore(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            var parts=line.Split('=',2);
            if (parts.Length!=2 || !int.TryParse(parts[1],out int value)) continue;
            switch (parts[0])
            {
                case "audioFloor": AudioFloor=Math.Clamp(value,0,20); break;
                case "rearFloor": RearFloor=Math.Clamp(value,0,20); break;
                case "rearGain": RearGain=Math.Clamp(value,25,300); break;
                case "clean": Clean=value==1; break;
                case "shortcuts": Shortcuts=value==1; break;
            }
        }
    }
    public string[] Lines()=>[$"audioFloor={AudioFloor}",$"rearFloor={RearFloor}",
        $"rearGain={RearGain}","clean="+(Clean?1:0),"shortcuts="+(Shortcuts?1:0)];

    // Preserve the original quiet response. Above 50% drive, roll off smoothly
    // up to full scale at 100% PCM instead of clipping the top half of the range.
    internal static float Shape(float raw,float gain,float floor,bool rear)
    {
        if (raw<=floor) return 0;
        float x=raw*gain;
        if (!rear) return Math.Min(1,x);
        x*=2;
        if (x<=.5f) return x;
        float delta=x-.5f;
        return Math.Min(1,.5f+delta/(1+delta*(4f/3)));
    }

    static readonly Signal Silence=new();
    internal Signal Select(Signal sample,Signal motor,long now,bool clean)
    {
        // Choose the source first. A gated rear packet must not expose rumble.
        bool rear=sample.Level>0 && now-sample.At<32;
        if (!rear && (clean || motor.Level<=0 || now-motor.At>=250)) return Silence;
        Signal input=rear ? sample : motor;
        float gain=RearGain/100f, floor=RearFloor/100f;
        return new(Shape(input.Left,gain,floor,rear),Shape(input.Right,gain,floor,rear),
            input.Level,rear ? sample.At : now);
    }
}

// Reserve only the six advertised chords while the selected game has focus.
sealed class TuningKeys
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint hwnd,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint hwnd,int id);
    const int FirstId=0x5310, Count=6;
    nint window;
    int registered;
    public string Conflict {get;private set;}="";
    public void Watch(nint target)
    {
        if (target==window) return;
        Release();
        window=target;
        if (target==0) return;
        Conflict="";
        for (int i=0;i<Count;i++)
        {
            // Control + Shift, no auto-repeat.
            if (!RegisterHotKey(target,FirstId+i,0x4006,(uint)Keys.F5+(uint)i))
            {
                Conflict=$"Ctrl + Shift + F{i+5} is busy. Shortcuts are off.";
                Release();
                return;
            }
            registered++;
        }
    }
    void Release()
    {
        while (registered>0) UnregisterHotKey(window,FirstId+--registered);
    }
    public int Index(nint id)=>registered==Count && id>=FirstId && id<FirstId+Count ? (int)id-FirstId : -1;
}

sealed partial class Dashboard
{
    readonly TuningKeys keys=new();
    readonly Bar threshold;
    readonly CheckBox clean;
    readonly Label tuningStatus;
    bool showingBridge;

    void RefreshTuning(bool bridge)
    {
        showingBridge=bridge;
        var tune=engine.Tune;
        sensitivity.Set(bridge ? tune.RearGain : tune.AudioGain);
        threshold.Set(bridge ? tune.RearFloor : tune.AudioFloor);
        clicks.Visible=!bridge;
        clean.Visible=bridge;
    }
    void Adjust(int index,bool focused)
    {
        if (!focused || !engine.Enabled || !engine.Tune.Shortcuts || engine.Selected==null) return;
        int direction=index%2==0 ? -1 : 1;
        switch (index)
        {
            case 0 or 1: sensitivity.Step(direction*5); break;
            case 2 or 3: strength.Step(direction*5); break;
            case 4 or 5: threshold.Step(direction); break;
        }
    }
    void CheckTuning(List<string> log)
    {
        void Verify(bool result,string name)
        {
            if (!result) throw new Exception(name);
            log.Add("PASS  "+name);
        }
        var t=engine.Tune;
        sensitivity.Set(75);
        threshold.Set(3);
        strength.Set(40);
        RefreshTuning(true);
        sensitivity.Set(100);
        threshold.Set(0);
        t.Shortcuts=true;
        Adjust(1,true);
        Verify(t.RearGain==100,"paused shortcuts cannot adjust sensitivity");
        engine.Enabled=true;
        Adjust(1,false);
        Verify(t.RearGain==100,"unfocused shortcut ignored");
        t.Shortcuts=false;
        Adjust(1,true);
        Verify(t.RearGain==100,"disabled shortcut ignored");
        t.Shortcuts=true;
        foreach (int i in new[]{1,3,5}) Adjust(i,true);
        Verify(sensitivity.Enabled && t.RearGain==105 && engine.Strength==45 && t.RearFloor==1,
            "minimized dashboard handles all three increase shortcuts in bridge mode");
        foreach (int i in new[]{0,2,4}) Adjust(i,true);
        Verify(t.RearGain==100 && engine.Strength==40 && t.RearFloor==0,"all decrease shortcuts apply live");
        RefreshTuning(false);
        Adjust(0,true);
        Verify(t.AudioGain==70 && t.AudioFloor==3 && t.RearGain==100 && t.RearFloor==0,
            "switching to game audio restores independent sliders");
        engine.Enabled=false;
        t.Shortcuts=false;
    }
    void OpenTuning()
    {
        using var dialog=new Form { Text="Live tuning",BackColor=Bg,ForeColor=Ink,Font=Font,
            ClientSize=new(522,454),StartPosition=FormStartPosition.CenterParent,
            FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false };
        LabelAt(dialog,"Live tuning",20,12,460,42,17,Ink,true);
        LabelAt(dialog,"Sensitivity changes how strongly the app responds. Grip strength caps the output. Raise Noise floor to ignore quiet signals. Start at 0% so you can feel soft steps.",23,60,474,78,10,Ink);
        var enable=new CheckBox { Text="Enable shortcuts while the game has focus",Bounds=new(23,145,480,31),
            Checked=engine.Tune.Shortcuts,ForeColor=Mint };
        dialog.Controls.Add(enable);
        enable.CheckedChanged+=(_,_)=>engine.Tune.Shortcuts=enable.Checked;
        LabelAt(dialog,"Hold Ctrl + Shift and tap a key to decrease / increase",23,185,475,30,10,Ink,true);
        string[] actions=["Sensitivity     −5% / +5%","Grip strength     −5% / +5%","Noise floor     −1% / +1%"];
        for (int i=0;i<3;i++)
        {
            LabelAt(dialog,$"F{5+2*i}  /  F{6+2*i}",23,218+32*i,123,30,10,Blue,true);
            LabelAt(dialog,actions[i],151,218+32*i,345,30,10,Ink);
        }
        var tip=LabelAt(dialog,"",23,319,470,63,9.5f,Muted);
        void Hint()=>tip.Text=enable.Checked && keys.Conflict!="" ? keys.Conflict+" Free the shortcut and refocus the game." :
            "Clean signal in DualSense beta uses rear audio only. It skips fallback rumble and trigger taps. Sensitivity and noise floor are saved separately for each mode.";
        using var timer=new System.Windows.Forms.Timer { Interval=500 };
        timer.Tick+=(_,_)=>Hint();
        Hint();
        timer.Start();
        var reset=ActionAt(dialog,"Reset sliders",23,396,212,39,false);
        reset.Click+=(_,_)=>{
            strength.Set(40);
            sensitivity.Set(100);
            threshold.Set(0);
        };
        var done=ActionAt(dialog,"Done",360,396,138,39,true);
        done.DialogResult=DialogResult.OK;
        dialog.CancelButton=done;
        dialog.ShowDialog(this);
    }
}
