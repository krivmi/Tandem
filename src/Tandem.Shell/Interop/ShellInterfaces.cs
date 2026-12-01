using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Tandem.Shell.Interop;

// More shell COM interfaces (context menus, shortcuts, thumbnails). Same rules as in
// ComInterfaces.cs: [GeneratedComInterface] for NativeAOT, and the method order must match
// ShObjIdl_core.h / ObjIdl.h exactly. Parameters Tandem doesn't use are plain nint.

[GeneratedComInterface]
[Guid("000214E6-0000-0000-C000-000000000046")]
internal unsafe partial interface IShellFolder
{
    void ParseDisplayName(nint hwnd, nint pbc, char* pszDisplayName, uint* pchEaten, nint* ppidl, uint* pdwAttributes);
    void EnumObjects(nint hwnd, uint grfFlags, out nint ppenumIDList);
    void BindToObject(nint pidl, nint pbc, in Guid riid, out nint ppv);
    void BindToStorage(nint pidl, nint pbc, in Guid riid, out nint ppv);
    [PreserveSig] int CompareIDs(nint lParam, nint pidl1, nint pidl2);
    void CreateViewObject(nint hwndOwner, in Guid riid, out nint ppv);
    void GetAttributesOf(uint cidl, nint* apidl, uint* rgfInOut);
    void GetUIObjectOf(nint hwndOwner, uint cidl, nint* apidl, in Guid riid, uint* rgfReserved, out nint ppv);
    void GetDisplayNameOf(nint pidl, uint uFlags, nint pName);
    void SetNameOf(nint hwnd, nint pidl, char* pszName, uint uFlags, nint* ppidlOut);
}

[GeneratedComInterface]
[Guid("000214E4-0000-0000-C000-000000000046")]
internal unsafe partial interface IContextMenu
{
    /// <summary>Returns an HRESULT whose code part is the number of command ids used.</summary>
    [PreserveSig] int QueryContextMenu(nint hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);
    [PreserveSig] int InvokeCommand(void* pici);
    [PreserveSig] int GetCommandString(nuint idCmd, uint uType, uint* pReserved, char* pszName, uint cchMax);
}

[GeneratedComInterface]
[Guid("000214F4-0000-0000-C000-000000000046")]
internal unsafe partial interface IContextMenu2 : IContextMenu
{
    [PreserveSig] int HandleMenuMsg(uint uMsg, nint wParam, nint lParam);
}

[GeneratedComInterface]
[Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719")]
internal unsafe partial interface IContextMenu3 : IContextMenu2
{
    [PreserveSig] int HandleMenuMsg2(uint uMsg, nint wParam, nint lParam, nint* plResult);
}

[GeneratedComInterface]
[Guid("000214F9-0000-0000-C000-000000000046")]
internal unsafe partial interface IShellLinkW
{
    void GetPath(char* pszFile, int cch, nint pfd, uint fFlags);
    void GetIDList(out nint ppidl);
    void SetIDList(nint pidl);
    void GetDescription(char* pszName, int cch);
    void SetDescription(char* pszName);
    void GetWorkingDirectory(char* pszDir, int cch);
    void SetWorkingDirectory(char* pszDir);
    void GetArguments(char* pszArgs, int cch);
    void SetArguments(char* pszArgs);
    ushort GetHotkey();
    void SetHotkey(ushort wHotkey);
    int GetShowCmd();
    void SetShowCmd(int iShowCmd);
    void GetIconLocation(char* pszIconPath, int cch, int* piIcon);
    void SetIconLocation(char* pszIconPath, int iIcon);
    void SetRelativePath(char* pszPathRel, uint dwReserved);
    void Resolve(nint hwnd, uint fFlags);
    void SetPath(char* pszFile);
}

[GeneratedComInterface]
[Guid("0000010B-0000-0000-C000-000000000046")]
internal unsafe partial interface IPersistFile
{
    Guid GetClassID();
    [PreserveSig] int IsDirty();
    void Load(char* pszFileName, uint dwMode);
    void Save(char* pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
    void SaveCompleted(char* pszFileName);
    nint GetCurFile();
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeSize(int cx, int cy)
{
    public int Cx = cx;
    public int Cy = cy;
}

[GeneratedComInterface]
[Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B")]
internal partial interface IShellItemImageFactory
{
    /// <summary>Returns an HBITMAP the caller must delete.</summary>
    [PreserveSig] int GetImage(NativeSize size, uint flags, out nint phbm);
}

internal static partial class ShellCom
{
    public static readonly Guid IID_IShellFolder = new("000214E6-0000-0000-C000-000000000046");
    public static readonly Guid IID_IContextMenu = new("000214E4-0000-0000-C000-000000000046");
    public static readonly Guid IID_IShellItemImageFactory = new("BCC18B79-BA16-442F-80C4-8A59C30C463B");
    public static readonly Guid CLSID_ShellLink = new("00021401-0000-0000-C000-000000000046");
    public static readonly Guid IID_IShellLinkW = new("000214F9-0000-0000-C000-000000000046");

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int SHParseDisplayName(string pszName, nint pbc, out nint ppidl, uint sfgaoIn, out uint psfgaoOut);

    [LibraryImport("shell32.dll")]
    public static partial int SHBindToParent(nint pidl, in Guid riid, out nint ppv, out nint ppidlLast);

    [LibraryImport("shell32.dll")]
    public static partial void ILFree(nint pidl);

    public static IShellLinkW CreateShellLink()
    {
        Marshal.ThrowExceptionForHR(CoCreateInstance(CLSID_ShellLink, 0, CLSCTX_ALL, IID_IShellLinkW, out var ptr));
        return Wrap<IShellLinkW>(ptr);
    }

    public static IShellItemImageFactory CreateImageFactory(string path)
    {
        Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(path, 0, IID_IShellItemImageFactory, out var ptr));
        return Wrap<IShellItemImageFactory>(ptr);
    }

    /// <summary>Wraps a raw interface pointer (and releases the caller's reference to it).</summary>
    public static T WrapAndRelease<T>(nint ptr) => Wrap<T>(ptr);
}
