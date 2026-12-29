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
    /// <summary>
    /// 把整簇渲染成 PNG（调试 / 验收用）。
    /// <para>
    /// 走 <see cref="RenderTargetBitmap"/> 而不是系统截屏：能精确控制背景色，
    /// 用来核对 D5（浅色 / 深色 / 壁纸三种底色下白泡 + 2.9px 缝还读不读得出来）。
    /// </para>
    /// </summary>
    public void SaveSnapshot(string path, System.Windows.Media.Color? backdrop)
    {
        System.Windows.Shapes.Rectangle? bg = null;
        if (backdrop is not null)
        {
            bg = new System.Windows.Shapes.Rectangle
            {
                Fill = new SolidColorBrush(backdrop.Value),
                Width = _root.Width,
                Height = _root.Height,
                IsHitTestVisible = false,
            };
            _root.Children.Insert(0, bg);
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(this);

        _root.Measure(new System.Windows.Size(_root.Width, _root.Height));
        _root.Arrange(new Rect(0, 0, _root.Width, _root.Height));
        _root.UpdateLayout();

        var rtb = new RenderTargetBitmap(
            Math.Max(1, (int)Math.Ceiling(_root.Width * dpi.DpiScaleX)),
            Math.Max(1, (int)Math.Ceiling(_root.Height * dpi.DpiScaleY)),
            96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);

        rtb.Render(_root);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using (System.IO.FileStream fs = System.IO.File.Create(path))
            encoder.Save(fs);

        if (bg is not null) _root.Children.Remove(bg);
    }

    /// <summary>空状态提示的弧半径（DIP）。</summary>
    public string DescribeLayout()
    {
        var sb = new System.Text.StringBuilder();
        ScreenMetrics screen = ScreenResolver.PreferredScreen(_hwnd);
        sb.AppendLine($"screen work={screen.Work.Width}x{screen.Work.Height} scale={screen.Scale:F3} " +
                      $"dip={screen.WidthDip:F0}x{screen.HeightDip:F0}");
        sb.AppendLine($"Rf={_frame.Rf:F1} corner={_frame.Corner} wallPress={_frame.WallPress:F2}");
        sb.AppendLine($"window={_root.Width:F1}x{_root.Height:F1} origin={_origin}");
        NativeMethods.GetWindowRectSafe(_hwnd, out NativeMethods.RECT wr);
        sb.AppendLine($"hwnd 物理矩形=({wr.Left},{wr.Top})-({wr.Right},{wr.Bottom}) {wr.Width}x{wr.Height} " +
                      $"ExStyle=0x{NativeMethods.GetExStyle(_hwnd):X8}");
        sb.AppendLine($"walls=({_walls.Left:F1},{_walls.Top:F1})-({_walls.Right:F1},{_walls.Bottom:F1})");
        foreach (BridgeItem it in _service.Items)
        {
            var local = new Vec2(it.X ?? 0, it.Y ?? 0);
            Vec2 win = ToWindow(local);
            BubbleView? v = _views.TryGetValue(it, out BubbleView? view) ? view : null;
            sb.AppendLine($"  {it.DisplayName,-16} r={it.Radius,5:F1} local=({local.X,6:F1},{local.Y,6:F1}) " +
                          $"win=({win.X,6:F1},{win.Y,6:F1}) rin={(v?.Rin ?? 0),5:F1}");
        }
        return sb.ToString();
    }

    // ———————————————— 诊断（--proptest）：把真实光标挪过去，量提示到底收没收 ————————————————
    //
    // 悬停是鼠标态：合成 `MouseLeave` 只能证明代码逻辑，证明不了真实输入下事件会不会来
    // （踩过：合成事件全 PASS，真机上什么都不发生）。这个入口直接 SetCursorPos 挪真光标。

    /// <summary>气泡接到 MouseEnter / MouseLeave 的次数 —— 判断"事件到底有没有来"。</summary>
    internal int ProbeEnterHits, ProbeLeaveHits;

    /// <summary>探针计数：窗口收到的鼠标消息条数（判断"输入有没有断"）。</summary>
    internal int ProbeMouseMoveMsgs, ProbeMouseLeaveMsgs, ProbeHitTests, ProbeTransparentHits;

    /// <summary>探针：工作区中心（屏幕 px）—— 用来把光标挪到离扇区很远的地方。</summary>
    internal Point ProbeFarPoint()
    {
        NativeMethods.RECT wa = ScreenResolver.WorkAreaOf(_hwnd).Work;
        return new Point(wa.Left + wa.Width / 2.0, wa.Top + wa.Height / 2.0);
    }

    internal IReadOnlyList<BubbleView> ProbeViews => _views.Values.ToArray();

    /// <summary>胞内一点（多边形质心）→ 屏幕物理像素。</summary>
    internal Point? ProbeScreenPoint(BubbleView view)
    {
        if (view.Polygon is not { Count: >= 3 } poly) return null;

        Vec2 c = Centroid(poly);
        return ProbeDipToScreen(c);
    }

    /// <summary>窗口 DIP → 屏幕物理像素（用窗口矩形 + DPI，和命中测试同一套换算）。</summary>
    internal Point ProbeDipToScreen(Vec2 dip)
    {
        NativeMethods.GetWindowRectSafe(_hwnd, out NativeMethods.RECT r);
        double scale = DpiScale();
        return new Point(r.Left + dip.X * scale, r.Top + dip.Y * scale);
    }

    /// <summary>屏幕物理像素 → 窗口 DIP。</summary>
    internal Vec2 ProbeScreenToDip(Point screen)
    {
        NativeMethods.GetWindowRectSafe(_hwnd, out NativeMethods.RECT r);
        double scale = DpiScale();
        return new Vec2((screen.X - r.Left) / scale, (screen.Y - r.Top) / scale);
    }

    private double DpiScale()
    {
        double scale = ScreenResolver.WorkAreaOf(_hwnd).Scale;
        return scale <= 0.1 ? 1 : scale;
    }

    private static Vec2 Centroid(IReadOnlyList<Vec2> poly)
    {
        double sx = 0, sy = 0;
        foreach (Vec2 p in poly) { sx += p.X; sy += p.Y; }
        return new Vec2(sx / poly.Count, sy / poly.Count);
    }

    /// <summary>
    /// 探针：**扇区内部**的一个空白点（离 <paramref name="near"/> 这颗泡 <paramref name="minGap"/>~<paramref name="maxGap"/> DIP）。
    /// <para>
    /// 组长报的场景就是这个：指针从泡挪到**同一扇区的空白处**，而不是挪出扇形窗口。
    /// 挪出窗口时窗口级 <c>WM_MOUSELEAVE</c> 一定会来，问题被掩盖了。
    /// </para>
    /// </summary>
    internal Point? ProbeBlankPointInFan(BubbleView near, double minGap = 12, double maxGap = 70)
    {
        if (near.Polygon is not { Count: >= 3 } poly) return null;

        Vec2 c = Centroid(poly);
        double rf = _frame.Rf;
        Vec2? best = null;
        double bestD = double.MaxValue;

        for (double y = 2; y < _windowDip; y += 4)
        {
            for (double x = 2; x < _windowDip; x += 4)
            {
                var p = new Vec2(x, y);
                if (!InFanQuarter(p, rf - 10)) continue;

                double d = p.DistanceTo(c);
                if (d < minGap || d >= maxGap || d >= bestD) continue;
                if (BubbleAt(p, minGap)) continue;

                bestD = d;
                best = p;
            }
        }

        return best is null ? null : ProbeDipToScreen(best.Value);
    }

    /// <summary>探针：当前悬停延迟（毫秒）。</summary>
    internal int ProbeHoverDelay => Math.Max(0, AppSettings.HoverDelayMs);

    /// <summary>探针：按当前光标位置跑一拍悬停判定（等于用户的"停一下/挪开"）。</summary>
    internal void ProbeHoverTick() => OnHoverTick(null, EventArgs.Empty);

    /// <summary>探针：收掉一切悬停状态。</summary>
    internal void ProbeCloseTip() => EndHover();

    /// <summary>探针：提示关着就开一条（冒烟验"真弹得出来 / Z 序"用）。</summary>
    internal void ProbeOpenTip(BubbleView view) => OpenTipFor(view);

    /// <summary>探针：这一刻扫一遍所有泡的提示状态。</summary>
    internal string ProbeTipStates()
        => _openTip is { IsOpen: true } t
            ? $"开着：{t.Content}"
            : "没有任何提示开着";

    /// <summary>探针：扇区几何（调试空白点为什么找不到）。</summary>
    internal string ProbeFanInfo()
        => $"角={_settings.Corner} 原点=({_origin.X:F0},{_origin.Y:F0}) Rf={_frame.Rf:F0} 窗口={_windowDip:F0}";

    /// <summary>探针：一次快照 —— 所有消息 / 事件计数。</summary>
    internal readonly record struct ProbeCounterSnapshot(
        int Move, int Leave, int Hit, int Transparent, int Enter, int LeaveEvt);

    internal ProbeCounterSnapshot ProbeSnapshot() => new(
        ProbeMouseMoveMsgs, ProbeMouseLeaveMsgs, ProbeHitTests, ProbeTransparentHits,
        ProbeEnterHits, ProbeLeaveHits);

    /// <summary>探针：这个屏幕点算不算"在泡上"（和 WM_NCHITTEST 用的是同一个判据）。</summary>
    internal bool ProbeIsOnBubble(Point screen)
        => HitTestScreenPoint((int)Math.Round(screen.X), (int)Math.Round(screen.Y));

    /// <summary>探针：本窗口句柄（诊断"空白处有没有穿透"用）。</summary>
    internal IntPtr ProbeHwnd => _hwnd;

    /// <summary>探针：这个屏幕点上真正吃鼠标的窗口是谁（会跳过 HTTRANSPARENT 的窗口）。</summary>
    internal static IntPtr ProbeWindowAt(Point screen)
        => NativeMethods.WindowFromPoint(new NativeMethods.POINT
        {
            X = (int)Math.Round(screen.X),
            Y = (int)Math.Round(screen.Y),
        });

    /// <summary>探针：WPF 认为光标此刻在哪个元素上（判断"悬停状态有没有跟着走"）。</summary>
    internal string ProbeHoverDescription()
    {
        if (System.Windows.Input.Mouse.DirectlyOver is not DependencyObject d)
            return "无（DirectlyOver = null）";

        string kind = d switch
        {
            System.Windows.Shapes.Path { Tag: BubbleView bv } => $"泡「{bv.Item.DisplayName}」的 Shape",
            System.Windows.Shapes.Path p => $"Path（{p.Name ?? "无名"}，Tag={p.Tag ?? "null"}）",
            FrameworkElement fe => $"{fe.GetType().Name}「{fe.Name}」",
            _ => d.GetType().Name,
        };

        return kind;
    }

    /// <summary>这个 DIP 点是不是压在（或离得太近）任何一颗泡上。</summary>
    private bool BubbleAt(Vec2 p, double gap)
    {
        foreach (BubbleView v in _views.Values)
        {
            if (v.Polygon is not { Count: >= 3 } poly) continue;
            if (CellGeometry.PointInPolygon(p, poly)) return true;
            if (p.DistanceTo(Centroid(poly)) < v.Rin + gap) return true;
        }
        return false;
    }

    // 离屏验收使用正式窗口的拖动、松手和绘制逻辑。只驱动隔离条目，不捕获鼠标或调用 OLE。
    internal void RecordDrag(string folder, Color backdrop, bool shake = false, bool rim = false)
    {
        System.IO.Directory.CreateDirectory(folder);
        StopReplay();
        var item = _service.Items.MaxBy(i => i.Radius)!;
        var view = _views[item];
        var start = Pose.Of(item).Center;
        var grab = new Vec2(8, -6);
        var gesture = new Core.Interaction.DragGesture(start + grab, start, KillRadius, CornerLocal);
        var layout = new ContactPreview(_service.Items, item, _frame, Pose.Of);
        var drag = new HeldBubble(view, gesture, layout);
        _input.Fire(Core.Interaction.InteractionEvent.PointerDownOnBubble);
        _drag = drag;
        var pointer = new Path
        {
            Data = Geometry.Parse("M 0,0 L 1,17 L 5,13 L 8,20 L 11,18.5 L 8,12 L 14,12 Z"),
            Stroke = Brushes.White, StrokeThickness = 1, Fill = Brushes.Black, IsHitTestVisible = false
        };
        Panel.SetZIndex(pointer, 500);
        _root.Children.Add(pointer);
        Vec2[] points = [start+grab, new(104,92), new(70,83), new(137,66), new(264,252),
            new(264,252), new(91,103), new(129,152)];
        if (shake)
        {
            var route = new List<Vec2> { start+grab, new(130,112), new(130,112), new(130,112) };
            for (int run = 0; run < 2; run++)
            {
                for (int j = 0; j < 14; j++) route.Add(new(130 + (j%2 == 0 ? 34 : 0),112));
                for (int j = 0; j < 6; j++) route.Add(new(130,112));
            }
            points = route.ToArray();
        }
        int segment = shake ? 5 : 36, release = 12 + segment*(points.Length - 1);
        for (int k = 0; k <= release + 26; k++)
        {
            var t = Math.Clamp((k-12)/(double)segment, 0, points.Length-1);
            int i = Math.Min((int)t, points.Length-2);
            double u = t-i;
            Vec2 p = points[i] + (points[i+1]-points[i]) * (u*u*(3-2*u));
            if (rim)
            {
                double angle = (43 + 30 * Math.Sin((k-74) * Math.Tau / 154) *
                    Math.Clamp((k-74)/20.0, 0, 1) * Math.Clamp((232-k)/18.0, 0, 1)) * Math.PI / 180;
                double fade = Math.Clamp(Math.Min((k-12)/60.0,(release-k)/48.0),0,1);
                double len = start.Length + (_frame.Rf - 15 - start.Length) * fade*fade*(3-2*fade);
                p = new Vec2(Math.Cos(angle),Math.Sin(angle))*len + grab;
            }
            if (k < release)
            {
                gesture.Move(p);
                if (gesture.Moved)
                {
                    if (_input.Fire(Core.Interaction.InteractionEvent.PointerMovedBeyondThreshold).Changed)
                        StartDragVisuals(drag);
                    long ms = k * 1000 / 30;
                    DetectShake(drag, ms);
                    PaintDragAt(ms, false);
                }
            }
            else if (k == release)
            {
                gesture.Move(p);
                ReleaseVisuals();
                _input.Fire(Core.Interaction.InteractionEvent.PointerUpInSector);
                CompletePlacement(drag);
            }
            else
            {
                _frameTime = (k-release)*1000.0/30;
                if (_motion is not null && _frameTime >= _motion.DurationMs) StopReplay();
                Render();
                p += new Vec2(66,38) * Math.Min(1,(k-release)/15.0);
            }
            var window = ToWindow(p);
            Canvas.SetLeft(pointer, window.X);
            Canvas.SetTop(pointer, window.Y);
            SaveSnapshot(System.IO.Path.Combine(folder, $"{k:D3}.png"), backdrop);
        }
        _root.Children.Remove(pointer);
    }

    internal void ShowDragPreview(double atFraction = 0.45)
    {
        _fanOutline.Visibility = Visibility.Visible;

        Ellipse ring = BuildKillRing();
        _root.Children.Add(ring);
        Panel.SetZIndex(ring, 301);

        if (_service.Items.Count == 0) return;

        BubbleView view = _views[_service.Items[0]];
        Canvas ghost = BuildGhost(view);
        Vec2 center = ToWindow(new Vec2(_frame.Rf * atFraction, _frame.Rf * atFraction));
        Canvas.SetLeft(ghost, center.X - view.Item.Radius);
        Canvas.SetTop(ghost, center.Y - view.Item.Radius);
        _root.Children.Add(ghost);
        Panel.SetZIndex(ghost, 300);
    }

    /// <summary>调试用：让拖入提示亮/灭，截图核对扇形形状（<c>--armed</c>）。</summary>
    internal void ShowDropPreview(bool on, bool animate = false)
    {
        SetDropArmed(on);
        if (!on) return;

        _dropGlow.Visibility = Visibility.Visible;
        if (!animate)
        {
            _dropGlow.BeginAnimation(UIElement.OpacityProperty, null);
            _dropGlow.Opacity = 1;
        }
    }

}
