using System.Text.Json;

namespace MudAdmin.ArchTests;

/// <summary>
/// 配置清单门禁（docs/需求说明-01-系统基础设施.md）：
/// <c>backend/config.manifest.json</c> 是"每个配置键都有人认领"的唯一事实来源。
/// G-1 正向覆盖：配置文件中的每个叶子键必须在 manifest 登记，或在框架白名单内；
/// G-2 反向覆盖：manifest 登记的键必须真实存在于对应文件（防止清单腐烂成谎言）；
/// G-3 归属校验：base 文件的每个条目必须写明消费方（"登记了但没人负责"同样不合格）；
/// G-4 分级校验：每个条目必须声明 <c>level</c>（decision / wiring），wiring 条目的消费方文本必须写清"禁止修改"
///     （接线项误改会双跑/断链，必须在清单里就能看出来）。
/// </summary>
public sealed class ConfigManifestArchitectureTests
{
    /// <summary>
    /// 由框架/宿主直接消费、无需业务登记的配置节。
    /// <c>Urls</c> 已从白名单移除：监听地址由 launchSettings/ASPNETCORE_URLS 提供，落回文件即死键。
    /// </summary>
    private static readonly string[] FrameworkSections =
    [
        "Logging", "AllowedHosts", "ConnectionStrings", "Kestrel", "Serilog",
    ];

    /// <summary>允许的配置分级（G-4）</summary>
    private static readonly string[] AllowedLevels = ["decision", "wiring"];

    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    [Fact]
    public void 清单判据应命中未登记键且不误伤已登记键()
    {
        var manifest = ParseManifest("""
        {"version":2,"files":[{"path":"appsettings.Shared.json","role":"shared",
          "entries":[{"section":"Display","level":"decision","consumer":"DisplayOptions","keys":["TimeZone"]}]}]}
        """);

        var section = manifest.Files.Single();

        Assert.True(section.Covers("Display:TimeZone"));
        Assert.False(section.Covers("Display:Unknown"));
        Assert.True(IsFrameworkSection("Logging:LogLevel:Default"));
    }

