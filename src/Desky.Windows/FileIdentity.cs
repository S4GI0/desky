using System.Runtime.InteropServices;
using Desky.Windows.Interop;

namespace Desky.Windows;

internal static class FileIdentity
{
    /// <summary>Volume serial + file id. Opens for attributes only, so cloud placeholders are neither read nor downloaded.</summary>
    public static string? TryGet(string path)
    {
        using var handle = NativeMethods.CreateFile(path, NativeMethods.FILE_READ_ATTRIBUTES, NativeMethods.FILE_SHARE_ALL, IntPtr.Zero, NativeMethods.OPEN_EXISTING,
            NativeMethods.FILE_FLAG_BACKUP_SEMANTICS | NativeMethods.FILE_FLAG_OPEN_REPARSE_POINT | NativeMethods.FILE_FLAG_OPEN_NO_RECALL, IntPtr.Zero);
        if (handle.IsInvalid || !NativeMethods.GetFileInformationByHandleEx(handle, NativeMethods.FileIdInfo, out var id, Marshal.SizeOf<NativeMethods.FILE_ID_INFO>())) return null;
        // All zeros or all ones means the file system has no usable ids.
        if ((id.IdLow | id.IdHigh) == 0 || (id.IdLow & id.IdHigh) == ulong.MaxValue) return null;
        return FormattableString.Invariant($"{id.VolumeSerialNumber:x}:{id.IdHigh:x}{id.IdLow:x16}");
    }
}
