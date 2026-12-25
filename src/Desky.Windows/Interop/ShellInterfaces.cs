using System.Runtime.InteropServices;

namespace Desky.Windows.Interop;

// Documented Shell COM interfaces (shobjidl_core.h, shlobj_core.h, exdisp.h, knownfolders).
// Members Desky doesn't call are declared as _name() placeholders: only their vtable position matters.

[StructLayout(LayoutKind.Sequential)]
internal struct POINT { public int X, Y; }

[ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
internal interface IShellWindows
{
    void _get_Count(); void _Item(); void _NewEnum(); void _Register(); void _RegisterPending(); void _Revoke(); void _OnNavigate(); void _OnActivated();
    [PreserveSig]
    int FindWindowSW([In] ref object location, [In] ref object root, int windowClass, out int window, int options, [MarshalAs(UnmanagedType.IDispatch)] out object? dispatch);
}

[ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IServiceProvider
{
    [return: MarshalAs(UnmanagedType.IUnknown)]
    object QueryService(in Guid service, in Guid riid);
}

[ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellBrowser
{
    void _GetWindow(); void _ContextSensitiveHelp(); void _InsertMenusSB(); void _SetMenuSB(); void _RemoveMenusSB(); void _SetStatusTextSB();
    void _EnableModelessSB(); void _TranslateAcceleratorSB(); void _BrowseObject(); void _GetViewStateStream(); void _GetControlWindow(); void _SendControlMsg();
    IShellView QueryActiveShellView();
}

[ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellView
{
    IntPtr GetWindow();
    void _ContextSensitiveHelp(); void _TranslateAccelerator(); void _EnableModeless(); void _UIActivate();
    void Refresh();
}

[ComImport, Guid("1AF3A467-214F-4298-908E-06B03E0B39F9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IFolderView2
{
    // IFolderView
    void _GetCurrentViewMode(); void _SetCurrentViewMode();
    [return: MarshalAs(UnmanagedType.IUnknown)] object GetFolder(in Guid riid);
    IntPtr Item(int index);
    int ItemCount(uint flags);
    void _Items(); void _GetSelectionMarkedItem(); void _GetFocusedItem();
    POINT GetItemPosition(IntPtr pidl);
    [PreserveSig] int GetSpacing(out POINT spacing);
    [PreserveSig] int GetDefaultSpacing(out POINT spacing);
    [PreserveSig] int GetAutoArrange();
    void _SelectItem();
    void SelectAndPositionItems(uint count, [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] IntPtr[] pidls, [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] POINT[] points, uint flags);
    // IFolderView2
    void _SetGroupBy(); void _GetGroupBy(); void _SetViewProperty(); void _GetViewProperty(); void _SetTileViewProperties(); void _SetExtendedTileViewProperties(); void _SetText();
    void SetCurrentFolderFlags(uint mask, uint flags);
    uint GetCurrentFolderFlags();
    int GetSortColumnCount();
    void SetSortColumns([In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] SORTCOLUMN[] columns, int count);
    void GetSortColumns([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] SORTCOLUMN[] columns, int count);
    void _GetItem(); void _GetVisibleItem(); void _GetSelectedItem(); void _GetSelection(); void _GetSelectionState(); void _InvokeVerbOnSelection();
    void SetViewModeAndIconSize(int mode, int size);
    void GetViewModeAndIconSize(out int mode, out int size);
}

/// <summary>A property key and a direction: 1 ascending, -1 descending.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct SORTCOLUMN { public Guid Format; public uint Id; public int Direction; }

internal static class ShellConstants
{
    public static readonly Guid ClsidShellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
    public static readonly Guid SidTopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    public const int SWC_DESKTOP = 8, SWFO_NEEDDISPATCH = 1, CSIDL_DESKTOP = 0;
    public const uint SVGIO_ALLVIEW = 2, SVSI_POSITIONITEM = 0x80, SVSI_NOSTATECHANGE = 0x80000000;
    public const uint FWF_AUTOARRANGE = 0x1, FWF_SNAPTOGRID = 0x4, FWF_NOICONS = 0x1000;
    public const uint SHGDN_FORPARSING = 0x8000;
}

[ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellFolder
{
    void _ParseDisplayName(); void _EnumObjects(); void _BindToObject(); void _BindToStorage(); void _CompareIDs(); void _CreateViewObject(); void _GetAttributesOf(); void _GetUIObjectOf();
    [PreserveSig] int GetDisplayNameOf(IntPtr pidl, uint flags, IntPtr strret);
}

[ComImport, Guid("8BE2D872-86AA-4D47-B776-32CCA40C7018"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IKnownFolderManager
{
    void _FolderIdFromCsidl(); void _FolderIdToCsidl(); void _GetFolderIds();
    IKnownFolder GetFolder(in Guid id);
}

[ComImport, Guid("3AA7AF7E-9B36-420C-A8E3-F77D4674A488"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IKnownFolder
{
    void _GetId(); void _GetCategory(); void _GetShellItem(); void _GetPath(); void _SetPath(); void _GetIDList(); void _GetFolderType();
    uint GetRedirectionCapabilities();
}

[ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellLink
{
    void _GetPath(); void _GetIDList(); void _SetIDList(); void _GetDescription();
    void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
    void _GetWorkingDirectory(); void _SetWorkingDirectory(); void _GetArguments();
    void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
    void _GetHotkey(); void _SetHotkey(); void _GetShowCmd(); void _SetShowCmd(); void _GetIconLocation();
    void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
    void _SetRelativePath(); void _Resolve();
    void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct PropertyKey(Guid format, uint id)
{
    public Guid Format = format;
    public uint Id = id;
    public static readonly PropertyKey Title = new(new("F29F85E0-4FF9-1068-AB91-08002B27B3D9"), 2);
    public static readonly PropertyKey AppUserModelId = new(new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);
}

/// <summary>PROPVARIANT restricted to VT_LPWSTR; padded to the native size.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct StringPropVariant
{
    public ushort Type; public ushort R1, R2, R3;
    public IntPtr Value; public IntPtr Padding;
}

[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPropertyStore
{
    void _GetCount(); void _GetAt(); void _GetValue();
    void SetValue(in PropertyKey key, in StringPropVariant value);
    void Commit();
}

[ComImport, Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IObjectArray { }

[ComImport, Guid("5632B1A4-E38A-400A-928A-D4CD63230295"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IObjectCollection
{
    void _GetCount(); void _GetAt();
    void AddObject([MarshalAs(UnmanagedType.IUnknown)] object item);
}

[ComImport, Guid("6332DEBF-87B5-4670-90C0-5E57B408A49E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ICustomDestinationList
{
    void SetAppID([MarshalAs(UnmanagedType.LPWStr)] string id);
    [return: MarshalAs(UnmanagedType.IUnknown)] object BeginList(out uint slots, in Guid riid);
    void _AppendCategory(); void _AppendKnownCategory();
    void AddUserTasks(IObjectArray tasks);
    void CommitList();
}

[ComImport, Guid("0000010B-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPersistFile
{
    void _GetClassID(); void _IsDirty(); void _Load();
    void Save([MarshalAs(UnmanagedType.LPWStr)] string path, [MarshalAs(UnmanagedType.Bool)] bool remember);
}

internal static class Com
{
    public static T Create<T>(string clsid) where T : class =>
        (T)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid(clsid), throwOnError: true)!)!;

    public static void Release(object? o) { if (o is not null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); }
}
