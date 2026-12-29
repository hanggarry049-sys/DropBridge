using DropBridge2.Core.Model;
using DropBridge2.Core.Persistence;

namespace DropBridge2.Tests;

/// <summary>FR-28 原子写 + 损坏重建；NFR-8 任何异常都不丢 items.json。</summary>
public class PersistenceTests : IDisposable
{
    private readonly string _dir;

    public PersistenceTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "dbtest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static BridgeItem Item(string name, double r = 30, double? x = 100, double? y = 200) => new()
    {
        Id = name,
        DisplayName = name,
        Path = @"C:\demo\" + name,
        Radius = r,
        X = x,
        Y = y,
    };

    [Fact]
    public void LargerFanSurvivesReloadAndTemporarilyFitsSmallerWorkArea()
    {
        var repo = new BridgeRepository(_dir);
        repo.SaveSettings(new AppSettings { FanRadiusFixed = 600, FanRadiusRatio = .65 });
        var restored = repo.LoadSettings(out _);
        Assert.Equal(600, restored.FanRadiusFixed);
        Assert.Equal(.65, restored.FanRadiusRatio);
        Assert.Equal(532, restored.FanRadiusFor(960, 540, 8));
        Assert.Equal(532, restored.FanRadiusFor(540, 960, 8));
        Assert.Equal(600, restored.FanRadiusFor(1920, 1080, 8));
        restored.FanRadiusFixed = 0;
        Assert.Equal(520, restored.FanRadiusFor(1200, 800, 8));
    }

    [Fact]
    public void AppearanceAndSnapshotSurviveReloadAndPreview()
    {
        var repo = new BridgeRepository(_dir);
        var item = Item("截图");
        item.IconPng = "AAECAwQ=";
        repo.SaveItems([item]);
        repo.SaveSettings(new AppSettings { BubbleColor = 0x334455, BubbleOpacity = 37,
            Style = BubbleStyle.Pastel, LabelColor = LabelTone.Light });
        var settings = repo.LoadSettings(out _);
        Assert.Equal(0x334455, settings.BubbleColor);
        Assert.Equal(37, settings.BubbleOpacity);
        Assert.Equal(BubbleStyle.Pastel, settings.Style);
        Assert.Equal(LabelTone.Light, settings.LabelColor);
        var loaded = repo.LoadItems(out _).Single();
        var scene = new Core.Layout.SettingsPreviewScene([loaded]);
        var copy = scene.Calculate(settings, new Core.Geometry.SectorFrame(Corner.TopLeft, 300, .22), false, 0).Single();
        Assert.Equal(item.IconPng, copy.IconPng);
        Assert.Equal(item.Id, copy.Id);
    }

    [Fact]
    public void PreSnapshotFilesKeepOriginalAppearance()
    {
        File.WriteAllText(Path.Combine(_dir, "settings.json"), "{}");
        var repo = new BridgeRepository(_dir);
        var settings = repo.LoadSettings(out _);
        Assert.Equal(0xE2EBF6, settings.BubbleColor);
        Assert.Equal(80, settings.BubbleOpacity);
        Assert.Equal(BubbleStyle.Solid, settings.Style);
        Assert.Equal(LabelTone.Auto, settings.LabelColor);
    }

    [Fact]
    public void Items_RoundTrip()
    {
        var repo = new BridgeRepository(_dir);
        var list = new List<BridgeItem> { Item("项目甲"), Item("ProjectB", 44.5) };
        repo.SaveItems(list);

        var back = repo.LoadItems(out LoadStatus status);

        Assert.Equal(LoadStatus.Ok, status);
        Assert.Equal(2, back.Count);
        Assert.Equal("项目甲", back[0].DisplayName);
        Assert.Equal(44.5, back[1].Radius, 6);
        Assert.Equal(100, back[0].X!.Value, 6);
        Assert.Equal(200, back[0].Y!.Value, 6);
    }

    [Fact]
    public void Items_MissingFile_IsMissing()
    {
        var repo = new BridgeRepository(_dir);
        Assert.Empty(repo.LoadItems(out LoadStatus status));
        Assert.Equal(LoadStatus.Missing, status);
    }

    /// <summary>坏文件 → 备份成 .bak、返回空库，绝不抛。</summary>
    [Fact]
    public void Items_Corrupted_BacksUpAndRebuilds()
    {
        string path = Path.Combine(_dir, "items.json");
        File.WriteAllText(path, "{ this is not json ][");
        var repo = new BridgeRepository(_dir);

        var list = repo.LoadItems(out LoadStatus status);

        Assert.Equal(LoadStatus.Corrupted, status);
        Assert.Empty(list);
        Assert.True(File.Exists(path + ".bak"), "损坏文件应备份为 .bak");
        Assert.False(File.Exists(path), "坏文件应被挪走，让下次保存从干净状态开始");
    }

    [Fact]
    public void Items_EmptyFile_IsCorrupted()
    {
        File.WriteAllText(Path.Combine(_dir, "items.json"), "   ");
        var repo = new BridgeRepository(_dir);
        repo.LoadItems(out LoadStatus status);
        Assert.Equal(LoadStatus.Corrupted, status);
    }

