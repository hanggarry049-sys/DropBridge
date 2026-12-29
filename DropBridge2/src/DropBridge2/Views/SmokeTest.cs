using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using DropBridge2.Core.Interaction;
using DropBridge2.Core.Geometry;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Model;
using System.Windows.Media;
using DropBridge2.Core.Services;
using DropBridge2.Interop;
using DropBridge2.Rendering;
using Point = System.Windows.Point;

namespace DropBridge2.Views;

/// <summary>
/// 界面层的冒烟测试（<c>--selftest=&lt;路径&gt;</c>）。
/// <para>
/// Core 单测已覆盖几何计算；这里验的是**这一层**接得对不对：
/// 加泡 → 结算 → 拖一下 → 删一颗 → 整理排列 → 老化 → 长大，每一步都不该抛、不该错位。
/// </para>
/// </summary>
internal sealed partial class ClusterWindow
{
    internal async Task<string> RunSmokeTestAsync()
    {
        var log = new StringBuilder();
        int pass = 0, fail = 0;

        void Check(string name, bool ok, string detail = "")
        {
            if (ok) { pass++; log.AppendLine($"  PASS  {name}   {detail}"); }
            else { fail++; log.AppendLine($"  FAIL  {name}   {detail}"); }
        }

        // 用一定存在的系统目录，避免测试依赖仓库路径
        string[] dirs =
        {
            Environment.SystemDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments),
        };
        dirs = dirs.Where(Directory.Exists).Distinct().ToArray();

        log.AppendLine("== 1. 清空 + 重新加入 ==");
        _service.Clear();
        Render();
        Check("清空后无条目", _service.Items.Count == 0);

        foreach (string d in dirs) _service.Add(d);
        Check("加入全部目录", _service.Items.Count == dirs.Length, $"{_service.Items.Count}/{dirs.Length}");

        log.AppendLine("== 2. 首次结算 ==");
        SettleOutcome first = _service.Settle(TimeSpan.Zero);
        Render();
        var originalGeometry = _views.Values.Select(v => v.Shape.Data).ToArray();
        Render();
        Check("静止的气泡复用轮廓", originalGeometry.All(g => g is { IsFrozen: true }) &&
            originalGeometry.SequenceEqual(_views.Values.Select(v => v.Shape.Data)));
        Check("静止时没有挂起的拖动帧或回放计时器", !_dragFramePending && !_replayTimer.IsEnabled);
        Check("气泡仅底色为八成不透明，图标和文字保持清晰", _views.Values.All(v =>
            v.Shape.Fill is SolidColorBrush { Color.A: 204 } && v.Icon.Opacity == 1 && v.Label.Opacity == 1));
        Check("名称使用系统图标标题字体", _views.Values.All(v =>
            v.Label.FontFamily.Equals(System.Windows.SystemFonts.IconFontFamily) &&
            v.Label.FontWeight == System.Windows.SystemFonts.IconFontWeight &&
            v.Label.FontStyle == System.Windows.SystemFonts.IconFontStyle));
        Check("通用图标取自 Windows Shell", ShellIcon.Placeholder is System.Windows.Media.Imaging.BitmapSource);
        var snap = await ShellIcon.CaptureAsync(dirs[0]);
        var snapItem = _service.Items.First();
        var snapView = _views[snapItem];
        snapItem.IconPng = snap;
        Render();
        Check("后台捕获的 PNG 在轮廓未变化时也更新", snap is not null &&
            snapView.Icon.Source is System.Windows.Media.Imaging.BitmapSource { IsFrozen: true } &&
            snapView.Icon.Source != ShellIcon.Placeholder);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<BridgeItem>(System.Text.Json.JsonSerializer.Serialize(snapItem))!;
        loaded.Path = @"Z:\Missing\renamed";
        loaded.Missing = true;
        var reloaded = new BubbleView(loaded);
        Check("保存后改名或离线仍使用原快照", loaded.IconPng == snap && reloaded.Icon.Source != ShellIcon.Placeholder &&
            reloaded.Icon.Source.Width == snapView.Icon.Source.Width);
        Check("损坏快照回退到通用图标", new BubbleView(new BridgeItem { IconPng = "bad/png!" }).Icon.Source == ShellIcon.Placeholder);
        var outlined = new BubbleAppearance(0x243552, 40, BubbleStyle.Outline, LabelTone.Auto);
        snapView.ApplyStyle(outlined);
        Check("改变底色和透明度不改变图标与文字透明度", snapView.Shape.Fill is SolidColorBrush { Color.A: 102, Color.R: 36 } &&
            snapView.Shape.Stroke != null && snapView.Label.Foreground is SolidColorBrush { Color.R: > 240 } &&
            snapView.Icon.Opacity == 1 && snapView.Label.Opacity == 1);
        var snapshotSource = snapView.Icon.Source;
        snapView.SetSourceGhost(true);
        var ghostDisc = (System.Windows.Shapes.Ellipse)BuildGhost(snapView).Children[0];
        snapView.SetSourceGhost(false);
        Check("拖动副本和松手还原保留自定义颜色与描边", ghostDisc.Fill is SolidColorBrush ghostBrush &&
            ghostBrush.Color == snapView.BaseColor && ghostDisc.Stroke == snapView.Shape.Stroke && snapView.Shape.StrokeThickness == 1);
        snapView.ApplyStyle(BubbleAppearance.Default);
        Check("切换样式不重新解码快照", ReferenceEquals(snapView.Icon.Source, snapshotSource) && snapView.Shape.Stroke == null);
        Check("全部走落位", first.PlacementCount == dirs.Length, $"落位 {first.PlacementCount}");
        Check("无重叠", first.MaxOverlap < 0.5, $"互吞 {first.MaxOverlap:F2}px");

        var xs = _service.Items.Select(i => i.X ?? 0).ToArray();
        var ys = _service.Items.Select(i => i.Y ?? 0).ToArray();
        var rs = _service.Items.Select(i => i.Radius).ToArray();
        Check("全部在合法域内", LayoutSolver.AllLegal(xs, ys, rs, _frame));

        log.AppendLine("== 3. 拒绝规则 ==");
        Check("重复路径被拒", _service.CanAdd(dirs[0]) == AddRejection.Duplicate);
        Check("不存在的路径被拒",
              _service.CanAdd(@"Z:\definitely\not\here") == AddRejection.NotFound);

        log.AppendLine("== 4. 幂等（连续两次结算不该挪动） ==");
        var before = _service.Items.Select(i => (i.X, i.Y)).ToArray();
        SettleOutcome second = _service.Settle(TimeSpan.Zero);
        double drift = 0;
        for (int i = 0; i < _service.Items.Count; i++)
        {
            BridgeItem it = _service.Items[i];
            drift = Math.Max(drift, new Vec2(it.X ?? 0, it.Y ?? 0)
                                        .DistanceTo(new Vec2(before[i].X ?? 0, before[i].Y ?? 0)));
        }
        Check("二次结算位移 < 1px", drift < 1.0, $"{drift:F2}px");

