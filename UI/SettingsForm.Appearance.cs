using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using CodexUsageMonitor.Models;

namespace CodexUsageMonitor.UI;

public sealed partial class SettingsForm
{
    private void BuildAppearanceTab(FlowLayoutPanel content)
    {
        // Section 1: 实时预览
        FlowLayoutPanel previewRows = CreateSection(content, "PreviewTitle");
        _appearancePreview = new AppearancePreview(_draft);
        previewRows.Controls.Add(_appearancePreview);

        // Section 2: 主题与缩放
        FlowLayoutPanel themeRows = CreateSection(content, "ThemeAndScaleSection");
        _modesPanel = new FlowLayoutPanel { Width = 580, Height = 114, WrapContents = false, Margin = new Padding(0, 4, 0, 10) };
        for (int i = 0; i < 3; i++)
        {
            int mode = i;
            var card = new SettingsButton { Width = 180, Height = 106, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 0, 10, 0) };
            card.OverlayPaint += (_, e) => DrawModeCard(e.Graphics, card, mode);
            card.Click += (_, _) =>
            {
                _draft.FollowSystemTheme = mode == 0;
                ThemeVariant variant = mode == 0 ? AppearanceTheme.SystemVariant() : mode == 1 ? ThemeVariant.Dark : ThemeVariant.Light;
                if (mode == 0) _lastSystemVariant = variant;
                if (!CompactBarPaletteCatalog.Supports(_draft.CodexPalette, variant))
                    variant = CompactBarPaletteCatalog.DefaultVariant(_draft.CodexPalette);
                ApplyColorThemeDefaults(_draft, _draft.CodexPalette, variant, preserveMetricFillColors: true);
                LoadValuesFromDraft();
                RaisePreview();
            };
            _modeCards.Add(card);
            _modesPanel.Controls.Add(card);
        }
        themeRows.Controls.Add(_modesPanel);

        _codexPalette.ItemHeight = 32;
        _codexPalette.DrawItem += DrawPaletteItem;
        _codexPalette.Items.AddRange(PaletteNames());
        themeRows.Controls.Add(MakeRow("CodexPalette", _codexPalette));

        var scaleEditor = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
        scaleEditor.Controls.AddRange([_compactBarScaleSlider, _compactBarScale]);
        themeRows.Controls.Add(MakeRow("CompactBarScale", scaleEditor));

        // Section 3: 背景与样式
        FlowLayoutPanel bgRows = CreateSection(content, "BackgroundAndStyleSection");
        _compactBarStyle.Items.AddRange(StyleNames());
        _transparentBg.Text = "";
        bgRows.Controls.Add(MakeRow("CompactBarStyle", _compactBarStyle));
        bgRows.Controls.Add(MakeRow("TransparentBackground", _transparentBg));
        bgRows.Controls.Add(CreateColorRow("RectangleBackground", () => _draft.BackgroundColor, v =>
        {
            _draft.BackgroundColor = v;
            if (HexColor.ParseOrDefault(v, Color.Transparent).A > 5 && _draft.TransparentBackground)
            {
                _draft.TransparentBackground = false;
                _loadingControls = true;
                _transparentBg.Checked = false;
                _loadingControls = false;
            }
        }));

        var resetBg = new SettingsButton { AutoSize = true, Text = T("ResetAction") };
        resetBg.Click += (_, _) =>
        {
            _draft.BackgroundColor = CompactBarTheme.DefaultBackground(_draft.CompactBarStyle, _draft.CodexPalette, _draft.ThemeVariant);
            _draft.TransparentBackground = false;
            LoadValuesFromDraft();
            RaisePreview();
        };
        bgRows.Controls.Add(MakeRow("UseThemeBackground", resetBg));

        // Section 4: 各项目进度条颜色
        FlowLayoutPanel colorRows = CreateSection(content, "MetricColorsSection");
        var resetColorful = new SettingsButton { AutoSize = true };
        SetLocalizationKey(resetColorful, "ResetColorfulAction");
        resetColorful.Click += (_, _) =>
        {
            AppSettings.ApplyDefaultMetricColors(_draft);
            LoadValuesFromDraft();
            RaisePreview();
        };
        colorRows.Controls.Add(MakeRow("DefaultColorfulPalette", resetColorful));

