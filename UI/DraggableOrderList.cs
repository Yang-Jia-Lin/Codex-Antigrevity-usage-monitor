using System.Drawing.Drawing2D;

namespace CodexUsageMonitor.UI;

internal sealed record OrderEntry(object Key, string Label, CompactBarRenderer.ProviderKind Provider, Color AccentColor);

internal sealed class DraggableOrderList : Control
{
    private readonly List<OrderEntry> _items = [];
    private int _hoverIndex = -1;
    private int _dragIndex = -1;
    private int _dragY;
    private int _dropIndex = -1;

    private float _zoom = 1f;
    public event Action<IReadOnlyList<object>>? OrderChanged;
    public Color Accent { get; set; } = Color.DodgerBlue;
    public bool LightTheme { get; set; }

    public DraggableOrderList()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
    }

    private int RowHeight => Math.Max(28, (int)Math.Round(36 * _zoom * DeviceDpi / 96f));
    private int RowGap => Math.Max(3, (int)Math.Round(5 * _zoom * DeviceDpi / 96f));

    public void SetZoom(float zoom)
    {
        _zoom = Math.Clamp(zoom, 0.7f, 1.6f);
        UpdateListHeight();
        Invalidate();
    }

    private void UpdateListHeight()
    {
        Height = _items.Count == 0
            ? RowHeight
            : _items.Count * RowHeight + (_items.Count - 1) * RowGap + 4;
    }

    public void SetItems(IEnumerable<OrderEntry> items)
    {
        _items.Clear();
        _items.AddRange(items);
        _dragIndex = -1;
        _dropIndex = -1;
        _hoverIndex = -1;
        UpdateListHeight();
        Invalidate();
    }

    private Rectangle RowRect(int index) =>
        new(0, index * (RowHeight + RowGap), Math.Max(1, Width - 1), RowHeight);

    private int IndexAtY(int y)
    {
        if (_items.Count == 0) return -1;
        int stride = RowHeight + RowGap;
        int idx = y / stride;
        return Math.Clamp(idx, 0, _items.Count - 1);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.Clear(Parent?.BackColor ?? BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        if (_items.Count == 0)
        {
            TextRenderer.DrawText(g, "—", Font, ClientRectangle, SettingsPaint.Blend(BackColor, ForeColor, .45f),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }

        float scale = DeviceDpi / 96f;
        int iconSize = Math.Max(14, (int)Math.Round(16 * scale));

        for (int i = 0; i < _items.Count; i++)
        {
            if (i == _dragIndex)
                continue;

            int visualSlot = i;
            if (_dragIndex >= 0 && _dropIndex >= 0)
            {
                if (_dragIndex < _dropIndex && i > _dragIndex && i <= _dropIndex)
                    visualSlot = i - 1;
                else if (_dragIndex > _dropIndex && i >= _dropIndex && i < _dragIndex)
                    visualSlot = i + 1;
            }
            DrawItemRow(g, _items[i], RowRect(visualSlot), i == _hoverIndex && _dragIndex < 0, false, iconSize, scale);
        }

        if (_dragIndex >= 0 && _dragIndex < _items.Count)
        {
            int y = Math.Clamp(_dragY - RowHeight / 2, 0, Math.Max(0, Height - RowHeight));
            var floatRect = new Rectangle(2, y, Math.Max(1, Width - 5), RowHeight);
            DrawItemRow(g, _items[_dragIndex], floatRect, true, true, iconSize, scale);
        }
    }

    private void DrawItemRow(Graphics g, OrderEntry item, Rectangle rect, bool hover, bool dragging, int iconSize, float scale)
    {
        Color surface = SettingsPaint.Blend(BackColor, ForeColor, dragging ? .14f : hover ? .09f : .05f);
        SettingsPaint.Surface(g, rect, surface);
        if (dragging)
        {
            using var border = new Pen(Accent, 1.5f);
            using var path = SettingsPaint.Rounded(rect);
            g.DrawPath(border, path);
        }

        // Drag grip dots (⋮⋮)
        int gripX = rect.X + (int)Math.Round(12 * scale);
        int gripY = rect.Y + (rect.Height - (int)Math.Round(12 * scale)) / 2;
        using var gripBrush = new SolidBrush(SettingsPaint.Blend(BackColor, ForeColor, .42f));
        int dot = Math.Max(2, (int)Math.Round(2 * scale));
        int step = Math.Max(4, (int)Math.Round(4 * scale));
        for (int r = 0; r < 3; r++)
        for (int c = 0; c < 2; c++)
            g.FillEllipse(gripBrush, gripX + c * step, gripY + r * step, dot, dot);

        // Provider icon
        int iconX = gripX + (int)Math.Round(16 * scale);
        var iconRect = new Rectangle(iconX, rect.Y + (rect.Height - iconSize) / 2, iconSize, iconSize);
        bool hasCodex2 = _items.Any(it => it.Provider == CompactBarRenderer.ProviderKind.ChatGpt2);
        bool hasAgy2 = _items.Any(it => it.Provider is CompactBarRenderer.ProviderKind.Gemini2 or CompactBarRenderer.ProviderKind.Claude2);
        bool showSlotBadge = item.Provider is CompactBarRenderer.ProviderKind.ChatGpt or CompactBarRenderer.ProviderKind.ChatGpt2
            ? hasCodex2
            : hasAgy2;
        CompactBarRenderer.DrawProviderIcon(g, item.Provider, iconRect, LightTheme, scale, showSlotBadge);

        // Accent swatch pill
        int dotW = Math.Max(6, (int)Math.Round(7 * scale));
        int textX = iconRect.Right + (int)Math.Round(10 * scale);
        var textRect = new Rectangle(textX, rect.Y, rect.Right - textX - (int)Math.Round(24 * scale), rect.Height);
        TextRenderer.DrawText(g, item.Label, Font, textRect, ForeColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

        using var colorBrush = new SolidBrush(item.AccentColor);
        g.FillEllipse(colorBrush, rect.Right - dotW - (int)Math.Round(12 * scale), rect.Y + (rect.Height - dotW) / 2, dotW, dotW);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || _items.Count <= 1) return;
        int idx = IndexAtY(e.Y);
        if (idx < 0) return;
        _dragIndex = idx;
        _dropIndex = idx;
        _dragY = e.Y;
        Capture = true;
        Cursor = Cursors.SizeNS;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragIndex >= 0)
        {
            _dragY = e.Y;
            _dropIndex = IndexAtY(e.Y);
            Invalidate();
            return;
        }
        int nextHover = ClientRectangle.Contains(e.Location) ? IndexAtY(e.Y) : -1;
        if (nextHover != _hoverIndex)
        {
            _hoverIndex = nextHover;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragIndex < 0) return;
        int from = _dragIndex;
        int to = _dropIndex;
        _dragIndex = -1;
        _dropIndex = -1;
        Capture = false;
        Cursor = Cursors.Hand;

        if (from != to && to >= 0 && to < _items.Count)
        {
            OrderEntry moved = _items[from];
            _items.RemoveAt(from);
            _items.Insert(to, moved);
            OrderChanged?.Invoke(_items.Select(x => x.Key).ToArray());
        }
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_dragIndex < 0)
        {
            _hoverIndex = -1;
            Invalidate();
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        SettingsForm.ScrollParent(this, e);
        base.OnMouseWheel(e);
    }
}
