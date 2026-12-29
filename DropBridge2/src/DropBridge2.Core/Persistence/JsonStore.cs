using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DropBridge2.Core.Persistence;

public enum LoadStatus
{
    /// <summary>正常读到。</summary>
    Ok,

    /// <summary>文件不存在（首次启动）。</summary>
    Missing,

    /// <summary>读到了但解析不了 —— 已备份为 <c>.bak</c>，调用方应重建空库（FR-28）。</summary>
    Corrupted,
}

/// <summary>
/// 一个 JSON 文件的读写（FR-28 / NFR-8）。
/// <para>
/// 两条都是**新增**的，旧版 <c>ItemStore.Save()</c> 是裸 <c>File.WriteAllText</c>：
/// ① **原子写** —— 写 tmp → flush(true) → 替换，断电不会留下半个文件；
/// ② **损坏不崩** —— 解析不了就把原文件挪成 <c>.bak</c>，交回空值让上层重建。
/// </para>
/// </summary>
public sealed class JsonStore<T> where T : class
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // 中文文件夹名不要写成 \u4E2D —— 出问题时人要看得到
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _path;

    public JsonStore(string path) => _path = path;

    public string FilePath => _path;

    public string BackupPath => _path + ".bak";

    /// <summary>读。失败不抛，用 <paramref name="status"/> 告知发生了什么。</summary>
    public T? Load(out LoadStatus status)
    {
        status = LoadStatus.Missing;


        try
        {
            string json = File.ReadAllText(_path, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json))
            {
                status = LoadStatus.Corrupted;
                BackupCorrupt();
                return null;
            }

            T? value = JsonSerializer.Deserialize<T>(json, Options);
            if (value is null)
            {
                status = LoadStatus.Corrupted;
                BackupCorrupt();
                return null;
            }

            status = LoadStatus.Ok;
            return value;
        }
        catch (JsonException)
        {
            status = LoadStatus.Corrupted;
            BackupCorrupt();
            return null;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        // 独占锁、权限问题和设备错误必须交给调用方处理。返回空库会在退出时覆盖原数据。
    }

    public void Save(T value)
    {
        string? dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        string tmp = _path + ".tmp";
        using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None,
                                           4096, FileOptions.WriteThrough))
        {
            JsonSerializer.Serialize(stream, value, Options);
            stream.Flush(flushToDisk: true);
        }

        if (File.Exists(_path))
        {
            try
            {
                File.Replace(tmp, _path, destinationBackupFileName: null, ignoreMetadataErrors: true);
                return;
            }
            catch (IOException)
            {
                // 某些文件系统不支持 Replace（网络盘等）→ 退化成覆盖移动
            }
            catch (PlatformNotSupportedException)
            {
            }
        }

        File.Move(tmp, _path, overwrite: true);
    }

    private void BackupCorrupt()
    {
        // 如果无法安全备份，阻止启动后写回空数据。
        var backup = File.Exists(BackupPath) ? $"{BackupPath}.{Guid.NewGuid():N}" : BackupPath;
        File.Move(_path, backup);
    }

    public void DeleteAll()
    {
        if (File.Exists(_path)) File.Delete(_path);
        if (File.Exists(BackupPath)) File.Delete(BackupPath);
    }
}