        foreach (DisplayItemId item in AppSettings.AllItemIds)
        {
            DisplayItemId captured = item;
            Control row = CreateColorRow(
                "Color_" + item,
                () => _draft.MetricFor(captured).FillColor,
                v => _draft.MetricFor(captured).FillColor = v);
            _metricColorRows.Add((item, row));
            colorRows.Controls.Add(row);
        }
    }

    private Control CreateColorRow(string labelKey, Func<string> getter, Action<string> setter)
    {
        Color selected = HexColor.ParseOrDefault(getter(), Color.Gray);
        var choose = new SettingsButton { Width = 148, Height = 28, UseVisualStyleBackColor = false, Tag = "color-swatch" };
        void UpdateButton()
        {
            choose.BackColor = Color.FromArgb(255, selected.R, selected.G, selected.B);
            double luminance = selected.R * 0.299 + selected.G * 0.587 + selected.B * 0.114;
            choose.ForeColor = luminance >= 150d ? Color.Black : Color.White;
            choose.Text = HexColor.Format(selected, includeAlpha: selected.A != 255);
        }
        _colorButtonUpdates.Add(UpdateButton);
        _refreshDraftEditors.Add(() => { selected = HexColor.ParseOrDefault(getter(), Color.Gray); UpdateButton(); });
        choose.Click += (_, _) =>
        {
            using var dialog = new ColorPickerDialog(selected, _displayLanguage);
            Color original = selected;
            dialog.SelectedColorChanged += (_, _) =>
            {
                selected = dialog.SelectedColor;
                setter(HexColor.Format(selected, includeAlpha: true));
                UpdateButton();
                RefreshOrderList();
                RaisePreview();
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                selected = original;
                setter(HexColor.Format(selected, includeAlpha: true));
                UpdateButton();
                RefreshOrderList();
                RaisePreview();
                return;
            }
            selected = dialog.SelectedColor;
            setter(HexColor.Format(selected, includeAlpha: true));
            UpdateButton();
            RefreshOrderList();
            RaisePreview();
        };
        Control row = MakeRow(labelKey, choose);
        UpdateButton();
        return row;
    }

    private void ConfigureSidebarTabs()
    {
        _tabs.Alignment = TabAlignment.Left;
        _tabs.SizeMode = TabSizeMode.Fixed;
        _tabs.ItemSize = new Size(44, 126);
        _tabs.DrawMode = TabDrawMode.OwnerDrawFixed;
        _tabs.DrawItem += (_, e) =>
        {
            Color sidebar = SettingsPaint.Blend(BackColor, ForeColor, .035f);
            using var background = new SolidBrush(sidebar);
            e.Graphics.FillRectangle(background, e.Bounds);
            bool hover = e.Bounds.Contains(_tabs.PointToClient(Cursor.Position));
            if (e.Index == _tabs.SelectedIndex || hover)
                SettingsPaint.Surface(e.Graphics, Rectangle.Inflate(e.Bounds, -8, -4), SettingsPaint.Blend(sidebar, ForeColor, hover ? .12f : .08f));
            TextRenderer.DrawText(e.Graphics, _tabs.TabPages[e.Index].Text, Font, Rectangle.Inflate(e.Bounds, -18, 0), ForeColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        };
    }

    private void RefreshAppearance()
    {
        var resolved = AppearanceTheme.Resolve(_draft);
        if (!ReferenceEquals(resolved, _draft))
        {
            _draft.ThemeVariant = resolved.ThemeVariant;
            _draft.BackgroundColor = resolved.BackgroundColor;
            foreach (DisplayItemId id in AppSettings.AllItemIds)
                AppSettings.CopyMetricInto(resolved.MetricFor(id), _draft.MetricFor(id));
            LoadValuesFromDraft();
        }
        RefreshAllPreviews();
        ApplyWindowTheme();
        foreach (var card in _modeCards) card.Invalidate();
    }

    private void RefreshSystemThemeIfChanged()
    {
        if (!Visible || !_draft.FollowSystemTheme) return;
        ThemeVariant current = AppearanceTheme.SystemVariant();
        if (_lastSystemVariant == current) return;
        _lastSystemVariant = current;
        RefreshAppearance();
        _pendingPreview = _draft.Copy();
        if (!_previewTimer.Enabled) _previewTimer.Start();
    }

    private void ApplyWindowTheme()
    {
        ThemeVariant resolvedVariant = AppearanceTheme.Resolve(_draft).ThemeVariant;
        var colors = CompactBarPaletteCatalog.Get(_draft.CodexPalette, resolvedVariant);
        Color background = HexColor.ParseOrDefault(colors.Background, Color.Black);
        Color foreground = HexColor.ParseOrDefault(colors.Foreground, Color.White);
        Color surface = SettingsPaint.Blend(background, foreground, .045f);
        Color editor = SettingsPaint.Blend(background, foreground, .08f);
        Color accent = HexColor.ParseOrDefault(colors.Accent, foreground);
        var themeKey = (_draft.CodexPalette, resolvedVariant, background.ToArgb(), foreground.ToArgb());

        void Apply(Control control)
        {
            if (control.Tag is not string tag || tag != "color-swatch")
            {
                control.BackColor = control is Button or SettingsComboBox or SettingsNumericUpDown or TextBox ? editor
                    : control is SettingsSection ? surface
                    : control.Parent is TabControl ? background
                    : control.Parent?.BackColor ?? background;
                control.ForeColor = foreground;
            }
            if (control is SettingsButton themedButton) themedButton.Accent = accent;
            if (control is SettingsComboBox combo) combo.Accent = accent;
            if (control is SettingsToggle toggle) toggle.Accent = accent;
            if (control is SettingsTrackBar slider) slider.Accent = accent;
            if (control is DraggableOrderList orderList) { orderList.Accent = accent; orderList.LightTheme = CompactBarTheme.IsLight(resolvedVariant); }
            if (control is Button button)
            {
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderColor = surface;
                button.FlatAppearance.MouseOverBackColor = SettingsPaint.Blend(editor, foreground, .12f);
                button.FlatAppearance.MouseDownBackColor = SettingsPaint.Blend(editor, foreground, .2f);
            }
            if (control is LinkLabel link)
            {
                link.LinkColor = CompactBarTheme.IsLight(resolvedVariant)
                    ? accent
                    : SettingsPaint.Blend(accent, Color.White, .38f);
                link.ActiveLinkColor = foreground;
            }
            foreach (Control child in control.Controls) Apply(child);
        }

        if (_appliedWindowTheme != themeKey)
        {
            SuspendLayout();
            try
            {
                BackColor = background;
                _currentAccent = accent;
                _currentEditorBg = editor;
                _currentForeground = foreground;
                Apply(this);
                RefreshAccountStatusVisuals();
                _appliedWindowTheme = themeKey;
            }
            finally { ResumeLayout(performLayout: true); }
        }
        if (IsHandleCreated)
        {
            int dark = CompactBarTheme.IsLight(resolvedVariant) ? 0 : 1;
            int caption = ColorTranslator.ToWin32(background);
            int text = ColorTranslator.ToWin32(foreground);
            DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
            DwmSetWindowAttribute(Handle, 35, ref caption, sizeof(int));
            DwmSetWindowAttribute(Handle, 36, ref text, sizeof(int));
        }
    }

    private void DrawPaletteItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        var colors = CompactBarPaletteCatalog.Get(PaletteValues[e.Index], AppearanceTheme.Resolve(_draft).ThemeVariant);
        using var background = new SolidBrush((e.State & DrawItemState.Selected) != 0 ? SettingsPaint.Blend(_codexPalette.BackColor, ForeColor, .14f) : _codexPalette.BackColor);
        e.Graphics.FillRectangle(background, e.Bounds);
        int swatchSize = Math.Max(1, Math.Min(24, e.Bounds.Height - 8));
        var swatch = new Rectangle(e.Bounds.X + 6, e.Bounds.Y + (e.Bounds.Height - swatchSize) / 2, swatchSize, swatchSize);
        Color swatchColor = HexColor.ParseOrDefault(colors.Background, Color.White);
        using var fill = new SolidBrush(swatchColor);
        using var border = new Pen(SettingsPaint.Blend(swatchColor, ForeColor, .22f));
        SmoothingMode prev = e.Graphics.SmoothingMode;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.FillEllipse(fill, swatch);
        e.Graphics.DrawEllipse(border, swatch.X, swatch.Y, swatch.Width - 1, swatch.Height - 1);
        e.Graphics.SmoothingMode = prev;
        TextRenderer.DrawText(e.Graphics, "Aa", Font, swatch, HexColor.ParseOrDefault(colors.Accent, Color.Green), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(e.Graphics, PaletteNames()[e.Index], Font, new Rectangle(e.Bounds.X + 37, e.Bounds.Y, e.Bounds.Width - 37, e.Bounds.Height), ForeColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        if ((e.State & DrawItemState.ComboBoxEdit) == 0 && e.Index == _codexPalette.SelectedIndex)
            TextRenderer.DrawText(e.Graphics, "✓", Font, new Rectangle(e.Bounds.Right - 24, e.Bounds.Y, 22, e.Bounds.Height), ForeColor, TextFormatFlags.VerticalCenter);
        e.DrawFocusRectangle();
    }

    private void DrawModeCard(Graphics graphics, Button card, int mode)
    {
        bool selected = _draft.FollowSystemTheme ? mode == 0 : mode == (_draft.ThemeVariant == ThemeVariant.Light ? 2 : 1);
        if (selected)
        {
            using var border = new Pen(HexColor.ParseOrDefault(CompactBarPaletteCatalog.Get(_draft.CodexPalette, _draft.ThemeVariant).Accent, Color.Green), 2);
            using var outline = SettingsPaint.Rounded(new Rectangle(2, 2, card.Width - 5, card.Height - 5));
            graphics.DrawPath(border, outline);
        }
        for (int half = 0; half < 2; half++)
        {
            bool light = mode == 2 || (mode == 0 && half == 0);
            var colors = CompactBarPaletteCatalog.Get(_draft.CodexPalette, light ? ThemeVariant.Light : ThemeVariant.Dark);
            Color bg = light ? Color.FromArgb(244, 244, 240) : Color.FromArgb(30, 35, 38);
            int x = 14 + half * (card.Width - 28) / 2;
            int width = (card.Width - 28) / 2;
            using var fill = new SolidBrush(bg);
            using var accent = new SolidBrush(HexColor.ParseOrDefault(colors.Accent, Color.Green));
            using var track = new SolidBrush(light ? Color.LightGray : Color.FromArgb(65, 75, 80));
            graphics.FillRectangle(fill, x, 22, width, 36);
            for (int row = 0; row < 2; row++)
            {
                graphics.FillRectangle(accent, x + 6, 30 + row * 12, 12, 5);
                graphics.FillRectangle(track, x + 22, 30 + row * 12, Math.Max(8, width - 30), 5);
                graphics.FillRectangle(accent, x + 22, 30 + row * 12, Math.Max(4, (width - 30) / (row + 2)), 5);
            }
        }
        string label = mode == 0 ? T("SystemMode") : mode == 1 ? T("DarkMode") : T("WhiteMode");
        int labelY = Math.Max(64, card.Height - 32);
        TextRenderer.DrawText(graphics, label, Font, new Rectangle(0, labelY, card.Width, 28), ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    private sealed class AppearanceTabs : TabControl
    {
        private int _hoverIndex = -1;
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int next = -1;
            for (int i = 0; i < TabCount; i++)
            {
                if (GetTabRect(i).Contains(e.Location))
                {
                    next = i;
                    break;
                }
            }
            if (next != _hoverIndex)
            {
                _hoverIndex = next;
                Invalidate();
            }
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverIndex != -1)
            {
                _hoverIndex = -1;
                Invalidate();
            }
        }
        public AppearanceTabs() => SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent?.BackColor ?? BackColor);
            using var sidebar = new SolidBrush(SettingsPaint.Blend(Parent?.BackColor ?? BackColor, ForeColor, .035f));
            e.Graphics.FillRectangle(sidebar, new Rectangle(0, 0, DisplayRectangle.Left, Height));
            for (int i = 0; i < TabCount; i++)
                OnDrawItem(new DrawItemEventArgs(e.Graphics, Font, GetTabRect(i), i,
                    i == SelectedIndex ? DrawItemState.Selected : DrawItemState.Default));
        }
    }
}
