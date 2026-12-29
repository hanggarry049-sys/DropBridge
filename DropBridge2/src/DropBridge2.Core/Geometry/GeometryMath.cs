namespace DropBridge2.Core.Geometry;

/// <summary>
/// 需求 §5 / §6 / FR-19 / FR-22 的**全部标量公式**，纯函数，无状态。
/// 任何一处数字只能从这里取，别在 UI 里就地写 0.8 / 0.22。
/// </summary>
public static class GeometryMath
{
    /// <summary>视觉基准半径：所有视觉尺寸乘 <c>k = R_f / 300</c>（需求 §6）。</summary>
    public const double RefRadius = 300.0;

    /// <summary>`R_f` 的下限（§5.2）。低于它容量会掉到 8 颗以下。</summary>
    public const double FanRadiusMin = 150.0;

    /// <summary>`R_f` 的上限（§5.2）。</summary>
    public const double FanRadiusMax = 600.0;
    public const double FanRadiusRatioMin = 0.20;
    public const double FanRadiusRatioMax = 0.65;

    /// <summary>固定压入比例 20%：`minDist = 0.8 × (rA + rB)`（FR-20，不做可调）。</summary>
    public const double OverlapRatio = 0.20;

    /// <summary>防吞下限的比例项 0.22（FR-20）。</summary>
    public const double MinDistFloorRatio = 0.22;

    /// <summary>容量估算系数：六方密排密度 0.71 反推出每颗占 <c>πr²/0.71 ≈ 4.4 r²</c>（§5.2）。</summary>
    public const double CapacityFactor = 4.4;

    /// <summary>容量闸门只用到扇区面积的 90%（留边角余量）。</summary>
    public const double CapacityFill = 0.9;

    /// <summary>`Rkill` 上下限（§5.3）。上限 v2.0 从 16 抬到 40，好让"删除区大小"成为可调参数。</summary>
    public const double KillRadiusMin = 8.0;

    public const double KillRadiusMax = 40.0;

    /// <summary>新泡出生半径在 <c>[RMin, RMax]</c> 里的位置（0.5 = 正中，v2.0 从 0.25 调上来）。</summary>
    public const double InitialRadiusRatioDefault = 0.5;

    /// <summary>贴墙内缩：`wallPad = 0`，直边压在屏幕边缘上（FR-21）。</summary>
    public const double WallPad = 0.0;

    // —————————————————————————— 簇半径 ——————————————————————————

    /// <summary>按工作区短边和占比计算扇区半径，不随内容自适应。</summary>
    public static double FanRadius(double workWidth, double workHeight, double ratio)
    {
        double shorter = Math.Min(workWidth, workHeight);
        if (shorter <= 0) return FanRadiusMin;
        return Math.Clamp(ratio * shorter, FanRadiusMin, FanRadiusMax);
    }

    /// <summary>视觉缩放系数 <c>k = R_f / 300</c>。</summary>
    public static double Scale(double rf) => rf / RefRadius;

    /// <summary>扇区面积 <c>πR_f² / 4</c>。</summary>
    public static double SectorArea(double rf) => Math.PI * rf * rf / 4.0;

    // —————————————————————————— 半径 ——————————————————————————

    /// <summary>
    /// 新泡出生半径 <c>RMin + (RMax − RMin) × ratio</c>，默认 ratio = 0.5 ≈ 37 DIP（FR-05，v2.0）。
    /// <para>
    /// ⚠️ **绝不能用 <c>RMin</c>**：`RMin` 是移除线（<c>≤ RMin</c> 直接删），
    /// 从它起步等于"一加入就被判定到寿"——v1.0~v1.3 藏了三版的死循环。
    /// </para>
    /// <para>
    /// v2.0 把 ratio 从 0.25 抬到 0.5：0.25 出的 25.5 DIP 在 1080p 上只有 65px 直径，
    /// 组长实测"拖进来小得像颗芝麻"。0.5 出 74px 直径，容量上 16 颗仍装得下
    /// （<c>4.4×16×37² = 96,377</c> ≤ <c>0.9×扇区 107,513</c>）。
    /// </para>
    /// </summary>
    public static double InitialRadius(double rMin, double rMax, double ratio = InitialRadiusRatioDefault)
        => rMin + (rMax - rMin) * Math.Clamp(ratio, 0.05, 0.95);

    /// <summary>双击长大后的半径，上限 <c>RMax</c>（FR-07）。</summary>
    public static double GrowRadius(double radius, double growPerOpen, double rMax)
        => Math.Min(radius + growPerOpen, rMax);

