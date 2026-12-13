using MudAdmin.Api.Contracts.Push;

namespace MudAdmin.Application.System;

/// <summary>
/// 站内消息盒子与原生推送共用的判定/文案规则（唯一实现）：
/// 「哪些消息落库/推送」与「标题/正文兜底」必须同口径，否则同一消息在消息盒子与系统通知里会不一致。
/// </summary>
internal static class PushMessageRules
{
    /// <summary>是否属于消息/通知类（排除 LLM 对话内容）：消息盒子与原生推送共用。</summary>
    public static bool Supports(PushPayload payload)
        => payload.Type is PushType.Message or PushType.Notice
           && payload.Source != PushSource.Llm;

    /// <summary>消息分类（源 resolveCategory）：notice / workflow / system。</summary>
    public static string ResolveCategory(PushPayload payload)
    {
        if (payload.Type == PushType.Notice || payload.Source == PushSource.Notice)
        {
            return "notice";
        }
        return payload.Source == PushSource.Workflow ? "workflow" : "system";
    }

    /// <summary>消息标题（源 resolveTitle）：按分类取固定文案。</summary>
    public static string ResolveTitle(PushPayload payload)
        => ResolveCategory(payload) switch
        {
            "notice" => "通知公告消息",
            "workflow" => "工作流消息",
            _ => "系统消息"
        };

    /// <summary>从 data 中提取 noticeContent（源 resolveContent）。</summary>
    public static string? ResolveNoticeContent(PushPayload payload)
        => payload.Data is IDictionary<string, object?> map && map.TryGetValue("noticeContent", out var value)
            ? value?.ToString()
            : null;
}
