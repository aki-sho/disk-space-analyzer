namespace DiskSpaceAnalyzer.Core;

public enum Listing { Folder, Largest, Search }
public enum SortField { Name, Bytes, Modified, Files, Extension, Coverage }
public record Query(string Name = "", string Extension = "", long? MinBytes = null, long? MaxBytes = null);
public record ExtensionGroup(string Extension, string Category, long Bytes, int Count, int Unknown);

public static class Analysis
{
    public static List<DiskNode> List(ScanResult scan, Listing view, int folder, Query query, int rankLimit,
        SortField field, bool descending, CancellationToken token = default)
    {
        IEnumerable<DiskNode> source = view == Listing.Folder
            ? scan.Nodes[folder].Children.Select(i => scan.Nodes[i])
            : scan.Nodes.Skip(1);
        string extension = query.Extension.Trim().TrimStart('*');
        if (extension.Length > 0 && extension[0] != '.') extension = "." + extension;
        var matches = new List<DiskNode>();
        foreach (var node in source)
        {
            token.ThrowIfCancellationRequested();
            if (view == Listing.Largest && (node.IsDirectory || !node.SizeKnown)) continue;
            if (view == Listing.Search)
            {
                if (!node.Name.Contains(query.Name.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                if (extension.Length > 0 && (node.IsDirectory || (extension == "."
                    ? node.Extension.Length != 0 : !node.Extension.Equals(extension, StringComparison.OrdinalIgnoreCase)))) continue;
                if ((query.MinBytes.HasValue || query.MaxBytes.HasValue) && !node.SizeKnown) continue;
                if (node.Bytes < query.MinBytes || node.Bytes > query.MaxBytes) continue;
            }
            matches.Add(node);
        }
        if (view == Listing.Largest)
            matches = matches.OrderByDescending(n => n.Bytes).ThenBy(n => n.Id).Take(rankLimit).ToList();
        matches.Sort((a, b) =>
        {
            if (field == SortField.Bytes && a.SizeKnown != b.SizeKnown) return a.SizeKnown ? -1 : 1;
            int cmp = field switch
            {
                SortField.Bytes => a.Bytes.CompareTo(b.Bytes),
                SortField.Modified => Nullable.Compare(a.ModifiedUtc, b.ModifiedUtc),
                SortField.Files => a.Files.CompareTo(b.Files),
                SortField.Extension => StringComparer.OrdinalIgnoreCase.Compare(a.Extension, b.Extension),
                SortField.Coverage => a.Coverage.CompareTo(b.Coverage),
                _ => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name)
            };
            return cmp != 0 ? (descending ? -cmp : cmp) : a.Id.CompareTo(b.Id);
        });
        token.ThrowIfCancellationRequested();
        return matches;
    }

    public static List<ExtensionGroup> Extensions(ScanResult scan, CancellationToken token = default)
    {
        var groups = new Dictionary<string, (long Bytes, int Count, int Unknown)>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in scan.Nodes)
        {
            token.ThrowIfCancellationRequested();
            if (file.IsDirectory) continue;
            var ext = file.Extension;
            groups.TryGetValue(ext, out var total);
            groups[ext] = (checked(total.Bytes + (file.SizeKnown ? file.Bytes : 0)), total.Count + 1,
                total.Unknown + (file.SizeKnown ? 0 : 1));
        }
        return groups.Select(pair => new ExtensionGroup(pair.Key, Display.Category(pair.Key), pair.Value.Bytes,
            pair.Value.Count, pair.Value.Unknown)).OrderByDescending(g => g.Bytes).ThenBy(g => g.Extension).ToList();
    }
}
