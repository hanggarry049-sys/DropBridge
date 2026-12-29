using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using DropBridge2.Core.Geometry;
using DropBridge2.Core.Model;
using DropBridge2.Core.Rendering;
using DropBridge2.Interop;
using Point = System.Windows.Point;

namespace DropBridge2.Rendering;

/// <summary>
/// 一颗气泡的视觉（视觉规格 §3.8 / §6）：胞 + 图标 + 一行短名。
/// <para>
/// 位置 = 可见胞的**面积质心**；大小 = 质心到最近一条**边**的距离（<c>rin</c>）。
/// 不用"最大内切圆心"：那个量对形状变化病态，泡被压成细长条时解会沿长轴游走。
/// </para>
/// </summary>
internal sealed class BubbleView
{
    private const double NameOnThreshold = 20;
    private const double NameOffThreshold = 18;

    private static readonly Typeface Face =
        new(SystemFonts.IconFontFamily, SystemFonts.IconFontStyle, SystemFonts.IconFontWeight, FontStretches.Normal);

    private static readonly Brush TextBrush = Frozen(Color.FromRgb(0x3D, 0x4A, 0x61));
    private static readonly Brush DashBrush = Frozen(Color.FromArgb(0xD9, 0xFF, 0xFF, 0xFF));

    private double _fitFontSize = -1;
    private double _fitAvailW = -1;
    private string _fitText = string.Empty;

    private bool _labelLatched;
    private bool _attached;
    private bool _hovered, _sourceGhost;
    private BubbleAppearance _appearance = BubbleAppearance.Default;
    private readonly int _tint;
    internal Color BaseColor { get; private set; } = BubbleAppearance.Default.Fill(0);
    internal Brush? BaseStroke { get; private set; }

