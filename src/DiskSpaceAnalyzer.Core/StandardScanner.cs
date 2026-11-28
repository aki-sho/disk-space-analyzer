using System.ComponentModel;
using System.Diagnostics;

namespace DiskSpaceAnalyzer.Core;

public sealed class StandardScanner
{
    public ScanResult Scan(string path, IProgress<ScanProgress>? progress = null, CancellationToken token = default)
    {
        var watch = Stopwatch.StartNew();
        string root = WindowsStorage.ValidateRoot(path);
        var result = new ScanResult(root);
        var pending = new Stack<int>();
        result.Items.Add(new(0, -1, Path.GetFileName(root) is { Length: > 0 } name ? name : root, true));
        pending.Push(0);
        int files = 0, folders = 0;
        long nextReport = 0;
        while (!token.IsCancellationRequested && pending.TryPop(out int id))
        {
            var folder = result.Items[id];
            string current = result.GetPath(id);
            try
            {
                Report(current);
                WindowsStorage.CheckDirectory(current);
                foreach (var data in WindowsStorage.ReadDirectory(current))
                {
                    if (token.IsCancellationRequested) break;
                    var child = MakeNode(result.Items.Count, id, data);
                    (folder.ChildIds ??= []).Add(child.Id);
                    result.Items.Add(child);
                    if (child.IsDirectory) folders++; else files++;
                    if (child.Coverage == Coverage.Pending) pending.Push(child.Id);
                    if (child.Coverage is Coverage.Link or Coverage.CloudDirectory) result.SkippedCount++;
                    Report(current);
                }
                folder.Coverage = token.IsCancellationRequested ? Coverage.Partial : Coverage.Complete;
                folder.SizeKnown = !token.IsCancellationRequested;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
            {
                folder.Coverage = folder.Children.Count == 0 ? Coverage.Unavailable : Coverage.Partial;
                Warn(current, e.Message);
            }
        }

        // Children are always allocated after their parents, even when enumeration stops midway.
        for (int i = result.Items.Count - 1; i > 0; i--)
        {
            var child = result.Items[i];
            var parent = result.Items[child.ParentId];
            parent.Files += child.Files + (child.IsDirectory ? 0 : 1);
            parent.Folders += child.Folders + (child.IsDirectory ? 1 : 0);
            if (child.SizeKnown && parent.Bytes >= 0)
            {
                if (long.MaxValue - parent.Bytes < child.Bytes)
                {
                    parent.Bytes = -1;
                    parent.SizeKnown = false;
                    Warn(result.GetPath(parent.Id), "容量が集計可能な範囲を超えました。");
                }
                else { parent.Bytes += child.Bytes; parent.SizeKnown = true; }
            }
            if ((child.Coverage is not (Coverage.Complete or Coverage.CloudFile) || parent.Bytes < 0)
                && parent.Coverage == Coverage.Complete) parent.Coverage = Coverage.Partial;
        }
        result.Elapsed = watch.Elapsed;
        result.Status = token.IsCancellationRequested ? ScanStatus.Cancelled :
            result.Root.Coverage == Coverage.Unavailable ? ScanStatus.Failed :
            result.WarningCount > 0 ? ScanStatus.Warnings : ScanStatus.Completed;
        return result;

        void Report(string current)
        {
            if (progress is null || watch.ElapsedMilliseconds < nextReport) return;
            nextReport = watch.ElapsedMilliseconds + 150;
            progress.Report(new(current, files, folders, result.WarningCount, watch.Elapsed));
        }
        void Warn(string item, string message)
        {
            result.WarningCount++;
            if (result.Messages.Count < 2000) result.Messages.Add(new(item, message));
        }
    }

    private static DiskNode MakeNode(int id, int parent, Native.FindData data)
    {
        bool directory = (data.Attributes & FileAttributes.Directory) != 0;
        bool reparse = (data.Attributes & FileAttributes.ReparsePoint) != 0;
        bool cloud = reparse && (data.Tag & 0xffff0fffU) == 0x9000001aU;
        var state = reparse && !cloud ? Coverage.Link : cloud ? (directory ? Coverage.CloudDirectory : Coverage.CloudFile) :
            directory ? Coverage.Pending : Coverage.Complete;
        long rawTime = ((long)data.Written.dwHighDateTime << 32) | (uint)data.Written.dwLowDateTime;
        bool known = !directory && state != Coverage.Link && data.SizeHigh <= int.MaxValue;
        return new(id, parent, data.Name, directory)
        {
            Attributes = data.Attributes, Coverage = state, SizeKnown = known,
            Bytes = known ? ((long)data.SizeHigh << 32) | data.SizeLow : 0,
            ModifiedUtc = rawTime > 0 && rawTime <= 2650467743999999999L ? DateTime.FromFileTimeUtc(rawTime) : null
        };
    }
}
