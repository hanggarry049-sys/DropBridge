using System.Text.Json.Serialization;

namespace DropBridge2.Core.Model;

/// <summary>
/// 一条入口（需求 §7.1）。
/// <para>
/// 关键口径：<see cref="Radius"/> 是**年龄载体**（唯一的老化状态），
/// <see cref="X"/>/<see cref="Y"/> 只是"你放的位置"的布局缓存。两者彻底解耦。
/// </para>
/// </summary>
public sealed class BridgeItem
{
    /// <summary>稳定标识。不随路径变化。</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>文件夹绝对路径。</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>完整文件夹名（不截断 —— FR-24 的悬停浮层要用它，渲染时才截到 4 字）。</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>拖入时保存的小尺寸 PNG，随条目持久化，改名或重启不重新提取。</summary>
    public string? IconPng { get; set; }

    /// <summary>加入时间（仅统计/排序用，不参与老化）。</summary>
    public DateTime AddedAt { get; set; } = DateTime.Now;

    /// <summary>年龄载体，DIP，区间 [RMin, RMax]。</summary>
    public double Radius { get; set; }

    /// <summary>锚点 X：相对**角心**的局部坐标，DIP。尚未摆放时为 <c>null</c>（无锚点）。</summary>
    public double? X { get; set; }

    /// <summary>锚点 Y：同上。</summary>
    public double? Y { get; set; }

    /// <summary>路径已失效（目标被删/改）。不入库。</summary>
    [JsonIgnore]
    public bool Missing { get; set; }

    /// <summary>是否已有锚点（"你放的位置"）。无锚点的泡在结算时一步到位。</summary>
    [JsonIgnore]
    public bool HasAnchor => X.HasValue && Y.HasValue;

    /// <summary>清空锚点（托盘「整理排列」/ 首次布局 FR-25）。</summary>
    public void ClearAnchor()
    {
        X = null;
        Y = null;
    }

    public override string ToString() => $"{DisplayName} r={Radius:F2}";
}
