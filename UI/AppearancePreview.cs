using System.Drawing.Drawing2D;
using CodexUsageMonitor.Models;

namespace CodexUsageMonitor.UI;

internal sealed class AppearancePreview : Panel
{
    private readonly PreviewCanvas _canvas;
    private readonly PreviewHorizontalScrollBar _horizontalScroll;
    private readonly System.Windows.Forms.Timer _rebuildTimer = new() { Interval = 45 };
    private int _horizontalOffset;
    internal AppSettings Settings { get; }
    internal UsageSnapshot Snapshot { get; set; } = UsageSnapshot.Waiting;
    internal SystemUsageSnapshot SystemUsage { get; set; } = SystemUsageSnapshot.Empty;

    public AppearancePreview(AppSettings settings)
    {
        Settings = settings;
        Width = 600;
        Height = 110;
        BorderStyle = BorderStyle.None;
        _canvas = new PreviewCanvas(this) { Location = Point.Empty };
        _horizontalScroll = new PreviewHorizontalScrollBar(SetHorizontalOffset) { Height = 12, Visible = false };
        Controls.Add(_canvas);
        Controls.Add(_horizontalScroll);
        _horizontalScroll.BringToFront();
        _rebuildTimer.Tick += (_, _) =>
        {
            _rebuildTimer.Stop();
            RefreshPreviewImmediate();
        };
    }

    internal void RefreshPreview(bool immediate = false)
    {
        if (immediate)
        {
            _rebuildTimer.Stop();
            RefreshPreviewImmediate();
            return;
        }
        _rebuildTimer.Stop();
        _rebuildTimer.Start();
    }

