using System.Text.Json.Nodes;

using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Install;
using MudAdmin.Seeding;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.ContractTests;

/// <summary>
/// 权限依赖目录门禁（docs/PRD/权限体系缺陷修复与能力完善方案.md §4.2）：
/// 依赖边只允许"写 → 只读查询"且必须同域，否则登录期展开会把别的域权限注入本端会话。
/// <list type="bullet">
/// <item>目标码必须以 <c>:query</c> 结尾（只读白名单为空，未来如放行 <c>:optionselect</c> 需显式登记）；</item>
/// <item>父子码都必须存在于权限基线与种子 F 按钮，且同域；</item>
/// <item>目标码在其域内必须是唯一 F 按钮（种子中 <c>system:role:edit</c> 同时是隐藏 C 菜单与 F 按钮，反查必须限定 F 型）；</item>
/// <item>目录无环、无自环，展开幂等；</item>
/// <item>更新模式写出 <c>permission-dependencies.json</c>，供前端 <c>pnpm gen:permissions</c> 生成 TS 常量。</item>
/// </list>
/// </summary>
public sealed class PermissionDependencyCatalogTests
{
    private const string BaselineFile = "permission-dependencies.json";

    /// <summary>允许作为依赖目标的只读动作后缀（当前只放行 query，新增需在此显式登记并说明理由）</summary>
    private static readonly string[] ReadOnlySuffixes = [":query"];

    /// <summary>种子中指定权限码的 F 按钮（按钮边界由父菜单继承，域以自身声明为准）</summary>
    private static List<MenuSeed> SeededButtons(string perms)
        => InstallSeedData.Menus
            .Where(menu => menu.Type == "F" && string.Equals(menu.Perms, perms, StringComparison.Ordinal))
            .ToList();

    private static HashSet<string> BaselinePermissions()
    {
        var baseline = OpenApiSurface.TryReadBaseline("permissions.baseline.json");
        Assert.True(baseline is not null,
            "缺少 permissions.baseline.json（先执行 MUDADMIN_CONTRACT_UPDATE=1 dotnet test tests/MudAdmin.ContractTests）");
        return (baseline!["codes"] as JsonArray ?? [])
            .Select(node => node!.GetValue<string>())
            .ToHashSet(StringComparer.Ordinal);
    }

    private static JsonObject ToJson()
    {
        var map = new JsonObject();
        foreach (var (code, dependencies) in PermissionDependencies.Map.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            map[code] = new JsonArray([.. dependencies
                .OrderBy(code => code, StringComparer.Ordinal)
                .Select(code => JsonValue.Create(code))]);
        }

        return map;
    }

    [Fact]
    public void 依赖目标必须是只读查询且存在于权限基线()
    {
        var baseline = BaselinePermissions();
        var violations = new List<string>();

        foreach (var (code, dependencies) in PermissionDependencies.Map)
        {
            if (!baseline.Contains(code))
            {
                violations.Add($"{code}：父码不在权限基线");
            }

            foreach (var dependency in dependencies)
            {
                if (!ReadOnlySuffixes.Any(suffix => dependency.EndsWith(suffix, StringComparison.Ordinal)))
                {
                    violations.Add($"{code} → {dependency}：依赖目标不是只读查询码（仅允许 {string.Join("/", ReadOnlySuffixes)}）");
                }
                if (!baseline.Contains(dependency))
                {
                    violations.Add($"{code} → {dependency}：目标码不在权限基线");
                }
            }
        }

        Assert.True(violations.Count == 0, "权限依赖目录非法：\n  " + string.Join("\n  ", violations));
    }

    [Fact]
    public void 依赖父子码必须有按钮种子且同域()
    {
        var violations = new List<string>();

        foreach (var (code, dependencies) in PermissionDependencies.Map)
        {
            var parents = SeededButtons(code);
            if (parents.Count == 0)
            {
                violations.Add($"{code}：缺少 F 型按钮种子");
                continue;
            }

            foreach (var dependency in dependencies)
            {
                var targets = SeededButtons(dependency);
                if (targets.Count == 0)
                {
                    violations.Add($"{code} → {dependency}：缺少 F 型按钮种子");
                    continue;
                }

                if (!parents.Any(parent => targets.Any(target =>
                        string.Equals(parent.Domain, target.Domain, StringComparison.Ordinal))))
                {
                    violations.Add($"{code} → {dependency}：父子码种子不同域（会把其他域权限注入本端会话）");
                }
            }
        }

        Assert.True(violations.Count == 0, "权限依赖种子配置非法：\n  " + string.Join("\n  ", violations));
    }