    [Fact]
    public void 配置文件的每个叶子键都必须登记()
    {
        var manifest = LoadManifest();
        var offenders = new List<string>();

        foreach (var file in manifest.Files)
        {
            foreach (var key in Flatten(LoadConfig(file.Path), string.Empty))
            {
                if (!file.Covers(key) && !IsFrameworkSection(key))
                {
                    offenders.Add($"{file.Path} → {key}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "配置键未在 backend/config.manifest.json 登记（要么登记消费方，要么删除该死键）：\n  " +
            string.Join("\n  ", offenders));
    }

    [Fact]
    public void 清单登记的键必须真实存在()
    {
        var manifest = LoadManifest();
        var offenders = new List<string>();

        foreach (var file in manifest.Files)
        {
            var leaves = Flatten(LoadConfig(file.Path), string.Empty).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var key in file.AllDeclaredKeys())
            {
                if (!leaves.Contains(key) && !file.AllowsDynamic(key))
                {
                    offenders.Add($"{file.Path} → {key}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "backend/config.manifest.json 登记了不存在的键（清单已腐烂，请同步删除/改名）：\n  " +
            string.Join("\n  ", offenders));
    }

    [Fact]
    public void 基础文件的每个条目必须有消费方()
    {
        var manifest = LoadManifest();
        var offenders = manifest.Files
            .Where(file => file.Role == "base")
            .SelectMany(file => file.Entries
                .Where(entry => string.IsNullOrWhiteSpace(entry.Consumer))
                .Select(entry => $"{file.Path} → {entry.Section}"))
            .ToList();

        Assert.True(offenders.Count == 0,
            "base 配置的每个节都必须写明消费方（登记了但没人负责同样不合格）：\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 每个条目必须声明分级且wiring必须写明禁止修改()
    {
        var manifest = LoadManifest();
        var offenders = manifest.Files
            .SelectMany(file => file.Entries
                .Where(entry => entry.Level is null || !AllowedLevels.Contains(entry.Level, StringComparer.OrdinalIgnoreCase))
                .Select(entry => $"{file.Path} → {entry.Section}（level={entry.Level ?? "缺失"}，允许 decision/wiring）"))
            .Concat(manifest.Files.SelectMany(file => file.Entries
                .Where(entry => string.Equals(entry.Level, "wiring", StringComparison.OrdinalIgnoreCase)
                                && !entry.Consumer.Contains("禁止修改", StringComparison.Ordinal))
                .Select(entry => $"{file.Path} → {entry.Section}（level=wiring 但消费方未写明\"禁止修改\"）")))
            .ToList();

        Assert.True(offenders.Count == 0,
            "配置清单必须区分决策项与接线项（接线项误改会双跑/断链，必须在清单里可识别）：\n  " +
            string.Join("\n  ", offenders));
    }

    /// <summary>金丝雀自证：G-4 判据必须在样本上命中</summary>
    [Fact]
    public void 分级判据应命中典型样本()
    {
        var manifest = ParseManifest("""
        {"version":2,"files":[{"path":"appsettings.Shared.json","role":"shared","entries":[
          {"section":"Retention","level":"decision","consumer":"RetentionOptions","keys":["OperLogDays"]},
          {"section":"Oss","level":"wiring","consumer":"OssOptions；禁止修改","keys":["RootPath"]},
          {"section":"Mqtt","level":"wiring","consumer":"MqttOptions","keys":["Host"]}]}]}
        """);

        var entries = manifest.Files.Single().Entries;
        Assert.Equal(["decision", "wiring", "wiring"], entries.Select(entry => entry.Level));
        Assert.Contains(entries, entry => entry.Level == "wiring" && !entry.Consumer.Contains("禁止修改", StringComparison.Ordinal));
    }

    // —— 解析与判据 ——

    private static bool IsFrameworkSection(string key)
        => FrameworkSections.Any(section =>
            string.Equals(key, section, StringComparison.OrdinalIgnoreCase)
            || key.StartsWith($"{section}:", StringComparison.OrdinalIgnoreCase));

    private static ConfigManifest LoadManifest()
    {
        var path = Path.Combine(FindRepositoryRoot(), "backend", "config.manifest.json");
        return ParseManifest(File.ReadAllText(path));
    }

    private static ConfigManifest ParseManifest(string json)
    {
        using var document = JsonDocument.Parse(json, JsonOptions);
        var files = new List<ManifestFile>();
        foreach (var file in document.RootElement.GetProperty("files").EnumerateArray())
        {
            var entries = new List<ManifestEntry>();
            foreach (var entry in file.GetProperty("entries").EnumerateArray())
            {
                var keys = entry.TryGetProperty("keys", out var keyArray)
                    ? keyArray.EnumerateArray().Select(item => item.GetString() ?? string.Empty).ToList()
                    : [];
                entries.Add(new ManifestEntry(
                    entry.GetProperty("section").GetString() ?? string.Empty,
                    entry.TryGetProperty("level", out var level) ? level.GetString() : null,
                    entry.TryGetProperty("consumer", out var consumer) ? consumer.GetString() ?? string.Empty : string.Empty,
                    keys,
                    entry.TryGetProperty("dynamic", out var dynamicPrefix) ? dynamicPrefix.GetString() : null));
            }

            files.Add(new ManifestFile(
                file.GetProperty("path").GetString() ?? string.Empty,
                file.TryGetProperty("role", out var role) ? role.GetString() ?? string.Empty : string.Empty,
                entries));
        }

        return new ConfigManifest(files);
    }

    private static JsonElement LoadConfig(string relativePath)
    {
        var path = Path.Combine(FindRepositoryRoot(), "backend", relativePath);
        using var document = JsonDocument.Parse(File.ReadAllText(path), JsonOptions);
        return document.RootElement.Clone();
    }

    private static IEnumerable<string> Flatten(JsonElement element, string prefix)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    if (property.Name.StartsWith('_')
                        || property.Name.StartsWith("//", StringComparison.Ordinal)
                        || property.Name == "$schema")
                    {
                        continue;
                    }

                    var key = string.IsNullOrEmpty(prefix) ? property.Name : $"{prefix}:{property.Name}";
                    foreach (var leaf in Flatten(property.Value, key))
                    {
                        yield return leaf;
                    }
                }

                break;
            case JsonValueKind.Array:
                yield return prefix;
                break;
            default:
                yield return prefix;
                break;
        }
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "backend", "MudAdmin.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException($"未能从 {AppContext.BaseDirectory} 向上定位仓库根（backend/MudAdmin.slnx）");
    }

    private sealed record ConfigManifest(IReadOnlyList<ManifestFile> Files);

    private sealed record ManifestFile(string Path, string Role, IReadOnlyList<ManifestEntry> Entries)
    {
        public bool Covers(string fullKey)
            => Entries.Any(entry => entry.Matches(fullKey));

        public IEnumerable<string> AllDeclaredKeys()
            => Entries.SelectMany(entry => entry.Keys.Select(key =>
                string.IsNullOrEmpty(key) ? entry.Section : $"{entry.Section}:{key}"));

        public bool AllowsDynamic(string fullKey)
            => Entries.Any(entry => entry.Dynamic is not null
                                    && (string.Equals(fullKey, entry.Dynamic, StringComparison.OrdinalIgnoreCase)
                                        || fullKey.StartsWith($"{entry.Dynamic}:", StringComparison.OrdinalIgnoreCase)));
    }

    private sealed record ManifestEntry(string Section, string? Level, string Consumer, IReadOnlyList<string> Keys,
        string? Dynamic)
    {
        public bool Matches(string fullKey)
        {
            if (Dynamic is not null
                && (string.Equals(fullKey, Dynamic, StringComparison.OrdinalIgnoreCase)
                    || fullKey.StartsWith($"{Dynamic}:", StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            return Keys.Any(key =>
            {
                var declared = string.IsNullOrEmpty(key) ? Section : $"{Section}:{key}";
                return string.Equals(fullKey, declared, StringComparison.OrdinalIgnoreCase);
            });
        }
    }
}
