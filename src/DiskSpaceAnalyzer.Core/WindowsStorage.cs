using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DiskSpaceAnalyzer.Core;

public record Volume(string Root, string Label, string Format, DriveType Type, long? Total, long? Free, bool Ready)
{
    public long? Used => Total - Free;
    public double? Percent => Total > 0 ? 100d * Used / Total : null;
}

public static class WindowsStorage
{
    public static List<Volume> Volumes()
    {
        var result = new List<Volume>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                var type = drive.DriveType;
                if (type is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram)) continue;
                if (!drive.IsReady) { result.Add(new(drive.Name, "", "", type, null, null, false)); continue; }
                bool known = Native.GetDiskFreeSpaceExW(drive.Name, out var free, out var total, out _)
                    && total <= long.MaxValue && free <= total;
                result.Add(new(drive.Name, drive.VolumeLabel, drive.DriveFormat, type,
                    known ? (long)total : null, known ? (long)free : null, true));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                result.Add(new(drive.Name, "", "", DriveType.Unknown, null, null, false));
            }
        }
        return result;
    }

    public static string ValidateRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("分析するフォルダーを指定してください。");
        // Accept local extended-length paths. Device and network namespaces have different traversal rules.
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) && path.Length > 6 && path[5] == ':')
            path = path[4..];
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('\\' or '/'))
            throw new ArgumentException("ローカルドライブまたはそのフォルダーを指定してください。");
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var volume = Path.GetPathRoot(full)!;
        if (new DriveInfo(volume).DriveType == DriveType.Network)
            throw new IOException("ネットワークドライブは標準分析の対象外です。");
        var current = volume;
        CheckDirectory(current);
        foreach (var segment in full[volume.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            CheckDirectory(current);
        }
        return full;
    }

    internal static void CheckDirectory(string path)
    {
        var attributes = File.GetAttributes(path);
        if (!attributes.HasFlag(FileAttributes.Directory)) throw new IOException("フォルダーを選択してください。");
        if (attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("リンクまたはクラウドの再解析ポイントは走査しません。");
    }

    internal static IEnumerable<Native.FindData> ReadDirectory(string path)
    {
        string pattern = @"\\?\" + Path.Combine(path, "*");
        using var handle = Native.FindFirstFileExW(pattern, 1, out var data, 0, IntPtr.Zero, 0);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            if (error == 2) yield break; // A completely empty directory.
            throw new Win32Exception(error);
        }
        do
        {
            if (data.Name is not ("." or "..")) yield return data;
        } while (Native.FindNextFileW(handle, out data));
        int end = Marshal.GetLastWin32Error();
        if (end != 18) throw new Win32Exception(end);
    }
}

internal static class Native
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct FindData
    {
        internal FileAttributes Attributes;
        internal System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
        internal uint SizeHigh, SizeLow, Tag, Reserved;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] internal string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] internal string ShortName;
    }

    internal sealed class FindHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public FindHandle() : base(true) { }
        protected override bool ReleaseHandle() => FindClose(handle);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    internal static extern FindHandle FindFirstFileExW(string pattern, int level, out FindData data, int search, IntPtr filter, int flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    internal static extern bool FindNextFileW(FindHandle handle, out FindData data);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FindClose(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    internal static extern bool GetDiskFreeSpaceExW(string root, out ulong callerFree, out ulong callerTotal, out ulong allFree);
}
