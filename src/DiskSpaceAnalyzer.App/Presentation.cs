using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using DiskSpaceAnalyzer.Core;

namespace DiskSpaceAnalyzer.App;

public record NavigationLink(string Key, string Title, Geometry Icon, bool Available);

public sealed class VolumeRow(Volume volume, bool binary)
{
    public Volume Volume { get; } = volume;
    public string Title => string.IsNullOrWhiteSpace(Volume.Label) ? $"ドライブ ({Volume.Root[..2]})" : $"{Volume.Label} ({Volume.Root[..2]})";
    public string Detail => (Volume.Type == System.IO.DriveType.Removable ? "リムーバブル" : "ローカルディスク")
        + (Volume.Format.Length > 0 ? "  ·  " + Volume.Format : "");
    public string Capacity => Volume.Total is long total ? Display.Size(total, binary) : "—";
    public string Free => Volume.Free is long free ? Display.Size(free, binary) : "—";
    public double Percent => Volume.Percent ?? 0;
    public string PercentText => Volume.Percent?.ToString("0.#") + (Volume.Percent.HasValue ? "%" : "—");
}

public sealed class NodeRow(ScanResult scan, DiskNode node, long? denominator, bool binary)
{
    public DiskNode Node => node;
    public int Id => node.Id;
    public string Name => node.Name;
    public string Path => scan.GetPath(node.Id);
    public string TypeIcon => node.IsDirectory ? "FolderIcon" : "FileIcon";
    public bool Folder => node.IsDirectory;
    public string Size => node.SizeKnown ? Display.Size(node.Bytes, binary) : "—";
    public string Share => node.SizeKnown && denominator > 0 ? (100d * node.Bytes / denominator.Value).ToString("0.#") + "%" : "—";
    public string Modified => node.ModifiedUtc?.ToLocalTime().ToString("yyyy/MM/dd HH:mm") ?? "—";
    public string Files => node.IsDirectory ? node.Files.ToString("N0") : "—";
    public string Extension => node.Extension;
    public string State => Display.CoverageText(node.Coverage);
}

public sealed class ExtensionRow(ExtensionGroup group, long denominator, bool binary)
{
    public ExtensionGroup Group => group;
    public string Name => group.Extension.Length == 0 ? "拡張子なし" : group.Extension;
    public string Category => group.Category;
    public string Size => Display.Size(group.Bytes, binary);
    public string Count => group.Count.ToString("N0");
    public string Unknown => group.Unknown.ToString("N0");
    public double ShareValue => denominator > 0 ? 100d * group.Bytes / denominator : 0;
    public string Share => denominator > 0 ? ShareValue.ToString("0.#") + "%" : "—";
}

public sealed class FolderBranch(ScanResult scan, DiskNode node) : INotifyPropertyChanged
{
    private List<FolderBranch>? _children;
    private bool _expanded, _selected, _marked;
    public DiskNode Node => node;
    public string Name => node.Name;
    public List<FolderBranch> Children => _children ??= node.Children.Select(i => scan.Nodes[i]).Where(n => n.IsDirectory)
        .OrderByDescending(n => n.Bytes).ThenBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase).Select(n => new FolderBranch(scan, n)).ToList();
    public bool Expanded { get => _expanded; set => Set(ref _expanded, value, nameof(Expanded)); }
    public bool Selected { get => _selected; set => Set(ref _selected, value, nameof(Selected)); }
    public bool Marked { get => _marked; set => Set(ref _marked, value, nameof(Marked)); }
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Set(ref bool field, bool value, string property)
    {
        if (field == value) return;
        field = value;
        PropertyChanged?.Invoke(this, new(property));
    }
}