        log.AppendLine("== 5. 拖动：把最大那颗拖到扇区中部 ==");
        BridgeItem biggest = _service.Items.OrderByDescending(i => i.Radius).First();
        var startPos = new Vec2(biggest.X ?? 0, biggest.Y ?? 0);
        ApplyDrop(biggest, new Vec2(_frame.Rf * 0.45, _frame.Rf * 0.45));
        var afterDrop = new Vec2(biggest.X ?? 0, biggest.Y ?? 0);
        Check("被拖那颗挪了位置", startPos.DistanceTo(afterDrop) > 5,
              $"{startPos} → {afterDrop}");

        xs = _service.Items.Select(i => i.X ?? 0).ToArray();
        ys = _service.Items.Select(i => i.Y ?? 0).ToArray();
        rs = _service.Items.Select(i => i.Radius).ToArray();
        Check("松手后无重叠", LayoutSolver.MaxOverlap(xs, ys, rs) < 0.5,
              $"{LayoutSolver.MaxOverlap(xs, ys, rs):F2}px");
        Check("松手后仍在合法域", LayoutSolver.AllLegal(xs, ys, rs, _frame));

        log.AppendLine("== 6. 内部落位时球心越界，夹回扇区 ==");
        int countBeforeOut = _service.Items.Count;
        ApplyDrop(biggest, new Vec2(_frame.Rf * 3, _frame.Rf * 3));
        Check("落位时球心越界不删条目", _service.Items.Count == countBeforeOut);
        Check("被夹回弧内",
              _frame.IsLegal(Pose.Of(biggest).Center, biggest.Radius),
              $"len={new Vec2(biggest.X ?? 0, biggest.Y ?? 0).Length:F1} r={biggest.Radius:F1}");

        log.AppendLine("== 7. 双击长大 ==");
        double rBefore = biggest.Radius;
        bool grew = _service.GrowOnOpen(biggest);
        Check("双击 +GrowPerOpen", grew && Math.Abs(biggest.Radius - (rBefore + _settings.GrowPerOpen)) < 0.01,
              $"{rBefore:F1} → {biggest.Radius:F1}");

        log.AppendLine("== 8. 删除一颗 ==");
        int n0 = _service.Items.Count;
        BridgeItem victim = _service.Items[0];
        _service.Remove(victim);
        SyncViews();
        Render();
        Check("条目数 -1", _service.Items.Count == n0 - 1);
        Check("视图同步移除", !_views.ContainsKey(victim));

        log.AppendLine("== 9. 整理排列 ==");
        SettleOutcome tidy = _service.Tidy();
        Render();
        xs = _service.Items.Select(i => i.X ?? 0).ToArray();
        ys = _service.Items.Select(i => i.Y ?? 0).ToArray();
        rs = _service.Items.Select(i => i.Radius).ToArray();
        Check("整理后无重叠", LayoutSolver.MaxOverlap(xs, ys, rs) < 0.5,
              $"{LayoutSolver.MaxOverlap(xs, ys, rs):F2}px");
        Check("整理后全在合法域", LayoutSolver.AllLegal(xs, ys, rs, _frame));

        // ρ 只在"半径确实有差异"时才说明问题：这里的泡全是 InitialRadius（37），
        // 大小一样就无所谓分层。分层本身由 Core 的 PlacementTests 用真实半径档验（ρ=1.0）。
        double rSpread = rs.Max() - rs.Min();
        if (rSpread > 8)
        {
            double rho = LayoutMetrics.LayeringRho(xs, ys, rs);
            Check("分层系数 ρ > 0.5", rho > 0.5, $"ρ={rho:F3}（半径跨度 {rSpread:F1}）");
        }
        else
        {
            log.AppendLine($"  SKIP  分层系数（半径跨度只有 {rSpread:F1}，大小一样谈不上分层）");
        }

        log.AppendLine("== 10. 老化 6 小时 ==");
        double maxR0 = _service.Items.Max(i => i.Radius);
        SettleOutcome aged = _service.Settle(TimeSpan.FromHours(6));
        Render();
        double maxR1 = _service.Items.Count > 0 ? _service.Items.Max(i => i.Radius) : 0;
        double expected = _settings.ShrinkPerHour * 6;
        Check("半径按 ShrinkPerHour 缩短",
              Math.Abs((maxR0 - maxR1) - expected) < 0.05,
              $"{maxR0:F1} → {maxR1:F1}（预期缩 {expected:F2}）");
        Check("没被清空（6 小时远不到 5 天寿命）", _service.Items.Count > 0, $"剩 {_service.Items.Count} 颗");

        log.AppendLine("== 11. 容量 / 上限 ==");
        // 用真实存在的子目录凑数，才能真正撞到闸门（不存在的路径会先被判 NotFound）
        var extra = new List<string>();
        try
        {
            extra.AddRange(Directory.GetDirectories(dirs[0]).Take(40));
        }
        catch (Exception ex)
        {
            log.AppendLine($"  (枚举 {dirs[0]} 失败：{ex.Message})");
        }

        int added = 0;
        foreach (string d in extra)
        {
            if (_service.Add(d).Ok) added++;
        }
        Check("上限挡住超量添加", _service.Items.Count <= _settings.MaxItems,
              $"{_service.Items.Count}/{_settings.MaxItems}（本次加 {added}）");
        Check("确实加进去过（闸门是后来关上的）", added > 0 || _service.Items.Count >= _settings.MaxItems,
              $"本次加 {added}");

        log.AppendLine("== 12. Shell 改名跟随 ==");
        BridgeItem renameMe = _service.Items[0];
        string oldPath = renameMe.Path;
        string? newPath = dirs.FirstOrDefault(d =>
            !string.Equals(BridgeService.NormalizePath(d), BridgeService.NormalizePath(oldPath),
                           StringComparison.OrdinalIgnoreCase));

        if (newPath is null)
        {
            log.AppendLine("  SKIP  改名跟随（找不到第二个可用目录）");
        }
        else
        {
            string oldLabel = _views.TryGetValue(renameMe, out BubbleView? v0) ? v0!.Label.Text : "";
            bool renamed = _service.RenamePath(oldPath, newPath);
            Render();
            BubbleView view = _views[renameMe];
            string expectName = System.IO.Path.GetFileName(newPath.TrimEnd('\\', '/'));
            Check("路径改写成功", renamed && _service.FindByPath(newPath) is not null, renameMe.Path);

            // Label.Text 是 «按可用宽度截断» 的结果，小泡上本来就留空 ——
            // 所以这里验的是它的来源 DisplayName 换了没有，而不是那段可能为空的文本。
            Check("DisplayName 换成新名", view.Item.DisplayName == expectName,
                  $"\"{expectName}\" / label=\"{(view.Label.Text.Length == 0 ? oldLabel : view.Label.Text)}\"");
            Check("视图还挂在这颗泡上（没被重建掉）", view.Item == renameMe);
        }