    public BubbleView(BridgeItem item)
    {
        Item = item;
        _tint = BubbleAppearance.TintIndex(string.IsNullOrEmpty(item.Path) ? item.DisplayName : item.Id);

        Shape = new Path
        {
            Fill = new SolidColorBrush(BaseColor),
            StrokeThickness = 0,
            IsHitTestVisible = true,
            SnapsToDevicePixels = false,
        };
        RenderOptions.SetEdgeMode(Shape, EdgeMode.Unspecified);

        Icon = new Image
        {
            Stretch = Stretch.Uniform,
            IsHitTestVisible = false,
            SnapsToDevicePixels = true,
        };
        RenderOptions.SetBitmapScalingMode(Icon, BitmapScalingMode.HighQuality);
        Icon.Source = ShellIcon.Decode(item.IconPng) ?? ShellIcon.Placeholder;

        Label = new TextBlock
        {
            Foreground = TextBrush,
            FontFamily = Face.FontFamily,
            FontStyle = Face.Style,
            FontWeight = Face.Weight,
            FontSize = SystemFonts.IconFontSize,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.None,
            IsHitTestVisible = false,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        };
        TextOptions.SetTextFormattingMode(Label, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(Label, TextRenderingMode.ClearType);

        _lastSnapshot = item.IconPng;
        _lastMissing = item.Missing;
        ApplyMissingTint();
        UpdateIcon();
    }

    private string? _lastSnapshot;
    private bool _lastMissing;

    private SoftCell.Contour? _outline;
    private int _revision;
    private string? _lastName;

    public void Paint(SoftCell.Contour outline, double gap)
    {
        bool changed = _outline != outline || _revision != outline.Revision
                       || Shape.Data is null || _lastName != Item.DisplayName;
        if (!ReferenceEquals(_lastSnapshot, Item.IconPng))
        {
            _lastSnapshot = Item.IconPng;
            Icon.Source = ShellIcon.Decode(_lastSnapshot) ?? ShellIcon.Placeholder;
        }
        if (_lastMissing != Item.Missing)
        {
            _lastMissing = Item.Missing;
            ApplyMissingTint();
        }
        GapHalf = gap;
        if (!changed) return;
        if (_lastName != Item.DisplayName) _fitFontSize = -1;
        _lastName = Item.DisplayName;
        _outline = outline;
        _revision = outline.Revision;
        if (outline.Segments.Count == 0) Update(null, null);
        else Update(CellRenderer.ToGeometry(outline), outline.Polygon);
    }

    private void ApplyMissingTint()
    {
        double o = Item.Missing ? 0.42 : 1.0;
        Shape.Opacity = o;
        Icon.Opacity = o;
        Label.Opacity = o;
    }

    public BridgeItem Item { get; }

    public Path Shape { get; }

    public Image Icon { get; }

    public TextBlock Label { get; }

    /// <summary>质心到最近边的距离 × 0.94（内容可用半径）。</summary>
    public double Rin { get; private set; }

    public double GapHalf { get; private set; }

    /// <summary>这次渲染用的胞多边形（窗口坐标），拖动命中测试直接用它。</summary>
    public IReadOnlyList<Vec2>? Polygon { get; private set; }

    public bool IsAttached => _attached;

    public void Attach(Canvas canvas)
    {
        if (_attached) return;
        canvas.Children.Add(Shape);
        canvas.Children.Add(Icon);
        canvas.Children.Add(Label);
        _attached = true;
    }

    public void Detach(Canvas canvas)
    {
        if (!_attached) return;
        canvas.Children.Remove(Shape);
        canvas.Children.Remove(Icon);
        canvas.Children.Remove(Label);
        _attached = false;
    }

    public void ApplyStyle(BubbleAppearance style)
    {
        if (_appearance == style) return;
        _appearance = style;
        BaseColor = style.Fill(_tint);
        Shape.Fill = new SolidColorBrush(_hovered ? BubbleAppearance.Hover(BaseColor) : BaseColor);
        BaseStroke = style.Style == BubbleStyle.Outline ? Frozen(style.Edge(BaseColor)) : null;
        if (!_sourceGhost) RestoreStroke();
        Label.Foreground = Frozen(style.Text(BaseColor));
    }

    private void RestoreStroke()
    {
        Shape.Stroke = BaseStroke;
        Shape.StrokeThickness = BaseStroke is null ? 0 : 1;
        Shape.StrokeDashArray = null;
    }

    public void SetHovered(bool hovered)
    {
        _hovered = hovered;
        Shape.Fill.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation
        {
            To = hovered ? BubbleAppearance.Hover(BaseColor) : BaseColor,
            Duration = TimeSpan.FromMilliseconds(120)
        });
    }

    /// <summary>拖动中被搬走的那颗：原位半透明 + 亮一档虚线（§3.13）。</summary>
    public void SetSourceGhost(bool ghost)
    {
        _sourceGhost = ghost;
        if (!ghost)
        {
            ApplyMissingTint();
            RestoreStroke();
            return;
        }

        Icon.Opacity = Label.Opacity = Shape.Opacity = 0.35;
        Shape.Stroke = DashBrush;
        Shape.StrokeThickness = 1.4;
        Shape.StrokeDashArray = new DoubleCollection { 3.2, 2.4 };
        Shape.StrokeDashCap = PenLineCap.Round;
        Shape.StrokeStartLineCap = PenLineCap.Round;
        Shape.StrokeEndLineCap = PenLineCap.Round;
    }

