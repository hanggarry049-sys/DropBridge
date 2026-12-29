using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DropBridge2.Core.Geometry;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Model;
using DropBridge2.Core.Rendering;
using DropBridge2.Rendering;

namespace DropBridge2.Views;

/// <summary>仅绘制副本。预览没有文件夹打开、移除、拖出或保存入口。</summary>
internal sealed partial class SettingsPreview : Border
{
    private readonly SettingsPreviewScene _scene;
    private readonly ClusterPainter _painter = new();
    private readonly Dictionary<string, BubbleView> _views = new();
    private readonly Viewbox _box = new() { Stretch = Stretch.Uniform };
    private readonly Canvas _stage = new() { ClipToBounds = true };
    private readonly Canvas _guides = new() { IsHitTestVisible = false };
    private readonly Button _source = new() { FontSize = 12, Height = 28, Padding = new Thickness(10,0,10,0) };
    private bool _examples;
    private readonly TextBlock _when = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.SlateGray };
    private readonly TextBlock _empty = new() { Text = "气泡已全部进入角落，向左拖动时间轴查看",
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(16) };
    private readonly Slider _time = new() { Maximum = 60, IsMoveToPointEnabled = true, TickFrequency = .5,
        IsSnapToTickEnabled = true, SmallChange = .5, LargeChange = 6, VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _refresh = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly Button _now = new() { Content = "回到现在", Height = 26, Width = 72, FontSize = 12, IsEnabled = false };
    private readonly SolidColorBrush _dark = new(Color.FromRgb(33, 46, 65));
    private readonly SolidColorBrush _light = new(Color.FromRgb(239, 242, 246));
    private readonly CheckBox _toggle = new() { Content = "浅色背景", VerticalAlignment = VerticalAlignment.Center };
    private AppSettings _draft = new();
    private SectorFrame _frame;
    private int _tab, _revision, _radiusDelta;
    private bool _working, _closed;

    public SettingsPreview(IEnumerable<BridgeItem> items)
    {
        _scene = new SettingsPreviewScene(items);
        Background = new SolidColorBrush(Color.FromRgb(245,247,251));
        BorderBrush = new SolidColorBrush(Color.FromRgb(228,232,240));
        BorderThickness = new Thickness(1,0,0,0);
        Padding = new Thickness(22, 16, 22, 16);
        var layout = new DockPanel();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 14), Height = 32 };
        _examples = !_scene.HasItems;
        _source.Content = "使用示例";
        _source.Visibility = _scene.HasItems ? Visibility.Visible : Visibility.Collapsed;
        _source.ToolTip = "当前气泡取自打开设置时的布局副本。示例中「新加入」用初始大小，「常用」模拟打开四次。";
        DockPanel.SetDock(_source, Dock.Right);
        header.Children.Add(_source);
        header.Children.Add(new TextBlock { Text = "实时预览", FontSize = 16, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(40, 59, 87)), VerticalAlignment = VerticalAlignment.Center });
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);

        var footer = new StackPanel();
        var details = new DockPanel { Margin = new Thickness(0, 12, 0, 8) };
        DockPanel.SetDock(_toggle, Dock.Right);
        details.Children.Add(_toggle);
        details.Children.Add(_when);
        footer.Children.Add(details);
        var seek = new DockPanel();
        DockPanel.SetDock(_now, Dock.Right);
        seek.Children.Add(_now);
        _time.Margin = new Thickness(0, 0, 10, 0);
        _time.ToolTip = "模拟 0 到 60 小时未使用，按正常时间计算";
        seek.Children.Add(_time);
        footer.Children.Add(seek);
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);

        var area = new Grid { Background = _dark, ClipToBounds = true };
        area.SizeChanged += (_, _) => area.Clip = new RectangleGeometry(new Rect(new Point(), area.RenderSize), 10, 10);
        _box.Child = _stage;
        area.Children.Add(_box);
        _empty.Foreground = Brushes.White;
        area.Children.Add(_empty);
        layout.Children.Add(area);
        Child = layout;
        _stage.Children.Add(_guides);
        Panel.SetZIndex(_guides, 2);
        _toggle.Click += (_, _) =>
        {
            area.Background = _toggle.IsChecked == true ? _light : _dark;
            _empty.Foreground = _toggle.IsChecked == true ? Brushes.SlateGray : Brushes.White;
        };
        _now.Click += (_, _) => _time.Value = 0;
        _source.Click += (_, _) =>
        {
            _examples = !_examples;
            _source.Content = _examples ? "使用当前气泡" : "使用示例";
            Schedule();
        };
        _time.ValueChanged += (_, _) => { _now.IsEnabled = _time.Value > 0; Schedule(); };
        _refresh.Tick += (_, _) => Refresh();
    }

    public void Update(AppSettings normalized, double radius, int tab, int radiusDelta)
    {
        _radiusDelta = radiusDelta;
        _draft = normalized;
        _frame = new SectorFrame(normalized.Corner, radius, normalized.WallPress);
        _tab = tab;
        Schedule();
    }

    public void ShowCurrent()
    {
        if (!_scene.HasItems) return;
        _examples = false;
        _source.Content = "使用示例";
        _time.Value = 0;
        Schedule();
    }

    // 合并滑块连续变化。未来时间的计算最多一个在途，过时结果不回写。
    private void Schedule()
    {
        _revision++;
        if (!_closed && !_working && !_refresh.IsEnabled) _refresh.Start();
    }

    public void Stop()
    {
        _closed = true;
        _refresh.Stop();
    }

    internal async void Refresh()
    {
        _refresh.Stop();
        if (_closed || _working) return;
        int revision = _revision;
        var settings = _draft;
        var frame = _frame;
        int delta = _radiusDelta;
        bool examples = _examples;
        double hours = _time.Value;
        _working = true;
        try
        {
            var items = hours == 0 ? _scene.Calculate(settings, frame, examples, 0, delta)
                : await Task.Run(() => _scene.Calculate(settings, frame, examples, hours, delta));
            if (!_closed && revision == _revision) Paint(items, hours);
        }
        catch (Exception ex)
        {
            Services.Log.Error("刷新设置预览失败", ex);
            if (!_closed && revision == _revision)
            {
                _stage.Visibility = Visibility.Hidden;
                _empty.Text = "暂时无法预览，请重新调整参数";
                _empty.Visibility = Visibility.Visible;
            }
        }
        finally
        {
            _working = false;
            if (!_closed && revision != _revision) _refresh.Start();
        }
    }

    private void Paint(List<BridgeItem> items, double hours)
    {
        // 保持同一比例尺，调半径时弧线移动。镜像只变换中心点，文字和图标方向不变。
        const double inset = ClusterWindow.Inset;
        double side = GeometryMath.FanRadiusMax + inset * 2;
        // 外观页优先展示气泡细节，常规页用固定比例尺比较半径。
        if (_tab == SettingsWindow.AppearanceTab && items.Count != 0)
            side = Math.Max(220, items.Max(i => Math.Max(i.X!.Value, i.Y!.Value) + i.Radius * 1.08) + inset * 2);
        _box.HorizontalAlignment = _frame.Sx > 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        _box.VerticalAlignment = _frame.Sy > 0 ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        _stage.Width = _stage.Height = side;
        var corner = _frame.Origin(new WorkAreaRect(0, 0, side, side));
        var origin = _frame.ToWorld(new Vec2(inset, inset), corner);
        var walls = WallBounds.Sector(origin, _frame);
        var alive = items.Select(i => i.Id).ToHashSet();
        foreach (var id in _views.Keys.Where(k => !alive.Contains(k)).ToArray())
        {
            _views[id].Detach(_stage);
            _views.Remove(id);
        }
        var views = new List<BubbleView>();
        var positions = new Neighbour[items.Count];
        foreach (var i in items)
        {
            if (!_views.TryGetValue(i.Id, out var view))
            {
                view = new BubbleView(i);
                view.Attach(_stage);
                view.Shape.ToolTip = string.IsNullOrEmpty(i.Path) ? i.DisplayName : i.Path;
                _views.Add(i.Id, view);
            }
            ToolTipService.SetInitialShowDelay(view.Shape, AppSettings.HoverDelayMs);
            positions[views.Count] = new Neighbour(_frame.ToWorld(Pose.Of(i).Center, origin), i.Radius);
            views.Add(view);
        }
        _painter.Paint(views, positions, walls, _draft.GapHalf, _draft);
        _guides.Children.Clear();
        if (_tab == SettingsWindow.LayoutTab)
        {
            var outline = ArcCue.Outline(true);
            outline.Data = ClusterWindow.SectorGeometry(_frame, origin, _frame.Rf);
            _guides.Children.Add(outline);
        }
        _empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _stage.Visibility = Visibility.Visible;
        _empty.Text = "气泡已全部进入角落，向左拖动时间轴查看";
        _when.Text = (hours == 0 ? (_examples ? "示例" : "当前") : $"{hours:0.#} 小时后") + $"  ·  {items.Count} 颗";
    }
}
