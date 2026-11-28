namespace DiskSpaceAnalyzer.Core;

public record MapItem(int Id, string Name, long Bytes, string Category);
public record MapTile(MapItem Item, double X, double Y, double Width, double Height);

public static class Treemap
{
    // Keep enough room for visible tiles. All remaining entries are still available in the directory list.
    public static List<MapItem> Items(ScanResult scan, int folder, int maximum = 72)
    {
        var nodes = scan.Nodes[folder].Children.Select(id => scan.Nodes[id]).Where(n => n.SizeKnown && n.Bytes > 0);
        var top = new PriorityQueue<DiskNode, (long, int)>();
        long rest = 0;
        int restCount = 0;
        foreach (var node in nodes)
        {
            top.Enqueue(node, (node.Bytes, -node.Id));
            if (top.Count > Math.Max(1, maximum - 1)) { rest += top.Dequeue().Bytes; restCount++; }
        }
        var items = top.UnorderedItems.Select(pair => new MapItem(pair.Element.Id, pair.Element.Name,
            pair.Element.Bytes, pair.Element.IsDirectory ? "フォルダー" : Display.Category(pair.Element.Extension))).ToList();
        if (restCount > 0) items.Add(new(-1, $"その他 {restCount:N0} 件", rest, "集約"));
        return items.OrderByDescending(item => item.Bytes).ThenBy(item => item.Id).ToList();
    }

    public static List<MapTile> Layout(IReadOnlyList<MapItem> sorted, double width, double height)
    {
        var tiles = new List<MapTile>(sorted.Count);
        if (width <= 0 || height <= 0 || sorted.Count == 0) return tiles;
        double total = sorted.Sum(item => (double)item.Bytes);
        if (total <= 0) return tiles;
        double factor = width * height / total, x = 0, y = 0;
        int first = 0;
        while (first < sorted.Count && width > 0 && height > 0)
        {
            double side = Math.Min(width, height);
            int end = first + 1;
            double largest = sorted[first].Bytes * factor, sum = largest;
            double worst = Aspect(sum, largest, largest, side);
            while (end < sorted.Count)
            {
                double next = sorted[end].Bytes * factor;
                double candidate = Aspect(sum + next, largest, next, side);
                if (candidate > worst) break;
                worst = candidate; sum += next; end++;
            }
            bool column = width >= height;
            double strip = end == sorted.Count ? (column ? width : height) : Math.Min(column ? width : height, sum / side);
            double offset = 0;
            for (int i = first; i < end; i++)
            {
                double length = i == end - 1 ? Math.Max(0, side - offset) : side * (sorted[i].Bytes * factor / sum);
                tiles.Add(column ? new(sorted[i], x, y + offset, strip, length) : new(sorted[i], x + offset, y, length, strip));
                offset += length;
            }
            if (column) { x += strip; width -= strip; } else { y += strip; height -= strip; }
            first = end;
        }
        return tiles;
    }

    private static double Aspect(double sum, double largest, double smallest, double side)
    {
        double ratio = side * side / (sum * sum);
        return Math.Max(largest * ratio, 1 / (smallest * ratio));
    }
}
