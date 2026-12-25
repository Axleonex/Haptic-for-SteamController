using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace HapticForSteamController;

record Endpoint(string Path, string Label, int Size)
{
    public override string ToString() => Label;
}

// Only the 2026 controller vendor collection. No Steam Input settings, input
// reports, desktop mode, pairing or firmware commands are touched.
sealed class Controller : IDisposable
{
    readonly SafeFileHandle handle;
    readonly byte[] buffer;
    public readonly Endpoint Endpoint;
    bool active;

    // The offline check routes the same WriteFile calls to an anonymous pipe.
    internal Controller(Endpoint target, SafeFileHandle pipe)
    {
        Endpoint=target;
        buffer=new byte[target.Size];
        handle=pipe;
    }

    public Controller(Endpoint target)
    {
        Endpoint = target;
        buffer = new byte[target.Size];
        handle = Open(target.Path, 0x40000000, 3, 0, 3, 0, 0);
        if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        if (Inspect(handle, target.Path) is not { } device || device.Size != target.Size)
        {
            handle.Dispose();
            throw new IOException("Controller interface changed");
        }
    }

    public static bool SonyHid=>SonyPaths.Length>0;
    public static volatile string[] SonyPaths=[];
    internal static string[] HidPaths()
    {
        HidD_GetHidGuid(out var guid);
        if (CM_Get_Device_Interface_List_SizeW(out int length, ref guid, 0, 0) != 0)
            throw new IOException("HID device list unavailable");
        char[] list = new char[length];
        if (CM_Get_Device_Interface_ListW(ref guid, 0, list, length, 0) != 0)
            throw new IOException("Device list changed");
        return new string(list).Split('\0',StringSplitOptions.RemoveEmptyEntries);
    }
    public static List<Endpoint> Scan()
    {
        var result = new List<Endpoint>();
        List<string> sony=[];
        foreach (string path in HidPaths().OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            if (path.Contains("vid_054c&pid_0ce6",StringComparison.OrdinalIgnoreCase)) sony.Add(path);
            if (!path.Contains("28de", StringComparison.OrdinalIgnoreCase)) continue;
            using var h = Open(path, 0, 3, 0, 3, 0, 0);
            if (h.IsInvalid || Inspect(h, path) is not { } ep) continue;
            int slot = result.Count(x => x.Label.StartsWith(ep.Label, StringComparison.Ordinal)) + 1;
            result.Add(ep with { Label = $"{ep.Label}   /   {slot}" });
        }
        SonyPaths=sony.ToArray();
        return result.OrderBy(x => x.Label.StartsWith("USB") ? 0 : 1).ToList();
    }

    static Endpoint? Inspect(SafeFileHandle h, string path)
    {
        var attrs = new Attributes { Size = Marshal.SizeOf<Attributes>() };
        if (!HidD_GetAttributes(h, ref attrs) || attrs.Vendor != 0x28DE) return null;
        if (!HidD_GetPreparsedData(h, out var info)) return null;
        try
        {
            if (HidP_GetCaps(info, out Caps c) != 0x110000) return null;
            return Match(path,attrs.Vendor,attrs.Product,c.Page,c.Usage,c.Output);
        }
        finally { HidD_FreePreparsedData(info); }
    }

    internal static Endpoint? Match(string path, ushort vendor, ushort product, ushort page, ushort usage, ushort size)
    {
        if (vendor!=0x28de || page!=0xff00 || usage!=1 || size is < 10 or > 512) return null;
        var name = product switch {
            0x1302 => "USB cable", 0x1303 => "Bluetooth", 0x1304 => "Steam Puck",
            0x1305 => "Nereid receiver", _ => null
        };
        return name==null ? null : new(path,name,size);
    }

    // Valve Triton output report 0x80. Both intensity and gain stay at zero.
    internal static void Pack(byte[] packet, ushort left, ushort right)
    {
        Array.Clear(packet);
        packet[0] = 0x80;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4), left);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(7), right);
    }

    public void Set(ushort left, ushort right)
    {
        bool moving = left != 0 || right != 0;
        if (!moving && !active) return;
        Pack(buffer, left, right);
        if (!WriteFile(handle, buffer, buffer.Length, out int written, 0))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (written != buffer.Length) throw new IOException("Short HID write");
        active = moving;
    }
    public void Dispose()
    {
        try { if (!handle.IsClosed) Set(0, 0); }
        catch (Exception) { /* USB removal */ }
        finally { handle.Dispose(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Attributes { public int Size; public ushort Vendor, Product, Version; }
    [StructLayout(LayoutKind.Sequential, Size=64)]
    struct Caps { public ushort Usage, Page, Input, Output; }
    [DllImport("cfgmgr32.dll", ExactSpelling=true)]
    static extern int CM_Get_Device_Interface_List_SizeW(out int count, ref Guid g, nint id, int flags);
    [DllImport("cfgmgr32.dll", ExactSpelling=true, CharSet=CharSet.Unicode)]
    static extern int CM_Get_Device_Interface_ListW(ref Guid g, nint id, [Out] char[] paths, int size, int flags);
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(nint data, out Caps c);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)]
    static extern bool HidD_GetAttributes(SafeFileHandle h, ref Attributes a);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)]
    static extern bool HidD_GetPreparsedData(SafeFileHandle h, out nint data);
    [DllImport("hid.dll")] static extern byte HidD_FreePreparsedData(nint data);
    [DllImport("kernel32.dll", EntryPoint="CreateFileW", ExactSpelling=true, CharSet=CharSet.Unicode, SetLastError=true)]
    static extern SafeFileHandle Open(string path, uint access, int share, nint sa, int disposition, int flags, nint template);
    [DllImport("kernel32.dll", SetLastError=true)]
    static extern bool WriteFile(SafeFileHandle h, byte[] bytes, int count, out int written, nint overlap);
}
