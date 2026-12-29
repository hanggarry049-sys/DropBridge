using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using DropBridge2.Core.Geometry;
using DropBridge2.Interop;
using DropBridge2.Rendering;

namespace DropBridge2.Views;

/// <summary>
/// 悬停提示的**真鼠标**验收探针（<c>--proptest=&lt;txt&gt;</c>）。
/// <para>
/// 关键：移开那一步必须落在**扇区内部的空白处**，不能挪出扇形窗口 ——
/// 挪出窗口时 WPF 会收到窗口级 <c>WM_MOUSELEAVE</c>，问题会被掩盖（前一版就吃了这个亏）。
/// </para>
/// <para>
/// 判据只有一条：光标在不在那颗泡的胞里（<see cref="ClusterWindow.HitBubbleAt"/>）。
/// 开提示和收提示都走它，所以这里逐轮验：停上去弹不弹、挪到空白收不收、挪回来还认不认。
/// </para>
/// </summary>
internal static class ToolTipProbe
{
    public static async Task RunAsync(ClusterWindow window, string path)
    {
        var log = new StringBuilder();
        NativeMethods.GetCursorPos(out NativeMethods.POINT keep);

        try
        {
            BubbleView? view = window.ProbeViews.FirstOrDefault(v => v.Polygon is { Count: >= 3 });
            Point? target = view is null ? null : window.ProbeScreenPoint(view);
            Point far = window.ProbeFarPoint();

            log.AppendLine($"泡 {window.ProbeViews.Count} 颗，目标 = {view?.Item.DisplayName ?? "(无)"}   扇区：{window.ProbeFanInfo()}");
            log.AppendLine($"目标点 {Fmt(target)}   远处点 {Fmt(far)}");

            if (view is null || target is null)
            {
                log.AppendLine("没有可用胞多边形，探针结束");
                return;
            }

            Point? blank = window.ProbeBlankPointInFan(view, minGap: 8, maxGap: 160);
            log.AppendLine(blank is null
                ? "扇区内空白点：没找到（泡挤满了？）"
                : $"扇区内空白点 {Fmt(blank)}（离目标 {Dist(target.Value, blank.Value):F0}px，" +
                  $"命中判据认为是泡={window.ProbeIsOnBubble(blank.Value)}）");

            if (blank is not null)
            {
                // 穿透验收：WindowFromPoint 会跳过 HTTRANSPARENT 的窗口，
                // 所以这里返回的应当**不是**本窗口（= 空白处真的让给了后面的资源管理器）。
                IntPtr under = ClusterWindow.ProbeWindowAt(blank.Value);
                bool self = under == window.ProbeHwnd;
                log.AppendLine($"穿透检查：空白点上的窗口 = 0x{under:X}（本窗口 0x{window.ProbeHwnd:X}）→ " +
                               (self ? "**没穿透，还是我们自己**" : "已穿透（不是本窗口）"));
            }

            if (blank is null)
            {
                log.AppendLine("没有空白点可测，探针结束");
                return;
            }

            log.AppendLine();
            log.AppendLine("== 泡 → 同扇区空白 → 回泡（三轮，指针始终留在窗口里） ==");

            int ok = 0;
            for (int i = 1; i <= 3; i++)
            {
                Move(far);
                await Task.Delay(300);

                await MoveSlow(far, target.Value, 12);
                await Task.Delay(Math.Max(700, window.ProbeHoverDelay + 500));
                bool opened = window.OpenTip is { IsOpen: true };
                string content = opened ? window.OpenTip!.Content as string ?? "(空)" : "—";

                await MoveSlow(target.Value, blank.Value, 14);
                await Task.Delay(400);
                bool closed = window.OpenTip is not { IsOpen: true };

                await MoveSlow(blank.Value, target.Value, 14);
                await Task.Delay(Math.Max(700, window.ProbeHoverDelay + 500));
                bool reopened = window.OpenTip is { IsOpen: true };

                if (opened && closed && reopened) ok++;

                log.AppendLine($"  第 {i} 轮：停上去弹出={Y(opened)}   挪到扇区空白收掉={Y(closed)}   挪回来再弹={Y(reopened)}");
                log.AppendLine($"        提示内容={content}");
            }

            log.AppendLine();
            log.AppendLine(ok == 3 ? "结论：3/3 轮全部正确（弹出 / 收起 / 再弹）"
                                   : $"结论：{ok}/3 轮正确 —— 有问题");

            // 对照组：挪出扇形窗口（旧探针只测这个，所以一直"看着没问题"）
            Move(far);
            await Task.Delay(600);
            log.AppendLine($"对照：挪出扇形窗口外 → 提示开着={Y(window.OpenTip is { IsOpen: true })}");
        }
        catch (Exception ex)
        {
            log.AppendLine("探针异常：" + ex);
        }
        finally
        {
            NativeMethods.SetCursorPos(keep.X, keep.Y);
            try { await File.WriteAllTextAsync(path, log.ToString(), Encoding.UTF8); } catch { }
        }
    }

    private static string Y(bool b) => b ? "是" : "**否**";

    /// <summary>一小步一小步挪过去（真手是连续的，一步跳跃会掩盖"事件到底来没来"）。</summary>
    private static async Task MoveSlow(Point from, Point to, int steps)
    {
        for (int i = 1; i <= steps; i++)
        {
            double k = (double)i / steps;
            Move(new Point(from.X + (to.X - from.X) * k, from.Y + (to.Y - from.Y) * k));
            await Task.Delay(25);
        }
    }

    private static void Move(Point p) => NativeMethods.SetCursorPos((int)Math.Round(p.X), (int)Math.Round(p.Y));

    private static string Fmt(Point? p) => p is null ? "(null)" : $"{p.Value.X:F0},{p.Value.Y:F0}";

    private static double Dist(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}
