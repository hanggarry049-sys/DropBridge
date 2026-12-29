using DropBridge2.Core.Interaction;

namespace DropBridge2.Tests;

/// <summary>需求 §4 交互状态机：路径可达、非法事件忽略、拖动期抑制前台判定。</summary>
public class InteractionMachineTests
{
    private static InteractionMachine Machine() => new();

    [Fact]
    public void ExternalFolderDrag_ArmsThenSettlesThenIdle()
    {
        var m = Machine();

        Assert.Equal(InteractionState.Armed, m.Fire(InteractionEvent.ExternalDragEnterFolder).To);
        Assert.Equal(InteractionState.Settling, m.Fire(InteractionEvent.ExternalDrop).To);
        Assert.Equal(InteractionState.Idle, m.Fire(InteractionEvent.SettleFinished).To);
    }

    /// <summary>非文件夹载荷 → 整窗让路，拖走就撤（FR-06）。</summary>
    [Fact]
    public void ExternalOtherDrag_PassThroughThenBackToIdle()
    {
        var m = Machine();

        Assert.Equal(InteractionState.PassThrough, m.Fire(InteractionEvent.ExternalDragEnterOther).To);
        Assert.True(m.IsPassThrough);
        Assert.Equal(InteractionState.Idle, m.Fire(InteractionEvent.ExternalDragLeave).To);
        Assert.False(m.IsPassThrough);
    }

    /// <summary>让路中收到 Drop 不该接住 —— 文件要落到下层资源管理器。</summary>
    [Fact]
    public void DropWhilePassThrough_IsIgnored()
    {
        var m = Machine();
        m.Fire(InteractionEvent.ExternalDragEnterOther);
        Assert.Equal(InteractionState.PassThrough, m.Fire(InteractionEvent.ExternalDrop).To);
    }

    [Fact]
    public void SelfDrag_FullPath()
    {
        var m = Machine();

        m.Fire(InteractionEvent.PointerDownOnBubble);
        Assert.Equal(InteractionState.Idle, m.State);
        Assert.True(m.IsPressed);

        Assert.Equal(InteractionState.SelfDrag, m.Fire(InteractionEvent.PointerMovedBeyondThreshold).To);
        Assert.Equal(InteractionState.Settling, m.Fire(InteractionEvent.PointerUpInSector).To);
        Assert.Equal(InteractionState.Idle, m.Fire(InteractionEvent.SettleFinished).To);
    }

    /// <summary>单击（没到 3px 阈值就松手）不构成拖动。</summary>
    [Fact]
    public void ClickWithoutMovement_StaysIdle()
    {
        var m = Machine();
        m.Fire(InteractionEvent.PointerDownOnBubble);
        m.Fire(InteractionEvent.PointerUpElsewhere);

        Assert.Equal(InteractionState.Idle, m.State);
        Assert.False(m.IsPressed);
    }

    [Fact]
    public void ReleaseInKillZone_MeansRemove()
    {
        var m = Machine();
        m.Fire(InteractionEvent.PointerDownOnBubble);
        m.Fire(InteractionEvent.PointerMovedBeyondThreshold);

        Assert.True(InteractionMachine.ShouldRemove(InteractionEvent.PointerUpInKillZone));
        Assert.False(InteractionMachine.ShouldRemove(InteractionEvent.PointerUpInSector));

        Assert.Equal(InteractionState.Settling, m.Fire(InteractionEvent.PointerUpInKillZone).To);
    }

    /// <summary>拖动期间抑制前台判定 —— 否则拖到资源管理器上时簇会自己消失（FR-01）。</summary>
    [Fact]
    public void Dragging_SuppressesForegroundCheck()
    {
        var m = Machine();
        Assert.False(m.SuppressForegroundCheck);

        m.Fire(InteractionEvent.PointerDownOnBubble);
        m.Fire(InteractionEvent.PointerMovedBeyondThreshold);
        Assert.True(m.SuppressForegroundCheck);

        m.Fire(InteractionEvent.PointerUpInSector);
        Assert.False(m.SuppressForegroundCheck);
    }

