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

/// <summary>
/// 角落气泡簇窗口。
/// 无边框、逐像素透明，不进任务栏，不抢焦点。
/// </summary>
internal sealed partial class ClusterWindow : Window
{
    // 屏幕内侧留一圈空白，避免气泡的切线与屏幕边缘连在一起。
    internal const double Inset = CornerZone.Inset;

    /// <summary>半缝宽（DIP，来自设置）。相邻两颗留 2× 的缝，缝里露下层背景。</summary>
    private double GapHalf => Math.Max(0, _settings.GapHalf);

    private double KillRadius => CornerZone.For(_settings, _frame.WallPress).Radius;

    private readonly ClusterPainter _painter = new();
    private readonly Canvas _root = new();

    private readonly Dictionary<BridgeItem, BubbleView> _views = new();
    private readonly BridgeService _service;
    private AppSettings _settings => _service.Settings;
    private readonly DispatcherTimer _replayTimer;

    private readonly Path _dropSurface = new()
    {
        Fill = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
        Visibility = Visibility.Collapsed,
        AllowDrop = true
    };

    private bool _dropArmed;

    /// <summary>
    /// 拖入时亮起的**扇区本体**（D6）。必须真的是四分之一圆盘：
    /// 亮一个正方形会让人以为角落那块空地也能放，而泡其实只能待在弧内，
    /// 松手后被夹回弧里 —— 看起来就像"没放在我松开的地方"。
    /// </summary>
    private readonly Path _dropGlow = new()
    {
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed,
        Fill = new SolidColorBrush(Color.FromArgb(0x1C, 0x5B, 0x8A, 0xD6)),
        Stroke = new SolidColorBrush(Color.FromArgb(0x6B, 0x5B, 0x8A, 0xD6)),
        StrokeThickness = 1.3,
        Opacity = 0,
    };

    private readonly Path _fanOutline = ArcCue.Outline();