    [Fact]
    public void 依赖目标在域内必须是唯一按钮()
    {
        var duplicated = new List<string>();
        foreach (var dependency in PermissionDependencies.Map.Values.SelectMany(item => item).Distinct(StringComparer.Ordinal))
        {
            var targets = SeededButtons(dependency);
            var domains = targets.Select(menu => menu.Domain).Distinct(StringComparer.Ordinal).ToList();
            var duplicatedDomains = domains
                .Where(domain => targets.Count(menu => string.Equals(menu.Domain, domain, StringComparison.Ordinal)) > 1)
                .ToList();
            if (duplicatedDomains.Count > 0)
            {
                duplicated.Add($"{dependency}：域 {string.Join(",", duplicatedDomains)} 内存在多条 F 按钮，反查将命中多条");
            }
        }

        Assert.True(duplicated.Count == 0, "依赖目标按钮不唯一：\n  " + string.Join("\n  ", duplicated));
    }

    [Fact]
    public void 依赖目录不得成环或自环()
    {
        var violations = new List<string>();
        foreach (var (code, dependencies) in PermissionDependencies.Map)
        {
            if (dependencies.Contains(code, StringComparer.Ordinal))
            {
                violations.Add($"{code}：自环");
            }
        }

        // 三色标记 DFS：灰=在当前栈上，命中灰色即为环
        var state = new Dictionary<string, int>(StringComparer.Ordinal);
        var stack = new List<string>();

        void Visit(string code)
        {
            state[code] = 1;
            stack.Add(code);
            if (PermissionDependencies.Map.TryGetValue(code, out var dependencies))
            {
                foreach (var dependency in dependencies)
                {
                    if (!state.TryGetValue(dependency, out var color))
                    {
                        Visit(dependency);
                    }
                    else if (color == 1)
                    {
                        violations.Add(string.Join(" → ", stack.SkipWhile(item => item != dependency).Append(dependency)));
                    }
                }
            }
            state[code] = 2;
            stack.RemoveAt(stack.Count - 1);
        }

        foreach (var code in PermissionDependencies.Map.Keys.OrderBy(code => code, StringComparer.Ordinal))
        {
            if (!state.ContainsKey(code))
            {
                Visit(code);
            }
        }

        Assert.True(violations.Count == 0, "权限依赖存在环：\n  " + string.Join("\n  ", violations));
    }

    [Fact]
    public void 依赖展开必须幂等且保留未知码()
    {
        foreach (var code in PermissionDependencies.Map.Keys)
        {
            var once = PermissionDependencyExpander.Expand([code]);
            var twice = PermissionDependencyExpander.Expand(once);

            Assert.Contains(code, once);
            Assert.Equal(once.OrderBy(item => item, StringComparer.Ordinal),
                twice.OrderBy(item => item, StringComparer.Ordinal));
            foreach (var dependency in PermissionDependencies.Map[code])
            {
                Assert.Contains(dependency, once);
            }
        }

        Assert.Empty(PermissionDependencyExpander.Expand([]));
        Assert.Equal(["unknown:perm"], PermissionDependencyExpander.Expand(["unknown:perm"]));
        Assert.DoesNotContain("unknown:perm", PermissionDependencyExpander.ExpandWithSource(["unknown:perm"]).Keys);
    }

    [Fact]
    public void 依赖展开应返回新增码及其来源()
    {
        var added = PermissionDependencyExpander.ExpandWithSource(["system:role:edit"]);

        Assert.Equal(["system:role:query"], added.Keys.OrderBy(code => code, StringComparer.Ordinal));
        Assert.Equal(["system:role:edit"], added["system:role:query"]);

        // 已显式授予的码不算新增
        Assert.DoesNotContain("system:role:query",
            PermissionDependencyExpander.ExpandWithSource(["system:role:edit", "system:role:query"]).Keys);
    }

    /// <summary>
    /// 生成物基线：默认要求精确一致（改依赖目录必须走 MUDADMIN_CONTRACT_UPDATE=1 重生成并审查），
    /// 前端 <c>gen:permissions</c> 只读这份文件，禁止在前端另维护依赖映射。
    /// </summary>
    [Fact]
    public void 依赖目录应与生成物一致()
    {
        var current = ToJson();

        if (OpenApiSurface.UpdateMode)
        {
            OpenApiSurface.WriteBaseline(BaselineFile, current);
            return;
        }

        var baseline = OpenApiSurface.TryReadBaseline(BaselineFile);
        if (baseline is null)
        {
            OpenApiSurface.WriteBaseline(BaselineFile, current);
            Assert.Fail($"依赖基线缺失，已生成 Baselines/{BaselineFile}；请审查后提交，再执行门禁。");
        }

        Assert.True(
            string.Equals(OpenApiSurface.Serialize(current), OpenApiSurface.Serialize(baseline), StringComparison.Ordinal),
            $"权限依赖目录与 Baselines/{BaselineFile} 不一致。确认变更后执行 "
            + "MUDADMIN_CONTRACT_UPDATE=1 dotnet test tests/MudAdmin.ContractTests 重生成，并重新执行 pnpm gen:permissions。");
    }
}