    private void RefreshPreviewImmediate()
    {
        float dpi = DeviceDpi / 96f;
        Size size = CompactBarRenderer.CalculateSize(Settings, dpi, (int)(48 * dpi));
        Size bar = CompactBarForm.ScaleSize(size, Settings.CompactBarScalePercent);
        int pad = (int)Math.Round(24 * dpi);
        _canvas.Size = new Size(Math.Max(ClientSize.Width - 2, bar.Width + pad * 2), bar.Height + pad * 2);
        int maximum = Math.Max(0, _canvas.Width - ClientSize.Width);
        _horizontalOffset = Math.Clamp(_horizontalOffset, 0, maximum);
        _canvas.Location = new Point(-_horizontalOffset, 0);
        _horizontalScroll.Visible = maximum > 0;
        _horizontalScroll.Bounds = new Rectangle(0, _canvas.Height, ClientSize.Width, 12);
        _horizontalScroll.SetRange(_horizontalOffset, maximum, ClientSize.Width);
        Height = Math.Clamp(_canvas.Height + (_horizontalScroll.Visible ? 16 : 2), (int)(86 * dpi), (int)(220 * dpi));
        _canvas.RebuildCache();
        _canvas.Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _rebuildTimer.Stop();
            _rebuildTimer.Dispose();
        }
        base.Dispose(disposing);
    }

    private void SetHorizontalOffset(int value)
    {
        int maximum = Math.Max(0, _canvas.Width - ClientSize.Width);
        _horizontalOffset = Math.Clamp(value, 0, maximum);
        _canvas.Location = new Point(-_horizontalOffset, 0);
        _horizontalScroll.SetRange(_horizontalOffset, maximum, ClientSize.Width);
    }

    internal sealed class PreviewCanvas : Control
    {
        private readonly AppearancePreview _owner;
        private Bitmap? _cachedBarBitmap;
        private Size _cachedScaledSize;
        private bool _cachedLight;
        private Bitmap? _checkerTileBitmap;
        private TextureBrush? _checkerBrush;
        private (bool Light, int Cell) _checkerKey;
        private float DpiScale => DeviceDpi / 96f;

        public PreviewCanvas(AppearancePreview owner)
        {
            _owner = owner;
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
        }

        internal void RebuildCache()
        {
            AppSettings resolved = AppearanceTheme.Resolve(_owner.Settings);
            _cachedLight = CompactBarTheme.IsLight(resolved.ThemeVariant);

            Size size = CompactBarRenderer.CalculateSize(resolved, DpiScale, (int)(48 * DpiScale));
            Size scaled = CompactBarForm.ScaleSize(size, resolved.CompactBarScalePercent);
            _cachedScaledSize = scaled;

            _cachedBarBitmap?.Dispose();
            _cachedBarBitmap = null;
            if (size.Width <= 1 || size.Height <= 1)
                return;

            var bitmap = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            bitmap.SetResolution(DeviceDpi, DeviceDpi);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                CompactBarRenderer.Draw(g, size, resolved, _owner.Snapshot, _owner.SystemUsage, DpiScale, themeResolved: true);
            }
            _cachedBarBitmap = bitmap;
        }

        private TextureBrush GetCheckerBrush(bool light, int cell)
        {
            var key = (light, cell);
            if (_checkerBrush is not null && _checkerKey == key)
                return _checkerBrush;

            _checkerBrush?.Dispose();
            _checkerTileBitmap?.Dispose();

            Color tileA = light ? Color.FromArgb(234, 238, 243) : Color.FromArgb(28, 31, 37);
            Color tileB = light ? Color.FromArgb(222, 227, 234) : Color.FromArgb(35, 39, 46);
            var tile = new Bitmap(cell * 2, cell * 2, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(tile))
            using (var brushA = new SolidBrush(tileA))
            using (var brushB = new SolidBrush(tileB))
            {
                g.FillRectangle(brushA, 0, 0, cell * 2, cell * 2);
                g.FillRectangle(brushB, cell, 0, cell, cell);
                g.FillRectangle(brushB, 0, cell, cell, cell);
            }
            _checkerTileBitmap = tile;
            _checkerBrush = new TextureBrush(tile, WrapMode.Tile);
            _checkerKey = key;
            return _checkerBrush;
        }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            RebuildCache();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (_cachedBarBitmap is null)
                RebuildCache();

            int cell = Math.Max(8, (int)Math.Round(10 * DpiScale));
            e.Graphics.FillRectangle(GetCheckerBrush(_cachedLight, cell), ClientRectangle);

            if (_cachedBarBitmap is not null && _cachedScaledSize.Width > 1 && _cachedScaledSize.Height > 1)
            {
                int xPos = Math.Max((int)Math.Round(16 * DpiScale), (Width - _cachedScaledSize.Width) / 2);
                int yPos = Math.Max(4, (Height - _cachedScaledSize.Height) / 2);
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                e.Graphics.DrawImage(_cachedBarBitmap, new Rectangle(xPos, yPos, _cachedScaledSize.Width, _cachedScaledSize.Height));
            }

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath borderPath = SettingsPaint.Rounded(new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1)), 8))
            using (var borderPen = new Pen(Color.FromArgb(32, ForeColor), 1))
                e.Graphics.DrawPath(borderPen, borderPath);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            SettingsForm.ScrollParent(this, e);
            base.OnMouseWheel(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _cachedBarBitmap?.Dispose();
                _cachedBarBitmap = null;
                _checkerBrush?.Dispose();
                _checkerBrush = null;
                _checkerTileBitmap?.Dispose();
                _checkerTileBitmap = null;
            }
            base.Dispose(disposing);
        }
    }

    private sealed class PreviewHorizontalScrollBar : Control
    {
        private readonly Action<int> _setValue;
        private int _value, _maximum, _viewport;
        private bool _hover, _dragging;
        private int _dragOriginX, _dragOriginValue;

        public PreviewHorizontalScrollBar(Action<int> setValue)
        {
            _setValue = setValue;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
        }

        internal void SetRange(int value, int maximum, int viewport)
        {
            _value = value; _maximum = maximum; _viewport = viewport; Invalidate();
        }

        private Rectangle Thumb()
        {
            int trackWidth = Math.Max(1, Width - 12);
            int thumbWidth = _maximum <= 0 ? trackWidth : Math.Max(36, trackWidth * _viewport / Math.Max(1, _viewport + _maximum));
            int travel = Math.Max(0, trackWidth - thumbWidth);
            int x = 6 + (_maximum <= 0 ? 0 : travel * _value / _maximum);
            return new Rectangle(x, 4, thumbWidth, Math.Max(4, Height - 7));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent?.BackColor ?? BackColor);
            using var track = new Pen(SettingsPaint.Blend(BackColor, ForeColor, .10f), 3)
            { StartCap = LineCap.Round, EndCap = LineCap.Round };
            e.Graphics.DrawLine(track, 7, Height / 2, Width - 7, Height / 2);
            Color color = SettingsPaint.Blend(BackColor, ForeColor, _dragging ? .48f : _hover ? .36f : .25f);
            SettingsPaint.Surface(e.Graphics, Thumb(), color);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; if (!_dragging) Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Rectangle thumb = Thumb();
            if (thumb.Contains(e.Location)) { _dragging = true; _dragOriginX = e.X; _dragOriginValue = _value; Capture = true; }
            else
            {
                int travel = Math.Max(1, Width - 12 - thumb.Width);
                _setValue((e.X - 6 - thumb.Width / 2) * _maximum / travel);
            }
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_dragging) return;
            int travel = Math.Max(1, Width - 12 - Thumb().Width);
            _setValue(_dragOriginValue + (e.X - _dragOriginX) * _maximum / travel);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            _dragging = false; Capture = false; Invalidate();
        }
    }
}
