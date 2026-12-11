using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using DiskSpaceAnalyzer.App;
using DiskSpaceAnalyzer.Core;
using Microsoft.Win32.SafeHandles;

namespace DiskSpaceAnalyzer.Checks;

internal static class Program
{
    private static int _checks;
    [STAThread]
    private static int Main(string[] args)
    {
        string qa = Path.GetFullPath(Path.Combine("artifacts", "qa"));
        Directory.CreateDirectory(qa);
        string run = Path.Combine(qa, "run-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(run);
        try
        {
            try
            {
                if (args.FirstOrDefault() == "--benchmark") Benchmark(run, int.Parse(args[1]));
                else if (args.FirstOrDefault() == "--ui") PrivateDesktop.Run(_ => UiChecks.Run(run, qa));
                else if (args.FirstOrDefault() == "--packages") PrivateDesktop.Run(desktop => PackageChecks.Run(desktop, run, Path.GetFullPath(args[1])));
                else Checks(run);
            }
            finally
            {
                if (Path.GetDirectoryName(Path.GetFullPath(run)) == qa && Path.GetFileName(run).StartsWith("run-", StringComparison.Ordinal))
                    RemoveRunDirectory(run);
            }
            Console.WriteLine($"PASS  {_checks} checks"); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void RemoveRunDirectory(string run)
    {
        // Windows can briefly retain the image mapping of a self-contained EXE after it exits.
        var timeout = Stopwatch.StartNew();
        while (true)
        {
            try { Directory.Delete(run, true); return; }
            catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && timeout.Elapsed < TimeSpan.FromSeconds(8))
            { Thread.Sleep(200); }
        }
    }
    internal static void Require(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        _checks++; Console.WriteLine("OK    " + description);
    }
    internal static void FileOfSize(string dir, string name, int bytes)
    {
        Directory.CreateDirectory(dir);
        using var file = File.Create(Path.Combine(dir, name)); file.SetLength(bytes);
    }
    private static void Checks(string run)
    {
        var preview = ReleaseClient.ReleaseVersion.Parse("v0.9.0-preview.2")!;
        var stable = ReleaseClient.ReleaseVersion.Parse("v0.9.0")!;
        ReleaseClient.Release[] releases = [new("v0.9.0-preview.10", true, false), new("v0.9.0-preview.3", true, false),
            new("v0.9.0", false, false), new("v1.0.0-preview.1", true, false), new("v2.0.0", false, true)];
        Require(ReleaseClient.Describe(preview, releases[..2]).StartsWith("v0.9.0-preview.10") &&
            ReleaseClient.Describe(preview, releases[..3]).StartsWith("v0.9.0 が"), "update check compares preview numbers and stable releases");
        Require(ReleaseClient.Describe(stable, releases).Contains("新しいバージョンはありません"), "update check ignores drafts and keeps stable users on stable releases");
        string root = Directory.CreateDirectory(Path.Combine(run, "対象")).FullName;
        string photos = Path.Combine(root, "写真📷"), empty = Path.Combine(root, "空フォルダー");
        Directory.CreateDirectory(empty);
        FileOfSize(photos, "秋.JPG", 4096); FileOfSize(photos, "冬.jpg", 128);
        FileOfSize(root, "video.mp4", 8192); FileOfSize(root, "empty", 0);
        FileOfSize(root, "README.txt", 23);
        File.SetAttributes(Path.Combine(root, "README.txt"), FileAttributes.Hidden);
        var scanner = new StandardScanner();
        var scan = scanner.Scan(root);
        Require(scan.Status == ScanStatus.Completed && scan.WarningCount == 0, "complete scan");
        Require(scan.Root.Bytes == 12439 && scan.Root.Files == 5 && scan.Root.Folders == 2, "exact inclusive totals, including hidden files");
        var photo = scan.Nodes.Single(n => n.Name == "写真📷");
        Require(photo.Bytes == 4224 && photo.Files == 2 && scan.GetPath(photo.Id) == photos, "nested totals and Unicode path");
        Require(scan.Nodes.Single(n => n.Name == "empty").SizeKnown && scan.Nodes.Single(n => n.Name == "空フォルダー").SizeKnown, "zero size is known for empty files and folders");
        var ranked = Analysis.List(scan, Listing.Largest, 0, new(), 2, SortField.Bytes, true);
        Require(ranked.Count == 2 && ranked[0].Name == "video.mp4" && ranked[1].Name == "秋.JPG", "top N across directories");
        var matches = Analysis.List(scan, Listing.Search, 0, new("", "*.JPG", 128, 4095), 100, SortField.Name, false);
        Require(matches.Count == 1 && matches[0].Name == "冬.jpg", "AND search with inclusive bounds and case-insensitive extension");
        Require(Analysis.List(scan, Listing.Search, 0, new("秋"), 100, SortField.Name, false).Single().Name == "秋.JPG", "partial name search");
        Require(Analysis.List(scan, Listing.Search, 0, new("", "."), 100, SortField.Name, false).Single().Name == "empty", "extensionless filter");
        Require(Analysis.Extensions(scan).Single(g => g.Extension == ".jpg") is { Count: 2, Bytes: 4224, Category: "画像" }, "extension groups count only files");
        Require(Analysis.List(scan, Listing.Folder, photo.Id, new(), 100, SortField.Bytes, false)[0].Bytes == 128, "folder sorting uses numeric bytes");
        var items = Treemap.Items(scan, 0, 3);
        var tiles = Treemap.Layout(items, 480, 210);
        Require(items.Sum(i => i.Bytes) == scan.Root.Bytes && items.Any(i => i.Id < 0), "treemap includes the aggregated remainder");
        Require(tiles.All(t => Math.Abs(t.Width * t.Height / (480d * 210) - (double)t.Item.Bytes / scan.Root.Bytes) < 1e-9), "treemap area matches bytes");
        Require(Treemap.Layout([], 0, 10).Count == 0 && Display.Size(1024, true) == "1 KiB", "empty map and IEC unit");
        var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        var partial = scanner.Scan(root, token: cancelled.Token);
        Require(partial.Status == ScanStatus.Cancelled && !partial.Root.SizeKnown, "unstarted scan is cancelled with unknown size");
        using var midScan = new CancellationTokenSource();
        var stopped = scanner.Scan(root, new InlineProgress(p =>
        {
            if (p.Files + p.Folders == 0) Thread.Sleep(175);
            else midScan.Cancel();
        }), midScan.Token);
        Require(stopped.Status == ScanStatus.Cancelled && stopped.Nodes.Count == 2 && stopped.Root.Coverage == Coverage.Partial,
            "cancellation during enumeration retains the first entry and marks the root partial");
        try { WindowsStorage.ValidateRoot(@"\\server\share"); Require(false, "UNC rejected"); }
        catch (ArgumentException) { Require(true, "UNC rejected before filesystem access"); }

        string deep = root;
        for (int i = 0; i < 40; i++) deep = Path.Combine(deep, $"階層-{i:D4}");
        FileOfSize(deep, "末尾.txt", 11);
        var longScan = scanner.Scan(root);
        var last = longScan.Nodes.Single(n => n.Name == "末尾.txt");
        Require(longScan.GetPath(last.Id).Length > 260 && last.Bytes == 11, "long paths and iterative traversal");
        string alias = Path.Combine(root, "same-video.mp4");
        if (CreateHardLinkW(alias, Path.Combine(root, "video.mp4"), IntPtr.Zero))
            Require(scanner.Scan(root).Root.Bytes == longScan.Root.Bytes + 8192, "logical size counts hard links by path");
        else Console.WriteLine("SKIP  hard links unavailable on this volume");

        var folder = Directory.CreateDirectory(Path.Combine(root, "restricted"));
        FileOfSize(folder.FullName, "private.txt", 5);
        var acl = folder.GetAccessControl();
        var sid = WindowsIdentity.GetCurrent().User!;
        var deny = new FileSystemAccessRule(sid, FileSystemRights.ListDirectory, AccessControlType.Deny);
        acl.AddAccessRule(deny);
        bool applied = false;
        try
        {
            folder.SetAccessControl(acl);
            applied = true;
            var denied = scanner.Scan(root);
            var unavailable = denied.Nodes.Single(n => n.Name == "restricted");
            Require(denied.WarningCount > 0 && !unavailable.SizeKnown && unavailable.Coverage == Coverage.Unavailable, "permission error is reported and not counted as zero");
            Require(denied.Root.Coverage == Coverage.Partial && denied.Nodes.Any(n => n.Name == "video.mp4"), "other folders survive access denial");
        }
        catch (UnauthorizedAccessException) { Console.WriteLine("SKIP  ACL changes unavailable"); }
        finally
        {
            if (applied)
            {
                var restored = folder.GetAccessControl();
                restored.RemoveAccessRuleSpecific(deny);
                folder.SetAccessControl(restored);
            }
        }

        string link = Path.Combine(root, "loop");
        var start = new ProcessStartInfo("pwsh") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        start.ArgumentList.Add("-NoProfile"); start.ArgumentList.Add("-Command");
        start.ArgumentList.Add("$ErrorActionPreference='Stop'; New-Item -ItemType Junction -Path $env:DSA_CHECK_LINK -Target $env:DSA_CHECK_ROOT | Out-Null");
        start.Environment["DSA_CHECK_LINK"] = link; start.Environment["DSA_CHECK_ROOT"] = root;
        using (var process = Process.Start(start)!)
        {
            process.WaitForExit();
            if (process.ExitCode != 0) throw new IOException("Unable to create junction fixture.");
        }
        try
        {
            var linked = scanner.Scan(root);
            Require(linked.SkippedCount == 1 && linked.Nodes.Single(n => n.Name == "loop").Coverage == Coverage.Link, "junction cycle is not followed");
            try { scanner.Scan(Path.Combine(link, "空フォルダー")); Require(false, "junction ancestor rejected"); }
            catch (IOException) { Require(true, "selected root with a junction ancestor is rejected"); }
        }
        finally { Directory.Delete(link); }

        string sparse = Path.Combine(run, "sparse");
        Directory.CreateDirectory(sparse);
        using (var file = File.Create(Path.Combine(sparse, "large.bin")))
        {
            if (DeviceIoControl(file.SafeFileHandle, 0x900c4, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero))
                file.SetLength((1L << 32) + 9);
        }
        if (new FileInfo(Path.Combine(sparse, "large.bin")).Length > 0)
            Require(scanner.Scan(sparse).Root.Bytes == (1L << 32) + 9, "file length over 4 GiB is preserved");
        SettingsChecks(run);
    }

    private static void SettingsChecks(string run)
    {
        string local = Path.Combine(run, "local"), pack = Path.Combine(run, "portable");
        string singleDir = Path.Combine(run, "単体 EXE");
        var portable = new SettingsStore("Portable", pack, local);
        var installed = new SettingsStore("Installed", pack, local);
        var single = new SettingsStore("SingleExe", singleDir, local);
        Require(portable.Root == Path.Combine(pack, "UserData") && single.Root == Path.Combine(singleDir, "UserData")
            && installed.Root == Path.Combine(local, "DiskSpaceAnalyzer", "Installed"), "settings use the expected root for each deployment");
        portable.Value.BinaryUnits = true; portable.Value.RankLimit = 250; portable.Save();
        string moved = Path.Combine(run, "moved"); Directory.Move(pack, moved);
        Require(new SettingsStore("Portable", moved, local).Value is { BinaryUnits: true, RankLimit: 250 }, "portable settings travel with the folder");
        Require(!single.Value.BinaryUnits && !installed.Value.BinaryUnits, "other modes keep their preferences");
        var concurrent = new SettingsStore("Installed", pack, local);
        installed.Value.Width = 1120;
        concurrent.Value.RankLimit = 250;
        Task.WaitAll(Task.Run(installed.Save), Task.Run(concurrent.Save));
        var merged = new SettingsStore("Installed", pack, local);
        Require(merged.Value is { Width: 1120, RankLimit: 250 }, "simultaneous writes preserve independently modified settings");
        installed.Value.Height = 690;
        installed.Save();
        concurrent.Save();
        Require(new SettingsStore("Installed", pack, local).Value is { Width: 1120, Height: 690, RankLimit: 250 },
            "closing an unchanged stale instance does not restore old preferences");
        single.Value.RankLimit = 500; single.Save();
        string movedSingle = Path.Combine(run, "移動後の単体版"); Directory.Move(singleDir, movedSingle);
        var reopened = new SettingsStore("SingleExe", movedSingle, local);
        Require(reopened.Value.RankLimit == 500 && File.Exists(Path.Combine(movedSingle, "UserData", "settings.json")), "standalone settings travel with the executable");
        File.WriteAllText(Path.Combine(reopened.Root, "settings.json"), "{oops");
        Require(new SettingsStore("SingleExe", movedSingle, local).Notice != null, "corrupt preferences give a visible notice");
        var blocked = Path.Combine(run, "blocked"); File.WriteAllText(blocked, "");
        var temporary = new SettingsStore("Portable", blocked, local);
        Require(!temporary.CanSave && temporary.Notice != null && temporary.Root.StartsWith(blocked), "unwritable portable mode stays local");
        var blockedSingle = new SettingsStore("SingleExe", blocked, local);
        blockedSingle.Save();
        Require(!blockedSingle.CanSave && blockedSingle.Notice != null && !Directory.Exists(Path.Combine(local, "DiskSpaceAnalyzer", "SingleExe")),
            "unwritable standalone mode leaves no settings in AppData");
    }

    private static void Benchmark(string run, int count)
    {
        if (count is < 1 or > 1000000) throw new ArgumentOutOfRangeException(nameof(count));
        string data = Directory.CreateDirectory(Path.Combine(run, "bench")).FullName;
        var creation = Stopwatch.StartNew();
        for (int i = 0; i < count; i++)
        {
            string bucket = Path.Combine(data, (i / 500).ToString("D4"));
            if (i % 500 == 0) Directory.CreateDirectory(bucket);
            using var f = File.Create(Path.Combine(bucket, i.ToString("D7") + ".dat"));
            f.WriteByte(1);
        }
        Console.WriteLine($"Created {count:N0} files in {creation.Elapsed.TotalSeconds:F2}s");
        var times = new List<double>();
        for (int i = 0; i < 5; i++)
        {
            var scan = new StandardScanner().Scan(data);
            Require(scan.Root.Files == count && scan.Root.Bytes == count && scan.Status == ScanStatus.Completed, $"benchmark pass {i + 1}");
            times.Add(scan.Elapsed.TotalSeconds);
        }
        Console.WriteLine($"FILES={count} FIRST={times[0]:F3}s MEDIAN={times.Order().ElementAt(2):F3}s MAX={times.Max():F3}s");
        using var stop = new CancellationTokenSource();
        var interrupted = new StandardScanner().Scan(data, new InlineProgress(p => { if (p.Files > 0) stop.Cancel(); }), stop.Token);
        if (times.Max() >= .15) Require(interrupted.Status == ScanStatus.Cancelled && interrupted.Root.Files > 0 && interrupted.Root.Files < count &&
            interrupted.Root.Bytes == interrupted.Root.Files, "mid-scan cancellation retains exactly the files read");
    }
    private sealed class InlineProgress(Action<ScanProgress> action) : IProgress<ScanProgress>
    { public void Report(ScanProgress value) => action(value); }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CreateHardLinkW(string newName, string existingName, IntPtr reserved);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle file, uint code, IntPtr input, int inSize, IntPtr output, int outSize, out int returned, IntPtr overlapped);
}
