using System.Text.Json;

using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 反馈原因标签 JSON（sys_ai_chat_turn.feedback_reason_tags_json）：读写共用同一口径；
/// 空集合返回 null（落库即空），脏数据反序列化一律回落空集合，历史回显不因脏数据报错。
/// </summary>
public static class AiFeedbackReasonTagsJson
{
    /// <summary>序列化标签（空集合返回 null）</summary>
    public static string? Serialize(IReadOnlyList<string>? reasonTags)
        => reasonTags is { Count: > 0 } ? JsonSerializer.Serialize(reasonTags, JsonDefaults.Web) : null;

    /// <summary>反序列化标签（空/损坏返回空集合）</summary>
    public static IReadOnlyList<string> Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json, JsonDefaults.Web) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>
/// 提交/更新一条助手回答反馈（PUT /ai/session/{sessionId}/turns/{seq}/feedback；幂等 upsert）。
/// <para><paramref name="ReasonTags"/> 只允许稳定码，最多 3 个；<paramref name="Comment"/> 选填、≤200 字符。
/// 服务端对枚举、数量与长度做二次校验，绝不信任前端。</para>
/// </summary>
public sealed record SetAiTurnFeedbackRequest(
    string Rating,
    IReadOnlyList<string>? ReasonTags = null,
    string? Comment = null);

/// <summary>
/// 管理端回答反馈总览（GET /ai/feedback/overview）：窗口内助手轮次与反馈分布。
/// 比率为 null 表示分母为 0，前端展示「—」。
/// </summary>
public sealed record AiFeedbackOverview(
    int Days,
    int TotalAssistantTurns,
    int RatedCount,
    int GoodCount,
    int BadCount,
    double? LikeRate,
    double? FeedbackRate);

/// <summary>
/// 管理端反馈明细行（GET /ai/feedback/list）：只读脱敏展示，不提供打开他人会话正文的入口。
/// <para><see cref="ContentSnippet"/> 由服务端截断至 ≤200 字；<see cref="UserName"/> 由翻译链路回填。
/// 模型/智能体显示名由读模型批量回填，缺失时留空，前端兜底展示键值。</para>
/// </summary>
public sealed class AiFeedbackRecordItem
{
    /// <summary>会话标识（仅用于定位，不提供跳转）</summary>
    public string SessionId { get; set; } = string.Empty;

    /// <summary>助手消息 seq</summary>
    public int Seq { get; set; }

    /// <summary>反馈用户主键</summary>
    public long UserId { get; set; }

    /// <summary>反馈用户昵称（响应前按 UserId 翻译，查不到为空）</summary>
    [Translation(TranslationType.UserIdToNickname, Mapper = nameof(UserId))]
    public string? UserName { get; set; }

    /// <summary>实际服务模型标识</summary>
    public string? ModelKey { get; set; }

    /// <summary>模型显示名（读模型批量回填，缺失为空）</summary>
    public string? ModelName { get; set; }

    /// <summary>降级来源模型（非空表示本轮发生过降级）</summary>
    public string? DegradedFrom { get; set; }

    /// <summary>智能体主键（字符串化对外；无智能体为空）</summary>
    public string? AgentId { get; set; }

    /// <summary>智能体名称（读模型批量回填，缺失为空）</summary>
    public string? AgentName { get; set; }

    /// <summary>评级：good / bad</summary>
    public string Rating { get; set; } = string.Empty;

    /// <summary>原因标签（稳定码，≤3）</summary>
    public IReadOnlyList<string> ReasonTags { get; set; } = [];

    /// <summary>备注（纯文本，可能为空）</summary>
    public string? Comment { get; set; }

    /// <summary>回答摘要（服务端截断 ≤200 字）</summary>
    public string ContentSnippet { get; set; } = string.Empty;

    /// <summary>引用数量</summary>
    public int CitationCount { get; set; }

    /// <summary>反馈时间（UTC）</summary>
    public DateTime? FeedbackTime { get; set; }
}