        log.AppendLine("== 13. 删除感知（标灰，不删） ==");
        int countBeforeMissing = _service.Items.Count;
        _service.MarkMissing(renameMe.Path);
        Render();
        Check("条目还在（只标失效）",
              _service.Items.Count == countBeforeMissing && renameMe.Missing,
              $"剩 {_service.Items.Count} 颗，Missing={renameMe.Missing}");
        Check("视觉淡下去（不是删掉）",
              _views[renameMe].Shape.Opacity < 0.6, $"opacity={_views[renameMe].Shape.Opacity:F2}");

        log.AppendLine("== 13b. Revalidate 自愈（按磁盘实况校对） ==");
        int fixedCount = _service.Revalidate();
        Check("路径其实还在 → 失效标记被清掉",
              fixedCount >= 1 && !renameMe.Missing, $"清了 {fixedCount} 条");
        Render();
        Check("视觉恢复不透明", _views[renameMe].Shape.Opacity > 0.9,
              $"opacity={_views[renameMe].Shape.Opacity:F2}");

        log.AppendLine("== 14. 目录监控 ==");
        bool watchOk = false;
        string watchDetail = "";
        try
        {
            using var probe = new Services.PathWatcher(_service);
            probe.Sync();
            watchOk = probe.ParentCount > 0;
            watchDetail = $"盯住 {probe.ParentCount} 个父目录";
        }
        catch (Exception ex)
        {
            watchDetail = ex.Message;
        }
        Check("PathWatcher 建监控成功", watchOk, watchDetail);

        log.AppendLine("== 15. 按指针越弧拖出 ==");
        var exportProbe = new Core.Interaction.DragGesture(new(50, 40), new(30,30), KillRadius, CornerLocal);
        Vec2 onArc = new Vec2(1, 1).WithLength(_frame.Rf);
        exportProbe.Move(onArc);
        Check("指针在弧上保持内部拖动", !exportProbe.ShouldExport(_frame));
        exportProbe.Move(onArc.WithLength(_frame.Rf + .1));
        Check("指针在矩形内刚过弧线就拖出", exportProbe.Pointer.X < _frame.Rf &&
              exportProbe.Pointer.Y < _frame.Rf && exportProbe.ShouldExport(_frame));
        exportProbe.Move(new(_frame.Rf + 1, 0));
        Check("指针沿边越弧也拖出", exportProbe.ShouldExport(_frame));

        log.AppendLine("== 托盘菜单 ==");
        {
            bool filled = true;
            var clicks = new List<string>();
            using var menu = new Services.TrayMenu(() => clicks.Add("tidy"), () => clicks.Add("settings"),
                () => clicks.Add("toggle"), () => clicks.Add("exit"), () => clicks.Add("preview"),
                () => clicks.Add("pause"), () => clicks.Add("clear"), () => clicks.Add("data"), () => filled);
            var top = menu.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().ToList();
            var more = menu.More.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().ToList();
            Check("常用操作在首层，清空入口收进更多", top.Count == 6 && top[0].Text == "设置…" &&
                top[4].DropDown == menu.More && more[^1].Text == "清空快捷入口…");
            menu.SetPaused(true);
            menu.SetVisibleState(false);
            Check("托盘动作反映隐藏和暂停状态", top[1].Text == "显示气泡" && top[2].Text == "恢复老化");
            menu.SetPaused(false);
            menu.SetVisibleState(true);
            Check("恢复后显示隐藏和暂停动作", top[1].Text == "隐藏气泡" && top[2].Text == "暂停老化");
            foreach (var command in top.Where(i => !i.HasDropDownItems).Concat(more))
                command.PerformClick();
            Check("托盘每项只调用对应操作一次", string.Join(",", clicks) == "settings,toggle,pause,tidy,exit,preview,data,clear");
            filled = false;
            menu.RefreshState();
            Check("空库禁用整理和清空", !top[3].Enabled && !more[^1].Enabled && more[0].Enabled);
        }

        log.AppendLine("== 16. 设置窗口能构造 ==");
        try
        {
            var panel = new SettingsWindow(_settings, _service);
            try
            {
                Check("设置草稿与在用设置隔离", !ReferenceEquals(panel.Result, _settings));
                await panel.CheckPreviewAsync(Check);
            }
            finally { panel.Close(); }
        }
        catch (Exception ex)
        {
            Check("设置与预览检查", false, ex.ToString());
        }

        log.AppendLine("== 17. 开机自启（只读，不写注册表） ==");
        log.AppendLine($"  INFO  当前状态：{(Services.AutoStart.IsEnabled ? "已开" : "未开")}");

        log.AppendLine("== 18. 拖入落点：泡长在松手的地方 ==");
        _service.Clear();
        SyncViews();

        var dropPoint = new Vec2(_frame.Rf * 0.45, _frame.Rf * 0.45);
        List<AddResult> dropped = _service.AddMany(dirs.Take(3), dropPoint);
        Check("带落点加入成功", dropped.Count(r => r.Ok) == Math.Min(3, dirs.Length),
              $"{dropped.Count(r => r.Ok)} 颗");

        if (dropped.Count > 0 && dropped[0].Item is { } firstDropped)
        {
            _service.Settle(TimeSpan.Zero);      // away=0：只分离，不搬家
            Render();

            Vec2 want = _frame.ClampInto(dropPoint, firstDropped.Radius);
            var got = new Vec2(firstDropped.X ?? 0, firstDropped.Y ?? 0);
            double off = got.DistanceTo(want);
            Check("第一颗停在松手点（不被落位器搬走）", off < 1.0, $"偏离 {off:F2}px，want={want} got={got}");
            Check("结算后没被挪成无锚点", _service.Items.All(i => i.HasAnchor));
        }

        log.AppendLine("== 19. 拖入提示是扇形，不是方形 ==");
        if (_dropGlow.Data is { } glow)
        {
            double rf = _frame.Rf + Inset;
            var edge = ToWindow(CornerLocal + new Vec2(2,2));
            Check("视觉留白仍能接收外部拖入", InFanQuarter(edge, _frame.Rf) && glow.FillContains(new Point(edge.X, edge.Y)));
            var gesture = new Core.Interaction.DragGesture(new(50, 50), new(50, 50), KillRadius, CornerLocal);
            gesture.Move(ToLocal(edge));
            Check("移除靶仍在工作区角落", gesture.Remove);

            // 方形角落里那个点（距角心 > Rf）必须在扇形之外 —— 方形底板会含住它
            var cornerPt = ToWindow(new Vec2(rf * 0.74, rf * 0.74));
            var midPt = ToWindow(new Vec2(rf * 0.30, rf * 0.30));

            Check("方形角落不在提示区内",
                  !glow.FillContains(new Point(cornerPt.X, cornerPt.Y)),
                  $"局部 ({rf * 0.74:F0},{rf * 0.74:F0}) 距角心 {rf * 0.74 * Math.Sqrt(2):F0} > Rf {rf:F0}");
            Check("扇区中部在提示区内", glow.FillContains(new Point(midPt.X, midPt.Y)));
            Check("提示区包含内侧留白",
                  Math.Abs(glow.Bounds.Width - rf) < 1.5 && Math.Abs(glow.Bounds.Height - rf) < 1.5,
                  $"{glow.Bounds.Width:F1}×{glow.Bounds.Height:F1}（Rf={rf:F1}）");
        }
        else
        {
            Check("提示几何已生成", false, "_dropGlow.Data 为空");
        }

