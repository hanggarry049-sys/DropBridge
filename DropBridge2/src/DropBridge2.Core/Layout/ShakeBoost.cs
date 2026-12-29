using DropBridge2.Core.Geometry;
using DropBridge2.Core.Interaction;
using DropBridge2.Core.Model;
using DropBridge2.Core.Services;

namespace DropBridge2.Core.Layout;

/// <summary>同一显示帧内的输入合并结算。寿命与流动直接作用于真实条目，抖动只改变绘制坐标。</summary>
public sealed class ShakeBoost
{
    public const double HoursPerSecond = 2;
    private readonly ShakeGesture _input = new();
    private int _pending;
    private long _lastMotion;
    private double _phase, _amplitude;
    private CornerZone _zone;
    public bool Changed { get; private set; }
    public bool Vibrating => _amplitude > 0;

    public void Sample(Vec2 point, long ms, SectorFrame frame, AppSettings settings, bool inRemoval)
    {
        int elapsed = _input.Sample(point, ms, frame, settings, inRemoval);
        if (elapsed == 0) return;
        _pending += elapsed;
        _lastMotion = ms;
    }

    public bool Advance(BridgeService service) => Advance(service, null);

    // 模型里的锚点与拖动时看见的位置可能不同。先让位，再用布局球心检测，排除纯视觉轻颤。
    public ContactPreview AdvanceDrag(BridgeService service, ContactPreview layout, BridgeItem held, Vec2 target)
    {
        if (!Advance(service, held)) return layout;
        layout = layout.FollowFlow(service.Items);
        layout.Move(target);
        bool removed = false;
        for (int i = service.Items.Count - 1; i >= 0; --i)
        {
            var item = service.Items[i];
            if (item == held || !_zone.Contains(layout.At(item).Center)) continue;
            removed |= service.Remove(item);
        }
        return removed ? new ContactPreview(service.Items, held, service.Frame, layout.At) : layout;
    }

    private bool Advance(BridgeService service, BridgeItem? held)
    {
        int elapsed = _pending;
        _pending = 0;
        if (elapsed == 0 || !service.Settings.ShakeToAge || service.Settings.PauseAging) return false;
        _zone = CornerZone.For(service.Settings, service.Frame.WallPress);
        service.AdvanceShake(TimeSpan.FromHours(elapsed * HoursPerSecond / 1000), held);
        Changed = true;
        return true;
    }

    public void Animate(long now, bool enabled)
    {
        _amplitude = enabled && Changed ? 1.4 * Math.Clamp(1 - (now - _lastMotion) / 120d, 0, 1) : 0;
        _phase = (now % 1000) * .009 * Math.Tau;
    }

    public Pose Display(Pose pose, int index, SectorFrame frame)
    {
        if (!Vibrating) return pose;
        double a = _phase + index * 2.4;
        // 接近红圈时收住轻颤，避免装饰位移让球心看起来提前进圈。
        double gap = pose.Center.DistanceTo(_zone.Origin) - _zone.Radius;
        var offset = new Vec2(Math.Sin(a), Math.Cos(a)) * Math.Clamp(gap * .5, 0, _amplitude);
        return new Pose(frame.ClampInto(pose.Center + offset, pose.Radius), pose.Radius);
    }
}
