using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DropBridge2.Views;

/// <summary>预览和桌面共享同一条静态边界。越弧依据指针几何位置，与显示状态无关。</summary>
internal static class ArcCue
{
    public static Path Outline(bool visible = false) => new()
    {
        IsHitTestVisible = false,
        Visibility = visible ? Visibility.Visible : Visibility.Collapsed,
        Stroke = new SolidColorBrush(Color.FromArgb(155, 123, 151, 183)),
        StrokeThickness = 1.1,
        StrokeDashArray = new DoubleCollection { 4, 4 },
        StrokeDashCap = PenLineCap.Round
    };
}
