using DropBridge2.Core.Geometry;
using DropBridge2.Core.Model;

namespace DropBridge2.Core.Lifecycle;

/// <summary>
/// 漂移（FR-14）：归位**不是**"解出堆满的终点再滑过去"，而是**按离开时长给预算的限速漂移**。
/// <code>
/// budget = min(ReturnRate × 离开小时 × |w|, 0.15 × R_f)
/// 方向   = w &gt; 0 ? 朝角心 : 朝扇区外沿（沿圆心—角心连线）
/// </code>
/// 有锚点的泡才漂；无锚点的泡走 FR-14 的例外，直接解到位（由布局层负责）。
/// </summary>
public static class DriftCalculator
{
    /// <summary>单颗单次位移硬上限占 `R_f` 的比例 —— 离开一个月也不会一次洗完牌。</summary>
    public const double BudgetRatioOfRf = 0.15;

    /// <summary>本次结算的预算（px）。<paramref name="weight"/> 取 FR-19 的有符号权重。</summary>
    public static double Budget(double weight, TimeSpan away, AppSettings settings, double rf)
    {
        if (away <= TimeSpan.Zero || settings.ReturnRate <= 0) return 0;
        double raw = settings.ReturnRate * away.TotalHours * Math.Abs(weight);
        return Math.Min(raw, BudgetRatioOfRf * rf);
    }

    /// <summary>
    /// 沿"角心 ↔ 弧"连线漂一步。只看权重方向，不改变方位角 —— 所以簇的形状不会因为漂移而扭曲。
    /// </summary>
    public static Vec2 Apply(Vec2 local, double radius, double weight, TimeSpan away,
                             SectorFrame frame, AppSettings settings)
    {
        double budget = Budget(weight, away, settings, frame.Rf);
        double len = local.Length;
        if (budget <= 0 || len < 1e-9 || Math.Abs(weight) < 1e-9) return local;

        double target;
        if (weight > 0)
        {
            // 朝角心：最小只能到"贴满两墙"的位置（墙是硬约束）
            double minLen = GeometryMath.CenterLimit(radius, frame.WallPress) * Math.Sqrt(2);
            target = Math.Max(minLen, len - budget);
        }
        else
        {
            // 朝扇区外沿：最大只能到弧上（含可压入的深度）
            target = Math.Min(frame.MaxCenterLength(radius), len + budget);
        }

        return local.WithLength(target);
    }

    /// <summary>目标的圆心距（不动方位角），用于回放动画一次性算终点。</summary>
    public static double TargetCenterLength(Vec2 local, double radius, double weight,
                                            TimeSpan away, SectorFrame frame, AppSettings settings)
        => Apply(local, radius, weight, away, frame, settings).Length;
}
