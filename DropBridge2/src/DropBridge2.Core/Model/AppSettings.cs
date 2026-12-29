using System.Text.Json.Serialization;

namespace DropBridge2.Core.Model;

public enum BubbleStyle { Solid, Outline, Pastel }
public enum LabelTone { Auto, Dark, Light }

/// <summary>
/// 现行设置（需求 §8.1）。区间一律在 <see cref="Normalize"/> 里夹紧，读盘后必须调用一次。
/// </summary>
public sealed class AppSettings
{
    /// <summary>数据格式版本，便于将来迁移。</summary>
    public int SchemaVersion { get; set; } = 2;

    // ——— 布局 ———
    public Corner Corner { get; set; } = Corner.TopLeft;

    public const int SmallestMinimum = 8, LargestMinimum = 24;
    public const int SmallestMaximum = 24, LargestMaximum = 100, RadiusSpan = 8;

    /// <summary>气泡缩小的下限，移除由球心位置决定。新泡出生半径见 <see cref="Geometry.GeometryMath.InitialRadius"/>。</summary>
    public double BubbleRadiusMin { get; set; } = 14;

    /// <summary>最大半径，DIP。60 是 D12 实测定的：44 装不下 4 字名字。</summary>
    public double BubbleRadiusMax { get; set; } = 60;

    /// <summary>
    /// 新泡出生半径在 <c>[RMin, RMax]</c> 里的位置。v2.0 默认 0.5（≈37 DIP）——
    /// 0.25 出的 25.5 DIP 在 1080p 上只有 65px 直径，实测"小得像颗芝麻"。
    /// </summary>
    public double InitialRadiusRatio { get; set; } = Geometry.GeometryMath.InitialRadiusRatioDefault;

    /// <summary>`R_f / min(W, H)`。仅在 <see cref="FanRadiusFixed"/> = 0 时生效。</summary>
    public double FanRadiusRatio { get; set; } = 0.375;

    /// <summary>扇区半径固定值（DIP）。**0 = 按 <see cref="FanRadiusRatio"/> 自动算**；&gt;0 时直接用它。</summary>
    public double FanRadiusFixed { get; set; }

    /// <summary>删除靶半径倍率（× §5.3 的基准 ≈11.6 DIP）。1.8 → ≈20.8 DIP。</summary>
    [JsonIgnore]
    public double KillRadiusScale { get; set; } = 1.8;

    /// <summary>屏幕边可压深度（FR-21）。0 = 硬边界。</summary>
    [JsonIgnore]
    public double WallPress { get; set; } = 0.22;

    public const int DefaultBubbleColor = 0xE2EBF6;
    public int BubbleColor { get; set; } = DefaultBubbleColor;
    public int BubbleOpacity { get; set; } = 80;
    public BubbleStyle Style { get; set; }
    public LabelTone LabelColor { get; set; }

    // ——— 寿命 ———
    /// <summary>寿命天数。老化速率由它**推导**，不单独存。</summary>
    public double LifetimeDays { get; set; } = 5;

    /// <summary>
    /// 关机时长折算权重。
    /// <para>
    /// **默认 1（全额）**，因为"关机不算老化"这件事在 UI 层用**开机时刻**解决了
    /// （<c>AppHost.ComputeAway</c>：上次结算早于本次开机就只从开机时刻算起）。
    /// 这里留一个 0~1 的开关给"我想让离线时间打折"的极端口味，正常别动。
    /// </para>
    /// <para>
    /// ⚠️ 第一版默认是 0，结果程序常驻时 <c>away</c> 普遍是几小时，全被折算成 60 秒，
    /// 5 天寿命实际变成"永远不变小"。
    /// </para>
    /// </summary>
    [JsonIgnore]
    public double OfflineShrinkFactor { get; set; } = 1.0;

    /// <summary>双击续命（FR-07）。</summary>
    [JsonIgnore]
    public double GrowPerOpen { get; set; } = 3;

    public bool PauseAging { get; set; }
    public bool ShakeToAge { get; set; } = true;

    /// <summary>
    /// **时间加速倍率**（v2.0 试验参数）：每次结算把"离开了多久"乘上这个数。
    /// <para>
    /// 老化 0.383 DIP/小时、归位 8 DIP/小时 —— 按真实时间算，要几小时才看得出变化，
    /// 根本没法在设置面板里调参数看效果。调到 60~500 就能"显示一次 = 过了几天"。
    /// </para>
    /// <para>1 = 关（真实时间）。只影响老化与漂移，不影响布局收敛。</para>
    /// </summary>
    [JsonIgnore]
    public double TimeWarp { get; set; } = 1;

    // ——— 引力（FR-19） ———
    /// <summary>引力漂移速率 px/h；0 = 位置锁死（FR-14）。</summary>
    [JsonIgnore]
    public double ReturnRate { get; set; } = 8;

    /// <summary>零引力半径。比它小向内、比它大向外。</summary>
    [JsonIgnore]
    public double GravityZeroRadius { get; set; } = 32;

    /// <summary>内吸权重上限。</summary>
    [JsonIgnore]
    public double GravityWeightMax { get; set; } = 1.3;

    /// <summary>外推权重下限（负数）；0 = 关掉外推。</summary>
    [JsonIgnore]
    public double GravityWeightMin { get; set; } = -1.0;

