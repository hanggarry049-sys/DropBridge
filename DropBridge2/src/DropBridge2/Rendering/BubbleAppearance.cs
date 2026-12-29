using System.Windows.Media;
using DropBridge2.Core.Model;

namespace DropBridge2.Rendering;

/// <summary>纯色画刷，不使用阴影、模糊或逐帧滤镜。</summary>
internal readonly record struct BubbleAppearance(int Rgb, int Opacity, BubbleStyle Style, LabelTone Label)
{
    public static readonly BubbleAppearance Default = From(new AppSettings());
    public static BubbleAppearance From(AppSettings settings) =>
        new(settings.BubbleColor, settings.BubbleOpacity, settings.Style, settings.LabelColor);

    private static readonly int[] Tints = [0x9CCBFE, 0x8DD9C0, 0xFFCE86, 0xE5A9CC, 0xB9ADF4, 0x84D7E2];

    // 跟随条目固定配色，拖动换位、预览和重启都不会重新分配颜色。
    public static int TintIndex(string id)
    {
        uint h = 2166136261;
        foreach (char c in id) h = unchecked((h ^ c) * 16777619);
        return (int)(h % Tints.Length);
    }

    public static Color ColorOf(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private static Color Mix(Color a, Color b, double t)
    {
        byte Channel(byte x, byte y) => (byte)Math.Round(x + (y - x) * t);
        return Color.FromRgb(Channel(a.R, b.R), Channel(a.G, b.G), Channel(a.B, b.B));
    }

    public Color Fill(int index)
    {
        var color = ColorOf(Rgb);
        if (Style == BubbleStyle.Pastel) color = Mix(color, ColorOf(Tints[index % Tints.Length]), .5);
        // 分层窗口中完全透明的像素不接收点击，保留最低一档命中透明度。
        color.A = (byte)Math.Max(1, (Opacity * 255 + 50) / 100);
        return color;
    }

    public static Color Hover(Color fill)
    {
        var c = Mix(fill, Light(fill) ? ColorOf(0x73AFFF) : Colors.White, .23);
        c.A = (byte)Math.Min(255, fill.A + 28);
        return c;
    }

    private static bool Light(Color c) => .2126 * c.ScR + .7152 * c.ScG + .0722 * c.ScB > .27;

    public Color Text(Color fill) =>
        Label == LabelTone.Light || (Label == LabelTone.Auto && !Light(fill))
            ? ColorOf(0xFAFCFF) : Light(fill) && Label == LabelTone.Auto && fill.ScG > .62f
                ? ColorOf(0x3D4A61) : ColorOf(0x182332);

    public Color Edge(Color fill) =>
        Light(fill) ? Color.FromArgb(155, 81, 101, 130) : Color.FromArgb(174, 221, 232, 247);
}
