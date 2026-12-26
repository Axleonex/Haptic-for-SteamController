using System.Diagnostics;
using System.Globalization;

namespace HapticForSteamController;

enum LaunchMode { Steam, Direct, SteamShortcut, Custom }

sealed record FfxivLauncher(LaunchMode Mode=LaunchMode.Steam,string SteamId="",string CustomExe="")
{
    public const string OfficialId="39210";
    public string Name=>Mode switch {
        LaunchMode.Direct=>"XIVLauncher",
        LaunchMode.SteamShortcut=>"XIVLauncher via Steam",
        LaunchMode.Custom=>"Custom launcher",
        _=>"Steam"
    };

    public static string Detect(string local)
    {
        if (!Path.IsPathFullyQualified(local)) return "";
        string root=Path.Combine(local,"XIVLauncher");
        foreach (string folder in new[]{root,Path.Combine(root,"current")})
        {
            string path=Path.Combine(folder,"XIVLauncher.exe");
            if (LocalFile(path,".exe")) return path;
        }
        return "";
    }

    static bool LocalFile(string file,string extension)
    {
        if (file.Length<4 || !char.IsAsciiLetter(file[0]) || file[1]!=':' || file[2]!='\\' ||
            file.AsSpan(2).Contains(':') || !file.EndsWith(extension,StringComparison.OrdinalIgnoreCase) ||
            file.Any(char.IsControl) || file.Contains('"')) return false;
        return new DriveInfo(file[..3]).DriveType is (DriveType.Fixed or DriveType.Removable) && File.Exists(file);
    }

    static bool ValidId(string value)=>ulong.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out var id)
        && id!=0 && id.ToString(CultureInfo.InvariantCulture)==value;

    // Read only the numeric Steam game ID. Never execute a shortcut, its arguments or its icon.
    public static string ReadShortcut(string file)
    {
        if (!LocalFile(file,".url") || new FileInfo(file).Length>65536) return "";
        bool section=false;
        const string prefix="URL=steam://rungameid/";
        string id="";
        foreach (var line in File.ReadLines(file))
        {
            string text=line.Trim();
            if (text.StartsWith('[')) section=text.Equals("[InternetShortcut]",StringComparison.OrdinalIgnoreCase);
            if (!section || !text.StartsWith("URL=",StringComparison.OrdinalIgnoreCase)) continue;
            if (id!="" || !text.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)) return "";
            id=text[prefix.Length..].TrimEnd('/');
            if (!ValidId(id)) return "";
        }
        return id;
    }

    public string[] Lines()=>["ffxivLauncher="+Mode,"steamShortcut="+SteamId,"customLauncher="+CustomExe];
    public static FfxivLauncher Restore(string[] saved)
    {
        string Read(string key)=>saved.FirstOrDefault(x=>x.StartsWith(key,StringComparison.Ordinal))?[key.Length..] ?? "";
        var mode=Read("ffxivLauncher=") switch {
            "Direct"=>LaunchMode.Direct,"SteamShortcut"=>LaunchMode.SteamShortcut,
            "Custom"=>LaunchMode.Custom,_=>LaunchMode.Steam
        };
        string id=Read("steamShortcut=");
        return new(mode,ValidId(id)?id:"",Read("customLauncher="));
    }

    public ProcessStartInfo? Resolve(string local)
    {
        if (Mode is LaunchMode.Steam or LaunchMode.SteamShortcut)
        {
            string id=Mode==LaunchMode.Steam ? OfficialId : SteamId;
            if (!ValidId(id)) return null;
            return new("steam://rungameid/"+id) { UseShellExecute=true };
        }
        string file=Mode==LaunchMode.Direct ? Detect(local) : CustomExe;
        if (!LocalFile(file,".exe") || string.Equals(file,Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))
            return null;
        return new(file) { UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(file)! };
    }
}

sealed partial class Dashboard
{
    FfxivLauncher launcher=new();
    readonly Button launcherButton;
    readonly Label launcherName;
    static string LocalApps=>Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    void ShowLauncher(Form owner)
    {
        using var dialog=new LauncherWindow(launcher);
        if (dialog.ShowDialog(owner)!=DialogResult.OK) return;
        launcher=dialog.Choice;
        launcherName.Text=launcher.Name;
        SaveSettings();
    }

