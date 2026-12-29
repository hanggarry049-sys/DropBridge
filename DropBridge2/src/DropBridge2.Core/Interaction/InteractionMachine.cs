namespace DropBridge2.Core.Interaction;

/// <summary>交互状态（需求 §4）。替掉旧版 <c>_armed/_dragging/_placing/_selfDragging/_suppressArm/_passThrough</c> 六个布尔量。</summary>
public enum InteractionState
{
    /// <summary>无交互。</summary>
    Idle,

    /// <summary>外部拖入且**是文件夹**，扇区已亮起待投放。</summary>
    Armed,

    /// <summary>外部拖入但**不是文件夹**，整窗让路。</summary>
    PassThrough,

    /// <summary>画布内拖气泡。</summary>
    SelfDrag,

    /// <summary>拖出扇区，<c>DoDragDrop</c> 中。</summary>
    OleDrag,

    /// <summary>松手后的补间 / 回放动画中。</summary>
    Settling,
}

public enum InteractionEvent
{
    /// <summary>外部 DragEnter，载荷含文件夹。</summary>
    ExternalDragEnterFolder,

    /// <summary>外部 DragEnter，载荷不含文件夹。</summary>
    ExternalDragEnterOther,

    ExternalDrop,
    ExternalDragLeave,

    /// <summary>在某颗泡上按下。</summary>
    PointerDownOnBubble,

    /// <summary>按下后移动超过 3px 阈值 —— 这一刻才算真正开始拖。</summary>
    PointerMovedBeyondThreshold,

    /// <summary>松手，且气泡中心在 <c>Rkill</c> 内（FR-11）。</summary>
    PointerUpInKillZone,

    /// <summary>松手，落在扇区内。</summary>
    PointerUpInSector,

    /// <summary>拖动中指针越出扇区弧。</summary>
    DraggedBeyondArc,

    /// <summary><c>DoDragDrop</c> 返回。</summary>
    OleReturned,

    /// <summary>补间 / 回放结束。</summary>
    SettleStarted,
    SettleFinished,

    /// <summary>其它位置松手（不构成拖动的单击）。</summary>
    PointerUpElsewhere,

    PointerEnterBubble,
    PointerLeaveBubble,

    /// <summary>前台窗口变化（拖动期间被抑制，FR-01）。</summary>
    ForegroundChanged,
}

/// <summary>状态变化。UI 按 <see cref="To"/> 执行副作用。</summary>
public readonly record struct StateChange(InteractionState From, InteractionState To, InteractionEvent Event)
{
    public bool Changed => From != To;
}

/// <summary>
/// 交互状态机（需求 §4）。
/// <para>
/// 只做**转移判定**，不碰 WPF：副作用由 UI 按状态变化执行 ——
/// <list type="bullet">
/// <item>→ <see cref="InteractionState.Armed"/>：亮扇区 / 显示投放提示</item>
/// <item>→ <see cref="InteractionState.PassThrough"/>：<c>WS_EX_TRANSPARENT</c>（<c>SWP_NOREDRAW</c>，不能用 FRAMECHANGED，会闪一帧）</item>
/// <item>离开 Armed/PassThrough：统一 <c>Disarm()</c></item>
/// <item>→ <see cref="InteractionState.SelfDrag"/>：原位 0.35 + 虚线、显示整圆副本与移除靶</item>
/// <item>→ <see cref="InteractionState.Settling"/>：起补间 / 回放</item>
/// <item>→ <see cref="InteractionState.OleDrag"/>：<c>DoDragDrop</c></item>
/// <item>→ <see cref="InteractionState.Idle"/>：停帧</item>
/// </list>
/// </para>
/// </summary>
public sealed class InteractionMachine
{
    private bool _pressed;

    public InteractionState State { get; private set; } = InteractionState.Idle;

    /// <summary>指针在某颗泡上（与 Idle 并存的纯视觉态，FR-24 悬停 250ms 出全名用）。</summary>
    public bool IsHovering { get; private set; }