    /// <summary>
    /// 每帧（其实是每次布局）刷新一颗泡：几何、图标大小、文字。
    /// </summary>
    /// <param name="geometry">胞的倒角几何（窗口坐标）。<c>null</c> = 这颗这轮不画。</param>
    /// <param name="polygon">胞多边形（窗口坐标），命中测试用。</param>
    public void Update(Geometry? geometry, IReadOnlyList<Vec2>? polygon)
    {
        Polygon = polygon;
        if (geometry is null || polygon is null || polygon.Count < 3)
        {
            Shape.Data = null;
            Shape.Visibility = Visibility.Collapsed;
            Icon.Visibility = Visibility.Collapsed;
            Label.Visibility = Visibility.Collapsed;
            return;
        }

        Shape.Visibility = Visibility.Visible;
        Shape.Data = geometry;

        Vec2 centroid = CellGeometry.Centroid(polygon);
        double rin = CellGeometry.InsetAt(centroid, polygon) * 0.94;
        if (!(rin > 0) || double.IsInfinity(rin) || double.IsNaN(rin)) rin = 0;
        Rin = rin;

        // rin < 3：图标和文字全藏（否则糊成一团）
        if (rin < 3)
        {
            Icon.Visibility = Visibility.Collapsed;
            Label.Visibility = Visibility.Collapsed;
            return;
        }

        // 显示与隐藏使用不同阈值，免得卡在阈值上来回闪
        bool withLabel = _labelLatched ? rin >= NameOffThreshold : rin >= NameOnThreshold;
        _labelLatched = withLabel;

        double iconH = Math.Round(Math.Min(44, rin * (withLabel ? 0.76 : 1.15)) * 2) / 2;
        // 使用 Windows 图标标题字体及字号。仅空间不足时缩小，避免大字号挤出轮廓。
        double fs = Math.Min(SystemFonts.IconFontSize, Math.Floor(rin * .66 * 2) / 2);

        if (!withLabel)
        {
            UpdateIcon(iconH);
            Icon.Visibility = Visibility.Visible;
            Canvas.SetLeft(Icon, centroid.X - iconH / 2);
            Canvas.SetTop(Icon, centroid.Y - iconH / 2);
            Label.Visibility = Visibility.Collapsed;
            return;
        }

        double labelH = fs * 1.30;
        double gapY = fs * 0.16;
        double total = iconH + gapY + labelH;
        double topY = centroid.Y - total / 2;

        // 文字行可用宽度 = 该行高度处的弦长，而不是「半径 × 固定系数」
        double dy = (iconH + gapY) * 0.5;
        double availW = Math.Floor(2 * Math.Sqrt(Math.Max(0, rin * rin - dy * dy)) * 0.96);

        if (Math.Abs(fs - _fitFontSize) > 0.01 || Math.Abs(availW - _fitAvailW) > 0.4)
        {
            _fitText = FitText(Item.DisplayName, fs, availW);
            _fitFontSize = fs;
            _fitAvailW = availW;
        }

        UpdateIcon(iconH);
        Icon.Visibility = Visibility.Visible;
        Canvas.SetLeft(Icon, centroid.X - iconH / 2);
        Canvas.SetTop(Icon, centroid.Y - total / 2);

        Label.Visibility = Visibility.Visible;
        Label.Text = _fitText;
        Label.FontSize = fs;
        Label.LineHeight = labelH;
        Label.Width = Math.Max(1, availW);
        Canvas.SetLeft(Label, centroid.X - availW / 2);
        Canvas.SetTop(Label, topY + iconH + gapY);
    }

    private void UpdateIcon(double size = 32)
    {
        if (Math.Abs(Icon.Width - size) < 0.05 && Math.Abs(Icon.Height - size) < 0.05) return;
        Icon.Width = size;
        Icon.Height = size;
    }

    /// <summary>最多 4 字、超长省略、再按宽度收（§3.8）。</summary>
    private static string FitText(string raw, double fontSize, double maxWidth)
    {
        if (string.IsNullOrEmpty(raw)) return string.Empty;

        var offsets = StringInfo.ParseCombiningCharacters(raw);
        for (int n = Math.Min(4, offsets.Length); n > 0; n--)
        {
            string candidate = n == offsets.Length ? raw : raw[..offsets[n]] + "…";
            if (Measure(candidate, fontSize) <= maxWidth) return candidate;
        }
        return string.Empty;
    }

    private static double Measure(string text, double fontSize)
    {
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                                   Face, fontSize, Brushes.Black, 1.0);
        return ft.WidthIncludingTrailingWhitespace;
    }

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
