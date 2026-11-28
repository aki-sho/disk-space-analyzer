using System.Globalization;
using System.Text;

namespace DiskSpaceAnalyzer.Core;

public enum Coverage { Pending, Complete, Partial, Unavailable, Link, CloudDirectory, CloudFile }
public enum ScanStatus { Completed, Warnings, Cancelled, Failed }

public sealed class DiskNode(int id, int parentId, string name, bool directory)
{
    public int Id { get; } = id;
    public int ParentId { get; } = parentId;
    public string Name { get; } = name;
    public bool IsDirectory { get; } = directory;
    public FileAttributes Attributes { get; internal set; }
    public DateTime? ModifiedUtc { get; internal set; }
    public long Bytes { get; internal set; }
    public bool SizeKnown { get; internal set; }
    public int Files { get; internal set; }
    public int Folders { get; internal set; }
    public Coverage Coverage { get; internal set; } = Coverage.Pending;
    internal List<int>? ChildIds { get; set; }
    public IReadOnlyList<int> Children => ChildIds ?? (IReadOnlyList<int>)Array.Empty<int>();
    public string Extension => IsDirectory ? "" : Path.GetExtension(Name).ToLowerInvariant();
}

public record ScanIssue(string Path, string Message);
public record ScanProgress(string Path, int Files, int Folders, int Warnings, TimeSpan Elapsed);

public sealed class ScanResult(string root)
{
    internal readonly List<DiskNode> Items = [];
    internal readonly List<ScanIssue> Messages = [];
    public string RootPath { get; } = root;
    public DiskNode Root => Items[0];
    public IReadOnlyList<DiskNode> Nodes => Items;
    public IReadOnlyList<ScanIssue> Issues => Messages;
    public int WarningCount { get; internal set; }
    public int SkippedCount { get; internal set; }
    public ScanStatus Status { get; internal set; }
    public TimeSpan Elapsed { get; internal set; }

    public string GetPath(int id)
    {
        if (id == 0) return RootPath;
        var segments = new Stack<string>();
        for (var node = Items[id]; node.ParentId >= 0; node = Items[node.ParentId])
            segments.Push(node.Name);
        var path = new StringBuilder(RootPath.TrimEnd(Path.DirectorySeparatorChar));
        foreach (var segment in segments) path.Append(Path.DirectorySeparatorChar).Append(segment);
        return path.ToString();
    }
}

public static class Display
{
    private static readonly string[] DecimalUnits = ["B", "KB", "MB", "GB", "TB", "PB", "EB"];
    private static readonly string[] BinaryUnits = ["B", "KiB", "MiB", "GiB", "TiB", "PiB", "EiB"];

    public static string Size(long bytes, bool binary = false)
    {
        var units = binary ? BinaryUnits : DecimalUnits;
        int step = binary ? 1024 : 1000;
        double value = bytes;
        int unit = 0;
        while (value >= step && unit < units.Length - 1) { value /= step; unit++; }
        return value.ToString(unit == 0 ? "N0" : "0.##", CultureInfo.CurrentCulture) + " " + units[unit];
    }

    public static string CoverageText(Coverage coverage) => coverage switch
    {
        Coverage.Complete => "取得済み", Coverage.Partial => "一部取得",
        Coverage.Link => "リンク・対象外", Coverage.CloudDirectory => "クラウド・対象外",
        Coverage.CloudFile => "クラウド", Coverage.Unavailable => "取得不可", _ => "未走査"
    };

    public static string Category(string extension) => extension.ToLowerInvariant() switch
    {
        ".mp4" or ".mov" or ".mkv" or ".avi" or ".webm" => "動画",
        ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".svg" or ".psd" or ".bmp" => "画像",
        ".wav" or ".flac" or ".mp3" or ".m4a" or ".aac" or ".ogg" => "音声",
        ".pdf" or ".docx" or ".xlsx" or ".pptx" or ".txt" or ".md" or ".csv" => "文書",
        ".zip" or ".rar" or ".7z" or ".tar" or ".gz" => "圧縮",
        ".cs" or ".ts" or ".tsx" or ".js" or ".json" or ".py" or ".java" or ".cpp" => "開発",
        ".exe" or ".msi" or ".dll" or ".msix" => "プログラム",
        ".iso" or ".vhd" or ".vhdx" or ".img" => "ディスクイメージ",
        ".db" or ".sqlite" or ".sqlite3" or ".mdb" or ".mdf" => "データベース",
        _ => "その他"
    };
}