        log.AppendLine("== 20. 拖出弧线搬走 → 泡消失（不是变灰） ==");
        string tmpRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dbsmoke-" + Guid.NewGuid().ToString("N"));
        try
        {
            System.IO.Directory.CreateDirectory(tmpRoot);
            string victimPath = System.IO.Path.Combine(tmpRoot, "victim");
            System.IO.Directory.CreateDirectory(victimPath);
            var scratch = Directory.CreateDirectory(Path.Combine(tmpRoot,"桌面测试")).FullName;
            var target = Directory.CreateDirectory(Path.Combine(tmpRoot,"示例 目录")).FullName;
            File.WriteAllText(Path.Combine(target,"保留.txt"),"原文件");
            var link = FolderShortcut.Create(target,scratch);
            var link2 = FolderShortcut.Create(target,scratch);
            Check("同名桌面快捷方式互不覆盖且均指回原目录", link != link2 &&
                string.Equals(FolderShortcut.ReadTarget(link),target,StringComparison.OrdinalIgnoreCase) &&
                string.Equals(FolderShortcut.ReadTarget(link2),target,StringComparison.OrdinalIgnoreCase));
            Check("目标目录只生成快捷方式且原文件不动",
                Directory.GetFileSystemEntries(scratch).Length == 2 && Directory.GetFiles(scratch,"*.lnk").Length == 2 &&
                File.ReadAllText(Path.Combine(target,"保留.txt")) == "原文件");

            // 容量闸门可能挡住（这时簇里有几颗），挡了就换一颗已存在的条目来验
            AddResult v = _service.Add(victimPath, new Vec2(_frame.Rf * 0.2, _frame.Rf * 0.7));
            if (!v.Ok)
            {
                log.AppendLine($"  SKIP  搬走消失（加不进去：{v.Reason}）");
            }
            else
            {
                BridgeItem gone = v.Item!;
                System.IO.Directory.Delete(victimPath);          // 模拟被搬走：父目录还在、目标没了

                DisappearAction action = _service.HandleDisappeared(victimPath);
                SyncViews();
                Render();

                Check("判定为「删掉」而不是「变灰」", action == DisappearAction.Removed, action.ToString());
                Check("条目已从模型里移除", _service.FindByPath(victimPath) is null);
                Check("视图跟着消失", !_views.ContainsKey(gone));
            }
        }
        catch (Exception ex)
        {
            Check("搬走消失（跑通了）", false, ex.Message);
        }
        finally
        {
            try { if (System.IO.Directory.Exists(tmpRoot)) System.IO.Directory.Delete(tmpRoot, true); }
            catch (System.IO.IOException) { }
        }

        log.AppendLine("== 21. v2.0 实验参数 ==");

        // 出生半径跟设置走
        _service.Clear();
        SyncViews();
        AddResult fresh = _service.Add(dirs[0], new Vec2(_frame.Rf * 0.4, _frame.Rf * 0.4));
        SyncViews();        // 新泡要进视图集合，后面验悬停提示才有东西可挂
        Check("新泡半径 = 设置推导值",
              fresh.Ok && Math.Abs(fresh.Item!.Radius - _settings.NewBubbleRadius) < 0.01,
              $"{fresh.Item?.Radius:F1} vs {_settings.NewBubbleRadius:F1} DIP");

        // 删除靶按倍率变大
        double killNow = KillRadius;
        double killBase = GeometryMath.KillRadius(_settings.BubbleRadiusMin, _settings.WallPress);
        Check("删除靶比基准大（默认 1.8 倍）", killNow > killBase * 1.5,
              $"{killNow:F1} vs 基准 {killBase:F1} DIP（倍率 {_settings.KillRadiusScale:F2}）");

        // 拖动夹取：方形角落里的点必须被拉回弧内
        var cornerProbe = new Vec2(_frame.Rf * 0.9, _frame.Rf * 0.9);
        double rProbe = 30;
        Vec2 clamped = ClampGhost(ToWindow(cornerProbe), rProbe, inKillZone: false);
        Vec2 backLocal = ToLocal(clamped);
        Check("拖动本体被夹进扇形（方形角落拉回弧内）",
              _frame.IsLegal(backLocal, rProbe),
              $"原距角心 {cornerProbe.Length:F1} → {backLocal.Length:F1}（r={rProbe}，Rf={_frame.Rf:F1}）");

        Vec2 killed = ClampGhost(ToWindow(cornerProbe), rProbe, inKillZone: true);
        Check("删除靶内不夹（泡能贴进角里）", Math.Abs(killed.X - ToWindow(cornerProbe).X) < 0.01);

        // 扇形边界线
        if (_fanOutline.Data is { } outline)
        {
            Check("拖动边界线是扇形（外接框 Rf×Rf）",
                  Math.Abs(outline.Bounds.Width - _frame.Rf) < 1.5 &&
                  Math.Abs(outline.Bounds.Height - _frame.Rf) < 1.5,
                  $"{outline.Bounds.Width:F1}×{outline.Bounds.Height:F1}（Rf={_frame.Rf:F1}）");
        }
        else
        {
            Check("拖动边界线已生成", false, "_fanOutline.Data 为空");
        }

        // 悬停全名：判据只有一条 —— 光标在不在那颗泡的胞里。
        // 亮起来、出提示、收提示全用它，所以「触发范围 = 消失范围」（组长指出的正是这一点）。
        // 系统的 ToolTipService 在本窗口靠不住：提示一弹出来，WPF 的悬停状态就冻在那颗泡上
        // 不再更新（`--proptest` 实测：窗口还在收 WM_MOUSEMOVE、无捕获，而它自己的视觉命中测试
        // 在空白处明明返回 Rectangle），服务等不到"移开"信号，提示就钉在屏幕上。
        Render();

