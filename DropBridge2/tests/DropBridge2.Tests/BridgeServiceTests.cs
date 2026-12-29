using DropBridge2.Core.Geometry;
using DropBridge2.Core.Model;
using DropBridge2.Core.Services;

namespace DropBridge2.Tests;

/// <summary>FR-05 添加 / FR-07 打开 / FR-22 双闸门 / D8 重复拖入。</summary>
public class BridgeServiceTests : IDisposable
{
    private readonly string _dir;
    private readonly List<string> _folders = new();

    public BridgeServiceTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "dbsvc-" + Guid.NewGuid().ToString("N"));
        for (int i = 0; i < 20; i++)
        {
            string p = Path.Combine(_dir, "folder" + i);
            Directory.CreateDirectory(p);
            _folders.Add(p);
        }
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private BridgeService NewService(double rf = 390) => new(new AppSettings(), new SectorFrame(Corner.TopLeft, rf, 0.22));

    [Fact]
    public void Add_Folder_UsesInitialRadiusAndNoAnchor()
    {
        var svc = NewService();
        AddResult r = svc.Add(_folders[0]);

        Assert.True(r.Ok);
        Assert.Equal(37, r.Item!.Radius, 6);       // v2.0 默认出生占比 0.5
        Assert.False(r.Item.HasAnchor);
        Assert.Equal("folder0", r.Item.DisplayName);
        Assert.Single(svc.Items);
    }

    [Fact]
    public void Add_SameFolderTwice_IsDuplicate()
    {
        var svc = NewService();
        svc.Add(_folders[0]);

        Assert.Equal(AddRejection.Duplicate, svc.CanAdd(_folders[0]));
        Assert.Equal(AddRejection.Duplicate, svc.Add(_folders[0]).Reason);
        Assert.Single(svc.Items);
    }

    /// <summary>路径大小写 / 尾部斜杠不该绕过重复判据。</summary>
    [Fact]
    public void Add_PathVariants_StillDuplicate()
    {
        var svc = NewService();
        svc.Add(_folders[0]);

        Assert.Equal(AddRejection.Duplicate, svc.Add(_folders[0] + Path.DirectorySeparatorChar).Reason);
        Assert.Equal(AddRejection.Duplicate, svc.Add(_folders[0].ToUpperInvariant()).Reason);
    }

    [Fact]
    public void Add_MissingFolder_IsRejected()
    {
        var svc = NewService();
        Assert.Equal(AddRejection.NotFound, svc.Add(Path.Combine(_dir, "nope")).Reason);
        Assert.Empty(svc.Items);
    }

    [Fact]
    public void Add_StopsAtMaxItems()
    {
        var svc = NewService();
        for (int i = 0; i < svc.Settings.MaxItems; i++)
            Assert.True(svc.Add(_folders[i]).Ok);

        Assert.Equal(AddRejection.MaxItems, svc.Add(_folders[16]).Reason);
        Assert.Equal(16, svc.Items.Count);
    }

    /// <summary>颗粒数没到上限，但面积装不下（FR-22 闸门 2）。</summary>
    [Fact]
    public void Add_RejectedByCapacity_BeforeCountLimit()
    {
        var svc = NewService(rf: 270);
        svc.ReplaceAll(Enumerable.Range(0, 8).Select(i => new BridgeItem
        {
            Id = "x" + i, Path = _folders[i], DisplayName = "x", Radius = 60,
        }));

        Assert.Equal(AddRejection.Capacity, svc.Add(_folders[9]).Reason);
        Assert.Equal("角上放不下更多了，先删几个", AddRejectionText.Describe(AddRejection.Capacity));
    }

    [Fact]
    public void Add_TinyWindow_SaysWindowTooSmall()
    {
        var svc = NewService(rf: 200);
        svc.ReplaceAll(Enumerable.Range(0, 10).Select(i => new BridgeItem
        {
            Id = "x" + i, Path = _folders[i], DisplayName = "x", Radius = 30,
        }));

        AddRejection reason = svc.Add(_folders[11]).Reason;
        Assert.Equal(AddRejection.WindowTooSmall, reason);
        Assert.Equal("窗口太小，放大一点再拖入", AddRejectionText.Describe(reason));
    }

    [Fact]
    public void AddMany_KeepsOrderAndSkipsDuplicates()
    {
        var svc = NewService();
        var results = svc.AddMany(new[] { _folders[0], _folders[1], _folders[0], _folders[2] });

        Assert.Equal(4, results.Count);
        Assert.True(results[0].Ok);
        Assert.True(results[1].Ok);
        Assert.Equal(AddRejection.Duplicate, results[2].Reason);
        Assert.True(results[3].Ok);
        Assert.Equal(3, svc.Items.Count);
    }

    // —————————————————— FR-07 双击 ——————————————————

    [Fact]
    public void GrowOnOpen_AddsThreeEachTime_ThenStopsAtMax()
    {
        var svc = NewService();
        BridgeItem item = svc.Add(_folders[0]).Item!;

        Assert.True(svc.GrowOnOpen(item));
        Assert.Equal(40, item.Radius, 6);          // 37 + 3（v2.0 出生半径 37）
        Assert.True(svc.GrowOnOpen(item));
        Assert.True(svc.GrowOnOpen(item));
        Assert.Equal(46, item.Radius, 6);

        item.Radius = 59;
        Assert.True(svc.GrowOnOpen(item));
        Assert.Equal(60, item.Radius, 6);
        Assert.False(svc.GrowOnOpen(item), "已在 RMax，应返回 false 让 UI 只给自己脉冲");
        Assert.Equal(60, item.Radius, 6);
    }

    /// <summary>双击不许动别人（2026-10-29 拍板取消双击推力）。</summary>
    [Fact]
    public void GrowOnOpen_DoesNotMoveNeighbours()
    {
        var svc = NewService();
        svc.AddMany(_folders.Take(4));
        svc.Settle(TimeSpan.Zero);

        double[] bx = svc.Items.Select(i => i.X!.Value).ToArray();
        double[] by = svc.Items.Select(i => i.Y!.Value).ToArray();

        svc.GrowOnOpen(svc.Items[0]);

        for (int i = 1; i < svc.Items.Count; i++)
        {
            Assert.Equal(bx[i], svc.Items[i].X!.Value, 9);
            Assert.Equal(by[i], svc.Items[i].Y!.Value, 9);
        }
    }

    // —————————————————— 移除 / 追踪 ——————————————————

    [Fact]
    public void Remove_OnlyDropsTheRecord()
    {
        var svc = NewService();
        BridgeItem item = svc.Add(_folders[0]).Item!;

        Assert.True(svc.Remove(item));
        Assert.Empty(svc.Items);
        Assert.True(Directory.Exists(_folders[0]), "删气泡不许动磁盘");
    }

    [Fact]
    public void RenamePath_FollowsFolderRename()
    {
        var svc = NewService();
        BridgeItem item = svc.Add(_folders[0]).Item!;

        Assert.True(svc.RenamePath(_folders[0], _folders[1]));
        Assert.Equal(BridgeService.NormalizePath(_folders[1]), item.Path);
        Assert.Equal("folder1", item.DisplayName);
    }

    [Fact]
    public void MarkMissing_FlagsItem()
    {
        var svc = NewService();
        BridgeItem item = svc.Add(_folders[0]).Item!;
        svc.MarkMissing(_folders[0]);
        Assert.True(item.Missing);
    }

    // —————————————————— 杂项 ——————————————————

    [Fact]
    public void NormalizePath_TrimsTrailingSeparator_ButKeepsDriveRoot()
    {
        Assert.Equal(@"C:\demo", BridgeService.NormalizePath(@"C:\demo\"));
        Assert.Equal(@"C:\", BridgeService.NormalizePath(@"C:\"));
    }

    [Fact]
    public void Headroom_ShrinksAsBubblesGrow()
    {
        var svc = NewService();
        int before = svc.HeadroomForNewBubble();

        svc.ReplaceAll(Enumerable.Range(0, 10).Select(i => new BridgeItem
        {
            Id = "x" + i, Path = _folders[i], DisplayName = "x", Radius = 60,
        }));

        Assert.True(svc.HeadroomForNewBubble() < before);
    }

    /// <summary>改分辨率后半径被夹回新区间，不会留下越界值。</summary>
    [Fact]
    public void UpdateFrame_ClampsRadii()
    {
        var svc = NewService();
        BridgeItem item = svc.Add(_folders[0]).Item!;
        item.Radius = 60;

        svc.Settings.BubbleRadiusMax = 44;
        svc.UpdateFrame(new SectorFrame(Corner.TopLeft, 300, 0.22));

        Assert.True(item.Radius <= 44);
    }

    // —————————————————————————— FR-28 存在性校对 ——————————————————————————

    [Fact]
    public void Revalidate_AllExist_NoChange()
    {
        var svc = NewService();
        svc.Add(_folders[0]);
        Assert.Equal(0, svc.Revalidate());
        Assert.False(svc.Items[0].Missing);
        Assert.Single(svc.Items);
    }

    /// <summary>父目录还在、目标没了 = 真被删/搬走 → 校对时顺手移除（不留灰影）。</summary>
    [Fact]
    public void Revalidate_DeletedUnderLiveParent_RemovesItem()
    {
        var svc = NewService();
        svc.Add(_folders[0]);
        Directory.Delete(_folders[0]);

        Assert.Equal(1, svc.Revalidate());
        Assert.Empty(svc.Items);

        // 幂等：再校一次什么都不该发生
        Assert.Equal(0, svc.Revalidate());
    }

    /// <summary>整个上层都没了（拔盘 / 网络盘）→ 只标灰，不移除。</summary>
    [Fact]
    public void Revalidate_WholeParentGone_MarksMissing()
    {
        var svc = NewService();
        var item = new BridgeItem
        {
            Path = Path.Combine(_dir, "gone", "leaf"),
            DisplayName = "leaf",
            Radius = 25.5,
        };
        svc.ReplaceAll(new[] { item });

        Assert.Equal(1, svc.Revalidate());
        Assert.Single(svc.Items);
        Assert.True(svc.Items[0].Missing);
        Assert.Equal(0, svc.Revalidate());
    }

    [Fact]
    public void Revalidate_FolderComesBack_ClearsFlag()
    {
        var svc = NewService();
        svc.Add(_folders[0]);
        svc.MarkMissing(_folders[0]);
        Assert.True(svc.Items[0].Missing);

        // 路径其实一直在 → 校对要把误标的清掉
        Assert.Equal(1, svc.Revalidate());
        Assert.False(svc.Items[0].Missing);
    }

    [Fact]
    public void RenamePath_ClearsMissingFlag()
    {
        var svc = NewService();
        svc.Add(_folders[0]);
        svc.MarkMissing(_folders[0]);

        Assert.True(svc.RenamePath(_folders[0], _folders[1]));
        Assert.False(svc.Items[0].Missing);
        Assert.Equal("folder1", svc.Items[0].DisplayName);
    }

    // —————————————————————————— 拖入落点（问题：泡跑到别处去了） ——————————————————————————

    /// <summary>给了落点就必须落在落点上 —— 用户松手在哪，泡长在哪。</summary>
    [Fact]
    public void Add_WithDropPoint_AnchorsOnThatPoint()
    {
        var svc = NewService();
        var at = new Vec2(150, 190);
        BridgeItem item = svc.Add(_folders[0], at).Item!;

        Assert.True(item.HasAnchor);
        Assert.Equal(at.X, item.X!.Value, 6);
        Assert.Equal(at.Y, item.Y!.Value, 6);
    }

    /// <summary>落点越界（拖到弧外 / 屏幕外）不能原样存下来，必须投影进合法域。</summary>
    [Fact]
    public void Add_WithOutOfRangeDropPoint_ClampsIntoSector()
    {
        var svc = NewService(rf: 300);
        BridgeItem item = svc.Add(_folders[0], new Vec2(5000, -800)).Item!;

        double r = item.Radius;
        var q = new Vec2(item.X!.Value, item.Y!.Value);
        Assert.True(svc.Frame.IsLegal(q, r, 0.6), $"{q} 出了合法域（r={r}）");
    }

    /// <summary>没有落点时保持老口径：无锚点，交给分层落位。</summary>
    [Fact]
    public void Add_WithoutDropPoint_StillHasNoAnchor()
    {
        var svc = NewService();
        Assert.False(svc.Add(_folders[0]).Item!.HasAnchor);
    }

    /// <summary>多颗一起拖入：各自错开，不能全叠在同一个点上（那根本解不开）。</summary>
    [Fact]
    public void AddMany_WithDropPoint_SpreadsItems()
    {
        var svc = NewService();
        List<AddResult> results = svc.AddMany(_folders.Take(4), new Vec2(200, 200));

        Assert.All(results, r => Assert.True(r.Ok));
        var pts = results.Select(r => new Vec2(r.Item!.X ?? 0, r.Item.Y ?? 0)).ToArray();
        Assert.Equal(4, pts.Distinct().Count());

        // 第一颗就是落点本身
        Assert.Equal(200, pts[0].X, 6);
        Assert.Equal(200, pts[0].Y, 6);
    }

    // —————————————————————————— 消失还是变灰（拖出窗口搬走） ——————————————————————————

    /// <summary>父目录还在、目标没了 = 真被搬走/删掉 → 泡该消失，而不是留个灰影。</summary>
    [Fact]
    public void HandleDisappeared_ParentAlive_RemovesItem()
    {
        var svc = NewService();
        svc.Add(_folders[0]);
        Directory.Delete(_folders[0]);

        Assert.Equal(DisappearAction.Removed, svc.HandleDisappeared(_folders[0]));
        Assert.Empty(svc.Items);
    }

    /// <summary>整个上层目录也没了（拔盘 / 网络盘掉线）→ 只标灰，等它回来。</summary>
    [Fact]
    public void HandleDisappeared_ParentGone_MarksMissing()
    {
        var svc = NewService();

        // 抹掉父目录 → 模拟"整块盘不见了"
        string ghost = Path.Combine(_dir, "gone", "leaf");
        var item = new BridgeItem { Path = ghost, DisplayName = "leaf", Radius = 25.5 };
        svc.ReplaceAll(new[] { item });

        Assert.Equal(DisappearAction.MarkedMissing, svc.HandleDisappeared(ghost));
        Assert.Single(svc.Items);
        Assert.True(svc.Items[0].Missing);

        // 幂等
        Assert.Equal(DisappearAction.None, svc.HandleDisappeared(ghost));
    }

    /// <summary>路径其实还在（改名通知来晚了 / 跨盘"复制"没删源）→ 撤掉灰。</summary>
    [Fact]
    public void HandleDisappeared_PathStillThere_Restores()
    {
        var svc = NewService();
        svc.Add(_folders[0]);
        svc.MarkMissing(_folders[0]);

        Assert.Equal(DisappearAction.Restored, svc.HandleDisappeared(_folders[0]));
        Assert.False(svc.Items[0].Missing);
        Assert.Equal(DisappearAction.None, svc.HandleDisappeared(_folders[0]));
    }
}
