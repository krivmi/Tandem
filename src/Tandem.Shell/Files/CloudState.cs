using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Tandem.Core.Files;
using Tandem.Shell.Interop;

namespace Tandem.Shell.Files;

/// <summary>
/// Asks the cloud provider (OneDrive, ...) for an item's sync state through the shell's
/// System.StorageProviderState property, the value Explorer's Status column draws. Needed for
/// folders, whose state sums up their contents; files get theirs from attributes for free.
/// Call on an STA thread (e.g. <see cref="Icons.ThumbnailWorkers.RunAsync"/>); it doesn't download anything.
/// </summary>
public static unsafe partial class CloudState
{
    // PKEY_StorageProviderState = {E77E90DF-6271-4F5B-834F-2DD1F245DDA4}, 3
    private static readonly PropertyKey StorageProviderState = new(new Guid("E77E90DF-6271-4F5B-834F-2DD1F245DDA4"), 3);
    private static readonly Guid IID_IPropertyStore = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
    private const ushort VT_UI4 = 19;
    private const uint GPS_DEFAULT = 0;

    public static CloudStatus Query(string path)
    {
        if (SHGetPropertyStoreFromParsingName(path, 0, GPS_DEFAULT, IID_IPropertyStore, out var ptr) < 0 || ptr == 0)
            return CloudStatus.None;

        var store = ShellCom.WrapAndRelease<IPropertyStore>(ptr);
        var key = StorageProviderState;
        PropVariant value = default;
        if (store.GetValue(&key, &value) < 0) return CloudStatus.None;
        var state = value.Type == VT_UI4 ? value.UInt32 : 0u;
        PropVariantClear(&value);
        return FromProviderState(state);
    }

    /// <summary>STORAGE_PROVIDER_STATE values (propkey.h) to what the Status column shows.</summary>
    public static CloudStatus FromProviderState(uint state) => state switch
    {
        1 => CloudStatus.OnlineOnly,                // sparse: (some) content only in the cloud
        2 => CloudStatus.Available,                 // in sync
        3 => CloudStatus.AlwaysAvailable,           // pinned
        4 or 5 or 6 or 10 => CloudStatus.SyncPending, // pending upload / download, transferring, pending
        7 or 8 => CloudStatus.Problem,              // error, warning
        _ => CloudStatus.None,                      // none, excluded
    };

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct PropertyKey(Guid formatId, uint propertyId)
    {
        public readonly Guid FormatId = formatId;
        public readonly uint PropertyId = propertyId;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct PropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public uint UInt32;
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHGetPropertyStoreFromParsingName(string pszPath, nint pbc, uint flags, in Guid riid, out nint ppv);

    [LibraryImport("ole32.dll")]
    private static partial int PropVariantClear(PropVariant* pvar);
}

[GeneratedComInterface]
[Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
internal unsafe partial interface IPropertyStore
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int GetAt(uint index, CloudState.PropertyKey* key);
    [PreserveSig] int GetValue(CloudState.PropertyKey* key, CloudState.PropVariant* value);
    [PreserveSig] int SetValue(CloudState.PropertyKey* key, CloudState.PropVariant* value);
    [PreserveSig] int Commit();
}