    [Fact]
    public void OleDrag_AlsoSuppressesForegroundCheck()
    {
        var m = Machine();
        m.Fire(InteractionEvent.PointerDownOnBubble);
        m.Fire(InteractionEvent.PointerMovedBeyondThreshold);
        m.Fire(InteractionEvent.DraggedBeyondArc);

        Assert.Equal(InteractionState.OleDrag, m.State);
        Assert.True(m.SuppressForegroundCheck);

        m.Fire(InteractionEvent.OleReturned);
        Assert.Equal(InteractionState.Settling, m.State);
    }

    [Fact]
    public void ArcTransitionOnlyFiresOnceDuringAnActiveDrag()
    {
        var m = Machine();
        Assert.False(m.Fire(InteractionEvent.DraggedBeyondArc).Changed);
        m.Fire(InteractionEvent.PointerDownOnBubble);
        Assert.False(m.Fire(InteractionEvent.DraggedBeyondArc).Changed);
        m.Fire(InteractionEvent.PointerMovedBeyondThreshold);
        Assert.Equal(InteractionState.OleDrag, m.Fire(InteractionEvent.DraggedBeyondArc).To);
        Assert.False(m.Fire(InteractionEvent.DraggedBeyondArc).Changed);
    }

    /// <summary>Settling 中按下任何一颗 → 立刻冻结当前位置进 SelfDrag（不等补间结束）。</summary>
    [Fact]
    public void PressDuringSettling_FreezesIntoSelfDrag()
    {
        var m = Machine();
        m.Fire(InteractionEvent.ExternalDragEnterFolder);
        m.Fire(InteractionEvent.ExternalDrop);

        Assert.Equal(InteractionState.SelfDrag, m.Fire(InteractionEvent.PointerDownOnBubble).To);
    }

    [Fact]
    public void IllegalEvents_AreIgnored()
    {
        var m = Machine();
        Assert.Equal(InteractionState.Idle, m.Fire(InteractionEvent.SettleFinished).To);
        Assert.Equal(InteractionState.Idle, m.Fire(InteractionEvent.OleReturned).To);
        Assert.Equal(InteractionState.Idle, m.Fire(InteractionEvent.PointerMovedBeyondThreshold).To);
        Assert.Equal(InteractionState.Idle, m.State);
    }

    [Fact]
    public void Hover_IsIndependentOfState()
    {
        var m = Machine();
        m.Fire(InteractionEvent.PointerEnterBubble);
        Assert.True(m.IsHovering);
        Assert.Equal(InteractionState.Idle, m.State);

        m.Fire(InteractionEvent.PointerLeaveBubble);
        Assert.False(m.IsHovering);
    }

    [Fact]
    public void Reset_ClearsEverything()
    {
        var m = Machine();
        m.Fire(InteractionEvent.PointerDownOnBubble);
        m.Fire(InteractionEvent.PointerMovedBeyondThreshold);
        m.Reset();

        Assert.Equal(InteractionState.Idle, m.State);
        Assert.False(m.IsPressed);
        Assert.False(m.IsHovering);
    }

    /// <summary>任何一条路径走完都必须能回到 Idle —— 不许卡死。</summary>
    [Fact]
    public void EveryPathReturnsToIdle()
    {
        var paths = new[]
        {
            new[] { InteractionEvent.ExternalDragEnterFolder, InteractionEvent.ExternalDrop, InteractionEvent.SettleFinished },
            new[] { InteractionEvent.ExternalDragEnterOther, InteractionEvent.ExternalDragLeave },
            new[] { InteractionEvent.PointerDownOnBubble, InteractionEvent.PointerMovedBeyondThreshold,
                    InteractionEvent.PointerUpInSector, InteractionEvent.SettleFinished },
            new[] { InteractionEvent.PointerDownOnBubble, InteractionEvent.PointerMovedBeyondThreshold,
                    InteractionEvent.DraggedBeyondArc, InteractionEvent.OleReturned, InteractionEvent.SettleFinished },
        };

        foreach (var path in paths)
        {
            var m = Machine();
            foreach (var e in path) m.Fire(e);
            Assert.Equal(InteractionState.Idle, m.State);
        }
    }
}
