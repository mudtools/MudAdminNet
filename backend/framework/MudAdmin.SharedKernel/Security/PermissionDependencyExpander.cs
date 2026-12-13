namespace MudAdmin.SharedKernel.Security;

/// <summary>
/// 权限依赖展开（纯函数、无状态、线程安全，与本仓 <c>SysMenuPresentation.ExpandWithAncestors</c> 同范式，零 DI）。
/// 两处调用，职责不同：
/// <list type="bullet">
/// <item>登录装配（<c>LoginUserBuilder</c>）：兜底展开，保证任何已存在的授权组合都能拿到只读依赖；</item>
/// <item>授权保存（<c>UpdateSysRoleMenusCommandHandler</c>）：把补齐码落库，可回显、可审计。</item>
/// </list>
/// </summary>
public static class PermissionDependencyExpander
{
    /// <summary>返回依赖闭包（含入参本身）；空集合返回空集，未知码原样保留。</summary>
    public static IReadOnlySet<string> Expand(IEnumerable<string> codes)
    {
        var input = Normalize(codes);
        var result = new HashSet<string>(input, StringComparer.Ordinal);
        foreach (var code in ExpandWithSource(input).Keys)
        {
            result.Add(code);
        }

        return result;
    }

    /// <summary>返回新增码 → 触发它的父码，供授权期日志与"自动补齐"提示使用；已在入参中的码不算新增。</summary>
    public static IReadOnlyDictionary<string, string[]> ExpandWithSource(IEnumerable<string> codes)
    {
        var input = Normalize(codes);
        // BFS 逐层展开；visited 防止目录里意外成环导致死循环（契约测试仍强制无环）
        var added = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        var visited = new HashSet<string>(input, StringComparer.Ordinal);
        var queue = new Queue<string>(input.OrderBy(code => code, StringComparer.Ordinal));

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!PermissionDependencies.Map.TryGetValue(current, out var dependencies))
            {
                continue;
            }

            foreach (var dependency in dependencies)
            {
                if (!added.TryGetValue(dependency, out var sources))
                {
                    added[dependency] = sources = new SortedSet<string>(StringComparer.Ordinal);
                }
                sources.Add(current);

                if (visited.Add(dependency))
                {
                    queue.Enqueue(dependency);
                }
            }
        }

        return added
            .Where(pair => !input.Contains(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal);
    }

    private static HashSet<string> Normalize(IEnumerable<string> codes)
        => codes.Where(code => !string.IsNullOrWhiteSpace(code))
            .Select(code => code.Trim())
            .ToHashSet(StringComparer.Ordinal);
}