    void PlayFfxiv(Form owner)
    {
        try
        {
            if (Engine.GameId()!=0) { MessageBox.Show(owner,"FFXIV is already running.",Text); return; }
            var start=launcher.Resolve(LocalApps);
            if (start==null)
            {
                MessageBox.Show(owner,"The saved launcher is unavailable. Choose a launcher and click Play FFXIV again.",Text);
                ShowLauncher(owner);
                return;
            }
            using var process=Process.Start(start);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageBox.Show(owner,$"Could not open {launcher.Name}. Check Launcher or start FFXIV manually. Haptic will detect the game.",Text);
        }
    }

    sealed class LauncherWindow : Form
    {
        public FfxivLauncher Choice {get; private set;}
        readonly ComboBox select;
        readonly Label help,status;
        readonly Button browse,save;
        readonly TextBox target;
        readonly string local;

        public LauncherWindow(FfxivLauncher choice,string? folder=null)
        {
            local=folder ?? LocalApps;
            Choice=choice;
            Text="FFXIV launcher";
            BackColor=Bg;
            ForeColor=Ink;
            Font=new("Segoe UI",10);
            ClientSize=new(550,445);
            AutoScaleDimensions=new(96,96);
            AutoScaleMode=AutoScaleMode.Dpi;
            FormBorderStyle=FormBorderStyle.FixedDialog;
            StartPosition=FormStartPosition.CenterParent;
            MinimizeBox=MaximizeBox=false;
            LabelAt(this,"FFXIV launcher",21,14,500,40,17,Ink,true);
            LabelAt(this,"Choose what opens when you click Play FFXIV.",24,55,505,29,10,Muted);
            select=Choices(this,24,100,501);
            select.AccessibleName="Preferred launcher";
            select.Items.AddRange(["Steam","XIVLauncher","XIVLauncher via Steam","Custom"]);
            help=LabelAt(this,"",24,143,502,80,10,Ink);
            help.TextAlign=ContentAlignment.TopLeft;
            target=new TextBox { Bounds=new(24,231,355,30),ReadOnly=true,BackColor=PanelColor,
                ForeColor=Ink,AccessibleName="Launch target",BorderStyle=BorderStyle.FixedSingle };
            Controls.Add(target);
            browse=ActionAt(this,"Browse…",390,225,135,38,false);
            browse.Click+=(_,_)=>Pick();
            status=LabelAt(this,"",24,268,502,47,9.5f,Mint);
            LabelAt(this,"Haptic leaves Steam Input and trackpad bindings alone. For the DualSense beta, connect the bridge before starting FFXIV.",24,318,503,52,9.5f,Muted);
            var cancel=ActionAt(this,"Cancel",237,384,138,41,false);
            cancel.DialogResult=DialogResult.Cancel;
            save=ActionAt(this,"Save",387,384,138,41,true);
            save.DialogResult=DialogResult.OK;
            CancelButton=cancel;
            AcceptButton=save;
            select.SelectedIndexChanged+=(_,_)=>{
                Choice=Choice with {Mode=(LaunchMode)select.SelectedIndex};
                RefreshChoice();
            };
            select.SelectedIndex=(int)choice.Mode;
        }

