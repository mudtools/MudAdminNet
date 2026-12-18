using System.Text.RegularExpressions;

namespace MudAdmin.ArchTests;

/// <summary>
/// 显式列 CAS 更新的字段覆盖门禁：仓储 UpdateAsync 逐个 .Set(a =&gt; a.Field, ...) 时，
/// 实体映射声明的业务字段必须全部出现在 Set 清单中，防止新增字段忘记补列导致保存静默丢字段。
/// 仅校验带 Version 乐观锁且采用显式 .Set 清单的文件；SetSource 全量更新风格不适用本门禁。
/// 创建后不可变的稳定键 / 治理标记列入 ImmutableFields 显式豁免（须与实体 XML 注释语义一致），
/// 新增字段默认必须覆盖，新增豁免等于人工审查签字。
/// </summary>
public sealed class CasUpdateFieldCoverageArchitectureTests
{
    /// <summary>审计列由 AuditAop 统一写入，不属于业务字段。</summary>
    private static readonly HashSet<string> AuditFields = new(StringComparer.Ordinal)
    {
        "CreateDept", "CreateBy", "CreateTime", "UpdateBy", "UpdateTime", "DelFlag"
    };

    /// <summary>
    /// 创建后不可变、更新语句有意省略的字段（理由须与实体 XML 注释一致）。
    /// 键为实体名，值为 (字段名, 理由) 集合。
    /// </summary>
    private static readonly Dictionary<string, IReadOnlyCollection<(string Field, string Reason)>> ImmutableFields =
        new(StringComparer.Ordinal)
        {
            // 稳定键创建后不可修改，已发布快照/唯一索引依赖其不变
            ["SysAiAgent"] = [("AgentKey", "稳定键创建后不可修改"), ("IsBuiltIn", "内置标记由创建决定，编辑不改变")],
            ["SysAiPrompt"] = [("PromptKey", "稳定键创建后不可修改")],
            ["SysBillRule"] = [("RuleCode", "规则编码创建后不可改")],
            ["SysBusinessApp"] = [("Code", "应用编码创建后不可修改")]
        };

    private static readonly Regex SetField = new(@"\.Set\(a => a\.(\w+),", RegexOptions.Compiled);

    private static readonly Regex UpdateSignature = new(
        @"async Task<bool> UpdateAsync\(\s*(?<entity>\w+)\s+\w+", RegexOptions.Compiled);

    private static readonly Regex MapBlock = new(
        @"Map<(?<entity>\w+)>\(\s*fsql\s*,\s*""[^""]*""\s*,\s*\[(?<ignores>[^\]]*)\]\s*,\s*a\s*=>",
        RegexOptions.Compiled);

    private static readonly Regex PropertyDecl = new(
        @"a\.Property\(p => p\.(\w+)\)(?<tail>[^;]*);", RegexOptions.Compiled);

    private static readonly Regex IgnoredIdentifier = new(@"""(\w+)""", RegexOptions.Compiled);

    [Fact]
    public void 映射与更新判据应命中典型样本()
    {
        Assert.True(UpdateSignature.IsMatch("async Task<bool> UpdateAsync(SysAiAgent entity, CancellationToken ct)"));
        Assert.True(SetField.IsMatch(".Set(a => a.AgentKey, entity.AgentKey)"));

        const string mapping = """
            Map<SysAiAgent>(fsql, "sys_ai_agent", ["CreateDept"], a =>
            {
                a.Property(p => p.Id).IsPrimary(true);
                a.Property(p => p.AgentKey).UpdateProperty(true);
            });
            """;
        var block = MapBlock.Match(mapping);
        Assert.True(block.Success);
        Assert.Equal("SysAiAgent", block.Groups["entity"].Value);
        Assert.Contains("CreateDept", block.Groups["ignores"].Value, StringComparison.Ordinal);

        var property = PropertyDecl.Match(mapping[block.Index..]);
        Assert.Equal("Id", property.Groups[1].Value);
        Assert.Contains("IsPrimary(true)", property.Groups["tail"].Value, StringComparison.Ordinal);
    }

