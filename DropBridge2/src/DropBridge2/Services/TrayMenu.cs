using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DropBridge2.Services;

/// <summary>保留系统托盘菜单的焦点、键盘和子菜单行为。高对比度下交由系统绘制。</summary>
internal sealed class TrayMenu : ContextMenuStrip
{
    private readonly ToolStripMenuItem _toggle, _pause, _tidy, _clear;
    private readonly Func<bool> _hasItems;
    internal ToolStripDropDownMenu More { get; } = new();

    internal TrayMenu(Action tidy, Action settings, Action toggle, Action exit, Action preview,
        Action pause, Action clear, Action data, Func<bool> hasItems)
    {
        _hasItems = hasItems;
        Configure(this);
        Configure(More);
        Items.Add(Entry("设置…", "\uE713", settings));
        Items.Add(new ToolStripSeparator());
        Items.Add(_toggle = Entry("隐藏气泡", "hide", toggle));
        Items.Add(_pause = Entry("暂停老化", "\uE769", pause));
        Items.Add(_tidy = Entry("整理排列", "\uE80A", tidy));
        var more = Entry("更多", "\uE712", null);
        more.DropDown = More;
        More.Items.Add(Entry("流动预览…", "\uE8B9", preview));
        More.Items.Add(Entry("打开数据目录", "folder", data));
        More.Items.Add(new ToolStripSeparator());
        More.Items.Add(_clear = Entry("清空快捷入口…", "\uE74D", clear));
        Items.Add(more);
        Items.Add(new ToolStripSeparator());
        Items.Add(Entry("退出", "\uE7E8", exit));
        Opening += (_, _) => RefreshState();
        More.Opening += (_, _) => RefreshState();
        RefreshState();
    }

    private static void Configure(ToolStripDropDownMenu menu)
    {
        menu.ShowImageMargin = menu.ShowCheckMargin = false;
        menu.Renderer = SystemInformation.HighContrast ? new ToolStripSystemRenderer() : new MenuPainter();
        int Scale(int n) => menu.LogicalToDeviceUnits(n);
        menu.MinimumSize = new Size(Scale(176), 0);
        menu.Padding = new Padding(1, Scale(5), 1, Scale(5));
    }

    private ToolStripMenuItem Entry(string name, string glyph, Action? run)
    {
        var item = new ToolStripMenuItem(name)
        {
            Tag = glyph, AutoSize = false,
            Size = new Size(LogicalToDeviceUnits(174), Math.Max(LogicalToDeviceUnits(34), Font.Height + 8))
        };
        if (run != null) item.Click += (_, _) => run();
        return item;
    }

    internal void RefreshState() => _tidy.Enabled = _clear.Enabled = _hasItems();

    internal void SetVisibleState(bool visible)
    {
        _toggle.Text = visible ? "隐藏气泡" : "显示气泡";
        _toggle.Tag = visible ? "hide" : "\uE7B3";
    }

    internal void SetPaused(bool paused)
    {
        _pause.Text = paused ? "恢复老化" : "暂停老化";
        _pause.Tag = paused ? "\uE768" : "\uE769";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) More.Dispose();
        base.Dispose(disposing);
    }

    private sealed class MenuPainter : ToolStripProfessionalRenderer
    {
        private static readonly Color Ink = Color.FromArgb(25,43,70), Blue = Color.FromArgb(36,94,204),
            Line = Color.FromArgb(222,229,239);

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(Color.White);

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(Line);
            e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using var pen = new Pen(Line);
            int pad = e.ToolStrip!.LogicalToDeviceUnits(12);
            e.Graphics.DrawLine(pen, pad, e.Item.Height / 2, e.Item.Width - pad, e.Item.Height / 2);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            int pad = e.ToolStrip!.LogicalToDeviceUnits(5);
            int d = 2 * pad, w = e.Item.Width, h = e.Item.Height;
            using var path = new GraphicsPath();
            path.AddArc(pad, 1, d, d, 180, 90);
            path.AddArc(w - pad - d, 1, d, d, 270, 90);
            path.AddArc(w - pad - d, h - d - 1, d, d, 0, 90);
            path.AddArc(pad, h - d - 1, d, d, 90, 90);
            path.CloseFigure();
            using var brush = new SolidBrush(Color.FromArgb(235,242,255));
            var state = e.Graphics.Save();
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.FillPath(brush, path);
            e.Graphics.Restore(state);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            int Scale(int n) => e.ToolStrip!.LogicalToDeviceUnits(n);
            var color = !e.Item.Enabled ? SystemColors.GrayText : e.Item.Selected ? Blue : Ink;
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
            string? glyph = e.Item.Tag as string;
            Color iconColor = e.Item.Enabled ? Blue : color;
            if (glyph == "folder")
            {
                var state = e.Graphics.Save();
                e.Graphics.TranslateTransform(Scale(15), e.Item.Height / 2f - Scale(7));
                e.Graphics.ScaleTransform(Scale(14) / 14f, Scale(14) / 14f);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var pen = new Pen(iconColor, 1) { LineJoin = LineJoin.Round };
                e.Graphics.DrawPolygon(pen, new Point[] { new(0,2),new(5,2),new(7,4),new(14,4),new(14,13),new(0,13) });
                e.Graphics.DrawLine(pen, 0, 6, 14, 6);
                e.Graphics.Restore(state);
            }
            else
            {
                using var icons = new Font("Segoe MDL2 Assets", Scale(15), FontStyle.Regular, GraphicsUnit.Pixel);
                TextRenderer.DrawText(e.Graphics, glyph == "hide" ? "\uE7B3" : glyph, icons,
                    new Rectangle(Scale(11), 0, Scale(22), e.Item.Height), iconColor, flags | TextFormatFlags.HorizontalCenter);
                if (glyph == "hide")
                {
                    var state = e.Graphics.Save();
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    using var pen = new Pen(iconColor, Scale(1));
                    e.Graphics.DrawLine(pen, Scale(16), e.Item.Height / 2 + Scale(6), Scale(28), e.Item.Height / 2 - Scale(6));
                    e.Graphics.Restore(state);
                }
            }
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont,
                new Rectangle(Scale(43), 0, e.Item.Width - Scale(54), e.Item.Height), color, flags);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            if (e.Item is { } item)
            {
                int side = item.Owner!.LogicalToDeviceUnits(16);
                e.ArrowRectangle = new Rectangle(item.Width - 2 * side, (item.Height - side) / 2, side, side);
            }
            e.ArrowColor = e.Item?.Selected == true ? Blue : Ink;
            base.OnRenderArrow(e);
        }
    }
}
