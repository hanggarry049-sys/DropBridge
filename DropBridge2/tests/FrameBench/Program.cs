using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DropBridge2.Core.Geometry;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Model;
using DropBridge2.Core.Rendering;
using DropBridge2.Rendering;
using DropBridge2.Interop;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args is ["--junction", var png]) { Junction(png); return; }
        if (args is ["--rim"])
        {
            Console.WriteLine("n layout_p95_ms UI_p95_ms software_p95_ms total_p50_ms total_p95_ms KB_frame KB_before_raster");
            foreach (int n in new[] {16,24}) Run(n, rim: true);
            return;
        }
        if (args is ["--shake"])
        {
            Console.WriteLine("n layout_p95_ms UI_p95_ms software_p95_ms total_p50_ms total_p95_ms KB_frame KB_before_raster");
            foreach (int n in new[] {16,24}) Run(n, true);
            return;
        }
        if (args is ["--motion"]) { DragMetrics(); return; }
        if (args is ["--styles", var folderRoot, var output]) { Styles(folderRoot, output); return; }
        if (args is ["--folders", var sample]) { FolderSample(sample); return; }
        if (args is ["--seam", var file]) { Stills(file, true); return; }
        if (args is ["--drag", var folder]) { DragFilm(folder); return; }
        if (args is [var path]) { Stills(path); return; }
        Console.WriteLine("n layout_p95_ms UI_p95_ms software_p95_ms total_p50_ms total_p95_ms KB_frame KB_before_raster");
        foreach (int n in new[] {16,24,32,64}) Run(n);
    }

    // 逐帧记录同一段连续手势的最大步幅，排查钉住和释放之间的突变。
    private static void DragMetrics()
    {
        var sector = new SectorFrame(Corner.TopLeft, 300, .22);
        foreach (var r in new[] { 15, 30, 48 })
        {
            var big = new BridgeItem { X=130, Y=130, Radius=48 };
            var small = new BridgeItem { X=.78*r, Y=.78*r, Radius=r };
            var drag = new ContactPreview([big, small], big, sector, Pose.Of);
            double minFraction = 1;
            for (int i=130; i>=37; --i)
            {
                drag.Move(new(i,i));
                minFraction=Math.Min(minFraction,drag.At(big).Center.DistanceTo(drag.At(small).Center) / (r+48));
            }
            Console.WriteLine($"corner {r} min={minFraction:F3} big={drag.At(big).Center} small={drag.At(small).Center}");
        }
        foreach (int n in new[] {11, 16, 24})
        {
            int[] sizes = [56,38,23,35,29,48,32,44,19,30,24];
            var frame = new SectorFrame(Corner.TopLeft, n == 11 ? 300 : 400, .22);
            var items = Enumerable.Range(0,n).Select(i => new BridgeItem { Radius = n == 11 ? sizes[i] : 28 + i%5 }).ToList();
            SettleEngine.TidyAll(items, frame, new AppSettings());
            var held = items[n == 11 ? 5 : 0];
            var drag = new ContactPreview(items, held, frame, Pose.Of);
            double pointerStep = 0, heldStep = 0, neighborStep = 0, slip = 0, overlap = 0, repeat = 0;
            Vec2 prev = new(201,112);
            drag.Move(prev);
            var prior = items.Select(i => drag.At(i).Center).ToArray();
            for (int k = 1; k <= 360; k++)
            {
                double t = k * Math.Tau / 360;
                Vec2 point = new(121 + 80 * Math.Cos(t),112 + 69 * Math.Sin(t * 2));
                pointerStep = Math.Max(pointerStep,point.DistanceTo(prev));
                drag.Move(point);
                for (int i = 0; i < n; i++)
                {
                    var p = drag.At(items[i]).Center;
                    double delta = p.DistanceTo(prior[i]);
                    if (items[i] == held) heldStep = Math.Max(heldStep,delta);
                    else neighborStep = Math.Max(neighborStep,delta);
                    prior[i] = p;
                    for (int j = 0; j < i; j++)
                    {
                        var diff = GeometryMath.MinDist(items[i].Radius, items[j].Radius) - p.DistanceTo(prior[j]);
                        overlap = Math.Max(overlap, diff);
                    }
                }
                slip = Math.Max(slip,drag.At(held).Center.DistanceTo(point));
                prev = point;
            }
            drag.Move(prev);
            for (int i = 0; i < n; i++)
                repeat = Math.Max(repeat,drag.At(items[i]).Center.DistanceTo(prior[i]));
            Console.WriteLine($"n={n} pointer={pointerStep:F3} held={heldStep:F3} neighbor={neighborStep:F3} slip={slip:F3} overlap={overlap:F3} sameTarget={repeat:F3}");
        }
    }

    // 以同一条指针轨迹经过密集簇中心，包含碰撞、重绘、文字排版以及 150% DPI 软件光栅化。
    static void Run(int n, bool shake = false, bool rim = false)
    {
        const double dip = 400;
        var frame = new SectorFrame(Corner.TopLeft, dip, .22);
        var painter = new ClusterPainter();
        var settings = new AppSettings();
        var items = Enumerable.Range(0,n).Select(i => new BridgeItem {
            DisplayName = "素材" + i, Radius = (n <= 24 ? 28 : n == 32 ? 24 : 17) + i % 5
        }).ToList();
        SettleEngine.TidyAll(items,frame,settings);
        if (rim)
        {
            for (int i = 0; i < 10; i++)
            {
                double angle = (i + .5) * Math.PI / 20;
                items[i].X = 375 * Math.Cos(angle);
                items[i].Y = 375 * Math.Sin(angle);
            }
            SettleEngine.Settle(items, frame, settings, TimeSpan.Zero);
        }
        var drag = new ContactPreview(items,items[0],frame,Pose.Of);
        var service = new DropBridge2.Core.Services.BridgeService(settings,frame);
        service.ReplaceAll(items);
        var boost = new ShakeBoost();
        var surface = new Canvas { Width = dip, Height = dip };
        var views = items.Select(i => new BubbleView(i)).ToArray();
        foreach (var v in views) v.Attach(surface);
        var positions = new Neighbour[n];
        var walls = WallBounds.Sector(Vec2.Zero, frame);
        var bitmap = new RenderTargetBitmap(600,600,144,144,PixelFormats.Pbgra32);
        const int samples = 150;
        double[] layout = new double[samples], paint = new double[samples], raster = new double[samples], total = new double[samples];
        long bytes = 0, managed = 0;
        for (int k = -36; k < samples; ++k)
        {
            double t = k * Math.PI / 60;
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            Vec2 pointer = new(121 + 80 * Math.Cos(t),112 + 69 * Math.Sin(t * 2));
            if (rim)
            {
                double theta = .785 + .70 * Math.Sin(t*.65);
                pointer = new Vec2(Math.Cos(theta), Math.Sin(theta)) * 388;
            }
            if (shake)
            {
                long ms = (k+36)*1000/60;
                pointer = new(121 + 24 * Math.Sin(6*t),112);
                boost.Sample(pointer, ms, frame, settings, false);
                drag = boost.AdvanceDrag(service, drag, items[0], pointer);
                boost.Animate(ms, true);
            }
            drag.Move(pointer);
            long moved = Stopwatch.GetTimestamp();
            for(int j = 0; j < n; ++j)
            {
                var p = boost.Display(drag.At(items[j]),j,frame);
                positions[j] = new(p.Center,p.Radius);
            }
            painter.Paint(views,positions,walls,1.45);
            surface.Measure(new Size(dip,dip));
            surface.Arrange(new Rect(0,0,dip,dip));
            surface.UpdateLayout();
            long painted = Stopwatch.GetTimestamp();
            if (k>=0) managed += GC.GetAllocatedBytesForCurrentThread()-before;
            bitmap.Clear();
            bitmap.Render(surface);
            long end = Stopwatch.GetTimestamp();
            if(k<0) continue;
            layout[k] = Stopwatch.GetElapsedTime(start,moved).TotalMilliseconds;
            paint[k] = Stopwatch.GetElapsedTime(moved,painted).TotalMilliseconds;
            raster[k] = Stopwatch.GetElapsedTime(painted,end).TotalMilliseconds;
            total[k] = Stopwatch.GetElapsedTime(start,end).TotalMilliseconds;
            bytes += GC.GetAllocatedBytesForCurrentThread()-before;
        }
        double P95(double[] a) => a.Order().ElementAt((int)(.95*samples));
        Console.WriteLine($"{n} {P95(layout):F3} {P95(paint):F3} {P95(raster):F3} {total.Order().ElementAt(samples/2):F3} {P95(total):F3} {bytes/1024.0/samples:F1} {managed/1024.0/samples:F1}");
    }

    // 指定隔离目录中的 1..6 子目录用于检查缩略图、快照重载和三种样式。
    static void Styles(string root, string output)
    {
        var frame = new SectorFrame(Corner.TopLeft, 240, .22);
        string[] names = ["项目", "素材", "灵感", "设计稿", "归档", "图片"];
        int[] radii = [58, 41, 38, 49, 34, 39];
        var items = new List<BridgeItem>();
        for (int i = 0; i < names.Length; i++)
        {
            string path = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, (i + 1).ToString()));
            string png = ShellIcon.CaptureAsync(path).GetAwaiter().GetResult() ?? throw new InvalidOperationException(path);
            var image = ShellIcon.Decode(png) ?? throw new InvalidOperationException("Snapshot decode failed");
            Console.WriteLine($"{names[i]} {image.PixelWidth}x{image.PixelHeight}, PNG {Convert.FromBase64String(png).Length} bytes");
            items.Add(new BridgeItem { Id = $"example-{i}", DisplayName = names[i], Path = path,
                Radius = radii[i], IconPng = png });
        }
        var settings = new AppSettings();
        SettleEngine.TidyAll(items, frame, settings);
        items = System.Text.Json.JsonSerializer.Deserialize<List<BridgeItem>>(
            System.Text.Json.JsonSerializer.Serialize(items))!;
        foreach (var i in items) i.Path = "offline";
        var surface = new Canvas { Width = 810, Height = 282, Background = new SolidColorBrush(Color.FromRgb(33,46,65)) };
        string[] captions = ["纯色", "细描边", "柔和彩色"];
        for (int k = 0; k < 3; ++k)
        {
            settings.Style = (BubbleStyle)k;
            var canvas = new Canvas { Width = 252, Height = 242 };
            Canvas.SetLeft(canvas, k * 270 + 8);
            Canvas.SetTop(canvas, 39);
            surface.Children.Add(canvas);
            var caption = new TextBlock { Text = captions[k], FontSize = 15, Foreground = Brushes.White,
                FontFamily = new FontFamily("Microsoft YaHei UI") };
            Canvas.SetLeft(caption, k * 270 + 16);
            Canvas.SetTop(caption, 12);
            surface.Children.Add(caption);
            var views = items.Select(i => new BubbleView(i)).ToArray();
            foreach (var v in views) v.Attach(canvas);
            var poses = items.Select(i => new Neighbour(Pose.Of(i).Center + new Vec2(8,8),i.Radius)).ToArray();
            new ClusterPainter().Paint(views, poses, new(8,8,248,248), settings.GapHalf, settings);
        }
        surface.Measure(new(810,282));
        surface.Arrange(new(0,0,810,282));
        surface.UpdateLayout();
        var shot = new RenderTargetBitmap(1620,564,192,192,PixelFormats.Pbgra32);
        shot.Render(surface);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(shot));
        using var file = System.IO.File.Create(output);
        encoder.Save(file);
    }

    // 仅使用公开的 Windows 已知目录，不读取用户条目或枚举目录内容。
    static void FolderSample(string path)
    {
        (Environment.SpecialFolder Folder, string Name)[] choices =
        [
            (Environment.SpecialFolder.MyDocuments, "文档"),
            (Environment.SpecialFolder.MyPictures, "图片"),
            (Environment.SpecialFolder.MyMusic, "音乐"),
            (Environment.SpecialFolder.DesktopDirectory, "桌面"),
            (Environment.SpecialFolder.MyVideos, "视频"),
            (Environment.SpecialFolder.Windows, "系统"),
            (Environment.SpecialFolder.Favorites, "收藏夹"),
            (Environment.SpecialFolder.ProgramFiles, "程序")
        ];
        var entries = new List<BridgeItem>();
        foreach (var (folder, name) in choices)
        {
            var realPath = Environment.GetFolderPath(folder);
            if (string.IsNullOrEmpty(realPath)) continue;
            var png = ShellIcon.CaptureAsync(realPath).GetAwaiter().GetResult();
            var icon = ShellIcon.Decode(png);
            if (icon is not BitmapSource bitmap || !bitmap.IsFrozen || icon == ShellIcon.Placeholder)
                throw new InvalidOperationException($"Shell icon was not loaded for {name}");
            Console.WriteLine($"{name} {bitmap.PixelWidth} x {bitmap.PixelHeight}");
            entries.Add(new BridgeItem { Path = realPath, DisplayName = name, IconPng = png });
        }
        Console.WriteLine($"{SystemFonts.IconFontFamily.Source} {SystemFonts.IconFontSize} DIP");
        if (entries.Count == 0) throw new InvalidOperationException("No known folders");
        Stills(path, examples: entries);
    }

    // 三球接缝放大五倍。左至右分别采用 2.9、1.1 和 0 DIP 缝宽。
    static void Junction(string path)
    {
        const int w = 234, h = 81, scale = 5;
        var surface = new Canvas { Width=w, Height=h, Background = new SolidColorBrush(Color.FromRgb(33,46,65)) };
        for (int i=0; i<3; ++i)
        {
            var area = new Canvas {Width=77,Height=h,ClipToBounds=true};
            Canvas.SetLeft(area,78*i);
            surface.Children.Add(area);
            double a= i==0 ? 54:62, b=i==0 ? 45:39, c=i==0 ? 34:29;
            double d = .8*(b+c), e = .8*(a+b), f = .8*(a+c);
            double x = (e*e+d*d-f*f)/(2*d), y = Math.Sqrt(e*e-x*x);
            double tx = SoftCell.Boundary(b,c,d);
            double ty = (e*SoftCell.Boundary(b,a,e)-tx*x)/y;
            Vec2 Map(double px, double py) => new(38+px-tx,41+ty-py);
            Neighbour[] scene = [new(Map(x,y),a),new(Map(0,0),b),new(Map(d,0),c)];
            var cluster = new SoftCell.Cluster();
            cluster.Trace(scene, i==0 ? 1.45 : i==1 ? .55 : 0, new(-160,-160,200,200));
            for(int j=0;j<3;j++)
            {
                area.Children.Add(new System.Windows.Shapes.Path { Data=CellRenderer.ToGeometry(cluster[j]),
                    Fill=new SolidColorBrush(Color.FromRgb(205,211,221)) });
            }
        }
        surface.Measure(new(w,h));
        surface.Arrange(new(0,0,w,h));
        surface.UpdateLayout();
        var bitmap=new RenderTargetBitmap(w*scale,h*scale,96*scale,96*scale,PixelFormats.Pbgra32);
        bitmap.Render(surface);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream=System.IO.File.Create(path);
        encoder.Save(stream);
    }

    static void Stills(string path, bool detail = false, List<BridgeItem>? examples = null)
    {
        var painter = new ClusterPainter();
        var settings = new AppSettings();
        var frame = new SectorFrame(Corner.TopLeft, 300, settings.WallPress);
        int width = detail ? 356 : 680, height = detail ? 140 : 300, scale = detail ? 3 : 2;
        var surface = new Canvas { Width = width, Height = height, Background = Brushes.SlateGray };
        for (int group = 0; group < 2; ++group)
        {
            var canvas = new Canvas { Width = 340, Height = 300,
                Background = group == 0 && !detail ? Brushes.WhiteSmoke : new SolidColorBrush(Color.FromRgb(33, 46, 65)) };
            var frameView = new Canvas { Width = width / 2.0 - (detail && group == 0 ? 1 : 0), Height = height, ClipToBounds = true };
            Canvas.SetLeft(frameView, width / 2.0 * group);
            Canvas.SetTop(canvas, detail ? -104 : 0);
            frameView.Children.Add(canvas);
            surface.Children.Add(frameView);
            int[] sizes = group == 0 && !detail ? [30,28,29,30,31,32,28,29,30,31,32,28,29,30,31,32]
                : [56, 38, 23, 35, 29, 48, 32, 44, 19, 30, 24];
            string[] names = ["项目","灵感","相册","资料","设计","归档","壁纸","图片","文档","素材","合同","参考","草稿","下载","音乐","笔记"];
            var items = sizes.Select((r,i) => new BridgeItem { DisplayName=names[i], Radius=r }).ToList();
            if (examples != null)
            {
                int[] radii = [56, 44, 37, 38, 46, 30, 33, 42];
                items = examples;
                for (int i = 0; i < items.Count; ++i) items[i].Radius = radii[i];
            }
            SettleEngine.TidyAll(items,frame,settings);
            var views = items.Select(i => new BubbleView(i)).ToArray();
            foreach (var v in views) v.Attach(canvas);
            var scene = items.Select(i => new Neighbour(Pose.Of(i).Center + new Vec2(8,8),i.Radius)).ToArray();
            painter.Paint(views,scene,new(8,8,308,308),1.45);
            if (!detail || group != 1) continue;
            var cluster = new SoftCell.Cluster();
            cluster.Trace(scene,settings.GapHalf,new(8,8,308,308));
            var ink = new SolidColorBrush(Color.FromRgb(206, 65, 51));
            for (int i = 0; i < 2; ++i)
            {
                var c = cluster[i];
                var from = c.Start;
                foreach (var seg in c.Segments)
                {
                    if (seg.Peer == 1 - i)
                    {
                        Console.WriteLine($"{names[i]} {from} to {seg.To} length {from.DistanceTo(seg.To):F6}");
                        var n = (scene[i].Center - scene[1-i].Center).WithLength(1);
                        foreach (var p in new[] { from, seg.To })
                        {
                            var q = p + n * 14;
                            canvas.Children.Add(new System.Windows.Shapes.Line
                            {
                                X1 = p.X, Y1 = p.Y, X2 = q.X, Y2 = q.Y,
                                Stroke = ink, StrokeThickness = .8
                            });
                            var dot = new System.Windows.Shapes.Ellipse { Width = 2.6, Height = 2.6, Fill = ink };
                            Canvas.SetLeft(dot, p.X - 1.3);
                            Canvas.SetTop(dot, p.Y - 1.3);
                            canvas.Children.Add(dot);
                        }
                    }
                    from = seg.To;
                }
            }
        }
        surface.Measure(new(width,height));
        surface.Arrange(new(0,0,width,height));
        surface.UpdateLayout();
        var target = new RenderTargetBitmap(width*scale,height*scale,96*scale,96*scale,PixelFormats.Pbgra32);
        target.Render(surface);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        using var output = System.IO.File.Create(path);
        encoder.Save(output);
    }

    // 用真实拖动预览和 WPF 路径生成独立演示。只对内存条目施加一条可重复的轨迹。
    private static void DragFilm(string folder)
    {
        System.IO.Directory.CreateDirectory(folder);
        var painter = new ClusterPainter();
        var settings = new AppSettings();
        var frame = new SectorFrame(Corner.TopLeft, 300, settings.WallPress);
        var canvas = new Canvas { Width = 316, Height = 316,
            Background = new SolidColorBrush(Color.FromRgb(33, 46, 65)) };
        int[] sizes = [56,38,23,35,29,48,32,44,19,30,24];
        string[] names = ["项目","灵感","相册","资料","设计","归档","壁纸","图片","文档","素材","合同"];
        var items = sizes.Select((r,i) => new BridgeItem { DisplayName = names[i], Radius = r }).ToList();
        SettleEngine.TidyAll(items,frame,settings);
        var views = items.Select(i => new BubbleView(i)).ToArray();
        foreach (var v in views) v.Attach(canvas);
        var drag = new ContactPreview(items,items[5],frame,Pose.Of);
        var cursor = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 0,0 L 1,17 L 5,13 L 8,20 L 11,18.5 L 8,12 L 14,12 Z"),
            Stroke = Brushes.White, StrokeThickness = 1, Fill = Brushes.Black
        };
        canvas.Children.Add(cursor);
        var target = new RenderTargetBitmap(948,948,288,288,PixelFormats.Pbgra32);
        var scene = new Neighbour[items.Count];
        Vec2 start = drag.At(items[5]).Center;
        Vec2[] path = [start, new(123,96), new(94,134), new(161,140), new(210,94), new(161,79)];
        for (int k = 0; k <= 210; k++)
        {
            double at = Math.Clamp((k - 15) / 36.0, 0, path.Length-1);
            int i = Math.Min((int)at,path.Length-2);
            double u = at - i;
            Vec2 pointer = path[i] + (path[i+1] - path[i]) * (u*u*(3-2*u));
            if (k > 15 && k <= 195) drag.Move(pointer);
            for (int j = 0; j < items.Count; j++)
            {
                var pose = drag.At(items[j]);
                scene[j] = new(pose.Center + new Vec2(8,8),pose.Radius);
            }
            painter.Paint(views,scene,new(8,8,308,308),settings.GapHalf,settings);
            Canvas.SetLeft(cursor, pointer.X+18);
            Canvas.SetTop(cursor, pointer.Y+8);
            canvas.Measure(new(316,316));
            canvas.Arrange(new(0,0,316,316));
            canvas.UpdateLayout();
            target.Clear();
            target.Render(canvas);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(target));
            using var output = System.IO.File.Create(System.IO.Path.Combine(folder,$"{k:D3}.png"));
            encoder.Save(output);
        }
    }
}