        BubbleView? tipProbe = _views.Count > 0 ? _views.Values.First() : null;
        if (tipProbe?.Polygon is not { Count: >= 3 } probePoly)
        {
            Check("悬停提示可测（需要一颗画出来的泡）", false, "没有带几何的泡");
        }
        else
        {
            double cx = 0, cy = 0;
            foreach (Vec2 v in probePoly) { cx += v.X; cy += v.Y; }
            cx /= probePoly.Count;
            cy /= probePoly.Count;

            // ① 同一个判据：胞内 → 这颗；挪开 200px → 没有
            Check("悬停判据：胞内算在这颗泡上",
                  ReferenceEquals(HitBubbleAt(new Vec2(cx, cy)), tipProbe),
                  $"质心 ({cx:F0},{cy:F0})");

            Check("悬停判据：移开 200px 就不算",
                  HitBubbleAt(new Vec2(cx + 200, cy + 200)) is null,
                  $"({cx + 200:F0},{cy + 200:F0})");

            // ② 提示内容是完整路径（旧版口径），并且真的是系统 ToolTip 控件
            ClusterWindow.ProbeFreezeHover = true;   // 手动开关提示：别让轮询同时插手
            ProbeOpenTip(tipProbe);
            Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.SystemIdle);

            var tip = OpenTip;
            Check("悬停提示内容是完整路径",
                  tip?.Content is string tipText && tipText == tipProbe.Item.Path,
                  tip?.Content as string ?? "（没弹出来）");

            if (tip is null)
            {
                Check("悬停提示真的弹得出来", false, "OpenTip 为空");
                Check("提示窗在 Z 序上位于本窗口之上", false, "没弹出来");
            }
            else
            {
                // Popup 是独立窗口，不在主窗口的 HWND 里：
                // 先看模板里的 PART_Popup，摸不到就沿视觉树往上走到根再取 PresentationSource。
                IntPtr tipHwnd = IntPtr.Zero;
                if (tip.Template?.FindName("PART_Popup", tip) is System.Windows.Controls.Primitives.Popup { Child: { } child } &&
                    System.Windows.PresentationSource.FromVisual(child) is System.Windows.Interop.HwndSource direct)
                {
                    tipHwnd = direct.Handle;
                }
                else
                {
                    System.Windows.DependencyObject? node = tip;
                    while (node is not null && tipHwnd == IntPtr.Zero)
                    {
                        if (System.Windows.PresentationSource.FromVisual(node as Visual) is System.Windows.Interop.HwndSource src)
                            tipHwnd = src.Handle;
                        node = VisualTreeHelper.GetParent(node);
                    }
                }

                bool shown = false;
                bool onTop = false;
                int tw = 0, th = 0;
                string zNote = "没摸到窗口";

                if (tipHwnd != IntPtr.Zero && NativeMethods.GetWindowRect(tipHwnd, out NativeMethods.RECT rect))
                {
                    tw = rect.Width;
                    th = rect.Height;
                    shown = tw > 0 && th > 0 && NativeMethods.IsWindowVisible(tipHwnd);

                    // 比 Z 序，不用 WindowFromPoint：WPF 的提示窗带 WS_EX_TRANSPARENT
                    // （故意的，鼠标要穿透过去继续操作下面），WindowFromPoint 会直接跳过它，
                    // 拿它判断"被谁盖住"必然假阳性。
                    int tipZ = -1, selfZ = -1, index = 0;
                    for (IntPtr w = NativeMethods.GetTopWindow(IntPtr.Zero);
                         w != IntPtr.Zero;
                         w = NativeMethods.GetWindow(w, NativeMethods.GW_HWNDNEXT), index++)
                    {
                        if (w == tipHwnd) tipZ = index;
                        if (w == _hwnd) selfZ = index;
                    }

                    onTop = tipZ >= 0 && (selfZ < 0 || tipZ < selfZ);
                    zNote = $"提示窗 Z={tipZ} / 本窗口 Z={selfZ}";
                }

                Check("悬停提示真的弹得出来", shown, $"提示窗 {tw}×{th}px，hwnd=0x{tipHwnd:X}");
                Check("提示窗在 Z 序上位于本窗口之上", onTop, zNote);

                ProbeCloseTip();
                ClusterWindow.ProbeFreezeHover = false;
                Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.SystemIdle);

