using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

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
            if (args.Length == 2 && args[0] == "--menu-shortcut")
            {
                ServeMenu(ResolveShortcut(args[1]));
                return 0;
            }
            if (args.Length == 3 && args[0] == "--menu-window" &&
                long.TryParse(args[1], out long hwnd) && uint.TryParse(args[2],out uint pid))
            {
                if (hwnd == 0 || pid == 0 || GetWindowThreadProcessId(new IntPtr(hwnd),out uint actual)==0 || actual!=pid) return 2;
                var id=ResolveWindow(new IntPtr(hwnd));
                if (GetWindowThreadProcessId(new IntPtr(hwnd),out actual)==0 || actual!=pid) return 2;
                ServeMenu(id);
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

    // AppResolver 2 is the modern shell's own shortcut/HWND identity resolver.
    // Source ABI cross-check: System Informer appresolverp.h and Windows shell.
    private static readonly Guid ResolverClass = new("660B90C8-73A9-4B58-8CAE-355B7F55341B");
    private static readonly Guid ShellItemId = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");
    private static string ResolveShortcut(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.Length>32767 ||
            !File.Exists(path) || !(Path.GetExtension(path).Equals(".lnk",StringComparison.OrdinalIgnoreCase) ||
            Path.GetExtension(path).Equals(".exe",StringComparison.OrdinalIgnoreCase))) throw new ArgumentException();
        object? resolver=null;
        IntPtr ptr=IntPtr.Zero,item=IntPtr.Zero;
        try
        {
            resolver=Create(ResolverClass);
            var iid=ShellItemId;
            // Native resolver requires the IShellItem interface pointer,
            // not an RCW marshalled back as its canonical IUnknown.
            Check(SHCreateItemFromParsingName(path,IntPtr.Zero,ref iid,out item));
            Check(((IResolver)resolver).GetAppIDForShortcut(item,out ptr));
            return ReadId(ptr);
        }
        finally { Marshal.FreeCoTaskMem(ptr); if(item!=IntPtr.Zero) Marshal.Release(item); Release(resolver); }
    }
    private static string ResolveWindow(IntPtr hwnd)
    {
        object? resolver=null;
        IntPtr ptr=IntPtr.Zero;
        try
        {
            resolver=Create(ResolverClass);
            Check(((IResolver)resolver).GetAppIDForWindow(hwnd,out ptr,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero));
            return ReadId(ptr);
        }
        finally { Marshal.FreeCoTaskMem(ptr); Release(resolver); }
    }
    private static string ReadId(IntPtr ptr)
    {
        var id=Marshal.PtrToStringUni(ptr);
        if (string.IsNullOrWhiteSpace(id) || id.Length>1024) throw new InvalidOperationException("Missing shell identity");
        return id;
    }
    private sealed record MenuEntry(int Index,string Group,string Label);
    private sealed record Destination(MenuEntry Entry,object Item,string Key);
    private static string? Name(IShellItem item,uint mode)
    {
        IntPtr p=IntPtr.Zero;
        try { return item.GetDisplayName(mode,out p)>=0?Marshal.PtrToStringUni(p):null; }
        finally { Marshal.FreeCoTaskMem(p); }
    }
    private static string? PropertyText(object item,Guid format,uint id)
    {
        if(item is not IPropertyStore store) return null;
        var key=new PropertyKey { Format=format,Id=id };
        PropVariant value=default;
        try
        {
            return store.GetValue(ref key,out value)>=0 && value.Type==31
                ? Marshal.PtrToStringUni(value.Pointer):null;
        }
        finally { PropVariantClear(ref value); }
    }
    private static string Localized(string value)
    {
        if(!value.StartsWith("@",StringComparison.Ordinal)) return value;
        var buf=new StringBuilder(1024);
        return SHLoadIndirectString(value,buf,(uint)buf.Capacity,IntPtr.Zero)>=0?buf.ToString():value;
    }
    private static (string? Label,string? Key) Describe(object item)
    {
        if(item is IShellItem si)
            return (Name(si,0),Name(si,0x80028000));
        if(item is not IShellLinkW link) return (null,null);
        // Read the original title and target. The COM object itself is retained
        // for invocation; we never reconstruct a command from the display text.
        string? label=PropertyText(item,new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9"),2);
        IntPtr pidl=IntPtr.Zero, p=IntPtr.Zero;
        string? target=null;
        try
        {
            if(link.GetIDList(out pidl)>=0 && pidl!=IntPtr.Zero)
            {
                if(string.IsNullOrWhiteSpace(label) && SHGetNameFromIDList(pidl,0,out p)>=0)
                    label=Marshal.PtrToStringUni(p);
                Marshal.FreeCoTaskMem(p);p=IntPtr.Zero;
                if(SHGetNameFromIDList(pidl,0x80028000,out p)>=0) target=Marshal.PtrToStringUni(p);
            }
        }
        finally { Marshal.FreeCoTaskMem(p); Marshal.FreeCoTaskMem(pidl); }
        string? arguments=PropertyText(item,new Guid("436F2667-14E2-4FEB-B30A-146C53B5B674"),100);
        return (label==null?null:Localized(label),target==null?null:target+"\0"+arguments);
    }
    private static void AddEntries(object array,string group,List<Destination> results,HashSet<string> pinned,bool markPinned)
    {
        var a=(IObjectArray)array;
        uint count=Count(array);
        for(uint i=0;i<count && results.Count<128;i++)
        {
            object? item=null;
            try
            {
                var iid=UnknownId;
                Check(a.GetAt(i,ref iid,out item));
                if(item==null) continue;
                var (label,key)=Describe(item);
                if(string.IsNullOrWhiteSpace(label) || label.Length>1024) continue;
                if(!markPinned && group!="Tasks" && key!=null && pinned.Contains(key)) continue;
                if(markPinned && key!=null) pinned.Add(key);
                results.Add(new Destination(new MenuEntry(results.Count,group,label),item,key??""));
                item=null; // ownership transferred to snapshot
            }
            finally { Release(item); }
        }
    }
    private static List<Destination> MenuSnapshot(string appId)
    {
        var results=new List<Destination>();
        var pinned=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        object? automatic=null,custom=null;
        void Auto(uint kind,string group)
        {
            if(automatic is not IPrivateAutomatic list) return;
            object? items=null;
            try
            {
                var iid=CollectionId;
                if(list.GetList(kind,100,1,ref iid,out items)>=0 && items!=null)
                    AddEntries(items,group,results,pinned,kind==0);
            }
            finally { Release(items); }
        }
        void Custom(IPrivateCustom list,uint index,string name)
        {
            object? items=null;
            try
            {
                var iid=CollectionId;
                if(list.EnumerateCategoryDestinations(index,ref iid,out items)>=0 && items!=null)
                    AddEntries(items,name,results,pinned,false);
            }
            finally { Release(items); }
        }
        try
        {
            automatic=Create(AutoClass);
            Check(((IPrivateAutomatic)automatic).Initialize(appId,null,null));
            Auto(0,"Pinned");
            custom=Create(CustomClass);
            var list=(IPrivateCustom)custom;
            Check(list.SetApplicationID(appId));
            Check(list.GetCategoryCount(out uint categories));
            if(categories>128) throw new InvalidOperationException("Unexpected category count");
            var tasks=new List<uint>();
            for(uint i=0;i<categories;i++)
            {
                if(list.GetCategory(i,1,out var cat)<0) continue;
                if(cat.Type==0)
                {
                    try
                    {
                        var name=Marshal.PtrToStringUni(cat.NameOrKnown);
                        if(!string.IsNullOrWhiteSpace(name) && name.Length<=1024)
                            Custom(list,i,Localized(name));
                    }
                    finally { Marshal.FreeCoTaskMem(cat.NameOrKnown); }
                }
                else if(cat.Type==1)
                {
                    uint known=unchecked((uint)cat.NameOrKnown.ToInt64());
                    if(known==1) Auto(2,"Frequent");
                    if(known==2) Auto(1,"Recent");
                }
                else if(cat.Type==2) tasks.Add(i);
            }
            if(categories==0) Auto(1,"Recent");
            foreach(uint i in tasks) Custom(list,i,"Tasks");
            return results;
        }
        catch { foreach(var item in results) Release(item.Item); throw; }
        finally { Release(automatic); Release(custom); }
    }
    private static void ServeMenu(string appId)
    {
        var items=MenuSnapshot(appId);
        try
        {
            Console.WriteLine(JsonSerializer.Serialize(items.Select(x=>x.Entry)));
            Console.Out.Flush();
            // Parent sends exactly one numeric selection after an explicit
            // menu click. EOF/dismissal cannot invoke any shell item.
            string? selection=Console.ReadLine();
            if(selection!=null && selection.Length<=4 && int.TryParse(selection,out int index) &&
                index>=0 && index<items.Count)
                InvokeDestination(items[index].Item);
        }
        finally { foreach(var entry in items) Release(entry.Item); }
    }
    private static void InvokeDestination(object item)
    {
        // Use the original shell object's default verb, preserving original
        // arguments and activation metadata. Never run a generated command line.
        if(item is IShellItem)
        {
            IntPtr pidl=IntPtr.Zero;
            try
            {
                Check(SHGetIDListFromObject(item,out pidl));
                var info=new ShellExecuteInfo { Size=Marshal.SizeOf<ShellExecuteInfo>(),Mask=0x4|0x4000000,
                    IdList=pidl,Show=1 };
                if(!ShellExecuteEx(ref info)) throw new InvalidOperationException("Shell item activation failed");
            }
            finally { Marshal.FreeCoTaskMem(pidl); }
            return;
        }
        if(item is not IContextMenu context) throw new InvalidOperationException("No shell action");
        IntPtr menu=CreatePopupMenu();
        if(menu==IntPtr.Zero) throw new InvalidOperationException("No menu");
        try
        {
            Check(context.QueryContextMenu(menu,0,1,1000,1));
            uint command=GetMenuDefaultItem(menu,false,0);
            if(command<1 || command>1000) throw new InvalidOperationException("No default verb");
            var invoke=new InvokeInfo { Size=Marshal.SizeOf<InvokeInfo>(),Mask=0x04000000,
                Verb=new IntPtr(command-1),Show=1 };
            Check(context.InvokeCommand(ref invoke));
        }
        finally { DestroyMenu(menu); }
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
            var snapshot=MenuSnapshot(id);
            try
            {
                if(snapshot.Count!=1 || snapshot[0].Entry.Group!="Tasks" ||
                    snapshot[0].Entry.Label!="BBL synthetic task")
                    throw new InvalidOperationException("Synthetic task title/category did not round-trip");
                Console.WriteLine("JUMPLIST_MENU_SNAPSHOT_OK");
            }
            finally { foreach(var entry in snapshot) Release(entry.Item); }
            // Resolve a real local shell link without guessing an identity.
            var temp=Path.Combine(Path.GetTempPath(),"BBL-JumpList-"+Guid.NewGuid().ToString("N")+".lnk");
            try
            {
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(temp,true);
                var resolved=ResolveShortcut(temp);
                if(string.IsNullOrWhiteSpace(resolved)) throw new InvalidOperationException("Shortcut identity absent");
                Console.WriteLine("JUMPLIST_SHORTCUT_RESOLUTION_OK");
            }
            finally { File.Delete(temp); }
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

    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] private static extern int SHCreateItemFromParsingName(string path,IntPtr bind,ref Guid iid,out IntPtr item);
    [DllImport("shell32.dll")] private static extern int SHGetNameFromIDList(IntPtr pidl,uint mode,out IntPtr value);
    [DllImport("shell32.dll")] private static extern int SHGetIDListFromObject([MarshalAs(UnmanagedType.IUnknown)] object obj,out IntPtr pidl);
    [DllImport("shlwapi.dll",CharSet=CharSet.Unicode)] private static extern int SHLoadIndirectString(string source,StringBuilder dest,uint count,IntPtr reserved);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant value);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll")] private static extern uint GetMenuDefaultItem(IntPtr menu,bool byPosition,uint flags);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] private static extern bool ShellExecuteEx(ref ShellExecuteInfo info);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct ShellExecuteInfo
    {
        public int Size; public uint Mask; public IntPtr Hwnd;
        public string? Verb,File,Parameters,Directory;
        public int Show; public IntPtr Instance,IdList;
        public string? Class; public IntPtr Key; public uint HotKey;
        public IntPtr IconOrMonitor,Process;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct InvokeInfo
    {
        public int Size; public uint Mask; public IntPtr Hwnd,Verb,Parameters,Directory;
        public int Show; public uint HotKey; public IntPtr Icon;
    }
    [ComImport, Guid("DE25675A-72DE-44B4-9373-05170450C140"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IResolver
    {
        [PreserveSig] int GetAppIDForShortcut(IntPtr item,out IntPtr id);
        [PreserveSig] int GetAppIDForShortcutObject(IntPtr link,IntPtr item,out IntPtr id);
        [PreserveSig] int GetAppIDForWindow(IntPtr hwnd,out IntPtr id,IntPtr pin,IntPtr explicitId,IntPtr embedded);
    }
    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        [PreserveSig] int BindToHandler(IntPtr ctx,ref Guid bhid,ref Guid iid,out IntPtr obj);
        [PreserveSig] int GetParent(out IntPtr parent);
        [PreserveSig] int GetDisplayName(uint mode,out IntPtr name);
    }
    [ComImport,Guid("000214E4-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr menu,uint index,uint first,uint last,uint flags);
        [PreserveSig] int InvokeCommand(ref InvokeInfo info);
        [PreserveSig] int GetCommandString(UIntPtr id,uint type,IntPtr reserved,IntPtr text,uint count);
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
