using DropBridge2.Core.Geometry;
using DropBridge2.Core.Model;

namespace DropBridge2.Core.Interaction;

/// <summary>只返回已发生的摇动时长。停住指针时没有采样，也就不会继续快进。</summary>
public sealed class ShakeGesture
{
    private const int Span = 16, MaxLegMs = 360, MaxGapMs = 260;
    private Vec2 _origin, _peak, _axis, _last;
    private long _start, _lastMs, _turn;
    private int _legs;
    private bool _tracking;

    private void Start(Vec2 p, long ms)
    {
        _origin = _last = _peak = p;
        _start = _lastMs = _turn = ms;
        _legs = 0;
        _tracking = true;
    }

    public int Sample(Vec2 p, long ms, SectorFrame frame, AppSettings settings, bool inRemoval)
    {
        if (!settings.ShakeToAge || settings.PauseAging || inRemoval || p.X < 0 || p.Y < 0 || frame.IsBeyondArc(p, 0))
        {
            _tracking = false;
            return 0;
        }
        if (!_tracking || ms < _lastMs || ms - _lastMs > MaxGapMs)
        {
            Start(p, ms);
            return 0;
        }
        // 过滤重复坐标和亚像素抖动。超时只重置识别，不给静止的时间补账。
        double distance = p.DistanceTo(_last);
        if (distance < 1.5) return 0;
        if (ms - _turn > MaxLegMs || (_legs < 3 && ms - _start > 850))
            Start(_last, _lastMs);

        int delta = (int)(ms - _lastMs);
        _last = p;
        _lastMs = ms;
        if (_legs == 0)
        {
            // 从往返区间的中间起手，第一段可能只走半程。保留端点以识别随后的完整一程。
            double travel = p.DistanceTo(_origin);
            double extent = _peak.DistanceTo(_origin);
            if (travel > extent) _peak = p;
            else if (extent - travel > 2) _origin = _peak;
            if (p.DistanceTo(_origin) >= Span)
            {
                _axis = (p - _origin).WithLength(1);
                _peak = p;
                _turn = ms;
                _legs = 1;
            }
            return 0;
        }

        Vec2 d = p - _peak;
        double forward = d.X * _axis.X + d.Y * _axis.Y;
        if (forward > 0) _peak = p;
        if (forward <= -Span && -forward >= d.Length * .7)
        {
            _peak = p;
            _axis = d.WithLength(1);
            _turn = ms;
            _legs = Math.Min(3, _legs + 1);
        }
        // 转向时短暂停顿属于连续摇动。长时间停住后的小挪动只计算实际移动的部分。
        return _legs < 3 ? 0 : Math.Min(delta, Math.Max(60, (int)(distance * 12.5)));
    }
}