        void RefreshChoice()
        {
            bool via=Choice.Mode==LaunchMode.SteamShortcut;
            bool custom=Choice.Mode==LaunchMode.Custom;
            help.Text=Choice.Mode switch {
                LaunchMode.Direct=>"Open XIVLauncher directly. Haptic checks its standard Windows folders. If you installed it elsewhere, choose Custom. Steam account holders should sign in to Steam first.",
                LaunchMode.SteamShortcut=>"Use your separate XIVLauncher entry in Steam. In the Steam Library, right-click that entry and choose Manage → Add desktop shortcut. Then click Browse and select its .url file.",
                LaunchMode.Custom=>"Choose a trusted launcher application (.exe) on this PC. Haptic opens it directly, without extra arguments. For a Steam shortcut, choose XIVLauncher via Steam instead.",
                _=>"Open Final Fantasy XIV from your Steam Library. Choose this if your FFXIV launch options already start XIVLauncher. For a separate Steam entry, choose XIVLauncher via Steam."
            };
            var start=Choice.Resolve(local);
            target.Text=start?.FileName ?? (via ? "No Steam shortcut selected" : custom ?
                (Choice.CustomExe.Length>0 ? Choice.CustomExe : "No launcher selected") : "XIVLauncher not found");
            target.SelectionStart=target.TextLength;
            target.ScrollToCaret();
            browse.Visible=via || custom;
            save.Enabled=start!=null;
            status.ForeColor=save.Enabled ? Mint : Color.FromArgb(255,203,116);
            status.Text=Choice.Mode switch {
                LaunchMode.Direct=>save.Enabled?"XIVLauncher detected.":"Could not find XIVLauncher. Choose Custom to browse for it.",
                LaunchMode.SteamShortcut when Choice.SteamId==FfxivLauncher.OfficialId=>"This is the regular Steam FFXIV entry. Check its launch options if you expect XIVLauncher.",
                LaunchMode.SteamShortcut=>save.Enabled?"Click Save to remember this Steam ID. You can then remove the desktop shortcut.":"Choose the .url shortcut that opens XIVLauncher in Steam.",
                LaunchMode.Custom=>save.Enabled?"Check the selected file before saving.":"Choose an existing local launcher .exe.",
                _=>FfxivLauncher.Detect(local)!="" ? "XIVLauncher detected. Choose it above for direct launch." :
                    "Default Steam entry. Haptic keeps your launch options."
            };
        }

