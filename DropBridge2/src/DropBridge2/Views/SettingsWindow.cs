using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DropBridge2.Core.Geometry;
using DropBridge2.Core.Model;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Services;
using DropBridge2.Interop;

namespace DropBridge2.Views;

internal sealed partial class SettingsWindow : Window
{
    internal const int LayoutTab = 0, AppearanceTab = 1;
    private StackPanel _panel = new();
    private readonly TabControl _tabs = new();
    private readonly double _shortSide;
    private readonly SettingsPreview _preview;
    private readonly TextBlock _hint = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap,
        Foreground = Brushes.SlateGray, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button _defaults = new()
    {
        Content = "恢复默认设置", Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
        ToolTip = "恢复全部设置（含关闭开机自启），保留文件夹入口。保存后生效。"
    };
    private readonly Dictionary<string, Slider> _sliders = new();
    private readonly Dictionary<string, RadioButton[]> _choices = new();
    private readonly List<Button> _swatches = new();

    public SettingsWindow(AppSettings settings, BridgeService service)
    {
        Result = settings.Clone();
        _shortSide = ScreenResolver.PreferredScreen(IntPtr.Zero).ShortSideDip;
        Result.AutoStart = Services.AutoStart.IsEnabled;
        CapacityHint = service;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/DropBridge2;component/Views/SettingsTheme.xaml", UriKind.Relative)
        });
        Title = "DropBridge2 设置";
        Width = Math.Min(860, SystemParameters.WorkArea.Width - 24);
        Height = Math.Min(620, SystemParameters.WorkArea.Height - 24);
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Microsoft YaHei UI");
        FontSize = 13;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Foreground = (Brush)FindResource("Ink");
        Background = Brushes.White;
        _preview = new SettingsPreview(service.Items);
        Closed += (_, _) => _preview.Stop();
        BuildForm();
        _tabs.SelectedIndex = 0;
        _tabs.SelectionChanged += (_, e) => { if (e.OriginalSource == _tabs) UpdateHint(); };

        var ok = new Button { Content = "保存", Width = 90, IsDefault = true, Margin = new Thickness(10, 0, 0, 0) };
        var cancel = new Button { Content = "取消", Width = 80, IsCancel = true };

        ok.Click += (_, _) =>
        {
            if (!CanFitCurrentBubbles())
            {
                _tabs.SelectedIndex = LayoutTab;
                _preview.ShowCurrent();
                _hint.Foreground = Brushes.Firebrick;
                _hint.Text = "扇区放不下当前气泡，请增大扇区半径或缩小气泡。";
                _sliders["扇区半径"].Focus();
                return;
            }
            if (Result.AutoStart != Services.AutoStart.IsEnabled &&
                !Services.AutoStart.SetEnabled(Result.AutoStart, out var error))
            {
                MessageBox.Show(this, error, "开机自启", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            DialogResult = true;
        };
        cancel.Click += (_, _) => { DialogResult = false; };

        _defaults.Click += (_, _) => RestoreDefaults();
        var buttons = new DockPanel { LastChildFill = false, Margin = new Thickness(14, 12, 24, 12) };
        DockPanel.SetDock(ok, Dock.Right);
        DockPanel.SetDock(cancel, Dock.Right);
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        buttons.Children.Add(_defaults);
        var footer = new Border { BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(0,1,0,0), Child = buttons };
        var root = new DockPanel { Background = Background };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(55, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(45, GridUnitType.Star) });
        var form = new DockPanel { Margin = new Thickness(26, 12, 22, 15) };
        DockPanel.SetDock(_hint, Dock.Bottom);
        form.Children.Add(_hint);
        form.Children.Add(_tabs);
        body.Children.Add(form);
        Grid.SetColumn(_preview, 1);
        body.Children.Add(_preview);
        root.Children.Add(body);
        Content = root;
        UpdateHint();
        _preview.Refresh();
    }

    public AppSettings Result { get; private set; }

    private void RestoreDefaults()
    {
        // 与首次启动共用默认值。保留计时信息，确认前不写磁盘或更改启动项。
        int page = _tabs.SelectedIndex;
        Result = new AppSettings
        {
            SchemaVersion = Result.SchemaVersion,
            LastSettledAt = Result.LastSettledAt,
            LastActiveTicks = Result.LastActiveTicks,
            LastBoot = Result.LastBoot
        };
        RadiusDelta = 0;
        _tabs.Items.Clear();
        _choices.Clear();
        _sliders.Clear();
        _swatches.Clear();
        BuildForm();
        _tabs.SelectedIndex = page;
        UpdateHint();
        _hint.Text = "已恢复全部默认值，点击「保存」后生效。";
    }

    private BridgeService CapacityHint { get; }

    private void AddPage(string title)
    {
        _panel = new StackPanel { Margin = new Thickness(0, 0, 6, 3) };
        _tabs.Items.Add(new TabItem
        {
            Header = title,
            Content = new ScrollViewer { Content = _panel, FontSize = 13, FontWeight = FontWeights.Normal,
                Foreground = (Brush)FindResource("Ink"), Cursor = System.Windows.Input.Cursors.Arrow,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }
        });
    }

    private void BuildForm()
    {
        AddPage("常规");
        AddChoice("屏幕角落", ["左上", "右上", "左下", "右下"], (int)Result.Corner, i => Result.Corner = (Corner)i);
        // 滑块最左一格为自动。其余刻度与真实半径一一对应，不留下无法使用的数值区间。
        const double auto = GeometryMath.FanRadiusMin - 1;
        var radius = AddSlider("扇区半径", auto, GeometryMath.FanRadiusMax,
            Result.FanRadiusFixed == 0 ? auto : Result.FanRadiusFixed, " DIP",
            v => Result.FanRadiusFixed = v == auto ? 0 : v, "F0", v => v == auto ? "自动" : $"{v:0} DIP");
        radius.ToolTip = "滑到最左侧可跟随屏幕大小自动调整";
        AddSection("气泡大小");
        BuildSizing();
        AddSlider("气泡间距", 0, 8, Result.GapHalf * 2, " DIP", v => Result.GapHalf = v / 2);

        AddSection("使用习惯");
        AddSlider("缩小周期", 1, 30, Result.LifetimeDays, " 天", v => Result.LifetimeDays = v);
        var shake = AddCheck("摇晃加速", Result.ShakeToAge, v => Result.ShakeToAge = v);
        shake.IsEnabled = !Result.PauseAging;
        _panel.Children.Add(new TextBlock
        {
            Text = Result.PauseAging ? "老化已暂停，可在托盘菜单中恢复。" : "摇动时加速，停下即止。球心进入角落红圈才移除入口。",
            FontSize = 12, Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 5)
        });
        AddCheck("登录 Windows 时启动", Result.AutoStart, v => Result.AutoStart = v);
        AddPage("外观");
        BuildAppearance();
    }

    // 批量调整在对话框关闭前只影响预览副本。
    public int RadiusDelta { get; private set; }
    private ButtonBase _smaller = null!, _larger = null!, _resetSize = null!;
    private TextBlock _deltaText = null!;

    private void BuildSizing()
    {
        Slider? upper = null;
        var lower = AddSlider("最小半径", AppSettings.SmallestMinimum, AppSettings.LargestMinimum,
            Result.BubbleRadiusMin, " DIP", value =>
            {
                Result.BubbleRadiusMin = value;
                if (upper != null && upper.Value < value + AppSettings.RadiusSpan)
                    upper.Value = value + AppSettings.RadiusSpan;
            }, "F0");
        upper = AddSlider("最大半径", AppSettings.SmallestMaximum, AppSettings.LargestMaximum,
            Result.BubbleRadiusMax, " DIP", value =>
            {
                Result.BubbleRadiusMax = value;
                if (lower.Value > value - AppSettings.RadiusSpan)
                    lower.Value = value - AppSettings.RadiusSpan;
            }, "F0");

        ButtonBase Step(string caption, string tip, int change)
        {
            ButtonBase button = change == 0 ? new Button() :
                new RepeatButton { Delay = 420, Interval = 85, Style = (Style)FindResource("ActionFace") };
            button.Content = caption;
            button.ToolTip = tip;
            button.Width = change == 0 ? 60 : 42;
            button.Height = 29;
            button.FontSize = change == 0 ? 12 : 17;
            button.Padding = new Thickness(0);
            System.Windows.Automation.AutomationProperties.SetName(button, tip);
            button.Click += (_, _) => SetDelta(change == 0 ? 0 : RadiusDelta + change);
            return button;
        }
        _smaller = Step("−", "全部气泡半径减小 1 DIP，按住连续减小", -1);
        _larger = Step("+", "全部气泡半径增大 1 DIP，按住连续增大", 1);
        _resetSize = Step("归零", "取消本次批量调整", 0);
        _deltaText = new TextBlock { TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var row = new DockPanel { ToolTip = "只调整现有气泡，保存后生效。达到上下限的气泡会停在边界。" };
        DockPanel.SetDock(_resetSize, Dock.Right);
        DockPanel.SetDock(_larger, Dock.Right);
        _resetSize.Margin = new Thickness(14, 0, 0, 0);
        row.Children.Add(_resetSize);
        row.Children.Add(_larger);
        row.Children.Add(_smaller);
        row.Children.Add(_deltaText);
        AddRow("全部气泡", row);
    }

    internal void SetDelta(int value)
    {
        RadiusDelta = value;
        _preview.ShowCurrent();
        UpdateHint();
    }

    private void UpdateSizeButtons(AppSettings settings)
    {
        if (_deltaText is null) return;
        var limits = BubbleSizing.DeltaLimits(CapacityHint.Items, settings);
        RadiusDelta = Math.Clamp(RadiusDelta, limits.Min, limits.Max);
        _smaller.IsEnabled = RadiusDelta > limits.Min;
        _larger.IsEnabled = RadiusDelta < limits.Max;
        _resetSize.IsEnabled = RadiusDelta != 0;
        _deltaText.Text = CapacityHint.Items.Count == 0 ? "暂无气泡" : $"{RadiusDelta:+0;−0;0} DIP";
        _deltaText.Foreground = (Brush)FindResource(RadiusDelta == 0 ? "Muted" : "Accent");
    }

    private bool CanFitCurrentBubbles()
    {
        var active = CapacityHint.Settings;
        if (RadiusDelta == 0 && Result.BubbleRadiusMin == active.BubbleRadiusMin &&
            Result.BubbleRadiusMax == active.BubbleRadiusMax && Result.FanRadiusFixed == active.FanRadiusFixed)
            return true;
        if (CapacityHint.Items.Count == 0) return true;
        var probe = Result.Clone();
        probe.Normalize();
        var frame = new SectorFrame(probe.Corner, probe.FanRadiusFor(_shortSide, _shortSide, ClusterWindow.Inset),
            probe.WallPress);
        var items = new SettingsPreviewScene(CapacityHint.Items)
            .Calculate(probe, frame, false, 0, RadiusDelta, out var outcome);
        return outcome.MaxOverlap <= 2 && items.All(i => frame.IsLegal(Pose.Of(i).Center, i.Radius));
    }

    private void AddSection(string title)
    {
        _panel.Children.Add(new TextBlock
        {
            Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, _panel.Children.Count == 0 ? 7 : 10, 0, 5)
        });
    }

    private void AddChoice(string label, string[] names, int value, Action<int> setter)
    {
        var strip = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        var options = _choices[label] = new RadioButton[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            var option = options[i] = new RadioButton { Content = names[i], IsChecked = i == value };
            option.Checked += (_, _) => { setter(index); UpdateHint(); };
            strip.Children.Add(option);
        }
        AddRow(label, new Border { Background = new SolidColorBrush(Color.FromRgb(239,243,248)),
            CornerRadius = new CornerRadius(7), Padding = new Thickness(2), Child = strip });
    }

    private Slider AddSlider(string label, double min, double max, double value, string suffix,
                           Action<double> setter, string format = "F1", Func<double,string>? display = null)
    {
        var slider = _sliders[label] = new Slider
        {
            Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max),
            VerticalAlignment = VerticalAlignment.Center, IsSnapToTickEnabled = true,
            TickFrequency = format == "F0" ? 1 : format == "F1" ? 0.1 : .01,
            IsMoveToPointEnabled = true
        };
        slider.SmallChange = slider.TickFrequency;
        slider.LargeChange = Math.Max(slider.SmallChange, (max - min) / 10);
        System.Windows.Automation.AutomationProperties.SetName(slider, label);
        string Read() => display?.Invoke(slider.Value) ?? (slider.Value.ToString(format, CultureInfo.CurrentCulture) + suffix);
        var text = new TextBlock { Text = Read(), Width = 82, TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("Muted") };
        slider.ValueChanged += (_, _) => { setter(slider.Value); text.Text = Read(); UpdateHint(); };
        var line = new DockPanel();
        DockPanel.SetDock(text, Dock.Right);
        line.Children.Add(text);
        line.Children.Add(slider);
        AddRow(label, line);
        return slider;
    }

    private CheckBox AddCheck(string label, bool value, Action<bool> setter)
    {
        var box = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0) };
        box.Checked += (_, _) => { setter(true); UpdateHint(); };
        box.Unchecked += (_, _) => { setter(false); UpdateHint(); };
        _panel.Children.Add(box);
        return box;
    }

    private void AddRow(string label, UIElement control)
    {
        var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(98) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);
        _panel.Children.Add(grid);
    }

    /// <summary>
    /// 把整个设置面板渲染成 PNG（调试 / 核验用）。
    /// <para>
    /// 这台机器没有系统截屏，而设置面板恰恰是最容易"控件挤出去 / 数值被裁"的地方，
    /// 所以让它自己画一张 —— 和 <c>ClusterWindow.SaveSnapshot</c> 一套做法。
    /// </para>
    /// </summary>
    internal void SaveSnapshot(string path, int page = 0)
    {
        _tabs.SelectedIndex = Math.Clamp(page, 0, _tabs.Items.Count - 1);
        _preview.Refresh();
        UpdateLayout();

        var root = (FrameworkElement)Content;
        double w = root.ActualWidth > 1 ? root.ActualWidth : Width;
        double h = root.ActualHeight > 1 ? root.ActualHeight : 640;

        root.Measure(new Size(w, h));
        root.Arrange(new Rect(0, 0, w, h));
        root.UpdateLayout();

        DpiScale dpi = VisualTreeHelper.GetDpi(root);
        var rtb = new RenderTargetBitmap(
            Math.Max(1, (int)Math.Ceiling(w * dpi.DpiScaleX)),
            Math.Max(1, (int)Math.Ceiling(h * dpi.DpiScaleY)),
            96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);

        rtb.Render(root);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using System.IO.FileStream fs = System.IO.File.Create(path);
        encoder.Save(fs);
    }

    private void UpdateHint()
    {
        var probe = Result.Clone();
        probe.Normalize();

        double rf = probe.FanRadiusFor(_shortSide, _shortSide, ClusterWindow.Inset);
        UpdateSizeButtons(probe);
        _preview.Update(probe, rf, _tabs.SelectedIndex, RadiusDelta);
        double days = (probe.NewBubbleRadius - probe.BubbleRadiusMin) / probe.ShrinkPerHour / 24;
        string life = $"新气泡 {probe.NewBubbleRadius:0.#} DIP  ·  " + (probe.PauseAging ? "老化已暂停" : $"约 {days:0.##} 天缩至最小");
        _hint.Foreground = Brushes.SlateGray;
        _hint.Text = _tabs.SelectedIndex == AppearanceTab
            ? "底色透明度不影响图标和文字。"
            : (probe.FanRadiusFixed == 0 || Math.Abs(rf - probe.FanRadiusFixed) > .5 ? $"实际半径 {rf:0} DIP   ·   " : "") + life;
    }
}