                Check("收掉之后提示真的关了",
                      OpenTip is null,
                      OpenTip is null ? "已收起" : "还开着");
            }
        }

        // 命中测试：不在泡上（扇形里的空白 + 方窗口多出来的四角）一律让路，
        // 资源管理器的点选 / 框选 / 右键照常。划过时掉鼠标消息没关系 ——
        // 悬停的开关由 GetCursorPos 轮询判，不看消息流（见 FR-24）。
        Check("命中测试：空白处让路给资源管理器（点选 / 框选）",
              ClusterWindow.ShouldPassThrough(onBubble: false));

        Check("命中测试：泡上永不让路（要能点、能拖）",
              !ClusterWindow.ShouldPassThrough(onBubble: true));

        // 缝宽跟设置走
        double gapBefore = _settings.GapHalf;
        _settings.GapHalf = 3;
        Render();
        Check("缝宽跟设置联动", _views.Count > 0 && _views.Values.All(v => v.GapHalf == 3));
        Check("气泡使用纯色且没有滤镜", _views.Values.All(v => v.Shape.Fill is SolidColorBrush &&
            v.Shape.Effect is null));
        _settings.GapHalf = gapBefore;
        Render();

        // 时间加速：默认关
        Check("时间加速默认 ×1（真实时间）", Math.Abs(_settings.TimeWarp - 1) < 1e-9);

        log.AppendLine();
        log.AppendLine("== 22. 生产绘制器与拖放接收面 ==");
        StopReplay();
        var sample = _service.Items.Single();
        var source = new System.Windows.DataObject(System.Windows.DataFormats.FileDrop, new[] { dirs[0], Environment.ProcessPath! });
        Check("混合载荷只返回文件夹", ReadFolders(source)?.SequenceEqual(new[] { dirs[0] }) == true);
        Check("文本载荷不截留", ReadFolders(new System.Windows.DataObject("text")) is { Length: 0 });
        Check("普通文件不截留", ReadFolders(new System.Windows.DataObject(System.Windows.DataFormats.FileDrop,
            new[] { Environment.ProcessPath! })) is { Length: 0 });
        Vec2 open = ToWindow(new Vec2(60, 60));
        var blank = new System.Windows.Point(open.X, open.Y);
        UpdateDropSurface(true);
        UpdateLayout();
        Check("拖入时空白处有实际可命中的接收面", _dropSurface.AllowDrop && ReferenceEquals(InputHitTest(blank), _dropSurface));
        UpdateDropSurface(false);
        UpdateLayout();
        Check("松手后接收面撤除", !ReferenceEquals(InputHitTest(blank), _dropSurface));
        UpdateDropSurface(true);
        _input.Fire(Core.Interaction.InteractionEvent.ExternalDragEnterFolder);
        UpdateDropSurface(false);
        Check("松键后为尚未送达的 Drop 保留接收面", Busy && _dropSurface.Visibility == System.Windows.Visibility.Visible);
        UpdateDropSurface(false);
        UpdateDropSurface(false);
        Check("取消拖入时漏掉 Leave 仍能退出等待状态", !Busy && _dropSurface.Visibility == System.Windows.Visibility.Collapsed);
        PassThrough(true);
        Check("非文件夹让路样式已设置", (NativeMethods.GetExStyle(_hwnd) & NativeMethods.WS_EX_TRANSPARENT) != 0);
        PassThrough(false);
        Check("让路样式可以撤回", (NativeMethods.GetExStyle(_hwnd) & NativeMethods.WS_EX_TRANSPARENT) == 0);

        {
            const System.Windows.DragDropEffects all = System.Windows.DragDropEffects.Copy |
                System.Windows.DragDropEffects.Move | System.Windows.DragDropEffects.Link;
            var desktop = new DesktopDropSource(true);
            var normal = new DesktopDropSource(false);
            var ptr = Marshal.GetComInterfaceForObject(desktop,typeof(IDropSource));
            try
            {
                var iid = typeof(IDropSourceNotify).GUID;
                int hr = Marshal.QueryInterface(ptr,ref iid,out IntPtr notify);
                Check("OLE 可获取拖放源和目标通知接口", hr == 0 && notify != IntPtr.Zero);
                if (notify != IntPtr.Zero) Marshal.Release(notify);
            }
            finally { Marshal.Release(ptr); }
            Check("系统桌面与资源管理器窗口分开判断", DesktopDropSource.DesktopClass("Progman") &&
                DesktopDropSource.DesktopClass("WorkerW") && !DesktopDropSource.DesktopClass("CabinetWClass"));
            Check("仅桌面限制为快捷方式", desktop.Allowed(all) == System.Windows.DragDropEffects.Link &&
                normal.Allowed(all) == all);
            Check("按住鼠标跨进和离开桌面都切换拖放模式", normal.Decide(false,1,true,false)==DesktopDropSource.Cancel &&
                normal.SwitchMode && desktop.Decide(false,1,false,true)==DesktopDropSource.Cancel && desktop.SwitchMode);
            var nativeLink = new DesktopDropSource(true);
            nativeLink.GiveFeedback((uint)System.Windows.DragDropEffects.Link);
            Check("桌面正常松手允许系统创建链接", nativeLink.Decide(false,0,true,true)==DesktopDropSource.Drop);
            var toFolder = new DesktopDropSource(false);
            Check("普通目录继续交给系统", toFolder.Decide(false,0,false,false)==DesktopDropSource.Drop);
            foreach (uint key in new uint[] {0,4,8,12})
            {
                var fast = new DesktopDropSource(false);
                var shortcut = new DesktopDropSource(true);
                shortcut.GiveFeedback(2);
                Check("快速松手或修饰键不向桌面提交移动复制 " + key,
                    fast.Decide(false,key,true,false)==DesktopDropSource.Cancel && fast.ShortcutOnRelease &&
                    shortcut.Decide(false,key,true,true)==DesktopDropSource.Cancel && shortcut.ShortcutOnRelease);
            }
            var notified = new DesktopDropSource(false);
            Check("拖影遮挡时桌面目标仍禁止移动", notified.Decide(false,0,null,true)==DesktopDropSource.Cancel &&
                notified.ShortcutOnRelease);
            var unknown = new DesktopDropSource(false);
            Check("无法确定目标时取消拖放", unknown.Decide(false,0,null,false)==DesktopDropSource.Cancel &&
                !unknown.ShortcutOnRelease);
            var cancel = new DesktopDropSource(true);
            Check("按 Esc 不创建快捷方式", cancel.Decide(true,0,true,true)==DesktopDropSource.Cancel &&
                !cancel.ShortcutOnRelease && !cancel.SwitchMode);
        }

        // 检查实际 Shell 数据对象和原生拖影，避免在无人按住鼠标时进入 OLE 的模态循环。
        var payload = ShellFolderDrag.CreateData(sample.Path);
        try
        {
            var probe = new ShellProbe(payload);
            string single = probe.SinglePath();
            Check("Shell 目录对象仅包含选中目录", string.Equals(single, sample.Path, StringComparison.OrdinalIgnoreCase),
                $"{single} / {sample.Path}");
            var bitmap = ShellIcon.Decode(snap);
            Check("Shell 接受文件夹拖影", bitmap != null && ShellFolderDrag.AttachImage(payload, bitmap, 1.5));
            Check("系统拖影带有图像数据", probe.HasImage());
        }
        finally { Marshal.ReleaseComObject(payload); }

        // 只替换系统拖放调用，检查真实窗口的穿透、数据和取消后的恢复。
        var poseBeforeCancel = Pose.Of(sample);
        _input.Fire(InteractionEvent.PointerDownOnBubble);
        _input.Fire(InteractionEvent.PointerMovedBeyondThreshold);
        _input.Fire(InteractionEvent.DraggedBeyondArc);
        bool handedOff = false;
        ExportFolder(sample, (_, data, effects) =>
        {
            UpdateDropSurface(true);
            handedOff = data == sample &&
                effects.HasFlag(System.Windows.DragDropEffects.Move | System.Windows.DragDropEffects.Copy);
            Check("系统拖放期间矩形窗口持续穿透", IsDragging && !AllowDrop &&
                _dropSurface.Visibility == System.Windows.Visibility.Collapsed &&
                (NativeMethods.GetExStyle(_hwnd) & NativeMethods.WS_EX_TRANSPARENT) != 0);
            return System.Windows.DragDropEffects.None;
        });
        Check("交给系统的载荷仅含所选文件夹", handedOff);
        Check("取消系统拖放后恢复交互且保留原位", !Busy && AllowDrop &&
            (NativeMethods.GetExStyle(_hwnd) & NativeMethods.WS_EX_TRANSPARENT) == 0 &&
            _service.Items.Contains(sample) && Pose.Of(sample) == poseBeforeCancel);

        var shakeDrag = new HeldBubble(_views[sample], new DragGesture(new(96,100),new(96,100),KillRadius),
            new ContactPreview(_service.Items, sample, _frame, Pose.Of));
        _drag = shakeDrag;
        _input.Fire(InteractionEvent.PointerDownOnBubble);
        _input.Fire(InteractionEvent.PointerMovedBeyondThreshold);
        StartDragVisuals(shakeDrag);
        Check("拖动时一定显示扇形边界", _fanOutline.Visibility == System.Windows.Visibility.Visible);
        for (int k = 0; k < 8; k++)
        {
            shakeDrag.Gesture.Move(new(100 + k%2 * 24, 100));
            DetectShake(shakeDrag, k * 140);
            PaintDragAt(k * 140, false);
        }
        var shakenRadius = sample.Radius;
        Check("小幅折返实时缩小", shakenRadius < poseBeforeCancel.Radius && shakeDrag.Boost.Changed);
        PaintDragAt(1300, true);
        Check("停止摇晃不再消耗寿命或挂起渲染", !_dragFramePending && sample.Radius == shakenRadius);
        CancelDrag();
        Check("取消拖动仍保留已快进的寿命", sample.Radius == shakenRadius && _service.Items.Contains(sample)
            && _fanOutline.Visibility == System.Windows.Visibility.Collapsed);
        StopReplay();
        Render();

        // 半径缩到底时，手中的气泡和远离角落的邻居都不能消失。
        var fading = new BridgeItem { Path = dirs[1], DisplayName = "小气泡",
            Radius = _settings.BubbleRadiusMin + .03, X = 42, Y = 40 };
        _service.ReplaceAll([sample, fading]);
        Render();
        var expiring = new HeldBubble(_views[fading], new DragGesture(new(90,80),new(90,80),KillRadius),
            new ContactPreview(_service.Items, fading, _frame, Pose.Of));
        _drag = expiring;
        _input.Fire(InteractionEvent.PointerDownOnBubble);
        _input.Fire(InteractionEvent.PointerMovedBeyondThreshold);
        StartDragVisuals(expiring);
        for (int k = 0; k < 4; k++)
        {
            expiring.Gesture.Move(new(95 + k%2 * 25,80));
            DetectShake(expiring, k * 120);
        }
        PaintDragAt(360, true);
        Check("手中气泡缩到下限后仍能继续拖动", IsDragging && _drag == expiring &&
            _service.Items.Contains(fading) && fading.Radius == _settings.BubbleRadiusMin &&
            _fanOutline.Visibility == System.Windows.Visibility.Visible);
        Check("最小气泡仍有可点击的轮廓和文件夹图标", _views[fading].Shape.Data?.Bounds.Width > 10 &&
            _views[fading].Shape.Visibility == System.Windows.Visibility.Visible &&
            _views[fading].Shape.IsHitTestVisible && _views[fading].Icon.Visibility == System.Windows.Visibility.Visible);
        CancelDrag();
        StopReplay();
        fading.X = fading.Y = GeometryMath.CenterLimit(fading.Radius, _frame.WallPress);
        var red = ToWindow(CornerLocal);
        var center = ToWindow(Pose.Of(fading).Center);
        Check("最小球心能抵达实际红圈", center.DistanceTo(red) <= KillRadius + 1e-6);
        _service.Settle(TimeSpan.Zero);
        Render();
        Check("只有进入红圈的球被移除", !_service.Items.Contains(fading) && !_views.ContainsKey(fading)
            && _service.Items.Contains(sample));
        var cornerBefore = _settings.Corner;
        foreach (Corner c in Enum.GetValues<Corner>())
        {
            _settings.Corner = c;
            Relayout();
            var gesture = new DragGesture(new(80,80),new(75,80),KillRadius);
            gesture.Move(new Vec2(1,1).WithLength(_frame.Rf-5));
            var bounds = _fanOutline.Data.Bounds;
            var previousPose = Pose.Of(sample);
            var pressed = _frame.ClampInto(gesture.Center, sample.Radius);
            sample.X = pressed.X;
            sample.Y = pressed.Y;
            Render();
            var shape = _views[sample].Shape.Data;
            bool InShape(double distance)
            {
                var point = ToWindow(pressed.WithLength(distance));
                return shape?.FillContains(new Point(point.X, point.Y), .01,
                    System.Windows.Media.ToleranceType.Absolute) == true;
            }
            Check("受压轮廓到达外弧且不越界 " + c,
                pressed.Length + sample.Radius > _frame.Rf && InShape(_frame.Rf - .15) && !InShape(_frame.Rf + .15));
            sample.X = previousPose.Center.X;
            sample.Y = previousPose.Center.Y;
            Render();
            Check("扇区拖动边界对齐且不截留鼠标 " + c,
                !_fanOutline.IsHitTestVisible && !_fanOutline.IsMouseCaptured && !gesture.ShouldExport(_frame) &&
                Math.Abs(bounds.Width - _frame.Rf) < .01 && Math.Abs(bounds.Height - _frame.Rf) < .01 &&
                new System.Windows.Rect(0,0,Width,Height).Contains(bounds));
        }
        _settings.Corner = cornerBefore;
        Relayout();
        ReleaseVisuals();
        var originalSettings = _service.Settings;
        var changed = originalSettings.Clone();
        changed.GapHalf = 2.5;
        changed.Corner = Corner.BottomRight;
        _service.UpdateSettings(changed);
        ApplySettings();
        Check("设置替换立即切角并刷新缝宽", _frame.Corner == Corner.BottomRight && _views[sample].GapHalf == 2.5);
        _service.UpdateSettings(originalSettings);
        ApplySettings();
        var beforeFlow = Pose.Of(sample);
        SettleAndShow(TimeSpan.FromHours(8));
        var saved = Pose.Of(sample);
        Check("新泡变小并向内移动", saved.Center.Length < beforeFlow.Center.Length && saved.Radius < beforeFlow.Radius);
        Check("回放不污染已提交的锚点与半径", Displayed(sample) == beforeFlow && Pose.Of(sample) == saved);
        StopReplay();
        Render();
        Check("回放停止，显示终点", !_replayTimer.IsEnabled && Displayed(sample) == saved);
        log.AppendLine($"结果：{pass} 通过 / {fail} 失败");
        return log.ToString();
    }
}

