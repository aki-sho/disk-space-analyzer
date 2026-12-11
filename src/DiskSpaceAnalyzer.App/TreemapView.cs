using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using DiskSpaceAnalyzer.Core;

namespace DiskSpaceAnalyzer.App;

public sealed class TreemapView : FrameworkElement
{
    private const string MapName = "ツリーマップ";
    private static readonly string[] FolderColors = ["#305BA0", "#167D87", "#5264B2", "#397398", "#466FA4", "#526F88"];
    private static readonly Dictionary<string, string> CategoryColors = new()
    {
        ["動画"] = "#6551A8", ["画像"] = "#117F79", ["音声"] = "#A34478", ["文書"] = "#376BB4",
        ["圧縮"] = "#94622D", ["開発"] = "#4D697B", ["プログラム"] = "#445986", ["その他"] = "#5D718D"
    };
    private static readonly Typeface Face = new("Segoe UI, Yu Gothic UI");
    private static readonly Dictionary<string, SolidColorBrush> BrushesByColor = [];
    private IReadOnlyList<MapItem> _items = [];
    private List<MapTile> _tiles = [];
    private int? _selected, _hover;
    private bool _binary;

    public TreemapView()
    {
        Focusable = true;
        AutomationProperties.SetName(this, MapName);
        AutomationProperties.SetHelpText(this, "矢印キーで項目を選択できます。Enter キーで選択したフォルダーを開きます。");
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
    }

    public event Action<int, bool>? ItemActivated;
    public void SetItems(IReadOnlyList<MapItem> items, bool binary)
    {
        _items = items; _binary = binary; _selected = _hover = null; ToolTip = null;
        UpdateAccessibleName();
        InvalidateVisual();
    }
    public void Select(int? id)
    {
        if (_selected == id) return;
        _selected = id;
        UpdateAccessibleName();
        InvalidateVisual();
    }

    private void UpdateAccessibleName()
    {
        string previous = AutomationProperties.GetName(this);
        var item = _items.FirstOrDefault(item => item.Id == _selected);
        string current = item == null ? MapName : $"{MapName}。{item.Name}、{item.Category}、{Display.Size(item.Bytes, _binary)}";
        if (previous == current) return;
        AutomationProperties.SetName(this, current);
        if (UIElementAutomationPeer.FromElement(this) is { } peer)
        {
            peer.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, previous, current);
            if (IsKeyboardFocused) peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new MapAutomationPeer(this);

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Keyboard.Modifiers == ModifierKeys.None && HandleKey(e.Key)) e.Handled = true;
    }

    internal bool HandleKey(Key key)
    {
        if (key is not (Key.Left or Key.Up or Key.Right or Key.Down or Key.Home or Key.End or Key.Enter)) return false;
        var choices = _items.Where(item => item.Id >= 0).Select(item => item.Id).ToArray();
        if (choices.Length == 0) return false;
        int index = Array.IndexOf(choices, _selected ?? -1);
        int next = key switch
        {
            Key.Home => 0,
            Key.End => choices.Length - 1,
            Key.Left or Key.Up => Math.Max(0, index - 1),
            Key.Right or Key.Down => Math.Min(choices.Length - 1, index + 1),
            _ => Math.Max(0, index)
        };
        Select(choices[next]);
        ItemActivated?.Invoke(choices[next], key == Key.Enter);
        return true;
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(Brushes.White, null, new Rect(RenderSize));
        _tiles = Treemap.Layout(_items, ActualWidth, ActualHeight);
        if (_tiles.Count == 0 && ActualWidth > 210 && ActualHeight > 25)
        {
            var empty = Label("面積で表示できる項目がありません", 12, Brushes.SlateGray);
            dc.DrawText(empty, new(Math.Max(4, (ActualWidth - empty.Width) / 2), (ActualHeight - empty.Height) / 2));
        }
        for (int i = 0; i < _tiles.Count; i++)
        {
            var tile = _tiles[i];
            var item = tile.Item;
            var rect = new Rect(tile.X + 0.65, tile.Y + 0.65, Math.Max(0, tile.Width - 1.3), Math.Max(0, tile.Height - 1.3));
            if (rect.Width < 0.5 || rect.Height < 0.5) continue;
            string color = item.Id < 0 ? "#758498" : item.Category == "フォルダー" ? FolderColors[i % FolderColors.Length]
                : CategoryColors.GetValueOrDefault(item.Category, "#486384");
            if (!BrushesByColor.TryGetValue(color, out var brush))
            {
                brush = new((Color)ColorConverter.ConvertFromString(color)); brush.Freeze(); BrushesByColor[color] = brush;
            }
            dc.DrawRoundedRectangle(brush, null, rect, 3, 3);
            if (item.Id == _selected || item.Id == _hover)
            {
                if (rect.Width > 5 && rect.Height > 5)
                {
                    var outline = rect; outline.Inflate(-2, -2);
                    dc.DrawRoundedRectangle(null, new Pen(Brushes.White, 2), outline, 2, 2);
                }
            }
            if (rect.Width < 40 || rect.Height < 22) continue;
            var name = Label(item.Name, 12, Brushes.White);
            name.MaxTextWidth = Math.Max(1, rect.Width - 14);
            name.Trimming = TextTrimming.CharacterEllipsis; name.MaxLineCount = 1;
            dc.DrawText(name, new(rect.X + 7, rect.Y + 3));
            if (rect.Height >= 43 && rect.Width > 55)
            {
                var size = Label(Display.Size(item.Bytes, _binary), 11, Brushes.White);
                if (size.Width < rect.Width - 14) dc.DrawText(size, new(rect.X + 7, rect.Y + 22));
            }
        }
        if (IsKeyboardFocused && ActualWidth > 4 && ActualHeight > 4)
            dc.DrawRectangle(null, new Pen(SystemColors.HighlightBrush, 2), new Rect(1, 1, ActualWidth - 2, ActualHeight - 2));
    }
    private FormattedText Label(string text, double size, Brush brush) => new(text, CultureInfo.CurrentUICulture,
        FlowDirection.LeftToRight, Face, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
    private MapItem? Hit(Point p) => _tiles.FirstOrDefault(t => p.X >= t.X && p.X < t.X + t.Width && p.Y >= t.Y && p.Y < t.Y + t.Height)?.Item;
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var item = Hit(e.GetPosition(this));
        if (item?.Id == _hover) return;
        _hover = item?.Id; ToolTip = item == null ? null : item.Name + "\n" + Display.Size(item.Bytes, _binary);
        Cursor = item?.Id >= 0 ? Cursors.Hand : Cursors.Arrow; InvalidateVisual();
    }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); _hover = null; InvalidateVisual(); }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (Hit(e.GetPosition(this)) is { Id: >= 0 } item)
        {
            Focus();
            Select(item.Id);
            ItemActivated?.Invoke(item.Id, e.ClickCount == 2);
        }
    }

    private sealed class MapAutomationPeer(TreemapView owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => nameof(TreemapView);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
        protected override bool IsContentElementCore() => true;
    }
}