    // —————————————————————————— 重叠与边界 ——————————————————————————

    /// <summary>
    /// 两圆最小中心距（FR-20）：
    /// <c>max(0.8 × (rA + rB), |rA − rB| + 0.22 × min(rA, rB))</c>。
    /// 第二项防止小泡被大泡吞掉（幂图里 <c>d ≤ R − r</c> 时小泡胞面积归零）。
    /// </summary>
    public static double MinDist(double ra, double rb)
    {
        double overlap = (1 - OverlapRatio) * (ra + rb);
        double floor = Math.Abs(ra - rb) + MinDistFloorRatio * Math.Min(ra, rb);
        return Math.Max(overlap, floor);
    }

    /// <summary>圆心到贴角两条工作区边的最小距离：<c>r − WallPress × r</c>（FR-21）。</summary>
    public static double CenterLimit(double r, double wallPress) => r * (1 - wallPress) + WallPad;

    /// <summary>旧设置给出的基准半径。实际红圈还需考虑布局留白，见 CornerZone。</summary>
    public static double KillRadius(double rMin, double wallPress, double scale = 1.0)
    {
        double raw = 0.75 * Math.Sqrt(2) * rMin * (1 - wallPress) * Math.Max(0.1, scale);
        return Math.Clamp(raw, KillRadiusMin, KillRadiusMax);
    }

    /// <summary>压满墙的最小泡，其中心到角心的距离 —— `Rkill` 必须小于它。</summary>
    public static double MinLegalCenterDistance(double rMin, double wallPress)
        => Math.Sqrt(2) * CenterLimit(rMin, wallPress);

    // —————————————————————————— 引力 ——————————————————————————

    /// <summary>
    /// 有符号引力权重（FR-19）：<c>w(r) = clamp(R0 / r − 1, −Wout, +Win)</c>。
    /// <list type="bullet">
    /// <item><c>w &gt; 0</c> → 朝角心漂（小泡，快消失）</item>
    /// <item><c>w = 0</c> → 不动（<c>r = R0</c>）</item>
    /// <item><c>w &lt; 0</c> → 朝扇区外沿漂（大泡，最常用）</item>
    /// </list>
    /// </summary>
    public static double GravityWeight(double r, double zeroRadius, double weightMax, double weightMin)
    {
        if (r <= 1e-9) return weightMax;                      // 防御：半径为 0 视为最小泡
        double raw = zeroRadius / r - 1.0;
        double lo = Math.Min(weightMin, weightMax);
        double hi = Math.Max(weightMin, weightMax);
        return Math.Clamp(raw, lo, hi);
    }

    // —————————————————————————— 容量预检（FR-22 闸门 2） ——————————————————————————

    /// <summary>
    /// 占位估算：<c>4.4 × Σ rᵢ²</c>（现有泡）+ <c>4.4 × r_new²</c>（新泡）。
    /// <para>
    /// ⚠️ 需求 v1.4 的 FR-22 原文写的是 `4.4 × Σ(rᵢ + r_new)²`，与 §5.2 的表对不上：
    /// 按原式 1080p 上 16 颗 <c>InitialRadius</c>(25.5) 要 `183,110 px²`，而闸门只有 `107,513 px²`
    /// —— 与验收「1080p 拖入 16 颗全部成功」直接冲突。此处按 §5.2 表的口径实现（每颗算自己的占位）。
    /// </para>
    /// </summary>
    public static double CapacityUsed(IEnumerable<double> radii, double incomingRadius)
    {
        double sum = incomingRadius * incomingRadius;
        foreach (double r in radii) sum += r * r;
        return CapacityFactor * sum;
    }

    /// <summary>容量是否还装得下这一颗。</summary>
    public static bool CapacityAllows(double rf, IEnumerable<double> radii, double incomingRadius)
        => CapacityUsed(radii, incomingRadius) <= CapacityFill * SectorArea(rf);

    /// <summary>当前容量还能再装几颗"这个尺寸"的泡（仅供参考/提示文案）。</summary>
    public static int CapacityHeadroom(double rf, IEnumerable<double> radii, double size)
    {
        double budget = CapacityFill * SectorArea(rf);
        double used = CapacityUsed(radii, 0);
        double per = CapacityFactor * size * size;
        if (per <= 0) return int.MaxValue;
        return Math.Max(0, (int)Math.Floor((budget - used) / per));
    }
}
