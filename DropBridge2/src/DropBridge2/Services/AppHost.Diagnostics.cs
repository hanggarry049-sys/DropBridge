using System.Windows;
using System.Windows.Threading;
using DropBridge2.Core.Geometry;
using DropBridge2.Core.Lifecycle;
using DropBridge2.Core.Interaction;
using DropBridge2.Core.Model;
using DropBridge2.Core.Persistence;
using DropBridge2.Core.Services;
using DropBridge2.Interop;
using DropBridge2.Views;

namespace DropBridge2.Services;

internal sealed partial class AppHost
{
    // 隔离条目，保留实际窗口的悬停检测、显示器检查与前台轮询，不挂托盘或文件监听。
    private async Task MeasureIdleAsync(ClusterWindow window, string report)
    {
        try
        {
            NativeMethods.AddExStyle(new System.Windows.Interop.WindowInteropHelper(window).Handle,
                                     NativeMethods.WS_EX_TRANSPARENT);
            _visible = true;
            Advance(TimeSpan.Zero);
            _pulse.Tick += (_, _) => Pulse();
            _pulse.Start();
            await Task.Delay(3000);
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            var start = process.TotalProcessorTime;
            long frames = window.RenderPasses;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            await Task.Delay(20000);
            process.Refresh();
            double cpu = (process.TotalProcessorTime - start).TotalSeconds / clock.Elapsed.TotalSeconds * 100;
            System.IO.File.WriteAllText(report,
                $"items={window.Service.Items.Count} seconds={clock.Elapsed.TotalSeconds:F2} " +
                $"logical_cpus={Environment.ProcessorCount} cpu_one_core={cpu:F3}% cpu_all={cpu/Environment.ProcessorCount:F4}% " +
                $"working_set={process.WorkingSet64 / 1048576.0:F1}MiB cluster_renders={window.RenderPasses-frames}");
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            Log.Error("静止窗口测试失败", ex);
            Application.Current.Shutdown(1);
        }
    }

