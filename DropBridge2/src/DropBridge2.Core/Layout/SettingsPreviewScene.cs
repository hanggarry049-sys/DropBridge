using DropBridge2.Core.Geometry;
using DropBridge2.Core.Model;

namespace DropBridge2.Core.Layout;

/// <summary>打开设置时冻结一份布局。每次从同一帧计算，拖回时间轴或调回参数时不会累计老化。</summary>
public sealed class SettingsPreviewScene(IEnumerable<BridgeItem> current)
{
    private readonly BridgeItem[] _original = current.Select(Copy).ToArray();
    public bool HasItems => _original.Length != 0;

    private static BridgeItem Copy(BridgeItem i) => new()
    {
        Id = i.Id, DisplayName = i.DisplayName, Path = i.Path, Missing = i.Missing, IconPng = i.IconPng,
        X = i.X, Y = i.Y, Radius = i.Radius, AddedAt = i.AddedAt
    };

    public List<BridgeItem> Calculate(AppSettings normalized, SectorFrame frame, bool examples, double hours, int radiusDelta = 0)
        => Calculate(normalized, frame, examples, hours, radiusDelta, out _);

    public List<BridgeItem> Calculate(AppSettings normalized, SectorFrame frame, bool examples, double hours,
                                      int radiusDelta, out SettleOutcome arrangement)
    {
        var items = examples || !HasItems ? Examples(normalized, frame) : _original.Select(Copy).ToList();
        // 与 BridgeService.UpdateSettings 相同。已有气泡保留寿命，数量上限只限制新增。
        foreach (var item in items)
            item.Radius = BubbleSizing.Radius(item.Radius, normalized, examples || !HasItems ? 0 : radiusDelta);
        arrangement = BubbleSizing.Arrange(items, frame, normalized);
        if (hours > 0)
        {
            var clock = normalized.Clone();
            clock.TimeWarp = 1;
            BubbleFlow.Advance(items, frame, clock, TimeSpan.FromHours(hours));
        }
        return items;
    }

    private static List<BridgeItem> Examples(AppSettings s, SectorFrame frame)
    {
        double fresh = s.NewBubbleRadius;
        double Range(double t) => s.BubbleRadiusMin + t * (s.BubbleRadiusMax - s.BubbleRadiusMin);
        (string Name, double X, double Y, double Radius)[] seeds =
        [
            ("新加入", 43, 42, fresh),
            ("常用", 118, 48, GeometryMath.GrowRadius(fresh, s.GrowPerOpen * 4, s.BubbleRadiusMax)),
            ("图片", 36, 112, Range(.36)), ("项目", 116, 134, Range(.92)),
            ("灵感", 34, 170, Range(.22)), ("素材", 190, 36, fresh),
            ("草稿", 184, 96, Range(.24)), ("文档", 67, 218, fresh),
            ("设计稿", 219, 152, Range(.62)), ("归档", 156, 224, Range(.29)),
            ("下载", 262, 51, Range(.54))
        ];
        var result = new List<BridgeItem>();
        foreach (var (name, x, y, r) in seeds)
        {
            if (result.Count >= s.MaxItems) break;
            if (result.Count > 0 && !GeometryMath.CapacityAllows(frame.Rf, result.Select(i => i.Radius), r)) continue;
            result.Add(new BridgeItem { Id = "sample:" + name, DisplayName = name, X = x, Y = y, Radius = r });
        }
        return result;
    }
}