    /// <summary>原子写不能留下 .tmp 残骸。</summary>
    [Fact]
    public void Save_LeavesNoTempFile()
    {
        var repo = new BridgeRepository(_dir);
        repo.SaveItems(new[] { Item("a") });
        repo.SaveItems(new[] { Item("a"), Item("b") });

        Assert.False(File.Exists(Path.Combine(_dir, "items.json.tmp")));
        Assert.Equal(LoadStatus.Ok, repo.LoadItems(out _).Count == 2 ? LoadStatus.Ok : LoadStatus.Corrupted);
    }

    /// <summary>连续覆盖写不会把数据写坏（第 5 次读到的必须是第 5 次写的）。</summary>
    [Fact]
    public void Save_RepeatedOverwritesStayValid()
    {
        var repo = new BridgeRepository(_dir);
        for (int i = 1; i <= 5; i++)
            repo.SaveItems(Enumerable.Range(0, i).Select(k => Item("n" + k)));

        Assert.Equal(5, repo.LoadItems(out LoadStatus status).Count);
        Assert.Equal(LoadStatus.Ok, status);
    }

    /// <summary>中文不转义成 \\uXXXX —— 出问题时人要看得到（旧版是裸 WriteAllText，没这个问题）。</summary>
    [Fact]
    public void Save_KeepsChineseReadable()
    {
        var repo = new BridgeRepository(_dir);
        repo.SaveItems(new[] { Item("太阳赞歌") });

        string raw = File.ReadAllText(Path.Combine(_dir, "items.json"));
        Assert.Contains("太阳赞歌", raw);
        Assert.DoesNotContain("\\u592A", raw);
    }

    [Fact]
    public void Save_OmitsUnanchoredCoordinates()
    {
        var repo = new BridgeRepository(_dir);
        repo.SaveItems(new[] { Item("naked", 25.5, null, null) });

        string raw = File.ReadAllText(Path.Combine(_dir, "items.json"));
        Assert.DoesNotContain("\"X\"", raw);
        Assert.DoesNotContain("\"Y\"", raw);
        Assert.False(repo.LoadItems(out _)[0].HasAnchor);
    }

    [Fact]
    public void Settings_RoundTrip()
    {
        var repo = new BridgeRepository(_dir);
        var s = new AppSettings { Corner = Corner.BottomRight, ReturnRate = 3, LifetimeDays = 3, ShakeToAge = false, PauseAging = true };
        s.LastSettledAt = new DateTimeOffset(2026, 10, 30, 12, 0, 0, TimeSpan.FromHours(8));
        repo.SaveSettings(s);

        AppSettings back = repo.LoadSettings(out LoadStatus status);

        Assert.Equal(LoadStatus.Ok, status);
        Assert.Equal(Corner.BottomRight, back.Corner);
        Assert.Equal(3, back.LifetimeDays);
        Assert.False(back.ShakeToAge);
        Assert.Equal(new AppSettings().ReturnRate, back.ReturnRate);
        Assert.True(back.PauseAging);
        Assert.Equal(s.LastSettledAt, back.LastSettledAt);
    }

    /// <summary>派生值不落盘：<c>ShrinkPerHour</c> 只出现在内存里。</summary>
    [Fact]
    public void Settings_DoesNotPersistDerivedShrinkRate()
    {
        var repo = new BridgeRepository(_dir);
        repo.SaveSettings(new AppSettings());
        string raw = File.ReadAllText(Path.Combine(_dir, "settings.json"));
        Assert.DoesNotContain("ShrinkPerHour", raw);
    }

    /// <summary>手改过 json 塞了越界值 → LoadSettings 必须夹回来。</summary>
    [Fact]
    public void Settings_OutOfRange_IsNormalizedOnLoad()
    {
        File.WriteAllText(Path.Combine(_dir, "settings.json"),
            "{ \"FanRadiusRatio\": 9.9, \"MaxItems\": 999, \"GravityZeroRadius\": -5 }");

        AppSettings s = new BridgeRepository(_dir).LoadSettings(out _);

        Assert.Equal(0.65, s.FanRadiusRatio);
        Assert.Equal(24, s.MaxItems);
        Assert.InRange(s.GravityZeroRadius, s.BubbleRadiusMin, s.BubbleRadiusMax);
    }

    [Fact]
    public void Settings_Corrupted_FallsBackToDefaults()
    {
        File.WriteAllText(Path.Combine(_dir, "settings.json"), "not json");
        AppSettings s = new BridgeRepository(_dir).LoadSettings(out LoadStatus status);

        Assert.Equal(LoadStatus.Corrupted, status);
        Assert.Equal(60, s.BubbleRadiusMax);
        Assert.Equal(8, s.ReturnRate);
    }

    [Fact]
    public void Save_CreatesDirectory()
    {
        string nested = Path.Combine(_dir, "a", "b");
        var repo = new BridgeRepository(nested);
        repo.SaveItems(new[] { Item("x") });
        Assert.True(File.Exists(Path.Combine(nested, "items.json")));
    }

    /// <summary>脏数据兜底：空路径的条目会被丢掉，不炸。</summary>
    [Fact]
    public void LoadItems_DropsEntriesWithoutPath()
    {
        File.WriteAllText(Path.Combine(_dir, "items.json"),
            "[{\"Id\":\"a\",\"Path\":\"\",\"Radius\":30},{\"Id\":\"b\",\"Path\":\"C:\\\\ok\",\"Radius\":30}]");

        var list = new BridgeRepository(_dir).LoadItems(out LoadStatus status);

        Assert.Equal(LoadStatus.Ok, status);
        Assert.Single(list);
        Assert.Equal("ok", list[0].DisplayName);
    }
}
