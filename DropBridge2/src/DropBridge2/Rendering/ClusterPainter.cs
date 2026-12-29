using DropBridge2.Core.Rendering;
using DropBridge2.Core.Model;

namespace DropBridge2.Rendering;

/// <summary>桌面和预览共用同一套接触面和内容排版。</summary>
internal sealed class ClusterPainter
{
    private readonly SoftCell.Cluster _cluster = new();

    public void Paint(IReadOnlyList<BubbleView> views, Neighbour[] positions,
                             WallBounds walls, double gap, AppSettings? settings = null)
    {
        _cluster.Trace(positions, gap, walls);
        var style = settings is null ? BubbleAppearance.Default : BubbleAppearance.From(settings);
        for (int i = 0; i < views.Count; i++)
        {
            views[i].ApplyStyle(style);
            views[i].Paint(_cluster[i], gap);
        }
    }
}