    /// <summary>
    /// 空状态（D7）：一颗泡都没有时，在角落画一段扇形虚线弧 + 一句提示。
    /// 这个程序没有任何主界面，不提示的话用户根本不知道该往哪拖。
    /// 形状跟着扇区走 —— 提示的形状就是将来亮起来的形状。
    /// </summary>
    private readonly Canvas _emptyHint = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };

    private readonly Path _emptyArc = new();
    private readonly TextBlock _emptyText = new();

    private SectorFrame _frame;
    private Vec2 _origin;
    private WallBounds _walls;
    private double _windowDip;

    private IntPtr _hwnd;
    private HwndSource? _source;

    private ScreenMetrics _screen;
    private bool _relayoutPending;

    public ClusterWindow(BridgeService service)
    {
        _service = service;
        _frame = service.Frame;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SnapsToDevicePixels = false;
        UseLayoutRounding = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Focusable = false;

        _root.Background = null;
        _root.IsHitTestVisible = true;
        Content = _root;

        _root.Children.Add(_dropSurface);
        _root.Children.Add(_dropGlow);
        _root.Children.Add(_fanOutline);
        _root.Children.Add(_emptyHint);
        Panel.SetZIndex(_dropSurface, 110);
        Panel.SetZIndex(_dropGlow, 100);   // 拖入提示压在泡上面（很淡，不影响读图标）
        Panel.SetZIndex(_fanOutline, 90);  // 拖动边界线：压在泡上（只有线，不挡读图标）
        BuildEmptyHint();

        AllowDrop = true;
        DragEnter += OnDragEnter;
        DragOver += OnDragOver;
        DragLeave += OnDragLeave;
        Drop += OnDrop;

        _replayTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16),
        };
        _replayTimer.Tick += OnReplayTick;

        _hoverWatch.Tick += OnHoverTick;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) _hoverWatch.Start();
            else
            {
                _hoverWatch.Stop();
                CancelDrag();
                EndHover();
                StopReplay();
                ResetDrop();
                _dropSurface.Visibility = Visibility.Collapsed;
            }
        };
        Closed += (_, _) => { CancelPendingFrame(); StopReplay(); _source?.RemoveHook(WndProc); };
    }

    public BridgeService Service => _service;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;
        _source = HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(WndProc);

        // 不进 Alt+Tab、不抢焦点、工具窗口（不显示在任务栏）
        NativeMethods.AddExStyle(_hwnd,
            NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOPMOST);

        Relayout();
    }

    /// <summary>
    /// 重算坐标系 + 窗口位置 + 全部几何。改角落、改分辨率、改设置、加泡之后都要走一次。
    /// </summary>
    private ScreenMetrics TargetScreen() => _settings.FollowExplorerScreen
        ? ScreenResolver.PreferredScreen(_hwnd) : ScreenResolver.WorkAreaOf(IntPtr.Zero);

    public void CheckScreen()
    {
        if (Busy) return;
        var s = TargetScreen();
        if (_relayoutPending || s != _screen)
        {
            _relayoutPending = false;
            ApplySettings();
        }
    }

    public void Relayout()
    {
        if (_hwnd == IntPtr.Zero) return;

        ScreenMetrics screen = TargetScreen();
        _screen = screen;
        double rf = _settings.FanRadiusFor(screen.WidthDip, screen.HeightDip, Inset);

        _frame = new SectorFrame(_settings.Corner, rf, _settings.WallPress);
        _service.Frame = _frame;

        (int x, int y, int w, int h) = ScreenResolver.WindowRect(_settings.Corner, screen, rf + Inset, 0);

        // 窗口位置用物理像素直接摆，绕开 WPF 在 PerMonitorV2 下的 DIP 换算
        NativeMethods.SetWindowPos(_hwnd, IntPtr.Zero, x, y, w, h,
                                   NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);

        _windowDip = w / screen.Scale;
        _origin = ScreenResolver.OriginInWindow(_settings.Corner, rf, 0) + new Vec2(_frame.Sx > 0 ? Inset : 0, _frame.Sy > 0 ? Inset : 0);
        Width = _windowDip;
        Height = h / screen.Scale;

        // 可见区使用与扇区同一原点。
        _walls = WallBounds.Sector(_origin, _frame);

        _dropSurface.Data = _dropGlow.Data = BuildSectorGeometry(CornerLocal, _frame.Rf + Inset);
        _fanOutline.Data = BuildSectorGeometry(Vec2.Zero, _frame.Rf); // 内部拖动沿实际布局边界

        Render();
    }

    // 视觉留白不改变拖入接收面和移除靶的原点，始终能拖到工作区真正的角落。
    private static readonly Vec2 CornerLocal = CornerZone.ScreenCorner;

    private Geometry BuildSectorGeometry(Vec2 origin, double radius) =>
        SectorGeometry(_frame, ToWindow(origin), radius);

    internal static Geometry SectorGeometry(SectorFrame frame, Vec2 o, double radius)
    {
        double rf = Math.Max(1, radius);

        var geo = new StreamGeometry();
        using (StreamGeometryContext ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(o.X, o.Y), isFilled: true, isClosed: true);
            ctx.LineTo(new Point(o.X + frame.Sx * rf, o.Y), true, false);

            var sweep = frame.Sx * frame.Sy > 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise;
            ctx.ArcTo(new Point(o.X, o.Y + frame.Sy * rf), new System.Windows.Size(rf, rf),
                      0, false, sweep, true, true);
        }

        geo.Freeze();
        return geo;
    }

    /// <summary>本地（角心为原点）→ 窗口 DIP。</summary>
    private Vec2 ToWindow(Vec2 local) => new(_origin.X + _frame.Sx * local.X, _origin.Y + _frame.Sy * local.Y);

    /// <summary>窗口 DIP → 本地。</summary>
    private Vec2 ToLocal(Vec2 window)
        => new(_frame.Sx * (window.X - _origin.X), _frame.Sy * (window.Y - _origin.Y));

    /// <summary>把条目集合同步成视图集合（多了加、少了删）。</summary>
    public void SyncViews() => SyncViews(_service.Items);

    private void SyncViews(IReadOnlyList<BridgeItem> items)
    {
        var alive = new HashSet<BridgeItem>(items);

        foreach (BridgeItem gone in _views.Keys.Where(k => !alive.Contains(k)).ToList())
        {
            // 泡要没了：如果悬停/提示正挂在它身上，先收干净（否则提示会留在屏幕上一条无主路径）
            if (ReferenceEquals(_hoverView, _views[gone]) || ReferenceEquals(_openTipView, _views[gone]))
                EndHover();

            _views[gone].Detach(_root);
            _views.Remove(gone);
        }

        foreach (BridgeItem item in items)
        {
            if (_views.ContainsKey(item)) continue;
            var view = new BubbleView(item);
            view.Attach(_root);
            view.Shape.Tag = view;
            view.Shape.MouseLeftButtonDown += OnBubbleMouseDown;
            view.Shape.MouseEnter += OnBubbleMouseEnter;
            view.Shape.MouseLeave += OnBubbleMouseLeave;
            _views[item] = view;
        }
    }

    private bool SameItems(IReadOnlyList<BridgeItem> items)
    {
        for (int i = 0; i < items.Count; ++i)
            if (_orderedViews[i]?.Item != items[i]) return false;
        return true;
    }

    internal long RenderPasses { get; private set; }
    private Neighbour[] _positions = [];
    private BubbleView[] _orderedViews = [];

    /// <summary>更新整簇几何并刷新视图。静止状态下只在布局变化时调用一次。</summary>
    public void Render()
    {
        RenderPasses++;
        var items = _motion?.VisibleItems(_service.Items, _frameTime) ?? _service.Items;
        int n = items.Count;
        if (_orderedViews.Length != n || !SameItems(items)) SyncViews(items);
        if (_positions.Length != n)
        {
            _positions = new Neighbour[n];
            _orderedViews = new BubbleView[n];
        }
        var positions = _positions;
        var views = _orderedViews;
        for (int i = 0; i < n; ++i)
        {
            var item = items[i];
            var pose = _drag is { } drag ? drag.Boost.Display(drag.Layout.At(item), i, _frame) : Displayed(item);
            positions[i] = new Neighbour(ToWindow(pose.Center), pose.Radius);
            views[i] = _views[item];
        }
        _painter.Paint(views, positions, _walls, GapHalf, _settings);
        if (_openTip is not null && _openTipView is not null) _openTip.Content = _openTipView.Item.Path;

        _root.Width = _windowDip;
        _root.Height = Height;

        bool empty = n == 0;
        _emptyHint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        if (empty) LayoutEmptyHint();
    }

    private const double EmptyHintRadius = 62;

    /// <summary>空状态（D7）：一颗泡都没有时，在角落画一段扇形虚线弧 + 一句提示。</summary>
    private void BuildEmptyHint()
    {
        _emptyArc.Stroke = new SolidColorBrush(Color.FromArgb(0x8C, 0x7E, 0x8F, 0xAB));
        _emptyArc.StrokeThickness = 1.8;
        _emptyArc.StrokeDashArray = new DoubleCollection { 4, 3.2 };
        _emptyArc.Fill = new SolidColorBrush(Color.FromArgb(0x14, 0x6B, 0x8A, 0xB8));

        _emptyText.Text = "把文件夹拖到这里";
        _emptyText.FontFamily = new FontFamily("Microsoft YaHei UI");
        _emptyText.FontSize = 13;
        _emptyText.Foreground = new SolidColorBrush(Color.FromArgb(0xB4, 0x5A, 0x66, 0x7A));
        _emptyText.Width = 150;
        _emptyText.TextAlignment = TextAlignment.Center;

        _emptyHint.Children.Add(_emptyArc);
        _emptyHint.Children.Add(_emptyText);
    }

    /// <summary>空提示的位置：扇形弧贴角，文字沿角平分线摆到弧外侧。</summary>
    private void LayoutEmptyHint()
    {
        _emptyArc.Data = BuildSectorGeometry(CornerLocal, EmptyHintRadius);

        // 沿 45° 角平分线摆到弧**外**（+40 让文字块整个落在弧外，不压住那条虚线弧）
        double d = (EmptyHintRadius + 40) * 0.7071067811865476;
        Vec2 corner = ToWindow(CornerLocal);
        double cx = corner.X + _frame.Sx * d;
        double cy = corner.Y + _frame.Sy * d;

        _emptyText.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        System.Windows.Size size = _emptyText.DesiredSize;

        Canvas.SetLeft(_emptyText, cx - size.Width / 2);
        Canvas.SetTop(_emptyText, cy - size.Height / 2);
    }
    private void SetDropArmed(bool armed)
    {
        if (_dropArmed == armed) return;
        _dropArmed = armed;

        if (armed)
        {
            _dropGlow.Visibility = Visibility.Visible;
            _dropGlow.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation
            {
                From = 0,
                To = 1,
                Duration = TimeSpan.FromMilliseconds(130),
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            });
        }
        else
        {
            _dropGlow.BeginAnimation(UIElement.OpacityProperty, null);
            _dropGlow.Opacity = 0;
            _dropGlow.Visibility = Visibility.Collapsed;
        }
    }

    private Ellipse BuildKillRing() => KillRing(KillRadius, ToWindow(CornerLocal));

    internal static Ellipse KillRing(double kill, Vec2 corner)
    {
        var ring = new Ellipse
        {
            Width = kill * 2,
            Height = kill * 2,
            Stroke = new SolidColorBrush(Color.FromArgb(0xB0, 0xE0, 0x6C, 0x6C)),
            StrokeThickness = 1.4,
            StrokeDashArray = new DoubleCollection { 2.4, 2.0 },
            Fill = new SolidColorBrush(Color.FromArgb(0x24, 0xE0, 0x6C, 0x6C)),
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(ring, corner.X - kill);
        Canvas.SetTop(ring, corner.Y - kill);
        return ring;
    }

    private bool InFanQuarter(Vec2 p, double reach)
    {
        var relative = ToLocal(p) - CornerLocal;
        return relative.X >= 0 && relative.Y >= 0 && relative.Length <= reach + Inset;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case NativeMethods.WM_MOUSEMOVE:
                ProbeMouseMoveMsgs++;
                break;

            case NativeMethods.WM_MOUSELEAVE:
                ProbeMouseLeaveMsgs++;
                break;

            case NativeMethods.WM_MOUSEACTIVATE:
                // 点了也不激活 —— 激活一下就会把资源管理器变成"非前台"，簇自己消失
                handled = true;
                return NativeMethods.MA_NOACTIVATE;

            case NativeMethods.WM_NCHITTEST:
            {
                ProbeHitTests++;
                if (_dropSurface.Visibility == Visibility.Visible || _input.State == Core.Interaction.InteractionState.Armed) break;

                int sx = unchecked((short)(long)lParam);
                int sy = unchecked((short)((long)lParam >> 16));

                // 不在泡上（扇区里的空白、以及方窗口多出来的四个角）一律让路 ——
                // 资源管理器的点选 / 框选 / 右键菜单照常，不受这块悬浮窗影响。
                //
                // 这条曾经是悬停失效的"真凶"：HTTRANSPARENT 让本窗口不再是"鼠标所在窗口"，
                // 指针一离开泡，WM_MOUSEMOVE / WM_MOUSELEAVE 就断了，WPF 的悬停状态会冻住。
                // v2.5 起悬停的开关已经**完全不看鼠标消息**（每 60ms 用 GetCursorPos 自己判），
                // 所以这里可以放心恢复"一律让路"—— 掉消息对提示没有任何影响。
                if (ShouldPassThrough(HitTestScreenPoint(sx, sy)))
                {
                    ProbeTransparentHits++;
                    handled = true;
                    return NativeMethods.HTTRANSPARENT;
                }
                break;
            }

            case NativeMethods.WM_DPICHANGED:
            case NativeMethods.WM_SETTINGCHANGE:
                _relayoutPending = true;
                Dispatcher.BeginInvoke(CheckScreen, DispatcherPriority.Background);
                break;
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// 这一下要不要让给下面的窗口（资源管理器点选 / 框选 / 右键）。
    /// <para>
    /// 判据只有一条：**点在不在泡上**。不在泡上就让路 —— 包括扇形弧外的方窗口四角。
    /// 划过时掉鼠标消息无所谓：悬停的开关由 <c>GetCursorPos</c> 轮询判，不看消息（见 FR-24）。
    /// </para>
    /// </summary>
    internal static bool ShouldPassThrough(bool onBubble) => !onBubble;

    private bool HitTestScreenPoint(int screenX, int screenY)
    {
        if (_source?.CompositionTarget is null) return false;

        // 物理屏幕坐标 → 窗口 DIP
        NativeMethods.GetWindowRectSafe(_hwnd, out NativeMethods.RECT r);
        double scale = ScreenResolver.WorkAreaOf(_hwnd).Scale;
        var p = new Vec2((screenX - r.Left) / scale, (screenY - r.Top) / scale);

        return HitBubbleAt(p) is not null;
    }
}