internal sealed partial class SettingsWindow
{
    internal async Task CheckPreviewAsync(Action<string, bool, string> check)
    {
        var before = CapacityHint.Items.Select(i => (i.X, i.Y, i.Radius)).ToArray();
        _tabs.SelectedIndex = LayoutTab;
        _choices["屏幕角落"][(int)Corner.BottomRight].IsChecked = true;
        var gap = _sliders["气泡间距"];
        for (int i = 0; i < 80; i++) gap.Value = i / 10d;
        await _preview.CheckChangesAsync(check);

        var radius = _sliders["扇区半径"];
        radius.Value = radius.Minimum;
        check("最左端自动按屏幕计算半径", Result.FanRadiusFixed == 0, "");
        radius.Value = radius.Minimum + 1;
        check("手动半径从 150 开始", Result.FanRadiusFixed == 150, "");
        radius.Value = radius.Maximum;
        _preview.Refresh();
        check("固定半径达到 600 且预览完整容纳弧线", Result.FanRadiusFixed == 600 &&
            _preview.ShowsRadius(Result.FanRadiusFor(_shortSide, _shortSide, ClusterWindow.Inset)), "");
        _sliders["最大半径"].Value = 24;
        _sliders["最小半径"].Value = 24;
        check("提高下限同步提高过近的上限", Result.BubbleRadiusMin == 24 && Result.BubbleRadiusMax == 32, "");
        _sliders["最大半径"].Value = 24;
        check("降低上限自动保留 8 DIP 范围", Result.BubbleRadiusMin == 16 && Result.BubbleRadiusMax == 24, "");
        _sliders["最小半径"].Value = 8;
        _sliders["最大半径"].Value = 100;
        static void Press(System.Windows.Controls.Primitives.ButtonBase button) =>
            button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Press(_larger);
        Press(_larger);
        Press(_smaller);
        _preview.Refresh();
        check("增减作用于全部当前气泡的副本", RadiusDelta == 1 && _preview.CurrentDeltaIs(1,before.Length), $"原有 {before.Length} 颗");
        Press(_resetSize);
        check("归零只取消本次增量", RadiusDelta == 0 && !_resetSize.IsEnabled && Result.BubbleRadiusMax == 100, "");
        SetDelta(100);
        radius.Value = 150;
        check("小扇区拒绝挤不下的批量放大", !CanFitCurrentBubbles(), "");
        radius.Value = 600;
        check("全部达到上限后停用加号", !_larger.IsEnabled && _smaller.IsEnabled, "");
        SetDelta(-100);
        check("全部达到下限后停用减号", _larger.IsEnabled && !_smaller.IsEnabled, "");
        SetDelta(3);
        check("扩大扇区并减少增量后可以保存", CanFitCurrentBubbles(), "");
        var empty = new SettingsWindow(Result, new BridgeService(Result, CapacityHint.Frame));
        try
        {
            empty.SetDelta(20);
            check("空库保留范围设置并停用批量操作", !empty._smaller.IsEnabled && !empty._larger.IsEnabled &&
                empty.RadiusDelta == 0 && empty._sliders["最大半径"].IsEnabled && empty.CanFitCurrentBubbles(), "");
        }
        finally { empty.Close(); }
        check("两页设置仅保留常用控件", _tabs.Items.Count == 2 && _sliders.Count == 6 && _choices.Count == 3, "");
        _tabs.SelectedIndex = AppearanceTab;
        _swatches[2].RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        _sliders["底色不透明度"].Value = 55;
        _choices["气泡样式"][2].IsChecked = true;
        _preview.Refresh();
        check("选择色块、柔和彩色和不透明度后预览同步", Result.BubbleColor == 0xC4EBD9 &&
            Result.BubbleOpacity == 55 && Result.Style == BubbleStyle.Pastel && _preview.ShowsPastels(), "");
        _tabs.SelectedIndex = LayoutTab;
        var oldDraft = Result;
        var active = System.Text.Json.JsonSerializer.Serialize(CapacityHint.Settings);
        Result.AutoStart = true;
        Result.PauseAging = true;
        Result.ShakeToAge = false;
        _defaults.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        _preview.Refresh();
        var defaults = new AppSettings
        {
            SchemaVersion = oldDraft.SchemaVersion, LastSettledAt = oldDraft.LastSettledAt,
            LastActiveTicks = oldDraft.LastActiveTicks, LastBoot = oldDraft.LastBoot
        };
        check("恢复全部默认值并保留页签和预览", RadiusDelta == 0 && _tabs.SelectedIndex == LayoutTab && _tabs.Items.Count == 2 &&
            System.Text.Json.JsonSerializer.Serialize(defaults) == System.Text.Json.JsonSerializer.Serialize(Result) &&
            _preview.ShowsRadius(defaults.FanRadiusFor(_shortSide, _shortSide, ClusterWindow.Inset)), "");
        check("恢复默认值未改动在用设置", System.Text.Json.JsonSerializer.Serialize(CapacityHint.Settings) == active, "");
        check("预览和回拖时间轴未修改真实条目", before.SequenceEqual(CapacityHint.Items.Select(i => (i.X, i.Y, i.Radius))), "");
    }
}

