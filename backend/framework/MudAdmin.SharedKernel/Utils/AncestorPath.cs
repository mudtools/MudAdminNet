namespace MudAdmin.SharedKernel.Utils;

/// <summary>
/// 树形实体的祖级路径（源端 ancestors 逗号串）解析、拼接与重挂载：部门、流程分类等共用。
/// </summary>
public static class AncestorPath
{
    /// <summary>拼接祖级列表：父级 ancestors + 父级 id（空父级回退根前缀）</summary>
    public static string Build(string? parentAncestors, long parentId, string rootAncestors)
        => $"{(string.IsNullOrWhiteSpace(parentAncestors) ? rootAncestors : parentAncestors)},{parentId}";

    /// <summary>解析祖级 ID 列表（跳过空白、非法值与非正数）</summary>
    public static IReadOnlyList<long> Parse(string? ancestors)
    {
        if (string.IsNullOrWhiteSpace(ancestors))
        {
            return [];
        }

        var result = new List<long>();
        foreach (var text in ancestors.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (long.TryParse(text, out var id) && id > 0)
            {
                result.Add(id);
            }
        }

        return result;
    }

    /// <summary>
    /// 由祖级列表推算节点层级（根级为 1）。
    /// 祖先串里的 "0" 与非法项会被 <see cref="Parse"/> 忽略，因此根节点的祖先 "0" 对应层级 1。
    /// </summary>
    public static int DepthOf(string? ancestors) => Parse(ancestors).Count + 1;

    /// <summary>
    /// 父级迁移后重算后代祖先链（replaceFirst 语义）
    /// 只替换首次出现的旧前缀，保持后续层级不变；参数为空时原样返回。
    /// </summary>
    public static string? Rebase(string? current, string? oldAncestors, string? newAncestors)
    {
        if (string.IsNullOrEmpty(oldAncestors) || string.IsNullOrEmpty(newAncestors))
        {
            return current;
        }

        var path = current ?? string.Empty;
        var index = path.IndexOf(oldAncestors, StringComparison.Ordinal);
        return index < 0
            ? newAncestors
            : string.Concat(path.AsSpan(0, index), newAncestors, path.AsSpan(index + oldAncestors.Length));
    }
}
