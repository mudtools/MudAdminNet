using System.Globalization;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>表单版本号规则：同编码下按可解析的 v{n} 递增，非法历史值不参与计算。</summary>
public static class FlowFormVersion
{
    /// <summary>下一版本号：v1/v2/... → v{n+1}；无有效版本时返回 v1</summary>
    public static string Next(IEnumerable<string?> versions)
    {
        var max = 0;
        foreach (var version in versions)
        {
            if (version is { Length: > 1 } && version[0] is 'v' or 'V'
                && int.TryParse(version[1..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
            {
                max = Math.Max(max, number);
            }
        }
        return $"v{max + 1}";
    }
}
