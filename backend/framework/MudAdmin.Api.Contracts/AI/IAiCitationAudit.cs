using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Api.Contracts.AI;

/// <summary>
/// 引用审计档位：<see cref="Warn"/>（默认，保留全部引用并标注未验证）/ <see cref="Strict"/>（下发前把未验证引用降级为纯文本）。
/// </summary>
public static class AiCitationAuditModes
{
    /// <summary>告警档：保留全部引用，未验证仅打内部标记与可信度摘要</summary>
    public const string Warn = "warn";

    /// <summary>严格档：未验证引用在下发前剔除 <c>[k]</c> 标记并从引用集合移除（审计计数保留）</summary>
    public const string Strict = "strict";

    /// <summary>把配置值归一化为两种档位之一；未知值按告警档处理</summary>
    public static string Normalize(string? mode)
        => string.Equals(mode, Strict, StringComparison.OrdinalIgnoreCase) ? Strict : Warn;
}

/// <summary>
/// 单条引用审计结论：<paramref name="Index"/> 即最终回答中的 <c>[k]</c> 编号（与引用集合顺序一致），
/// <paramref name="Verified"/>=支撑句在源 Chunk 文本中定位。
/// </summary>
public sealed record AiCitationAuditItem(int Index, bool Verified);

/// <summary>
/// 引用审计摘要：随 <c>event: citations</c> 帧与落库元数据同口径下发；只含计数与档位，绝不携带引用正文。
/// </summary>
public sealed record AiCitationAuditSummary(
    [property: JsonPropertyName("total")] int Total,
    [property: JsonPropertyName("verified")] int Verified,
    [property: JsonPropertyName("unverified")] int Unverified,
    [property: JsonPropertyName("mode")] string Mode);

/// <summary>一轮引用审计结果：逐条结论 + 汇总；绝不重写 <c>[k]</c> 编号、不修改绑定集合。</summary>
public sealed record AiCitationAuditResult(
    IReadOnlyList<AiCitationAuditItem> Items,
    AiCitationAuditSummary Summary);

/// <summary>
/// 回答期引用审计端口（只读）：对最终回答中每个 <c>[k]</c> 取所绑定源 Chunk 文本，
/// 按归一化口径（折叠空白、统一全半角标点/大小写）判断引用附近支撑句是否在源文本中定位。
/// 实现不得重写答案、不得增删引用集合；strict 降级由调用方按档位执行。
/// </summary>
public interface IAiCitationAudit
{
    Task<AiCitationAuditResult> AuditAsync(string answer, IReadOnlyList<AiChatCitation> citations, string mode,
        CancellationToken ct = default);
}

/// <summary>
/// 引用审计摘要 JSON：只存计数与档位（防泄漏，绝不存正文/片段）。
/// </summary>
public static partial class AiCitationAuditJson
{
    public static string? Serialize(AiCitationAuditSummary? audit)
        => audit is null ? null : JsonSerializer.Serialize(audit, JsonDefaults.Web);

    /// <summary>正式引用标记 <c>[k]</c> 抽取（编译期生成，避免运行时编译与裁剪告警）。</summary>
    [GeneratedRegex(@"\[(\d{1,9})\]", RegexOptions.Compiled | RegexOptions.CultureInvariant)]
    public static partial Regex CitationMarkerRegex();
}

/// <summary>
/// strict 档下发前降级：仅把 <c>unverified</c> 的 <c>[k]</c> 标记去掉并从 <c>citations</c> 移除；
/// 绝不把任何引用伪造成 <c>verified</c>，也不重写仍为已核实的编号。warn 档原样返回。
/// </summary>
public static class AiCitationAuditDowngrade
{
    public static (string Answer, IReadOnlyList<AiChatCitation> Citations) Apply(string answer,
        IReadOnlyList<AiChatCitation> citations, AiCitationAuditResult audit, string mode)
    {
        if (!string.Equals(AiCitationAuditModes.Normalize(mode), AiCitationAuditModes.Strict,
                StringComparison.Ordinal)
            || audit.Items.Count == 0)
        {
            return (answer, citations);
        }

        var kept = new List<AiChatCitation>(audit.Items.Count);
        var verifiedByIndex = new bool[audit.Items.Count];
        for (var index = 0; index < audit.Items.Count; index++)
        {
            if (audit.Items[index].Verified && index < citations.Count)
            {
                kept.Add(citations[index]);
            }

            verifiedByIndex[index] = audit.Items[index].Verified;
        }

        var cursor = 0;
        var builder = new System.Text.StringBuilder(answer.Length);
        foreach (Match match in AiCitationAuditJson.CitationMarkerRegex().Matches(answer))
        {
            builder.Append(answer, cursor, match.Index - cursor);
            var number = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            // 越界或未核实的标记一律去除；核实标记原样保留（编号不被审计重写）
            if (number >= 1 && number <= verifiedByIndex.Length && verifiedByIndex[number - 1])
            {
                builder.Append(match.Value);
            }

            cursor = match.Index + match.Length;
        }

        builder.Append(answer, cursor, answer.Length - cursor);
        return (builder.ToString(), kept);
    }
}
