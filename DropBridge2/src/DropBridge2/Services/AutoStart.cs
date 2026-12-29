using Microsoft.Win32;

namespace DropBridge2.Services;

/// <summary>
/// 开机自启：只写 <c>HKCU\...\Run</c>，不建计划任务、不动服务 ——
/// 用户能自己去任务管理器里关掉，卸载也干净。
/// </summary>
internal static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "DropBridge2";

    public static bool IsEnabled
    {
        get
        {
            try
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(ValueName) is string s && s.Length > 0;
            }
            catch (Exception ex)
            {
                Log.Error("读开机自启失败", ex);
                return false;
            }
        }
    }

    /// <summary>开 / 关。失败时把原因带回给设置窗，别静默。</summary>
    public static bool SetEnabled(bool on, out string? error)
    {
        error = null;
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true)
                                    ?? throw new InvalidOperationException("打不开 Run 键");

            if (!on)
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                return true;
            }

            // 必须是可执行文件本体；从 dotnet run 起来时 ProcessPath 是 dotnet.exe，要挡住
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                System.IO.Path.GetFileName(exe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            {
                error = "当前不是以 exe 方式运行（dotnet run 下无法写自启），请用 publish 出来的 exe";
                return false;
            }

            key.SetValue(ValueName, "\"" + exe + "\"");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("写开机自启失败", ex);
            error = ex.Message;
            return false;
        }
    }
}