        internal static void Check(List<string> log)
        {
            void Verify(bool pass,string name)
            {
                if (!pass) throw new Exception(name);
                log.Add("PASS  "+name);
            }
            var temp=Directory.CreateTempSubdirectory("HapticLauncher-");
            string path=Path.Combine(temp.FullName,"XIVLauncher");
            string current=Path.Combine(path,"current");
            string rootExe=Path.Combine(path,"XIVLauncher.exe");
            string nested=Path.Combine(current,"XIVLauncher.exe");
            string custom=Path.Combine(temp.FullName,"My launcher = test.exe");
            string shortcut=Path.Combine(temp.FullName,"Game.url");
            try
            {
                var steam=FfxivLauncher.Restore(["trackpads=Left","rearGain=135"]);
                Verify(steam.Resolve(temp.FullName) is {FileName:"steam://rungameid/39210",UseShellExecute:true},
                    "old settings use the original Steam entry");
                Verify(FfxivLauncher.Restore(["ffxivLauncher=invalid"])==steam,"unknown launcher setting uses Steam");
                var direct=new FfxivLauncher(LaunchMode.Direct);
                Verify(direct.Resolve(temp.FullName)==null,"missing direct launcher never silently starts Steam");
                using var picker=new LauncherWindow(direct,temp.FullName);
                Verify(!picker.save.Enabled,"missing direct launcher explains how to browse");
                Directory.CreateDirectory(current);
                File.WriteAllBytes(nested,[]);
                Verify(direct.Resolve(temp.FullName)?.FileName==nested,"detect XIVLauncher current folder");
                File.WriteAllBytes(rootExe,[]);
                var launch=direct.Resolve(temp.FullName);
                Verify(launch?.FileName==rootExe && !launch.UseShellExecute && launch.WorkingDirectory==path,
                    "prefer the XIVLauncher root executable over current");
                picker.RefreshChoice();
                Verify(picker.save.Enabled && picker.target.Text==rootExe,"resolved launcher appears in the picker");
                File.WriteAllBytes(custom,[]);
                var other=new FfxivLauncher(LaunchMode.Custom,CustomExe:custom);
                Verify(other.Resolve(temp.FullName) is {UseShellExecute:false,Arguments:""} start &&
                    start.FileName==custom && start.WorkingDirectory==temp.FullName,"custom launcher keeps spaces and uses its own folder");
                foreach (string invalid in new[]{@"\\server\app.exe","relative.exe",custom+" --args",shortcut,Environment.ProcessPath!})
                    Verify((other with {CustomExe=invalid}).Resolve(temp.FullName)==null,"reject unsafe or missing launcher target");
                File.Delete(custom);
                Verify(other.Resolve(temp.FullName)==null,"deleted launcher requires a new selection");

                const string id="16000000000002097152";
                const string header="[InternetShortcut]\r\nURL=";
                const string prefix="steam://rungameid/";
                File.WriteAllText(shortcut,header+prefix+id+"\r\nIconIndex=0");
                var via=new FfxivLauncher(LaunchMode.SteamShortcut,FfxivLauncher.ReadShortcut(shortcut));
                Verify(via.SteamId==id,"import unsigned 64-bit non-Steam shortcut ID");
                File.WriteAllText(shortcut,header+prefix+id+"/",System.Text.Encoding.Unicode);
                Verify(FfxivLauncher.ReadShortcut(shortcut)==id,"read Unicode Steam shortcuts");
                foreach (string invalid in new[]{"https://example.com",prefix+"0",prefix+"123?arg",prefix+"-4",
                    prefix+"1/arg",prefix+"18446744073709551616",prefix+"123\r\nURL="+prefix+"124"})
                {
                    File.WriteAllText(shortcut,header+invalid);
                    Verify(FfxivLauncher.ReadShortcut(shortcut)=="","reject invalid Steam target "+invalid.ReplaceLineEndings(" "));
                }
                File.Delete(shortcut);
                Verify(via.Resolve(temp.FullName) is {UseShellExecute:true,Arguments:""} viaStart && viaStart.FileName==prefix+id,
                    "launch through the Steam ID even after shortcut removal");
                Verify(FfxivLauncher.Restore(["ffxivLauncher=SteamShortcut","steamShortcut=bad"]).Resolve(temp.FullName)==null,
                    "tampered Steam ID cannot launch");
                foreach (var choice in new[]{steam,direct,via,other})
                {
                    string[] settings=["trackpads=Split","rearGain=75","1|C:\\Games\\Example.exe",..choice.Lines()];
                    var tuning=new Tuning();
                    tuning.Restore(settings);
                    Verify(FfxivLauncher.Restore(settings)==choice && tuning.RearGain==75 &&
                        PadPair.Preference(settings)==PadRoute.Split,"remember "+choice.Name+" independently of tuning and trackpads");
                }
                picker.select.SelectedIndex=(int)LaunchMode.SteamShortcut;
                Verify(!picker.save.Enabled && picker.Choice.Mode==LaunchMode.SteamShortcut,"Steam shortcut mode requires a selection");
                picker.select.SelectedIndex=(int)LaunchMode.Steam;
                Verify(picker.save.Enabled && picker.Choice.Mode==LaunchMode.Steam,"switch back to Steam without a file");
            }
            finally
            {
                foreach (var file in new[]{custom,shortcut,rootExe,nested}) File.Delete(file);
                if (Directory.Exists(current)) Directory.Delete(current);
                if (Directory.Exists(path)) Directory.Delete(path);
                temp.Delete();
            }
        }

        void Pick()
        {
            bool via=Choice.Mode==LaunchMode.SteamShortcut;
            using var file=new OpenFileDialog { DereferenceLinks=false,CheckFileExists=true,
                Title=via ? "Select the Steam shortcut for XIVLauncher" : "Select a trusted launcher",
                Filter=via ? "Steam desktop shortcut (*.url)|*.url" : "Launcher (*.exe)|*.exe" };
            if (via) file.InitialDirectory=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (file.ShowDialog(this)!=DialogResult.OK) return;
            try
            {
                Choice=via ? Choice with {SteamId=FfxivLauncher.ReadShortcut(file.FileName)} :
                    Choice with {CustomExe=file.FileName};
                RefreshChoice();
                if (via && !save.Enabled)
                    status.Text="No Steam game ID found. Create a desktop shortcut from the Steam Library and select that .url file.";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this,"Could not read this file. Select an accessible local file.",Text);
            }
        }
    }
}