internal sealed partial class SettingsPreview
{
    internal bool CurrentDeltaIs(int expected, int count) =>
        !_examples && _radiusDelta == expected && _time.Value == 0 && _views.Count == count;

    internal bool ShowsPastels() => _views.Values.Select(v => v.BaseColor).Distinct().Count() > 1 &&
        _views.Values.All(v => v.BaseColor.A == 140 && v.Shape.Stroke == null);

    internal bool ShowsRadius(double radius) =>
        _guides.Children.Count == 1 && _guides.Children[0] is System.Windows.Shapes.Path arc &&
        Math.Abs(arc.Data.Bounds.Width - radius) < .001 &&
        Math.Abs(arc.Data.Bounds.Height - radius) < .001 &&
        new System.Windows.Rect(0, 0, _stage.Width, _stage.Height).Contains(arc.Data.Bounds);

    internal async Task CheckChangesAsync(Action<string, bool, string> check)
    {
        async Task WaitForPaint()
        {
            for (int i = 0; i < 150 && (_working || _refresh.IsEnabled); i++) await Task.Delay(20);
            if (_working || _refresh.IsEnabled) throw new TimeoutException("设置预览未完成");
        }
        _examples = true;
        Schedule();
        await WaitForPaint();
        check("连续调间距取最终值，右下角预览带有边界", _views.Count > 0 &&
            _views.Values.All(v => Math.Abs(v.GapHalf - 3.95) < .001) &&
            _box.HorizontalAlignment == System.Windows.HorizontalAlignment.Right &&
            _box.VerticalAlignment == System.Windows.VerticalAlignment.Bottom && _guides.Children.Count == 1, "");
        int first = _views.Count;
        _time.Value = 6;
        _time.Value = 24;
        await WaitForPaint();
        check("时间轴已显示最后选择的时刻", _when.Text.StartsWith("24 ") && _now.IsEnabled, _when.Text);
        _now.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        await WaitForPaint();
        check("回到现在恢复气泡且预览停止计时", _time.Value == 0 && _views.Count == first &&
            !_now.IsEnabled && !_refresh.IsEnabled, _when.Text);
    }
}

internal sealed partial class ClusterWindow
{
    private sealed class ShellProbe(IDataObject data)
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern uint DragQueryFileW(IntPtr drop, uint index, StringBuilder? file, uint count);
        [DllImport("ole32.dll")]
        private static extern void ReleaseStgMedium(ref STGMEDIUM medium);

        private static FORMATETC Format(int id) => new()
        {
            cfFormat = unchecked((short)id), dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1,
            tymed = TYMED.TYMED_HGLOBAL
        };
        internal string SinglePath()
        {
            var fmt = Format(15);
            data.GetData(ref fmt, out var storage);
            try
            {
                if (DragQueryFileW(storage.unionmember, uint.MaxValue, null, 0) != 1) return "";
                var path = new StringBuilder(1024);
                DragQueryFileW(storage.unionmember, 0, path, (uint)path.Capacity);
                return path.ToString();
            }
            finally { ReleaseStgMedium(ref storage); }
        }

        public bool HasImage()
        {
            var fmt = Format(System.Windows.DataFormats.GetDataFormat("DragImageBits").Id);
            if (data.QueryGetData(ref fmt) != 0) return false;
            data.GetData(ref fmt, out var storage);
            try { return storage.unionmember != IntPtr.Zero && GlobalSize(storage.unionmember) > 1024; }
            finally { ReleaseStgMedium(ref storage); }
        }

        [DllImport("kernel32.dll")] private static extern nuint GlobalSize(IntPtr handle);
    }
}
