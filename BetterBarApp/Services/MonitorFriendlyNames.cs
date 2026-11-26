using System.Runtime.InteropServices;

namespace BetterBarApp.Services;

/// <summary>Read-only Windows display topology. Friendly names are presentation
/// only; existing assignments continue to use the original GDI source name.</summary>
internal static class MonitorFriendlyNames
{
    internal static Dictionary<string,string> Read()
    {
        var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            const uint active=2;
            for (int attempt=0;attempt<3;attempt++)
            {
                if (GetDisplayConfigBufferSizes(active,out uint pathCount,out uint modeCount)!=0 ||
                    pathCount==0 || pathCount>4096 || modeCount>8192) break;
                var paths=new PathInfo[pathCount];
                var modes=new ModeInfo[Math.Max(1u,modeCount)];
                int status=QueryDisplayConfig(active,ref pathCount,paths,ref modeCount,modes,IntPtr.Zero);
                if (status==122) continue; // topology changed; resize and retry
                if (status!=0) break;
                foreach (var path in paths.Take((int)pathCount))
                {
                    var source=new SourceName { Header=new Header { Type=1,Size=(uint)Marshal.SizeOf<SourceName>(),
                        Adapter=path.Source.Adapter,Id=path.Source.Id }, Name="" };
                    var target=new TargetName { Header=new Header { Type=2,Size=(uint)Marshal.SizeOf<TargetName>(),
                        Adapter=path.Target.Adapter,Id=path.Target.Id }, Friendly="", DevicePath="" };
                    if (GetSourceName(ref source)!=0 || GetTargetName(ref target)!=0 ||
                        string.IsNullOrWhiteSpace(source.Name)) continue;
                    string name=target.Friendly?.Trim()??"";
                    // A driver may expose only a hardware ID, not an EDID model name.
                    if (name.Length==0 && !string.IsNullOrWhiteSpace(target.DevicePath))
                    {
                        var parts=target.DevicePath.Split('#');
                        if (parts.Length>1) name=parts[1];
                    }
                    if (name.Length==0) continue;
                    if (result.TryGetValue(source.Name,out var previous))
                    {
                        if (!previous.Split(" / ").Contains(name,StringComparer.OrdinalIgnoreCase))
                            result[source.Name]=previous+" / "+name;
                    }
                    else result[source.Name]=name;
                }
                break;
            }
        }
        catch { /* fallback is the original display identifier */ }
        return result;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Luid { public uint Low; public int High; }
    [StructLayout(LayoutKind.Sequential)] private struct Header { public uint Type,Size; public Luid Adapter; public uint Id; }
    [StructLayout(LayoutKind.Sequential)] private struct SourceInfo { public Luid Adapter; public uint Id,Mode,Status; }
    [StructLayout(LayoutKind.Sequential)] private struct TargetInfo
    {
        public Luid Adapter;
        public uint Id,Mode,Technology,Rotation,Scaling,RefreshNumerator,RefreshDenominator,Scanline;
        public int Available;
        public uint Status;
    }
    [StructLayout(LayoutKind.Sequential)] private struct PathInfo { public SourceInfo Source; public TargetInfo Target; public uint Flags; }
    // Native union is 48 bytes; mode data is not consumed by this query.
    [StructLayout(LayoutKind.Explicit,Size=64)] private struct ModeInfo
    { [FieldOffset(0)] public uint Type; [FieldOffset(16)] public ulong Alignment; }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] private struct SourceName
    {
        public Header Header;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Name;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] private struct TargetName
    {
        public Header Header;
        public uint Flags,Technology;
        public ushort Manufacturer,Product;
        public uint Connector;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)] public string Friendly;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string DevicePath;
    }
    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags,out uint paths,out uint modes);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags,ref uint paths,[Out] PathInfo[] pathArray,
        ref uint modes,[Out] ModeInfo[] modeArray,IntPtr topology);
    [DllImport("user32.dll",EntryPoint="DisplayConfigGetDeviceInfo")] private static extern int GetSourceName(ref SourceName source);
    [DllImport("user32.dll",EntryPoint="DisplayConfigGetDeviceInfo")] private static extern int GetTargetName(ref TargetName target);
}
