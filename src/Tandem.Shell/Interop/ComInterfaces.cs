using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Tandem.Shell.Interop;

// Shell COM interfaces, declared with .NET's COM source generator ([GeneratedComInterface]) so
// they work under NativeAOT. Method order must match the Windows SDK headers (ShObjIdl_core.h)
// exactly: COM calls go by vtable position, not by name.

[GeneratedComInterface]
[Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
internal partial interface IShellItem
{
    void BindToHandler(nint pbc, in Guid bhid, in Guid riid, out nint ppv);
    IShellItem GetParent();
    /// <summary>Returns a CoTaskMem string; the caller frees it with Marshal.FreeCoTaskMem.</summary>
    nint GetDisplayName(uint sigdnName);
    uint GetAttributes(uint sfgaoMask);
    int Compare(IShellItem psi, uint hint);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8")]
internal partial interface IFileOperation
{
    uint Advise(nint pfops);
    void Unadvise(uint dwCookie);
    void SetOperationFlags(uint dwOperationFlags);
    void SetProgressMessage(string pszMessage);
    void SetProgressDialog(nint popd);
    void SetProperties(nint pproparray);
    void SetOwnerWindow(nint hwndOwner);
    void ApplyPropertiesToItem(IShellItem psiItem);
    void ApplyPropertiesToItems(nint punkItems);
    void RenameItem(IShellItem psiItem, string pszNewName, nint pfopsItem);
    void RenameItems(nint pUnkItems, string pszNewName);
    void MoveItem(IShellItem psiItem, IShellItem psiDestinationFolder, string? pszNewName, nint pfopsItem);
    void MoveItems(nint punkItems, IShellItem psiDestinationFolder);
    void CopyItem(IShellItem psiItem, IShellItem psiDestinationFolder, string? pszCopyName, nint pfopsItem);
    void CopyItems(nint punkItems, IShellItem psiDestinationFolder);
    void DeleteItem(IShellItem psiItem, nint pfopsItem);
    void DeleteItems(nint punkItems);
    void NewItem(IShellItem psiDestinationFolder, uint dwFileAttributes, string pszName, string? pszTemplateName, nint pfopsItem);
    [PreserveSig] int PerformOperations();
    [return: MarshalAs(UnmanagedType.Bool)]
    bool GetAnyOperationsAborted();
}

internal static partial class ShellCom
{
    public static readonly Guid CLSID_FileOperation = new("3AD05575-8857-4850-9277-11B85BDB8E09");
    public static readonly Guid IID_IFileOperation = new("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8");
    public static readonly Guid IID_IShellItem = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");

    private const uint CLSCTX_ALL = 0x17;

    private static readonly StrategyBasedComWrappers Wrappers = new();

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid rclsid, nint pUnkOuter, uint dwClsContext, in Guid riid, out nint ppv);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string pszPath, nint pbc, in Guid riid, out nint ppv);

    public static IFileOperation CreateFileOperation()
    {
        Marshal.ThrowExceptionForHR(CoCreateInstance(CLSID_FileOperation, 0, CLSCTX_ALL, IID_IFileOperation, out var ptr));
        return Wrap<IFileOperation>(ptr);
    }

    public static IShellItem CreateItem(string path)
    {
        Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(path, 0, IID_IShellItem, out var ptr));
        return Wrap<IShellItem>(ptr);
    }

    private static T Wrap<T>(nint ptr)
    {
        try
        {
            return (T)Wrappers.GetOrCreateObjectForComInstance(ptr, CreateObjectFlags.UniqueInstance);
        }
        finally
        {
            Marshal.Release(ptr);
        }
    }
}
