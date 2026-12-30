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
        _modesPanel = new FlowLayoutPanel { Width = 580, Height = 116, WrapContents = false, Margin = new Padding(0, 4, 0, 12) };
        for (int i = 0; i < 3; i++)
        {
            int mode = i;
            var card = new SettingsButton { Width = 180, Height = 108, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 0, 12, 0) };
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

        _codexPalette.ItemHeight = 34;
        _codexPalette.DrawItem += DrawPaletteItem;
        _codexPalette.Items.AddRange(PaletteNames());
        themeRows.Controls.Add(MakeRow("CodexPalette", _codexPalette));

        var scaleEditor = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
        scaleEditor.Controls.AddRange([_compactBarScaleSlider, _compactBarScale]);
        themeRows.Controls.Add(MakeRow("CompactBarScale", scaleEditor));

        // Section 3: 背景与样式 (transparent background hides background color rows!)
        FlowLayoutPanel bgRows = CreateSection(content, "BackgroundAndStyleSection");
        _bgSectionRows = bgRows;
        _compactBarStyle.Items.AddRange(StyleNames());
        _transparentBg.Text = "";
        bgRows.Controls.Add(MakeRow("CompactBarStyle", _compactBarStyle));
        bgRows.Controls.Add(MakeRow("TransparentBackground", _transparentBg));
        _bgColorRow = MakeRow("RectangleBackground", () => _draft.BackgroundColor, v =>
        {
            _draft.BackgroundColor = v;
            if (HexColor.ParseOrDefault(v, Color.Transparent).A > 5 && _draft.TransparentBackground)
            {
                _draft.TransparentBackground = false;
                _loadingControls = true;
                _transparentBg.Checked = false;
                _loadingControls = false;
                UpdateDependentControls();
            }
        });
        bgRows.Controls.Add(_bgColorRow);

        var resetBg = new SettingsButton { AutoSize = true, Text = T("ResetAction") };
        resetBg.Click += (_, _) =>
        {
            _draft.BackgroundColor = CompactBarTheme.DefaultBackground(_draft.CompactBarStyle, _draft.CodexPalette, _draft.ThemeVariant);
            _draft.TransparentBackground = false;
            LoadValuesFromDraft();
            RaisePreview();
        };
        _resetBgRow = MakeRow("UseThemeBackground", resetBg);
        bgRows.Controls.Add(_resetBgRow);

        // Section 4: Collapsible custom metric colors
        FlowLayoutPanel colorRows = CreateSection(content, "MetricColorsSection", collapsible: true, collapsedByDefault: true, out _metricColorsSection);
        _metricColorSectionRows = colorRows;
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
            if (item is DisplayItemId.ClaudeCodeFiveHour or DisplayItemId.ClaudeCodeWeekly)
                continue;
            DisplayItemId captured = item;
            Control row = MakeRow(
                "Color_" + item,
                () => _draft.MetricFor(captured).FillColor,
                v => _draft.MetricFor(captured).FillColor = v);
            _metricColorRows.Add((item, row));
            colorRows.Controls.Add(row);
        }
    }

    private Control MakeRow(string labelKey, Func<string> getter, Action<string> setter) =>
        CreateColorRow(labelKey, getter, setter);

    private Control CreateColorRow(string labelKey, Func<string> getter, Action<string> setter)
    {
        Color selected = HexColor.ParseOrDefault(getter(), Color.Gray);
        var choose = new SettingsButton { Width = 148, Height = 30, UseVisualStyleBackColor = false, Tag = "color-swatch" };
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
        _tabs.ItemSize = new Size(44, 152);
        _tabs.DrawMode = TabDrawMode.OwnerDrawFixed;
        _tabs.DrawItem += (_, e) =>
        {
            if (e.Index < 0 || e.Index >= _tabs.TabPages.Count) return;
            Color sidebar = SettingsPaint.Blend(BackColor, ForeColor, .03f);
            using var background = new SolidBrush(sidebar);
            e.Graphics.FillRectangle(background, e.Bounds);

            bool selected = e.Index == _tabs.SelectedIndex;
            bool hover = !selected && e.Bounds.Contains(_tabs.PointToClient(Cursor.Position));
            if (selected || hover)
            {
                Color pillBg = SettingsPaint.Blend(sidebar, ForeColor, selected ? .085f : .05f);
                SettingsPaint.Surface(e.Graphics, new Rectangle(e.Bounds.X + 8, e.Bounds.Y + 3, e.Bounds.Width - 16, e.Bounds.Height - 6), pillBg);
            }
            if (selected)
            {
                SmoothingMode prevSm = e.Graphics.SmoothingMode;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                var indicator = new Rectangle(e.Bounds.X + 8, e.Bounds.Y + 11, 3, Math.Max(10, e.Bounds.Height - 22));
                using (GraphicsPath ip = SettingsPaint.Rounded(indicator, 2))
                using (var ib = new SolidBrush(_currentAccent))
                    e.Graphics.FillPath(ib, ip);
                e.Graphics.SmoothingMode = prevSm;
            }

            Color fg = selected
                ? ForeColor
                : hover
                    ? SettingsPaint.Blend(sidebar, ForeColor, .88f)
                    : SettingsPaint.Blend(sidebar, ForeColor, .64f);

            var iconRect = new Rectangle(e.Bounds.X + 22, e.Bounds.Y + (e.Bounds.Height - 16) / 2, 16, 16);
            DrawSidebarIcon(e.Graphics, e.Index, iconRect, selected ? _currentAccent : fg);

            Font drawFont = selected ? _uiFontBold : _uiFont;
            TextRenderer.DrawText(
                e.Graphics,
                _tabs.TabPages[e.Index].Text,
                drawFont,
                new Rectangle(iconRect.Right + 11, e.Bounds.Y, Math.Max(1, e.Bounds.Right - iconRect.Right - 18), e.Bounds.Height),
                fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        };
    }

    private static void DrawSidebarIcon(Graphics g, int tabIndex, Rectangle r, Color color)
    {
        SmoothingMode prev = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(color, 1.55f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        float x = r.X, y = r.Y;
        switch (tabIndex)
        {
            case 0: // 账号 (user)
                g.DrawEllipse(pen, x + 4.5f, y + 1.5f, 7f, 7f);
                g.DrawArc(pen, x + 1.5f, y + 9.5f, 13f, 9f, 190, 160);
                break;
            case 1: // 显示 (layout grid)
                g.DrawRectangle(pen, x + 1.5f, y + 2f, 5.5f, 5.5f);
                g.DrawRectangle(pen, x + 9f, y + 2f, 5.5f, 5.5f);
                g.DrawRectangle(pen, x + 1.5f, y + 9.5f, 13f, 4.5f);
                break;
            case 2: // 外观 (palette/sparkle)
                g.DrawEllipse(pen, x + 1.5f, y + 1.5f, 13f, 13f);
                using (var dotBrush = new SolidBrush(color))
                {
                    g.FillEllipse(dotBrush, x + 4.5f, y + 5.2f, 2.2f, 2.2f);
                    g.FillEllipse(dotBrush, x + 9f, y + 4.6f, 2.2f, 2.2f);
                    g.FillEllipse(dotBrush, x + 9.2f, y + 9.2f, 2.2f, 2.2f);
                    g.FillEllipse(dotBrush, x + 4.8f, y + 9.8f, 2.2f, 2.2f);
                }
                break;
            case 3: // 常规 (sliders)
                g.DrawLine(pen, x + 2f, y + 4f, x + 14f, y + 4f);
                g.DrawLine(pen, x + 2f, y + 8.5f, x + 14f, y + 8.5f);
                g.DrawLine(pen, x + 2f, y + 13f, x + 14f, y + 13f);
                using (var kBrush = new SolidBrush(color))
                {
                    g.FillEllipse(kBrush, x + 4.5f, y + 2.3f, 3.4f, 3.4f);
                    g.FillEllipse(kBrush, x + 9f, y + 6.8f, 3.4f, 3.4f);
                    g.FillEllipse(kBrush, x + 5.8f, y + 11.3f, 3.4f, 3.4f);
                }
                break;
            default: // 关于 (info)
                g.DrawEllipse(pen, x + 1.5f, y + 1.5f, 13f, 13f);
                g.DrawLine(pen, x + 8f, y + 7.2f, x + 8f, y + 11.5f);
                using (var dot = new SolidBrush(color))
                    g.FillEllipse(dot, x + 7f, y + 4.2f, 2f, 2f);
                break;
        }
        g.SmoothingMode = prev;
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
        RefreshAllPreviews(immediate: false);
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
        bool isLight = CompactBarTheme.IsLight(resolvedVariant);
        Color surface = isLight
            ? SettingsPaint.Blend(background, Color.FromArgb(15, 23, 42), .035f)
            : SettingsPaint.Blend(background, Color.White, .048f);
        Color editor = isLight
            ? SettingsPaint.Blend(background, Color.FromArgb(15, 23, 42), .06f)
            : SettingsPaint.Blend(background, Color.White, .08f);
        Color accent = HexColor.ParseOrDefault(colors.Accent, foreground);
        Color accentText = (0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B) >= 150
            ? Color.FromArgb(18, 22, 28)
            : Color.White;
        var themeKey = (_draft.CodexPalette, resolvedVariant, background.ToArgb(), foreground.ToArgb());

        void Apply(Control control)
        {
            if (control.Tag is not string tag || tag != "color-swatch")
            {
                if (control is SettingsTextBox tb)
                {
                    tb.ApplyEditorColors(editor, foreground, accent);
                }
                else if (control is SettingsButton themedBtn && themedBtn.IsPrimary)
                {
                    themedBtn.BackColor = accent;
                    themedBtn.ForeColor = accentText;
                    themedBtn.Accent = foreground;
                }
                else
                {
                    control.BackColor = control is Button or SettingsComboBox or SettingsNumericUpDown or TextBox ? editor
                        : control is SettingsSection ? surface
                        : control.Parent is TabControl ? background
                        : control.Parent?.BackColor ?? background;
                    control.ForeColor = foreground;
                }
            }
            if (control is SettingsButton themedButton && !themedButton.IsPrimary) themedButton.Accent = accent;
            if (control is SettingsComboBox combo) combo.Accent = accent;
            if (control is SettingsToggle toggle) toggle.Accent = accent;
            if (control is SettingsTrackBar slider) slider.Accent = accent;
            if (control is DraggableOrderList orderList) { orderList.Accent = accent; orderList.LightTheme = isLight; }
            if (control is Button button)
            {
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderColor = surface;
                button.FlatAppearance.MouseOverBackColor = SettingsPaint.Blend(editor, foreground, .12f);
                button.FlatAppearance.MouseDownBackColor = SettingsPaint.Blend(editor, foreground, .2f);
            }
            if (control is LinkLabel link)
            {
                link.LinkColor = isLight
                    ? accent
                    : SettingsPaint.Blend(accent, Color.White, .38f);
                link.ActiveLinkColor = foreground;
            }
            if (control is not SettingsTextBox)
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
                if (_codexDesktopSection is not null)
                    _codexDesktopSection.BadgeBackColor = accent;
                if (_codexDesktopSection is not null)
                    _codexDesktopSection.AccentStripeColor = accent;
                if (_versionPill is not null)
                {
                    _versionPill.BackColor = SettingsPaint.Blend(background, accent, isLight ? .16f : .24f);
                    _versionPill.ForeColor = isLight ? accent : SettingsPaint.Blend(accent, Color.White, .42f);
                    _versionPill.Invalidate();
                }
                if (_bottomBarDivider is not null)
                    _bottomBarDivider.BackColor = SettingsPaint.Blend(background, foreground, .09f);
                if (_accountsSegmentTrack is not null)
                    _accountsSegmentTrack.BackColor = surface;
                RefreshAccountStatusVisuals();
                _tabs.Invalidate();
                _appliedWindowTheme = themeKey;
            }
            finally { ResumeLayout(performLayout: true); }
        }
        if (IsHandleCreated)
        {
            int dark = isLight ? 0 : 1;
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
        var colors = CompactBarPaletteCatalog.Get(_availablePalettes[e.Index], AppearanceTheme.Resolve(_draft).ThemeVariant);
        using var background = new SolidBrush((e.State & DrawItemState.Selected) != 0 ? SettingsPaint.Blend(_codexPalette.BackColor, ForeColor, .14f) : _codexPalette.BackColor);
        e.Graphics.FillRectangle(background, e.Bounds);
        int swatchSize = Math.Max(1, Math.Min(24, e.Bounds.Height - 8));
        var swatch = new Rectangle(e.Bounds.X + 8, e.Bounds.Y + (e.Bounds.Height - swatchSize) / 2, swatchSize, swatchSize);
        Color swatchColor = HexColor.ParseOrDefault(colors.Background, Color.White);
        using var fill = new SolidBrush(swatchColor);
        using var border = new Pen(SettingsPaint.Blend(swatchColor, ForeColor, .22f));
        SmoothingMode prev = e.Graphics.SmoothingMode;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.FillEllipse(fill, swatch);
        e.Graphics.DrawEllipse(border, swatch.X, swatch.Y, swatch.Width - 1, swatch.Height - 1);
        e.Graphics.SmoothingMode = prev;
        TextRenderer.DrawText(e.Graphics, "Aa", _uiFontSmall, swatch, HexColor.ParseOrDefault(colors.Accent, Color.Green), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(e.Graphics, PaletteNames()[e.Index], Font, new Rectangle(e.Bounds.X + 39, e.Bounds.Y, e.Bounds.Width - 39, e.Bounds.Height), ForeColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        if ((e.State & DrawItemState.ComboBoxEdit) == 0 && e.Index == _codexPalette.SelectedIndex)
            TextRenderer.DrawText(e.Graphics, "✓", Font, new Rectangle(e.Bounds.Right - 26, e.Bounds.Y, 24, e.Bounds.Height), _currentAccent, TextFormatFlags.VerticalCenter);
        e.DrawFocusRectangle();
    }

    private void DrawModeCard(Graphics graphics, Button card, int mode)
    {
        bool selected = _draft.FollowSystemTheme ? mode == 0 : mode == (_draft.ThemeVariant == ThemeVariant.Light ? 2 : 1);
        if (selected)
        {
            SmoothingMode prev = graphics.SmoothingMode;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var border = new Pen(_currentAccent, 2);
            using var outline = SettingsPaint.Rounded(new Rectangle(1, 1, card.Width - 3, card.Height - 3), 8);
            graphics.DrawPath(border, outline);
            graphics.SmoothingMode = prev;
        }
        for (int half = 0; half < 2; half++)
        {
            bool light = mode == 2 || (mode == 0 && half == 0);
            var colors = CompactBarPaletteCatalog.Get(_draft.CodexPalette, light ? ThemeVariant.Light : ThemeVariant.Dark);
            Color bg = light ? Color.FromArgb(245, 246, 248) : Color.FromArgb(28, 32, 38);
            int x = 16 + half * (card.Width - 32) / 2;
            int width = (card.Width - 32) / 2;
            using var fill = new SolidBrush(bg);
            using var accent = new SolidBrush(HexColor.ParseOrDefault(colors.Accent, Color.Green));
            using var track = new SolidBrush(light ? Color.FromArgb(215, 220, 228) : Color.FromArgb(62, 70, 82));
            graphics.FillRectangle(fill, x, 20, width, 40);
            for (int row = 0; row < 2; row++)
            {
                graphics.FillRectangle(accent, x + 7, 30 + row * 12, 12, 5);
                graphics.FillRectangle(track, x + 23, 30 + row * 12, Math.Max(8, width - 31), 5);
                graphics.FillRectangle(accent, x + 23, 30 + row * 12, Math.Max(4, (width - 31) / (row + 2)), 5);
            }
        }
        string label = mode == 0 ? T("SystemMode") : mode == 1 ? T("DarkMode") : T("WhiteMode");
        int labelY = Math.Max(66, card.Height - 34);
        TextRenderer.DrawText(graphics, label, selected ? _uiFontBold : Font, new Rectangle(0, labelY, card.Width, 28), ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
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
            Color bg = Parent?.BackColor ?? BackColor;
            e.Graphics.Clear(bg);
            Color sidebar = SettingsPaint.Blend(bg, ForeColor, .03f);
            using (var sidebarBrush = new SolidBrush(sidebar))
                e.Graphics.FillRectangle(sidebarBrush, new Rectangle(0, 0, DisplayRectangle.Left, Height));
            using (var sep = new Pen(SettingsPaint.Blend(bg, ForeColor, .08f)))
                e.Graphics.DrawLine(sep, DisplayRectangle.Left - 1, 0, DisplayRectangle.Left - 1, Height);
            for (int i = 0; i < TabCount; i++)
                OnDrawItem(new DrawItemEventArgs(e.Graphics, Font, GetTabRect(i), i,
                    i == SelectedIndex ? DrawItemState.Selected : DrawItemState.Default));
        }
    }
}
