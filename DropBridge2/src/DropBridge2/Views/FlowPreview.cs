using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DropBridge2.Core.Geometry;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Model;
using DropBridge2.Core.Rendering;
using DropBridge2.Rendering;

namespace DropBridge2.Views;

/// <summary>一份完全独立的时间轴。用生产求解器、生产绘制器，绝不引用用户的可写条目。</summary>
internal sealed class FlowPreview : Window
{
    private readonly ClusterPainter _painter = new();
    private readonly Canvas _stage = new() { Width = 330, Height = 330, ClipToBounds = true };
    private readonly AppSettings _settings;
    private readonly List<BridgeItem> _items = [];
    private readonly Dictionary<BridgeItem, BubbleView> _views = [];
    private readonly Slider _time = new() { Maximum = 60, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _clock = new() { Width = 100, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
    private readonly Button _play = new() { Content = "暂停", Width = 68, Height = 28 };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Stopwatch _elapsed = new();
    private const int StepsPerHour = 6;
    private readonly List<Dictionary<BridgeItem, Pose>> _timeline = [];
    private static readonly SectorFrame Frame = new(Corner.TopLeft, 300, 0.22);

    public FlowPreview(AppSettings settings)
    {
        _settings = settings.Clone();
        _settings.Normalize();
        _settings.TimeWarp = 1;
        Title = "DropBridge2  ·  流动预览";
        FontFamily = new FontFamily("Microsoft YaHei UI");
        Width = 456;
        Height = 548;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        Background = Brushes.White;
        var stack = new StackPanel { Margin = new Thickness(24, 18, 24, 12) };
        stack.Children.Add(new TextBlock { Text = "气泡如何向内流动", FontSize = 19, FontWeight = FontWeights.SemiBold });
        stack.Children.Add(new TextBlock { Text = "用示例文件夹预演 60 小时。拖动时间轴可反复查看。", FontSize = 13,
            Foreground = Brushes.SlateGray, Margin = new Thickness(0, 5, 0, 14) });
        _stage.HorizontalAlignment = HorizontalAlignment.Left;
        var backdrop = new SolidColorBrush(Color.FromRgb(33, 46, 65));
        var border = new Border { Child = _stage, Background = backdrop };
        stack.Children.Add(border);
        var tools = new DockPanel { Margin = new Thickness(0, 12, 0, 12) };
        _play.Click += (_, _) => { if (_timer.IsEnabled) Stop(); else Play(); };
        DockPanel.SetDock(_clock, Dock.Right);
        tools.Children.Add(_play);
        tools.Children.Add(_clock);
        _time.Margin = new Thickness(12, 0, 0, 0);
        tools.Children.Add(_time);
        stack.Children.Add(tools);
        var light = new CheckBox { Content = "浅色背景" };
        light.Checked += (_, _) => border.Background = new SolidColorBrush(Color.FromRgb(238, 242, 247));
        light.Unchecked += (_, _) => border.Background = backdrop;
        stack.Children.Add(light);
        Content = stack;
        _time.ValueChanged += (_, _) => Seek(_time.Value);
        _time.PreviewMouseLeftButtonDown += (_, _) => Stop();
        _timer.Tick += (_, _) =>
        {
            double delta = _elapsed.Elapsed.TotalSeconds;
            _elapsed.Restart();
            _time.Value = Math.Min(_time.Maximum, _time.Value + delta * 4);
            if (_time.Value >= _time.Maximum) Stop();
        };
        Loaded += (_, _) => Play();
        Closed += (_, _) => Stop();
        Seek(0);
    }

    private void Play()
    {
        if (_time.Value >= _time.Maximum) _time.Value = 0;
        _play.Content = "暂停";
        _elapsed.Restart();
        _timer.Start();
    }

    private void Stop()
    {
        _timer.Stop();
        _play.Content = _time.Value >= _time.Maximum ? "重播" : "播放";
    }

    private void ResetScene()
    {
        foreach (var view in _views.Values) view.Detach(_stage);
        _views.Clear();
        _items.Clear();
        _timeline.Clear();
        (string Name, double X, double Y, double R)[] seeds =
        [
            ("项目资料", 46, 46, 52), ("灵感", 116, 40, 39), ("收件箱", 41, 119, 43),
            ("合同", 106, 111, 33), ("草稿", 160, 90, 23), ("周报", 173, 28, 21),
            ("参考图", 29, 179, 27), ("素材库", 197, 153, 47), ("发票", 126, 198, 27),
            ("设计稿", 235, 47, 40), ("归档", 53, 244, 38)
        ];
        foreach (var seed in seeds)
        {
            var item = new BridgeItem { DisplayName = seed.Name, X = seed.X, Y = seed.Y,
                Radius = _settings.BubbleRadiusMin + (seed.R - 14) / 46 *
                    (Math.Min(64, _settings.BubbleRadiusMax) - _settings.BubbleRadiusMin) };
            _items.Add(item);
            var view = new BubbleView(item);
            view.Attach(_stage);
            _views[item] = view;
        }
        SettleEngine.Settle(_items, Frame with { WallPress = _settings.WallPress }, _settings, TimeSpan.Zero);
    }

    private void Seek(double hour)
    {
        var frame = Frame with { WallPress = _settings.WallPress };
        if (_timeline.Count == 0)
        {
            ResetScene();
            _timeline.Add(_items.ToDictionary(i => i, Pose.Of));
        }

        // 只向前计算固定十分钟步长。回拖、跳转、低帧率播放都读取同一条物理轨迹。
        double at = hour * StepsPerHour;
        int first = (int)Math.Floor(at), last = (int)Math.Ceiling(at);
        while (_timeline.Count <= last)
        {
            BubbleFlow.Advance(_items, frame, _settings, TimeSpan.FromMinutes(60 / StepsPerHour));
            _timeline.Add(_items.ToDictionary(i => i, Pose.Of));
        }

        var from = _timeline[first];
        var to = _timeline[last];
        foreach (var (item, view) in _views)
            if (!from.ContainsKey(item)) view.Update(null, null);

        var positions = new List<Neighbour>();
        foreach (var (item, start) in from)
        {
            var end = to.GetValueOrDefault(item, Pose.Of(item));
            var pose = Pose.Lerp(start, end, at - first);
            positions.Add(new Neighbour(pose.Center + new Vec2(8,8), pose.Radius));
        }
        _clock.Text = $"{hour:F1} 小时";
        _painter.Paint(from.Keys.Select(i => _views[i]).ToList(), positions.ToArray(),
            WallBounds.Sector(new(8,8), Frame), _settings.GapHalf, _settings);
    }

    internal void RenderFrames(string directory)
    {
        System.IO.Directory.CreateDirectory(directory);
        var shot = new Grid { Width = 480, Height = 352, Background = new SolidColorBrush(Color.FromRgb(33, 46, 65)) };
        ((Border)_stage.Parent).Child = null;
        _stage.VerticalAlignment = VerticalAlignment.Top;
        shot.Children.Add(_stage);
        var caption = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 0, 22, 22), Width = 150 };
        var number = new TextBlock { FontSize = 32, FontFamily = new FontFamily("Segoe UI Light"), Foreground = Brushes.White, TextAlignment = TextAlignment.Right };
        caption.Children.Add(new TextBlock { Text = "DropBridge  2.8.0", FontSize = 14, Foreground = Brushes.LightSteelBlue,
            FontFamily = new FontFamily("Segoe UI Semibold"), TextAlignment = TextAlignment.Right });
        caption.Children.Add(number);
        var meter = new Border { Height = 2, Background = Brushes.Goldenrod, HorizontalAlignment = HorizontalAlignment.Left };
        caption.Children.Add(new Grid { Background = Brushes.SlateGray, Height = 2, Margin = new Thickness(0, 10, 0, 0), Children = { meter } });
        shot.Children.Add(caption);
        for (int i = 0; i <= 360; ++i)
        {
            double hour = i / 6.0;
            Seek(hour);
            number.Text = $"{hour:F1} h";
            meter.Width = 150 * hour / 60;
            shot.Measure(new Size(480, 352));
            shot.Arrange(new Rect(0, 0, 480, 352));
            shot.UpdateLayout();
            var image = new RenderTargetBitmap(960, 704, 192, 192, PixelFormats.Pbgra32);
            image.Render(shot);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream = System.IO.File.Create(System.IO.Path.Combine(directory, $"{i:D3}.png"));
            encoder.Save(stream);
        }
    }
}