    /// <summary>
    /// <c>--shot=&lt;路径&gt; [--bg=#RRGGBB]</c>：渲染一张快照然后退出。
    /// <c>--selftest=&lt;路径&gt;</c>：跑一遍界面层冒烟测试并写结果。
    /// 用来核对视觉 / 验交互，不需要坐在电脑前点。
    /// </summary>
    private void SetupSnapshotIfRequested()
    {
        string? shot = ArgValue("--shot=");
        string? selftest = ArgValue("--selftest=");
        string? settingsShot = ArgValue("--shot-settings=");
        string? proptest = ArgValue("--proptest=");
        if ((shot is null && selftest is null && settingsShot is null && proptest is null) || _window is null) return;

        System.Windows.Media.Color? bg = ParseColor(ArgValue("--bg="));

        // 冒烟测试会清空并重新填数据，截图会重排一次 —— 两者都只该"看一看"，
        // 绝不能把结果写回用户正在用的那份数据（尤其是正式实例还开着的时候）


        // 回放动效最长 760ms（SettleEngine 的 clamp 上限），等它播完再拍，
        // 否则拍到的是插值中间态 —— 泡看着是散开的，容易误判成"没压实"
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        timer.Tick += async (_, _) =>
        {
            timer.Stop();

            // --proptest：真光标探针（要跑好几秒，自己管退出），别和下面那些一次性任务混在一起
            if (proptest is not null)
            {
                _ = RunProbeAsync(_window!, proptest);
                return;
            }

            try
            {
                // --empty：只在内存里清空，拍"空状态"的样子（不动盘）
                if (HasFlag("--empty") && _service is not null)
                {
                    _service.Clear();
                    _window!.SyncViews();
                    _window.Render();
                }

                // --reflow：只在内存里清掉锚点重排一次（等价托盘「整理排列」），
                // 用来拍"全量落位"的样子，不必去改盘上的 items.json
                if (HasFlag("--reflow") && _window is not null) _window.Tidy();

                // --armed：亮起拖入提示，核对它是扇形而不是方形
                if (HasFlag("--armed") && _window is not null) _window.ShowDropPreview(true);

                // --drag：摆出"正在拖"的样子（扇形边界 + 移除靶 + 跟手副本）
                if (shot is not null && ArgValue("--drag-frames=") is { } frames)
                    _window!.RecordDrag(frames, bg ?? System.Windows.Media.Color.FromRgb(33, 46, 65), HasFlag("--shake"), HasFlag("--rim-demo"));
                else if (HasFlag("--drag") && _window is not null) _window.ShowDragPreview();

                if (selftest is not null)
                {
                    string report = await _window!.RunSmokeTestAsync();
                    System.IO.File.WriteAllText(selftest, report, System.Text.Encoding.UTF8);
                    if (report.Contains("  FAIL ")) { Application.Current.Shutdown(2); return; }
                }

                if (ArgValue("--tray-shot=") is { } trayPath)
                {
                    static void Ignore() { }
                    using var menu = new TrayMenu(Ignore, Ignore, Ignore, Ignore, Ignore, Ignore, Ignore, Ignore, () => !HasFlag("--empty"));
                    menu.SetPaused(HasFlag("--paused"));
                    menu.SetVisibleState(!HasFlag("--hidden"));
                    static void Draw(System.Windows.Forms.ToolStripDropDownMenu part, string file)
                    {
                        part.PerformLayout();
                        part.Size = part.GetPreferredSize(System.Drawing.Size.Empty);
                        using var bitmap = new System.Drawing.Bitmap(part.Width, part.Height);
                        part.DrawToBitmap(bitmap, part.ClientRectangle);
                        bitmap.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                    }
                    Draw(menu, trayPath);
                    Draw(menu.More, trayPath + ".more.png");
                }

                // --shot-settings：把设置面板自己渲染一张，核对控件有没有挤出去
                if (settingsShot is not null && _service is not null)
                {
                    var panel = new SettingsWindow(_settings, _service) { Opacity = 0, ShowInTaskbar = false, ShowActivated = false };
                    if (HasFlag("--settings-compact")) { panel.Width = 780; panel.Height = 540; }
                    panel.Show();
                    panel.UpdateLayout();
                    int.TryParse(ArgValue("--settings-page="), out int page);
                    if (int.TryParse(ArgValue("--size-delta="), out int delta)) panel.SetDelta(delta);
                    panel.SaveSnapshot(settingsShot, page);
                    panel.Close();
                }

                if (shot is not null)
                {
                    _window!.SaveSnapshot(shot, bg);
                    System.IO.File.WriteAllText(shot + ".txt", _window.DescribeLayout(), System.Text.Encoding.UTF8);
                }
            }
            catch (Exception ex)
            {
                System.IO.File.WriteAllText((selftest ?? shot ?? settingsShot) + ".error.txt", ex.ToString());
                Application.Current.Shutdown(1);
                return;
            }
            Application.Current?.Shutdown();
        };
        timer.Start();
    }

    /// <summary>悬停探针跑完就退出（它自己会写结果文件）。</summary>
    private static async Task RunProbeAsync(ClusterWindow window, string path)
    {
        try
        {
            await ToolTipProbe.RunAsync(window, path);
        }
        catch (Exception ex)
        {
            Log.Error("悬停探针失败", ex);
        }
        finally
        {
            Application.Current?.Shutdown();
        }
    }

    private static bool HasFlag(string flag)
        => Environment.GetCommandLineArgs().Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

    private static string? ArgValue(string prefix)
        => Environment.GetCommandLineArgs()
                      .FirstOrDefault(a => a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                      ?[prefix.Length..];

    private static System.Windows.Media.Color? ParseColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        string s = hex.TrimStart('#');
        if (s.Length != 6) return null;
        try
        {
            return System.Windows.Media.Color.FromRgb(
                Convert.ToByte(s[..2], 16), Convert.ToByte(s[2..4], 16), Convert.ToByte(s[4..], 16));
        }
        catch
        {
            return null;
        }
    }

}
