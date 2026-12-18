using System.Globalization;

using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System.AiAsset;

/// <summary>
/// 智能体关系引用的唯一归一口径：知识库 / 子智能体 / 技能版本以 long 承载，MCP 服务以字符串承载。
/// 保存侧（Codec）与比较侧（Comparer）共用同一套过滤 / 去重 / 排序规则，避免两处漂移。
/// </summary>
internal static class AiAgentRefNormalizer
{
    /// <summary>long 引用集合：过滤非正数 → 去重 → 数值升序。</summary>
    internal static long[] Ids(IEnumerable<long>? source)
        => (source ?? []).Where(id => id > 0).Distinct().Order().ToArray();

    /// <summary>
    /// MCP 服务标识（字符串承载）：去空白 → 校验为正整数 → 去重 → 数值升序 → 规范字符串。
    /// 与保存侧同一规则，保证"快照 JSON"与"Diff 回填"的顺序一致。
    /// </summary>
    internal static string[] McpServerIds(IEnumerable<string>? source)
    {
        var values = (source ?? []).Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim()).ToArray();
        var ids = new List<long>(values.Length);
        foreach (var value in values)
        {
            if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            {
                throw new ServiceException("MCP 服务标识必须是大于零的整数字符串");
            }
            ids.Add(id);
        }

        return ids.Distinct().Order().Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray();
    }
}