    [Fact]
    public void 显式CAS更新的Set清单应覆盖实体全部业务字段()
    {
        var root = LocateBackendRoot();
        var repositoriesDir = Path.Combine(root, "framework", "MudAdmin.Persistence.FreeSql", "Persistence", "Repositories");
        var mappings = LoadMappings(root);
        Assert.True(mappings.Count > 0, "实体映射目录未解析出任何映射声明，映射判据可能已失配");

        var files = Directory.EnumerateFiles(repositoriesDir, "*.cs", SearchOption.AllDirectories).ToList();
        Assert.True(files.Count > 0, $"仓储目录未扫描到任何 .cs 文件：{repositoriesDir}");

        var offenders = new List<string>();
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            if (!text.Contains(".Set(a => a.Version", StringComparison.Ordinal))
            {
                continue;
            }

            var signature = UpdateSignature.Match(text);
            if (!signature.Success)
            {
                continue;
            }

            var entity = signature.Groups["entity"].Value;
            if (!mappings.TryGetValue(entity, out var mapped))
            {
                offenders.Add($"{Path.GetFileName(file)} 实体 {entity} 未找到映射声明，无法校验");
                continue;
            }

            var setFields = new HashSet<string>(
                SetField.Matches(text).Select(match => match.Groups[1].Value),
                StringComparer.Ordinal);
            var immutable = ImmutableFields.TryGetValue(entity, out var entries)
                ? entries.Select(entry => entry.Field).ToHashSet(StringComparer.Ordinal)
                : [];
            var missing = mapped.Where(field => !setFields.Contains(field) && !immutable.Contains(field))
                .OrderBy(field => field, StringComparer.Ordinal);
            if (missing.Any())
            {
                offenders.Add($"{Path.GetFileName(file)} {entity} 缺少字段：{string.Join(", ", missing)}");
            }

            var unknownImmutable = immutable.Where(field => !mapped.Contains(field)).ToList();
            if (unknownImmutable.Count > 0)
            {
                offenders.Add($"{Path.GetFileName(file)} {entity} 豁免了不存在于映射的字段：{string.Join(", ", unknownImmutable)}");
            }
        }

        Assert.True(offenders.Count == 0,
            "显式列 CAS 更新必须覆盖实体全部业务字段，否则新增字段会被静默丢弃：\n  "
            + string.Join("\n  ", offenders));
    }

    private static Dictionary<string, HashSet<string>> LoadMappings(string root)
    {
        var result = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var mappingsDir = Path.Combine(root, "framework", "MudAdmin.Persistence.FreeSql", "Persistence", "EntityMappings");
        foreach (var file in Directory.EnumerateFiles(mappingsDir, "*.cs"))
        {
            var text = File.ReadAllText(file);
            foreach (Match block in MapBlock.Matches(text))
            {
                var entity = block.Groups["entity"].Value;
                var ignored = new HashSet<string>(
                    IgnoredIdentifier.Matches(block.Groups["ignores"].Value)
                        .Select(match => match.Groups[1].Value),
                    StringComparer.Ordinal);

                var fields = new HashSet<string>(StringComparer.Ordinal);
                var bodyStart = block.Index + block.Length;
                foreach (Match property in PropertyDecl.Matches(text, bodyStart))
                {
                    if (property.Index > bodyStart && IsMappingBodyEnd(text, bodyStart, property.Index))
                    {
                        break;
                    }

                    var name = property.Groups[1].Value;
                    if (ignored.Contains(name) || AuditFields.Contains(name))
                    {
                        continue;
                    }

                    // 主键由应用侧雪花 ID 生成，更新语句不应包含
                    if (property.Groups["tail"].Value.Contains("IsPrimary(true)", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    fields.Add(name);
                }

                result[entity] = fields;
            }
        }

        return result;
    }

    private static bool IsMappingBodyEnd(string text, int bodyStart, int index)
    {
        // 映射块以 }); 收尾；属性声明之后出现首个 "});" 即视为离开该块
        var tail = text.Substring(bodyStart, index - bodyStart);
        return tail.Contains("});", StringComparison.Ordinal);
    }

    private static string LocateBackendRoot() => ArchScan.BackendRoot;
}
