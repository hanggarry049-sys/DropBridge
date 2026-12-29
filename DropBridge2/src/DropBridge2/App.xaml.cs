using System.Windows;
using DropBridge2.Services;

namespace DropBridge2;

/// <summary>
/// 应用入口。生命周期很直白：
/// <code>
/// 单实例 → 读盘 → 建窗口 → 结算一次 → 挂托盘 → 等前台变化
/// </code>
/// </summary>
public partial class App : Application
{
    private System.Threading.Mutex? _mutex;
    private AppHost? _host;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.FirstOrDefault(a => a.StartsWith("--film=")) is { } film)
        {
            try
            {
                var preview = new Views.FlowPreview(new Core.Model.AppSettings());
                preview.RenderFrames(film[7..]);
                Shutdown();
            }
            catch (Exception ex)
            {
                System.IO.File.WriteAllText(film[7..] + ".error.txt", ex.ToString());
                Shutdown(1);
            }
            return;
        }

        // 单实例：第二个实例直接退出（旧版踩过双开互相覆盖数据）
        // 无头任务（--shot / --selftest）另用一个锁：它们只是渲染一张图 / 跑一遍自检，
        // 不该被正在用的那个实例挡住，也不该被当成"第二份"退出掉（否则调试时永远拿不到结果）。
        if (e.Args.Contains("--preview"))
        {
            var preview = new Views.FlowPreview(new Core.Model.AppSettings());
            preview.Closed += (_, _) => Shutdown();
            preview.Show();
            return;
        }

        bool headless = AppHost.IsDiagnostic();
        string mutexName = headless ? @"Local\DropBridge2.Headless" : @"Local\DropBridge2.SingleInstance";
        _mutex = new System.Threading.Mutex(true, mutexName, out bool isNew);
        if (!isNew)
        {
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("UI 未处理异常", args.Exception);
            args.Handled = true;   // 别因为一次渲染异常就把整簇崩掉
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log.Error("后台未处理异常", args.ExceptionObject as Exception);

        try
        {
            _host = new AppHost();
            _host.Start();
        }
        catch (Exception ex)
        {
            Log.Error("启动失败", ex);
            MessageBox.Show($"DropBridge2 启动失败：\n{ex.Message}\n\n详情见 {Core.Persistence.DataPaths.Root}\\error.log",
                            "DropBridge2", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _host?.Stop();
        }
        catch (Exception ex)
        {
            Log.Error("退出清理失败", ex);
        }

        _mutex?.Dispose();
        base.OnExit(e);
    }
}
