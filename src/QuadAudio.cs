using System.Runtime.InteropServices;
using System.Text;
using System.Diagnostics;

namespace HapticForSteamController;

enum PlaybackState { Missing, Disabled, Unknown, WrongLayout, Muted, RearSilent, LevelsUnknown, Quad }
record Playback(string Text,PlaybackState State=PlaybackState.Missing);

// On-demand, read-only Windows playback diagnostics. Never select by friendly
// name or change the user's default device, speaker layout or channel levels.
static class QuadAudio
{
    [StructLayout(LayoutKind.Sequential)]
    struct Key(Guid id,uint index) { public Guid Id=id; public uint Index=index; }

    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int CM_Get_Device_Interface_PropertyW(string path,ref Key key,out uint type,
        [Out] byte[] data,ref uint length,uint flags);
    [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int CM_Locate_DevNodeW(out uint node,string id,uint flags);
    [DllImport("cfgmgr32.dll",ExactSpelling=true)]
    static extern int CM_Get_DevNode_PropertyW(uint node,ref Key key,out uint type,
        out Guid value,ref uint length,uint flags);

    static Guid Container(string id)
    {
        var key=new Key(new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"),2);
        uint size=16;
        if (CM_Locate_DevNodeW(out uint node,id,0)==0 &&
            CM_Get_DevNode_PropertyW(node,ref key,out uint type,out Guid value,ref size,0)==0 &&
            type==13 && size==16 && value!=new Guid("00000000-0000-0000-ffff-ffffffffffff"))
            return value;
        return Guid.Empty;
    }

    static Guid HidContainer(string path)
    {
        var key=new Key(new Guid("78c34fc8-104a-4aca-9ea4-524d52996e57"),256);
        uint size=1024;
        var data=new byte[size];
        if (CM_Get_Device_Interface_PropertyW(path,ref key,out uint type,data,ref size,0)!=0 || type!=18)
            return Guid.Empty;
        return Container(Encoding.Unicode.GetString(data,0,(int)size).TrimEnd('\0'));
    }

    [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevices
    {
        void EnumAudioEndpoints(int flow,int mask,out IList list);
        void GetDefaultAudioEndpoint(int flow,int role,out IDevice device);
    }
    [ComImport,Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IList { void GetCount(out int count); void Item(int index,out IDevice device); }

    [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice
    {
        void Activate(ref Guid iid,int context,nint args,[MarshalAs(UnmanagedType.IUnknown)] out object obj);
        void OpenPropertyStore();
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        void GetState(out int state);
    }
    [ComImport,Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVolume
    {
        void Register(); void Unregister(); void GetChannelCount(out int count);
        void SetMaster(); void SetMasterScalar(); void GetMaster(); void GetMasterScalar(out float level);
        void SetChannel(); void SetChannelScalar(); void GetChannel();
        void GetChannelScalar(int channel,out float level);
        void SetMute(); void GetMute(out int mute);
    }
    [ComImport,Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IManager
    {
        void GetControl(); void GetVolume(); void GetSessionEnumerator(out ISessions sessions);
    }
    [ComImport,Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISessions
    {
        void GetCount(out int count);
        void GetSession(int index,[MarshalAs(UnmanagedType.IUnknown)] out object control);
    }
    [ComImport,Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISession
    {
        void GetState(out int state); void GetName(); void SetName(); void GetIcon(); void SetIcon();
        void GetGroup(); void SetGroup(); void Register(); void Unregister();
        void GetIdentifier(); void GetInstanceIdentifier(); void GetProcessId(out uint pid);
    }

    static string Use<T>(IDevice device,Func<T,string> read) where T:class
    {
        var iid=typeof(T).GUID;
        device.Activate(ref iid,23,0,out var instance);
        try { return read((T)instance); }
        finally { Marshal.ReleaseComObject(instance); }
    }

    internal static string Layout(int channels,uint mask,int rate)
    {
        string format=channels switch {
            2=>"Stereo • choose Quadraphonic if available",
            4 when mask==0x33=>"Quadraphonic • front L/R + rear L/R",
            4 when mask==0=>"4 channels • speaker positions unknown",
            _=>$"{channels} channels • check speaker map 0x{mask:X}"
        };
        return $"{format}  ({rate} Hz)";
    }
    static string Mix(GameAudio.IClient client,out bool quad)
    {
        client.GetMixFormat(out nint ptr);
        try
        {
            var wave=Marshal.PtrToStructure<GameAudio.WaveFormat>(ptr);
            uint mask=wave.Tag==0xfffe && wave.Extra>=22 ? (uint)Marshal.ReadInt32(ptr,20) : 0;
            quad=wave.Channels==4 && mask==0x33;
            return Layout(wave.Channels,mask,wave.Rate);
        }
        finally { Marshal.FreeCoTaskMem(ptr); }
    }
    static string Levels(IVolume volume,bool quad,out PlaybackState state)
    {
        state=PlaybackState.LevelsUnknown;
        volume.GetMute(out int mute);
        volume.GetMasterScalar(out float master);
        if (mute!=0 || master==0)
        {
            state=PlaybackState.Muted;
            return "Playback muted or master level at zero";
        }
        volume.GetChannelCount(out int count);
        if (!quad || count!=4) return $"Master {master:P0} • rear controls unavailable";
        volume.GetChannelScalar(2,out float l);
        volume.GetChannelScalar(3,out float r);
        state=l==0 || r==0 ? PlaybackState.RearSilent : PlaybackState.Quad;
        return $"Master {master:P0} • rear L {l:P0}   R {r:P0}"+(l==0 || r==0 ? " • check balance" : "");
    }

    static string Session(IManager manager,int pid)
    {
        manager.GetSessionEnumerator(out var sessions);
        try
        {
            sessions.GetCount(out int count);
            bool idle=false;
            for (int i=0;i<count;i++)
            {
                sessions.GetSession(i,out object raw);
                try
                {
                    var session=(ISession)raw;
                    session.GetProcessId(out uint owner);
                    if (owner!=pid) continue;
                    session.GetState(out int state);
                    if (state==1) return "FFXIV session active on this device";
                    if (state==0) idle=true;
                }
                finally { Marshal.ReleaseComObject(raw); }
            }
            return idle ? "FFXIV session idle" : "No FFXIV session visible here";
        }
        finally { Marshal.ReleaseComObject(sessions); }
    }

    static IDevices Devices() => (IDevices)Activator.CreateInstance(
        Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"),true)!)!;

    static string Read<T>(IDevice device,Func<T,string> read,string fallback) where T:class
    {
        try { return Use(device,read); }
        catch (COMException) { return fallback; }
    }

    static Playback Inspect(IDevice device,int pid)
    {
        device.GetState(out int state);
        if (state!=1) return state==2 ? new("Controller playback disabled • enable it in Sound",PlaybackState.Disabled) :
            new("Controller playback disconnected");
        bool quad=false;
        PlaybackState status=PlaybackState.LevelsUnknown;
        var mix=Read<GameAudio.IClient>(device,c=>Mix(c,out quad),"Mix format unavailable");
        var levels=Read<IVolume>(device,v=>Levels(v,quad,out status),"Volume unavailable");
        string session=pid==0 ? "Launch FFXIV to check its audio session" :
            Read<IManager>(device,m=>Session(m,pid),"FFXIV session check unavailable");
        return new(mix+"\r\n"+levels+"\r\n"+session,quad ? status : PlaybackState.WrongLayout);
    }

    internal static string Scan(int pid)=>InspectController(pid).Text;
    internal static Playback InspectController(int pid)=>Scan(pid,Controller.SonyPaths);
    static Playback Scan(int pid,string[] paths)
    {
        try
        {
            var ids=paths.Select(HidContainer).Where(id=>id!=Guid.Empty).Distinct().ToArray();
            if (ids.Length!=1) return new(paths.Length==0 ? "Waiting for a USB DualSense • connect the bridge first" :
                "No unique USB controller match • check playback manually");
            var devices=Devices();
            try
            {
                devices.EnumAudioEndpoints(0,15,out var list);
                try
                {
                    list.GetCount(out int count);
                    Playback? pending=null;
                    for (int i=0;i<count;i++)
                    {
                        list.Item(i,out var device);
                        try
                        {
                            device.GetId(out string id);
                            if (Container(@"SWD\MMDEVAPI\"+id)!=ids[0]) continue;
                            device.GetState(out int state);
                            if (state==1) return Inspect(device,pid);
                            pending=Inspect(device,pid);
                        }
                        finally { Marshal.ReleaseComObject(device); }
                    }
                    return pending ?? new Playback("No matching playback endpoint • check Windows Sound");
                }
                finally { Marshal.ReleaseComObject(list); }
            }
            finally { Marshal.ReleaseComObject(devices); }
        }
        catch (Exception) { return new("Windows audio check unavailable • check Sound manually",PlaybackState.Unknown); }
    }

    internal static string Remappers()
    {
        var names=new List<string>();
        foreach (string name in new[]{"DS4Windows","reWASD","reWASDEngine","reWASDService"})
        {
            var processes=Process.GetProcessesByName(name);
            foreach (var p in processes) p.Dispose();
            if (processes.Length>0) names.Add(name.StartsWith("reWASD")?"reWASD":name);
        }
        return names.Count==0 ? "DS4Windows and reWASD not detected by name" :
            "Possible remapper running • "+string.Join(", ",names.Distinct());
    }

    // Read-only check of the COM calls, even on PCs with no controller attached.
    internal static void CheckWindows(Action<bool,string> check)
    {
        var devices=Devices();
        try
        {
            check(Scan(0,[]).Text.StartsWith("Waiting"),"no controller cannot match an unrelated playback device");
            devices.GetDefaultAudioEndpoint(0,1,out var device);
            try
            {
                device.GetId(out string id);
                check(id.Length>0,"read default playback identity without modifying it");
                check(Use<GameAudio.IClient>(device,c=>Mix(c,out _)).Contains("Hz"),"read Windows playback mix format");
                check(Use<IVolume>(device,v=>Levels(v,false,out _)).Length>0,"read playback mute and master controls");
                check(Use<IManager>(device,m=>Session(m,Environment.ProcessId)).Contains("FFXIV"),
                    "enumerate endpoint sessions without opening playback");
                var peripherals=Controller.HidPaths().GroupBy(HidContainer).Where(g=>g.Key!=Guid.Empty);
                foreach (var group in peripherals)
                {
                    if (Scan(0,group.ToArray()).Text.Contains("Hz"))
                    {
                        check(true,"match a real Windows HID collection to playback by device container");
                        break;
                    }
                }
            }
            finally { Marshal.ReleaseComObject(device); }
        }
        finally { Marshal.ReleaseComObject(devices); }
    }
}
