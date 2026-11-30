using System.Runtime.InteropServices;

namespace Bbl.JumpListProbe;

// Private interface signatures cross-checked against JumpListManager
// (0x5bfa, MIT) and Open-Shell JumpLists.cpp. This process is deliberately
// isolated from the BBL taskbar and calls only read methods on real IDs.
internal static class Program
{
    private static readonly Guid AutoClass = new("F0AE1542-F497-484B-A175-A20DB09144BA");
    private static readonly Guid CustomClass = new("77F10CF0-3DB5-4966-B520-B7C54FD35ED6");
    private static readonly Guid ArrayId = new("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9");
    private static readonly Guid CollectionId = new("5632B1A4-E38A-400A-928A-D4CD63230295");
    private static readonly Guid UnknownId = new("00000000-0000-0000-C000-000000000046");

    [STAThread]
    public static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess) return 2;
        try
        {
            if (args.Length == 1 && args[0] == "--self-test")
            {
                SelfTest();
                return 0;
            }
            if (args.Length != 2 || args[0] != "--app-id" || args[1].Length is < 1 or > 1024) return 2;
            Probe(args[1]);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"JUMPLIST_PROBE_FAILED {ex.GetType().Name} 0x{ex.HResult:X8}");
            return 1;
        }
    }

    private static object Create(Guid clsid) =>
        Activator.CreateInstance(Type.GetTypeFromCLSID(clsid, true)!)!;
    private static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
    private static void Release(object? o)
    {
        if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o);
    }

    private static uint Count(object? array)
    {
        if (array is not IObjectArray a) throw new InvalidOperationException("No object array");
        Check(a.GetCount(out uint count));
        if (count > 4096) throw new InvalidOperationException("Unreasonable destination count");
        return count;
    }

    private static (uint Custom, uint Tasks, uint Known) ReadCustom(string appId)
    {
        object? instance = null;
        uint custom=0, tasks=0, known=0;
        try
        {
            instance = Create(CustomClass);
            var list = (IPrivateCustom)instance;
            Check(list.SetApplicationID(appId));
            Check(list.GetCategoryCount(out uint categories));
            if (categories > 128) throw new InvalidOperationException("Unreasonable category count");
            for (uint i=0; i<categories; i++)
            {
                Check(list.GetCategory(i, 0, out var category));
                if (category.Type == 1) { known++; continue; }
                if (category.Type != 0 && category.Type != 2) continue;
                object? items = null;
                try
                {
                    var iid = CollectionId;
                    Check(list.EnumerateCategoryDestinations(i, ref iid, out items));
                    uint count = Count(items);
                    if (category.Type == 0) custom += count; else tasks += count;
                }
                finally { Release(items); }
            }
            return (custom,tasks,known);
        }
        finally { Release(instance); }
    }

    private static uint ReadAutomatic(string appId, uint category)
    {
        object? instance = null, items = null;
        try
        {
            instance = Create(AutoClass);
            var list = (IPrivateAutomatic)instance;
            Check(list.Initialize(appId, null, null));
            Check(list.HasList(out bool has));
            if (!has) return 0;
            var iid = ArrayId;
            Check(list.GetList(category, 100, 0, ref iid, out items));
            return Count(items);
        }
        finally { Release(items); Release(instance); }
    }

    private static void Probe(string appId)
    {
        // Counts only: no titles, filenames, arguments, or clipboard contents
        // leave the local machine or appear in runner logs.
        var custom = ReadCustom(appId);
        Console.WriteLine($"Custom destinations: {custom.Custom}; Tasks: {custom.Tasks}; Known categories: {custom.Known}");
        Console.WriteLine($"Pinned: {ReadAutomatic(appId,0)}; Recent: {ReadAutomatic(appId,1)}; Frequent: {ReadAutomatic(appId,2)}");
    }

    private static void SelfTest()
    {
        // Use a unique synthetic identity and a harmless shell link. Never
        // modify Explorer's list, another app's list, or taskbar pin state.
        string id = "BBL.JumpListProbe." + Guid.NewGuid().ToString("N");
        object? dest = null, collection = null, link = null, removed = null;
        bool started=false, committed=false;
        try
        {
            dest = Create(CustomClass);
            var writer=(IPublicCustom)dest;
            Check(writer.SetAppID(id));
            var iid=ArrayId;
            Check(writer.BeginList(out _, ref iid, out removed));
            started=true;
            link=Create(new Guid("00021401-0000-0000-C000-000000000046"));
            Check(((IShellLinkW)link).SetPath(System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")));
            var store=(IPropertyStore)link;
            var key=new PropertyKey { Format=new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9"), Id=2 };
            var value=new PropVariant { Type=31, Pointer=Marshal.StringToCoTaskMemUni("BBL synthetic task") };
            try { Check(store.SetValue(ref key,ref value)); Check(store.Commit()); }
            finally { Marshal.FreeCoTaskMem(value.Pointer); }
            collection=Create(new Guid("2D3468C1-36A7-43B6-AC24-D3F02FD9607A"));
            Check(((IObjectCollection)collection).AddObject(link));
            Check(writer.AddUserTasks((IObjectArray)collection));
            Check(writer.CommitList());
            committed=true;
            var counts=ReadCustom(id);
            if (counts.Tasks!=1) throw new InvalidOperationException("Synthetic task not returned by internal reader");
            Console.WriteLine("JUMPLIST_CUSTOM_TASK_ROUNDTRIP_OK");
            // Prove the read-only automatic interface can initialize and
            // distinguish a fresh identity without creating real history.
            if (ReadAutomatic(id,0)!=0) throw new InvalidOperationException("Unexpected synthetic pins");
            Console.WriteLine("JUMPLIST_AUTOMATIC_INTERFACE_OK");
        }
        finally
        {
            if (dest is IPublicCustom writer)
            {
                if(started && !committed) writer.AbortList();
                writer.DeleteList(id);
            }
            Release(removed); Release(collection); Release(link); Release(dest);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Category
    {
        public uint Type;
        public IntPtr NameOrKnown;
        public uint ItemCount, SeparatorCount;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid Format; public uint Id; }
    [StructLayout(LayoutKind.Explicit, Size=24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public IntPtr Pointer;
    }

    [ComImport, Guid("507101CD-F6AD-46C8-8E20-EEB9E6BAC47F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPrivateCustom
    {
        [PreserveSig] int SetMinItems(uint n);
        [PreserveSig] int SetApplicationID([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int GetSlotCount(out uint n);
        [PreserveSig] int GetCategoryCount(out uint n);
        [PreserveSig] int GetCategory(uint index, uint flags, out Category category);
        [PreserveSig] int DeleteCategory(uint index,int flags);
        [PreserveSig] int EnumerateCategoryDestinations(uint index,ref Guid iid,[MarshalAs(UnmanagedType.Interface)] out object array);
    }

    [ComImport, Guid("E9C5EF8D-FD41-4F72-BA87-EB03BAD5817C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPrivateAutomatic
    {
        [PreserveSig] int Initialize([MarshalAs(UnmanagedType.LPWStr)] string id,
            [MarshalAs(UnmanagedType.LPWStr)] string? path,[MarshalAs(UnmanagedType.LPWStr)] string? file);
        [PreserveSig] int HasList([MarshalAs(UnmanagedType.Bool)] out bool has);
        [PreserveSig] int GetList(uint type,int count,uint flags,ref Guid iid,[MarshalAs(UnmanagedType.Interface)] out object array);
    }

    [ComImport, Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IObjectArray
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index,ref Guid iid,[MarshalAs(UnmanagedType.Interface)] out object item);
    }
    [ComImport, Guid("5632B1A4-E38A-400A-928A-D4CD63230295"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IObjectCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index,ref Guid iid,[MarshalAs(UnmanagedType.Interface)] out object item);
        [PreserveSig] int AddObject([MarshalAs(UnmanagedType.IUnknown)] object item);
    }
    [ComImport, Guid("6332DEBF-87B5-4670-90C0-5E57B408A49E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPublicCustom
    {
        [PreserveSig] int SetAppID([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int BeginList(out uint slots,ref Guid iid,[MarshalAs(UnmanagedType.Interface)] out object removed);
        [PreserveSig] int AppendCategory([MarshalAs(UnmanagedType.LPWStr)] string name,IObjectArray items);
        [PreserveSig] int AppendKnownCategory(uint category);
        [PreserveSig] int AddUserTasks(IObjectArray items);
        [PreserveSig] int CommitList();
        [PreserveSig] int GetRemovedDestinations(ref Guid iid,[MarshalAs(UnmanagedType.Interface)] out object items);
        [PreserveSig] int DeleteList([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int AbortList();
    }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index,out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key,out PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key,ref PropVariant value);
        [PreserveSig] int Commit();
    }
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        [PreserveSig] int GetPath(IntPtr p,int n,IntPtr data,uint flags);
        [PreserveSig] int GetIDList(out IntPtr pidl);
        [PreserveSig] int SetIDList(IntPtr pidl);
        [PreserveSig] int GetDescription(IntPtr p,int n);
        [PreserveSig] int SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
        [PreserveSig] int GetWorkingDirectory(IntPtr p,int n);
        [PreserveSig] int SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
        [PreserveSig] int GetArguments(IntPtr p,int n);
        [PreserveSig] int SetArguments([MarshalAs(UnmanagedType.LPWStr)] string s);
        [PreserveSig] int GetHotkey(out short hotkey);
        [PreserveSig] int SetHotkey(short hotkey);
        [PreserveSig] int GetShowCmd(out int cmd);
        [PreserveSig] int SetShowCmd(int cmd);
        [PreserveSig] int GetIconLocation(IntPtr p,int n,out int index);
        [PreserveSig] int SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string s,int index);
        [PreserveSig] int SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string s,uint reserved);
        [PreserveSig] int Resolve(IntPtr hwnd,uint flags);
        [PreserveSig] int SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }
}
