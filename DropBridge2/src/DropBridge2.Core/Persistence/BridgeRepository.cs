using DropBridge2.Core.Model;

namespace DropBridge2.Core.Persistence;

/// <summary>数据目录约定（FR-28）：<c>%LOCALAPPDATA%\DropBridge2</c>，不迁移旧版数据。</summary>
public static class DataPaths
{
    /// <summary>目录名。旧版是 <c>DropBridge</c>，新版多一个 2，两边互不干扰。</summary>
    public const string FolderName = "DropBridge2";

    public static string Root => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), FolderName);

    public static string ItemsFile => Path.Combine(Root, "items.json");

    public static string SettingsFile => Path.Combine(Root, "settings.json");

    public static string IconsDir => Path.Combine(Root, "icons");
}

/// <summary>条目与设置的读写入口。</summary>
public sealed class BridgeRepository
{
    private readonly JsonStore<List<BridgeItem>> _items;
    private readonly JsonStore<AppSettings> _settings;

    public BridgeRepository() : this(DataPaths.Root)
    {
    }

    public BridgeRepository(string dataDirectory)
    {
        DataDirectory = dataDirectory;
        _items = new JsonStore<List<BridgeItem>>(Path.Combine(dataDirectory, "items.json"));
        _settings = new JsonStore<AppSettings>(Path.Combine(dataDirectory, "settings.json"));
    }

    public string DataDirectory { get; }

    public void BackupBeforeUpgrade()
    {
        foreach (var file in new[] { _items.FilePath, _settings.FilePath })
        {
            string target = file + ".pre-2.1.bak";
            if (File.Exists(file) && !File.Exists(target)) File.Copy(file, target);
        }
    }

    /// <summary>读条目。损坏时返回空列表（原文件已备份为 .bak）。</summary>
    public List<BridgeItem> LoadItems(out LoadStatus status)
    {
        List<BridgeItem>? list = _items.Load(out status);
        if (list is null) return new List<BridgeItem>();

        // 防御：脏数据里可能有空路径 / 半径越界
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        list.RemoveAll(item =>
        {
            if (item is null || string.IsNullOrWhiteSpace(item.Path) || !Path.IsPathFullyQualified(item.Path))
                return true;
            try { item.Path = Services.BridgeService.NormalizePath(item.Path); }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { return true; }
            return !seen.Add(item.Path);
        });
        foreach (BridgeItem item in list)
        {
            if (!double.IsFinite(item.Radius) || item.Radius <= 0) item.Radius = 37;
            if (!item.HasAnchor || !(Math.Abs(item.X!.Value) <= 1e6 && Math.Abs(item.Y!.Value) <= 1e6))
                item.ClearAnchor();
            if (string.IsNullOrWhiteSpace(item.DisplayName))
                item.DisplayName = Services.BridgeService.FolderName(item.Path);
        }
        return list;
    }

    public void SaveItems(IEnumerable<BridgeItem> items) => _items.Save(items.ToList());

    /// <summary>
    /// 读设置。无论读成功与否，返回的对象都**已经 Normalize** ——
    /// 越界值（手改过 json、或旧字段残留）不会带着往下跑（FR-26）。
    /// </summary>
    public AppSettings LoadSettings(out LoadStatus status)
    {
        AppSettings settings = _settings.Load(out status) ?? new AppSettings();
        settings.Normalize();
        return settings;
    }

    public void SaveSettings(AppSettings settings) => _settings.Save(settings);
}