    // ——— 交互 ———
    /// <summary>松手补间基准毫秒（按位移放大到 760 上限）。</summary>
    [JsonIgnore]
    public double SettleMs { get; set; } = 480;

    /// <summary>相邻两胞之间的半缝宽（DIP）。0 = 完全贴合（浅色底上会读成一坨白）。</summary>
    public double GapHalf { get; set; } = 1.45;

    public const int HoverDelayMs = 400;

    /// <summary>硬上限；实际还可能被容量预检卡得更低（FR-22）。</summary>
    public int MaxItems { get; set; } = 16;

    // ——— 系统 ———
    public bool AutoStart { get; set; }

    /// <summary>跟随资源管理器所在屏（FR-04）；false = 钉在主屏。</summary>
    [JsonIgnore]
    public bool FollowExplorerScreen { get; set; } = true;

    [JsonIgnore]
    public bool NaturalFlow { get; set; } = true;
    public DateTimeOffset? LastSettledAt { get; set; }
    public long? LastActiveTicks { get; set; }
    public DateTimeOffset? LastBoot { get; set; }

    /// <summary>
    /// 老化速率 px/h —— **推导值，绝不落盘**（FR-17）：
    /// <c>(RMax − RMin) / (LifetimeDays × 24)</c>，默认 <c>(60 − 14) / 120 = 0.383</c>。
    /// 调 <c>BubbleRadiusMax</c> 时它会自动跟着变，别手改这个数。
    /// </summary>
    [JsonIgnore]
    public double ShrinkPerHour =>
        LifetimeDays <= 0 ? 0 : (BubbleRadiusMax - BubbleRadiusMin) / (LifetimeDays * 24.0);

    /// <summary>新泡出生半径（推导值）：<c>RMin + (RMax − RMin) × InitialRadiusRatio</c>。</summary>
    [JsonIgnore]
    public double NewBubbleRadius =>
        Geometry.GeometryMath.InitialRadius(BubbleRadiusMin, BubbleRadiusMax, InitialRadiusRatio);

    /// <summary>固定值优先。按当前工作区短边留出边距，换到小屏时保留原设置。</summary>
    public double FanRadiusFor(double workWidth, double workHeight, double inset = 0)
    {
        double requested = FanRadiusFixed > 0
            ? FanRadiusFixed
            : Geometry.GeometryMath.FanRadius(workWidth, workHeight, FanRadiusRatio);
        double available = Math.Min(workWidth, workHeight) - inset;
        return Math.Clamp(requested, Geometry.GeometryMath.FanRadiusMin,
            Math.Clamp(available, Geometry.GeometryMath.FanRadiusMin, Geometry.GeometryMath.FanRadiusMax));
    }

    /// <summary>把越界值拉回区间（FR-26）。</summary>
    public void Normalize()
    {
        BubbleRadiusMin = Math.Clamp(BubbleRadiusMin, SmallestMinimum, LargestMinimum);
        BubbleRadiusMax = Math.Clamp(BubbleRadiusMax, SmallestMaximum, LargestMaximum);
        if (BubbleRadiusMax < BubbleRadiusMin + RadiusSpan)
            BubbleRadiusMax = BubbleRadiusMin + RadiusSpan;

        InitialRadiusRatio = Math.Clamp(InitialRadiusRatio, 0.05, 0.95);

        GrowPerOpen = Math.Clamp(GrowPerOpen, 0.5, 8);
        LifetimeDays = Math.Clamp(LifetimeDays, 1, 30);
        OfflineShrinkFactor = Math.Clamp(OfflineShrinkFactor, 0, 1);
        TimeWarp = Math.Clamp(TimeWarp, 1, 500);

        FanRadiusRatio = Math.Clamp(FanRadiusRatio, Geometry.GeometryMath.FanRadiusRatioMin, Geometry.GeometryMath.FanRadiusRatioMax);
        FanRadiusFixed = FanRadiusFixed <= 0 ? 0 :
            Math.Clamp(FanRadiusFixed, Geometry.GeometryMath.FanRadiusMin, Geometry.GeometryMath.FanRadiusMax);
        WallPress = Math.Clamp(WallPress, 0, 0.50);
        KillRadiusScale = Math.Clamp(KillRadiusScale, 0.5, 3.0);

        ReturnRate = Math.Clamp(ReturnRate, 0, 400);   // v2.0 上限 24→400：试验要用极端值
        GravityZeroRadius = Math.Clamp(GravityZeroRadius, BubbleRadiusMin, BubbleRadiusMax);
        GravityWeightMax = Math.Clamp(GravityWeightMax, 0.2, 3);
        GravityWeightMin = Math.Clamp(GravityWeightMin, -3, 0);

        SettleMs = Math.Clamp(SettleMs, 150, 1000);
        GapHalf = Math.Clamp(GapHalf, 0, 4);
        MaxItems = Math.Clamp(MaxItems, 8, 24);

        if (BubbleColor is < 0 or > 0xFFFFFF) BubbleColor = DefaultBubbleColor;
        BubbleOpacity = Math.Clamp(BubbleOpacity, 0, 100);
        if (!Enum.IsDefined(Style)) Style = BubbleStyle.Solid;
        if (!Enum.IsDefined(LabelColor)) LabelColor = LabelTone.Auto;

        if (!Enum.IsDefined(Corner)) Corner = Corner.TopLeft;
    }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}
