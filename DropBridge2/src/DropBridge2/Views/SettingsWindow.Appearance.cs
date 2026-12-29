using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DropBridge2.Core.Model;
using DropBridge2.Rendering;

namespace DropBridge2.Views;

internal sealed partial class SettingsWindow
{

    private void BuildAppearance()
    {
        AddSection("气泡底色");
        var palette = new WrapPanel();
        var chips = new Dictionary<int, Button>();
        (string Name, int Rgb)[] colors =
        [
            ("雾蓝", AppSettings.DefaultBubbleColor), ("纯白", 0xFFFFFF), ("薄荷", 0xC4EBD9),
            ("晴蓝", 0xB1D7FF), ("丁香", 0xDAD1FA), ("藕粉", 0xF7CCD9),
            ("杏黄", 0xFFE1A8), ("青灰", 0x445D6A), ("藏蓝", 0x243552), ("炭黑", 0x242832)
        ];
        var hex = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Consolas"),
            FontSize = 14, Foreground = Brushes.DarkSlateGray };
        var sample = new Border { Width = 25, Height = 21, CornerRadius = new CornerRadius(3),
            BorderBrush = Brushes.LightSlateGray, BorderThickness = new Thickness(.7), Margin = new Thickness(0, 0, 9, 0) };

        void ShowSelection()
        {
            foreach (var (rgb, chip) in chips)
            {
                chip.BorderBrush = rgb == Result.BubbleColor ? Brushes.RoyalBlue : Brushes.Transparent;
                chip.BorderThickness = new Thickness(2);
            }
            hex.Text = $"#{Result.BubbleColor:X6}";
            sample.Background = new SolidColorBrush(BubbleAppearance.ColorOf(Result.BubbleColor));
        }

        void Choose(int rgb)
        {
            Result.BubbleColor = rgb;
            ShowSelection();
            UpdateHint();
        }

        foreach (var (name, rgb) in colors)
        {
            var chip = new Button
            {
                ToolTip = $"{name}  #{rgb:X6}", Background = Brushes.Transparent,
                Padding = new Thickness(2), Margin = new Thickness(0, 0, 4, 3), Height = 31, Width = 31,
                Content = new Border { Width = 23, Height = 23, CornerRadius = new CornerRadius(12),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(60, 50, 62, 81)), BorderThickness = new Thickness(1),
                    Background = new SolidColorBrush(BubbleAppearance.ColorOf(rgb)) }
            };
            System.Windows.Automation.AutomationProperties.SetName(chip, name);
            chip.Click += (_, _) => Choose(rgb);
            _swatches.Add(chip);
            palette.Children.Add(chip);
            chips.Add(rgb, chip);
        }
        _panel.Children.Add(palette);
        var pick = new Button { Content = "自定义颜色…", Height = 27, Padding = new Thickness(10, 0, 10, 0),
            Margin = new Thickness(14, 0, 0, 0) };
        pick.Click += (_, _) =>
        {
            using var dialog = new System.Windows.Forms.ColorDialog
            {
                FullOpen = true, AnyColor = true,
                Color = System.Drawing.Color.FromArgb(Result.BubbleColor | unchecked((int)0xFF000000))
            };
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                Choose(dialog.Color.ToArgb() & 0xFFFFFF);
        };
        ShowSelection();
        AddRow("当前颜色", new StackPanel { Orientation = Orientation.Horizontal, Children = { sample, hex, pick } });
        AddSlider("底色不透明度", 0, 100, Result.BubbleOpacity, "%", v => Result.BubbleOpacity = (int)Math.Round(v), "F0");
        AddSection("显示");
        AddChoice("气泡样式", ["纯色", "细描边", "柔和彩色"], (int)Result.Style, i => Result.Style = (BubbleStyle)i);
        AddChoice("文字颜色", ["自动", "深色", "浅色"], (int)Result.LabelColor, i => Result.LabelColor = (LabelTone)i);
    }
}