    /// <summary>
    /// 拖动期（含 <c>DoDragDrop</c>）**抑制前台判定** —— 否则拖到资源管理器窗口上时，
    /// 前台变成"另一个资源管理器"或"桌面"，簇会自己在拖动中途消失（FR-01）。
    /// </summary>
    public bool SuppressForegroundCheck => State is InteractionState.SelfDrag or InteractionState.OleDrag;

    /// <summary>整窗让路中 —— UI 据此把窗口摘出命中测试（FR-06）。</summary>
    public bool IsPassThrough => State == InteractionState.PassThrough;

    /// <summary>是否正在按着某颗泡（还没到拖动阈值）。</summary>
    public bool IsPressed => _pressed;

    public void Reset()
    {
        State = InteractionState.Idle;
        _pressed = false;
        IsHovering = false;
    }

    /// <summary>喂一个事件，返回状态变化。非法事件一律忽略（不抛、不卡）。</summary>
    public StateChange Fire(InteractionEvent e)
    {
        InteractionState from = State;
        InteractionState to = from;

        switch (e)
        {
            case InteractionEvent.ExternalDragEnterFolder:
                if (from == InteractionState.Idle) to = InteractionState.Armed;
                break;

            case InteractionEvent.ExternalDragEnterOther:
                if (from == InteractionState.Idle) to = InteractionState.PassThrough;
                break;

            case InteractionEvent.ExternalDrop:
                if (from == InteractionState.Armed) to = InteractionState.Settling;
                break;

            case InteractionEvent.ExternalDragLeave:
                // 统一收口：Armed / PassThrough 都回 Idle（撤穿透由 UI 的 Disarm 做）
                if (from is InteractionState.Armed or InteractionState.PassThrough) to = InteractionState.Idle;
                break;

            case InteractionEvent.PointerDownOnBubble:
                if (from == InteractionState.Settling)
                {
                    // 立刻冻结当前位置，不等补间结束
                    to = InteractionState.SelfDrag;
                    _pressed = true;
                }
                else if (from == InteractionState.Idle)
                {
                    _pressed = true;      // 先等移动阈值（3px），单击不构成拖动
                }
                break;

            case InteractionEvent.PointerMovedBeyondThreshold:
                if (_pressed && from == InteractionState.Idle) to = InteractionState.SelfDrag;
                break;

            case InteractionEvent.DraggedBeyondArc:
                if (from == InteractionState.SelfDrag) to = InteractionState.OleDrag;
                break;

            case InteractionEvent.PointerUpInKillZone:
            case InteractionEvent.PointerUpInSector:
                if (from == InteractionState.SelfDrag) to = InteractionState.Settling;
                _pressed = false;
                break;

            case InteractionEvent.OleReturned:
                if (from == InteractionState.OleDrag) to = InteractionState.Settling;
                _pressed = false;
                break;

            case InteractionEvent.SettleStarted:
                if (from == InteractionState.Idle && !_pressed) to = InteractionState.Settling;
                break;

            case InteractionEvent.SettleFinished:
                if (from == InteractionState.Settling) to = InteractionState.Idle;
                break;

            case InteractionEvent.PointerUpElsewhere:
                _pressed = false;
                break;

            case InteractionEvent.PointerEnterBubble:
                IsHovering = true;
                break;

            case InteractionEvent.PointerLeaveBubble:
                IsHovering = false;
                break;

            case InteractionEvent.ForegroundChanged:
                // 拖动期忽略；其余情况由外层直接走显隐判定，状态机不参与
                break;
        }

        State = to;
        return new StateChange(from, to, e);
    }

    /// <summary>松手后是否要移除条目（只有落进角落靶才算，FR-11）。</summary>
    public static bool ShouldRemove(InteractionEvent e) => e == InteractionEvent.PointerUpInKillZone;
}
