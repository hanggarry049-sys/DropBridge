using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using DropBridge2.Core.Geometry;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Model;
using DropBridge2.Core.Persistence;
using DropBridge2.Core.Rendering;
using DropBridge2.Core.Services;
using DropBridge2.Interop;
using DropBridge2.Rendering;
using DropBridge2.Services;
using Point = System.Windows.Point;

namespace DropBridge2.Views;

internal sealed partial class ClusterWindow
{
    private void OnBubbleMouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is Path { Tag: BubbleView }) ProbeEnterHits++;

        // 亮起来和出提示**不在这里做**：本窗口的 WPF 悬停状态不可靠（原因见下方 FR-24 的说明），
        // 统一由 `OnHoverTick` 按光标真实位置判。这两个处理只留计数，给 `--proptest` 观察用。
    }

    private void OnBubbleMouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is Path { Tag: BubbleView }) ProbeLeaveHits++;
    }

    // ———————————————————— 悬停：亮起来 + 全名提示（FR-23 / FR-24） ————————————————————
    //
    // 判据只有**一条**：光标落不落在这颗泡的胞里（`Shape.Data.FillContains`）。
    // 「该亮」和「该收」用的是同一个判断 —— 组长指出的就是这个：触发范围 = 消失范围。
    //
    // 为什么不用 WPF 自带的悬停（MouseEnter / MouseLeave）和 ToolTipService：
    // `--proptest` 实测，提示一弹出来，本窗口虽然还在正常收 `WM_MOUSEMOVE`（+14 条、无捕获），
    // 但 WPF 的 `Mouse.DirectlyOver` / `IsMouseOver` 就冻在那颗泡上不再更新 —— 而它自己的
    // 视觉命中测试在那个点上明明返回 Rectangle（空白处）。系统的提示服务是靠悬停状态判"移开"的，
    // 于是永远等不到那个信号：换字符串、加 PlacementTarget、默认 Placement 三种挂法全都不收。
    // （早期还试过从服务外面写 `IsOpen = false`：能收，但服务仍认为"当前提示是这颗"，
    //   同一颗泡就再也弹不出来 —— 两头堵。）
    //
    // 所以：光标位置用 `GetCursorPos` 自己轮询（全局 API，不依赖我们的窗口收不收消息），
    // `ToolTip` 对象自己开自己关，**不挂到 `Shape.ToolTip` 上**，让提示服务完全不参与。
    // 外观一点没变：还是 WPF 原生的 `ToolTip` 控件、系统主题模板、阴影、圆角、字体。

    /// <summary>悬停判定的节拍（60ms ≈ 16fps，肉眼就是"跟着手走"）。</summary>
    private readonly DispatcherTimer _hoverWatch = new(DispatcherPriority.Input)
    {
        Interval = TimeSpan.FromMilliseconds(60),
    };

    /// <summary>光标此刻在哪颗泡上（null = 不在任何泡上）。</summary>
    private BubbleView? _hoverView;

    /// <summary>在这颗泡上已经停了几拍（×60ms 判 <see cref="AppSettings.HoverDelayMs"/>）。</summary>
    private int _hoverTicks;

    private ToolTip? _openTip;
    private BubbleView? _openTipView;

    /// <summary>正开着的提示（冒烟 / 探针要看）。</summary>
    internal ToolTip? OpenTip => _openTip;

    /// <summary>光标（窗口 DIP）落在哪颗泡上 —— **开提示和收提示共用的唯一判据**。</summary>
    internal BubbleView? HitBubbleAt(Vec2 dip)
    {
        BubbleView? hit = null;
        foreach (BubbleView v in _views.Values)
            if (v.Shape.Data is { } geo && geo.Bounds.Contains(dip.X, dip.Y) && geo.FillContains(new Point(dip.X, dip.Y)) && _service.Items.Contains(v.Item)) hit = v;

        return hit;      // 后画的压在上面，取最后一个命中的
    }

    /// <summary>探针开关：冻住自动悬停判定（冒烟要手动开关提示，不能被轮询插手）。</summary>
    internal static bool ProbeFreezeHover;

    private void OnHoverTick(object? sender, EventArgs e)
    {
        UpdateDropSurface(NativeMethods.MouseButtonDown());
        if (ProbeFreezeHover) return;
        if (_drag is not null && (!NativeMethods.MouseButtonDown() || NativeMethods.EscapeDown())) CancelDrag();

        // 拖动 / 拖出窗口搬文件时，提示一律收掉（那时候指针在动，读名字没有意义）
        if (Busy || !IsVisible || NativeMethods.MouseButtonDown())
        {
            EndHover();
            return;
        }

        if (!TryCursorDip(out Vec2 dip))
            return;                                       // 拿不到就不动，别乱闪

        BubbleView? hit = dip.X < 0 || dip.Y < 0 || dip.X > Width || dip.Y > Height ? null : HitBubbleAt(dip);

        if (!ReferenceEquals(hit, _hoverView))
        {
            _hoverView?.SetHovered(false);
            CloseTip();                                   // 换了目标：上一条立刻收
            _hoverView = hit;
            _hoverTicks = 0;
            hit?.SetHovered(true);
        }

        if (_hoverView is null || _openTip is not null) return;

        _hoverTicks++;
        if (_hoverTicks * 60 < Math.Max(0, AppSettings.HoverDelayMs)) return;

        OpenTipFor(_hoverView);
    }

    /// <summary>真实光标 → 窗口 DIP（和命中测试同一套换算）。</summary>
    private bool TryCursorDip(out Vec2 dip)
    {
        dip = default;
        if (!NativeMethods.GetCursorPos(out NativeMethods.POINT p)) return false;
        if (!NativeMethods.GetWindowRect(_hwnd, out NativeMethods.RECT r)) return false;

        double scale = DpiScale();
        dip = new Vec2((p.X - r.Left) / scale, (p.Y - r.Top) / scale);
        return true;
    }

    /// <summary>收起一切悬停状态（提示 + 提亮）。</summary>
    private void EndHover()
    {
        _hoverView?.SetHovered(false);
        _hoverView = null;
        _hoverTicks = 0;
        CloseTip();
    }

    /// <summary>给这颗泡弹一行完整路径。内容用**路径**而不是 4 字短名（旧版口径）：悬停就是为了确认"这是哪个文件夹"。</summary>
    private void OpenTipFor(BubbleView view)
    {
        CloseTip();

        var tip = new ToolTip
        {
            Content = view.Item.Path,
            PlacementTarget = view.Shape,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse,
            HorizontalOffset = 14,      // 让开指针，和桌面悬停图标一样不压手
            VerticalOffset = 20,
            StaysOpen = true,
        };

        _openTip = tip;
        _openTipView = view;
        tip.IsOpen = true;
    }

    private void CloseTip()
    {
        if (_openTip is null) return;
        _openTip.IsOpen = false;
        _openTip = null;
        _openTipView = null;
    }

}
