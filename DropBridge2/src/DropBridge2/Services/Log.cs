using System.IO;
using System.Text;
using DropBridge2.Core.Persistence;

namespace DropBridge2.Services;

/// <summary>极简错误日志。崩了要能查，但绝不因为写日志再崩一次。</summary>
internal static class Log
{
    private static readonly object Gate = new();

    public static void Error(string message, Exception? ex = null) => Write(message, ex);

    /// <summary>正常但值得记一笔的事（改名跟随、路径失效之类），排障时能对着时间线看。</summary>
    public static void Info(string message) => Write("INFO  " + message, null);

    private static void Write(string message, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(DataPaths.Root);
            var sb = new StringBuilder();
            sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append("  ").Append(message);
            if (ex is not null)
            {
                sb.AppendLine().Append(ex.GetType().Name).Append(": ").Append(ex.Message)
                  .AppendLine().Append(ex.StackTrace);
            }
            sb.AppendLine().AppendLine(new string('-', 60));

            lock (Gate)
            {
                File.AppendAllText(Path.Combine(DataPaths.Root, "error.log"), sb.ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // 日志写不进去就算了
        }
    }
}
