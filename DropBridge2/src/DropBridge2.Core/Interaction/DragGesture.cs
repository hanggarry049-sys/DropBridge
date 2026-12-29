using DropBridge2.Core.Geometry;

namespace DropBridge2.Core.Interaction;

/// <summary>同一坐标系记录按下点、抓取偏移与释放点。只认真正越过阈值的拖动。</summary>
public sealed class DragGesture(Vec2 press, Vec2 center, double killRadius, Vec2 targetOrigin = default)
{
    public const double Threshold = 3;
    private readonly Vec2 _press = press;
    private readonly CornerZone _zone = new(targetOrigin, killRadius);
    public Vec2 Grab { get; } = press - center;
    public Vec2 Pointer { get; private set; } = press;
    public Vec2 Center => Pointer - Grab;
    public bool Moved { get; private set; }
    public bool Armed { get; private set; } = press.DistanceTo(targetOrigin) > killRadius && center.DistanceTo(targetOrigin) > killRadius;
    public bool InTarget => _zone.Contains(Center);
    public bool Remove => Moved && Armed && InTarget;

    // 与屏幕上画出的弧线共用角心和半径，抓取偏移与气泡大小不影响移交位置。
    public bool ShouldExport(SectorFrame frame) =>
        Moved && !InTarget && frame.IsBeyondArc(Pointer, 0);

    public void Move(Vec2 pointer)
    {
        Pointer = pointer;
        Moved |= pointer.DistanceTo(_press) > Threshold;
        // 从红圈里起手时，球心必须先离开它，避免轻微手抖删掉贴角的小泡。
        if (Moved && !InTarget) Armed = true;
    }
}
