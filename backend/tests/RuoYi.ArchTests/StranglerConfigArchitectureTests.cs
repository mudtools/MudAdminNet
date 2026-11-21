using System.Text.Json;

namespace RuoYi.ArchTests;

/// <summary>
/// 网关切流配置门禁（docs/config-audit-remediation-plan.md T-01）：
/// 仓库只允许携带"不生效"的样例覆盖文件（<c>strangler.override.sample.json</c>），
/// 任何随仓库提交的 <c>strangler*.json</c> 都不得把 <c>Strangler:KillSwitch</c> 置为 true——
/// 否则主配置的 <c>KillSwitch=false</c> 会被覆盖文件静默压掉，.NET 分流默认不可用。
/// </summary>
public sealed class StranglerConfigArchitectureTests
{
    /// <summary>判据：JSON 中 Strangler.KillSwitch 显式为 true（缺省视为未开启）</summary>
    internal static bool IsKillSwitchEnabled(string json)
    {
        var options = new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        using var document = JsonDocument.Parse(json, options);
        if (!document.RootElement.TryGetProperty("Strangler", out var section)
            || section.ValueKind != JsonValueKind.Object
            || !section.TryGetProperty("KillSwitch", out var value))
        {
            return false;
        }

        return value.ValueKind == JsonValueKind.True
               || (value.ValueKind == JsonValueKind.String
                   && bool.TryParse(value.GetString(), out var parsed)
                   && parsed);
    }

    /// <summary>金丝雀自证：判据必须命中真实风险样本，且不误伤安全样本</summary>
    [Fact]
    public void 切流判据应命中真实风险样本()
    {
        Assert.True(IsKillSwitchEnabled("""{"Strangler":{"KillSwitch":true}}"""));
        Assert.True(IsKillSwitchEnabled("""{"Strangler":{"KillSwitch":"true"}}"""));
        Assert.False(IsKillSwitchEnabled("""{"Strangler":{"KillSwitch":false}}"""));
        Assert.False(IsKillSwitchEnabled("""{"Strangler":{"Modules":{}}}"""));
    }

    [Fact]
    public void 仓库不得携带生效状态的KillSwitch覆盖文件()
    {
        var gatewayDirectory = Path.Combine(FindRepositoryRoot(), "backend", "gateways", "RuoYi.Gateway");
        var offenders = EnumerateOverrideFiles(gatewayDirectory)
            .Where(file => IsKillSwitchEnabled(File.ReadAllText(file)))
            .Select(file => Path.GetFileName(file))
            .ToList();

        Assert.True(offenders.Count == 0,
            "仓库内不得存在 KillSwitch=true 的 strangler*.json（会让网关默认全量回切 Java）；" +
            "回切演练请由部署侧放置覆盖文件，仓库只保留 sample：\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public void 样例覆盖文件必须存在且默认不启用KillSwitch()
    {
        var gatewayDirectory = Path.Combine(FindRepositoryRoot(), "backend", "gateways", "RuoYi.Gateway");
        var samplePath = Path.Combine(gatewayDirectory, "strangler.override.sample.json");

        Assert.True(File.Exists(samplePath), "缺少 strangler.override.sample.json（运维放置覆盖文件的模板）");
        Assert.False(IsKillSwitchEnabled(File.ReadAllText(samplePath)), "样例覆盖文件不得默认开启 KillSwitch");
        Assert.False(File.Exists(Path.Combine(gatewayDirectory, "strangler.override.json")),
            "仓库内不得提交命名恰为 strangler.override.json 的生效文件（应为 .sample.json）");
    }

    private static IEnumerable<string> EnumerateOverrideFiles(string directory)
        => Directory.EnumerateFiles(directory, "strangler*.json", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                           && !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "backend", "RuoYi.Net.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException($"未能从 {AppContext.BaseDirectory} 向上定位仓库根（backend/RuoYi.Net.slnx）");
    }
}
