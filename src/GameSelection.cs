using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace HapticForSteamController;

enum GameScope { Ffxiv, Any, PlayStation }
record AddedGame(string Exe,bool PlayStation);
record GameRules(GameScope Scope,AddedGame[] Extra)
{
    public static readonly GameRules Default=new(GameScope.Ffxiv,[]);
    public string Waiting => Scope switch {
        GameScope.Any=>"Focus a game or use Game list",
        GameScope.PlayStation=>"Focus a PlayStation PC game",
        _=>"Waiting for FFXIV to start"
    };
}
record GameTitle(string Name,bool PlayStation);

// No network lookup at runtime. Steam IDs from the PlayStation Publishing LLC
// game catalog. Match Steam by ID, Epic by normalized catalog title.
sealed class GameSelection
{
    static readonly Dictionary<int,string> sony=new()
    {
        [553850]="Helldivers 2", [2215430]="Ghost of Tsushima Director's Cut",
        [2651280]="Marvel's Spider-Man 2", [2322010]="God of War Ragnarök",
        [1817070]="Marvel's Spider-Man Remastered", [1888930]="The Last of Us Part I",
        [3280350]="Death Stranding 2 On the Beach", [1593500]="God of War",
        [2531310]="The Last of Us Part II Remastered", [2420110]="Horizon Forbidden West Complete Edition",
        [1817190]="Marvel's Spider-Man Miles Morales", [1259420]="Days Gone",
        [3787240]="Marvel Tōkon Fighting Souls", [1895880]="Ratchet & Clank Rift Apart",
        [1659420]="Uncharted Legacy of Thieves Collection", [2172010]="Until Dawn",
        [1151640]="Horizon Zero Dawn Complete Edition", [2561580]="Horizon Zero Dawn Remastered",
        [1599660]="Sackboy A Big Adventure", [1649240]="Returnal",
        [394510]="Helldivers Dive Harder Edition", [3378960]="Lost Soul Aside",
        [2428810]="LEGO Horizon Adventures", [2698870]="Midnight Murder Club",
        [417880]="Everybody's Gone to the Rapture", [4244910]="Horizon Hunters Gathering",
        [4810160]="DABA Land of Water Scar", [3355360]="4 LOOP", [3485810]="Kena Scars of Kosmora"
    };
    static string Key(string value) => new(value.Normalize(NormalizationForm.FormD)
        .Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    static readonly HashSet<string> epicNames=new(sony.Values.Select(Key));
    static readonly StringComparison Ignore=StringComparison.OrdinalIgnoreCase;
    static readonly HashSet<string> skip=new(StringComparer.OrdinalIgnoreCase) {
        "steam","steamwebhelper","gameoverlayui","epicgameslauncher","epicwebhelper",
        "discord","chrome","msedge","msedgewebview2","firefox","brave","opera","explorer",
        "applicationframehost","gamebar","ffxivboot","ffxivboot64","ffxivlauncher","ffxivlauncher64",
        "crs-handler","crashreportclient","unrealcefsubprocess","unitycrashhandler64",
        "easyanticheat","easyanticheat_eos","haptic for steamcontroller","riftpulse"
    };
    public static bool Candidate(string exe)
    {
        string stem=Path.GetFileNameWithoutExtension(exe);
        return Path.IsPathFullyQualified(exe) && !exe.StartsWith(@"\\") &&
            exe.EndsWith(".exe",Ignore) && !skip.Contains(stem) &&
            !stem.EndsWith("launcher",Ignore) && !stem.EndsWith("bootstrapper",Ignore);
    }
    readonly string epicFolder;
    string? lastExe;
    long refresh;
    GameTitle? cached;
    public GameSelection(string? epic=null)
    {
        epicFolder=epic ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic","EpicGamesLauncher","Data","Manifests");
    }

    [DllImport("kernel32.dll")] static extern SafeProcessHandle OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern bool QueryFullProcessImageNameW(SafeProcessHandle process,uint flags,StringBuilder path,ref int size);
    internal static string? Image(int pid)
    {
        if (pid<=0 || pid==Environment.ProcessId) return null;
        using var h=OpenProcess(0x1000,false,pid); // QUERY_LIMITED_INFORMATION
        if (h.IsInvalid) return null;
        int length=2048;
        var name=new StringBuilder(length);
        return QueryFullProcessImageNameW(h,0,name,ref length) ? name.ToString() : null;
    }
    public (int Pid,string Name) Find(GameRules rules)
    {
        if (rules.Scope==GameScope.Ffxiv) return (Engine.GameId(),"FFXIV");
        int pid=InputMonitor.ForegroundPid();
        if (Image(pid) is not string exe || Match(exe,rules) is not GameTitle title ||
            !InputMonitor.Foreground(pid)) return (0,"");
        return (pid,title.Name);
    }
    internal GameTitle? Match(string exe,GameRules rules)
    {
        if (!Candidate(exe)) return null;
        string stem=Path.GetFileNameWithoutExtension(exe);
        bool ffxiv=stem.Equals("ffxiv_dx11",Ignore) || stem.Equals("ffxiv",Ignore);
        if (rules.Scope==GameScope.Ffxiv) return ffxiv ? new("FFXIV",false) : null;
        var extra=rules.Extra.FirstOrDefault(g=>g.Exe.Equals(exe,Ignore));
        if (extra!=null && (rules.Scope==GameScope.Any || extra.PlayStation))
            return new(stem,extra.PlayStation);
        if (ffxiv) return rules.Scope==GameScope.Any ? new("FFXIV",false) : null;
        if (!exe.Equals(lastExe,Ignore) || Environment.TickCount64>=refresh)
        {
            lastExe=exe;
            refresh=Environment.TickCount64+30000;
            cached=null;
            try { cached=Steam(exe) ?? Epic(exe); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) {}
        }
        return rules.Scope==GameScope.Any || cached?.PlayStation==true ? cached : null;
    }
    static GameTitle? Steam(string exe)
    {
        const string marker=@"\steamapps\common\";
        int start=exe.IndexOf(marker,Ignore);
        if (start<0) return null;
        string relative=exe[(start+marker.Length)..];
        int end=relative.IndexOf('\\');
        if (end<1) return null;
        string folder=relative[..end];
        string root=Path.Combine(exe[..start],"steamapps");
        foreach (var file in Directory.EnumerateFiles(root,"appmanifest_*.acf"))
        {
            if (!int.TryParse(Path.GetFileNameWithoutExtension(file).AsSpan(12),out int id) ||
                id is 228980 or 250820 or 431960 or 1173510 or 1494460) continue;
            try
            {
                string? name=null,dir=null;
                foreach (var line in File.ReadLines(file).Take(60))
                {
                    var fields=line.Split('"');
                    if (fields.Length<5) continue;
                    if (fields[1]=="name") name=fields[3];
                    if (fields[1]=="installdir") dir=fields[3];
                    if (dir!=null && name!=null) break;
                }
                if (folder.Equals(dir,Ignore)) return new(name??folder,sony.ContainsKey(id));
            }
            catch (Exception e) when(e is IOException or UnauthorizedAccessException) {}
        }
        return null;
    }
    GameTitle? Epic(string exe)
    {
        if (!Directory.Exists(epicFolder)) return null;
        foreach (string file in Directory.EnumerateFiles(epicFolder,"*.item"))
        {
            try
            {
                using var data=JsonDocument.Parse(File.ReadAllBytes(file));
                var item=data.RootElement;
                if (!item.TryGetProperty("bIsApplication",out var app) || app.ValueKind!=JsonValueKind.True ||
                    (item.TryGetProperty("bIsIncompleteInstall",out var partial) && partial.ValueKind==JsonValueKind.True) ||
                    !item.TryGetProperty("InstallLocation",out var directory) ||
                    !item.TryGetProperty("DisplayName",out var title) ||
                    directory.GetString() is not string dir || title.GetString() is not string name ||
                    !Path.IsPathFullyQualified(dir)) continue;
                dir=Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
                if (dir.Length>3 && exe.StartsWith(dir+@"\",Ignore))
                    return new(name,epicNames.Contains(Key(name)));
            }
            catch (Exception e) when(e is JsonException or IOException or UnauthorizedAccessException
                or InvalidOperationException or ArgumentException) {}
        }
        return null;
    }
}
