using System.Windows;
using System.Windows.Media;
using DropBridge2.Core.Rendering;

namespace DropBridge2.Rendering;

internal static class CellRenderer
{
    public static StreamGeometry ToGeometry(SoftCell.Contour contour)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(contour.Start.X, contour.Start.Y), true, true);
            foreach (var segment in contour.Segments)
            {
                var p = new Point(segment.To.X, segment.To.Y);
                if (segment.IsCurve)
                    ctx.BezierTo(new Point(segment.Control1.X, segment.Control1.Y),
                                 new Point(segment.Control2.X, segment.Control2.Y), p, true, true);
                else if (segment.Radius == 0) ctx.LineTo(p, true, true);
                else ctx.ArcTo(p, new Size(segment.Radius, segment.Radius), 0, segment.Large,
                               SweepDirection.Clockwise, true, true);
            }
        }
        geometry.Freeze();
        return geometry;
    }
}
