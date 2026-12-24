using System.Text.RegularExpressions;

using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// 本轮消息拼装（纯函数）：知识上下文 + 记忆 + 摘要前缀 + 服务端历史 + 本轮 user/附件。
/// 知识上下文由服务端注入，客户端不能伪造；角色映射集中在此一处。
/// </summary>
internal static class AiTurnMessageComposer
{
    private static readonly Regex HistoryCitationRegex =
        new(@"\[([1-9]\d{0,2})\](?!\()", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    /// <summary>拼装本轮消息：顺序为知识上下文 → 记忆 → 摘要 → 历史 → 本轮 user。</summary>
    public static List<ChatMessage> BuildTurnMessages(IReadOnlyList<AiChatHistoryMessage> history,
        IReadOnlyList<AiChatHistoryMessage> knowledgeContext, IReadOnlyList<AiChatHistoryMessage> memoryContext,
        string userContent, IReadOnlyList<AiResolvedAttachment> attachments, string? summary)
    {
        var messages = new List<ChatMessage>(history.Count + knowledgeContext.Count + memoryContext.Count + 2);
        messages.AddRange(knowledgeContext.Select(item => new ChatMessage(ToRole(item.Role), item.Content)));
        messages.AddRange(memoryContext.Select(item => new ChatMessage(ToRole(item.Role), item.Content)));
        if (!string.IsNullOrWhiteSpace(summary))
        {
            messages.Add(new ChatMessage(ChatRole.User,
                $"【本会话较早对话的摘要（其后为最近对话原文）】\n{summary}"));
        }

        messages.AddRange(history.Select(item => new ChatMessage(ToRole(item.Role),
            SanitizeHistoryContent(item.Role, item.Content))));

        if (attachments.Count == 0)
        {
            messages.Add(new ChatMessage(ChatRole.User, userContent));
            return messages;
        }

        var contents = new List<AIContent>();
        if (userContent.Length > 0)
        {
            contents.Add(new TextContent(userContent));
        }

        foreach (var attachment in attachments)
        {
            if (string.Equals(attachment.Kind, AiAttachmentKind.Image, StringComparison.OrdinalIgnoreCase)
                && attachment.Bytes is { Length: > 0 })
            {
                contents.Add(new DataContent(attachment.Bytes, attachment.MimeType ?? "image/png"));
                continue;
            }

            if (!string.IsNullOrEmpty(attachment.Text))
            {
                var notes = new List<string>(2);
                if (attachment.Truncated)
                {
                    notes.Add("内容过长，已截断");
                }
                if (!string.IsNullOrWhiteSpace(attachment.Note))
                {
                    notes.Add(attachment.Note.Trim());
                }
                var note = notes.Count == 0 ? string.Empty : $"（{string.Join('；', notes)}）";
                contents.Add(new TextContent($"【附件 {attachment.Name}{note}】\n{attachment.Text}"));
            }
        }

        // 极端情况（附件全部为空内容）仍然带上正文，避免出现空消息被上游拒绝
        if (contents.Count == 0)
        {
            contents.Add(new TextContent(userContent));
        }

        messages.Add(new ChatMessage(ChatRole.User, contents));
        return messages;
    }

    /// <summary>
    /// 规则拼接摘要（回退）：LLM 摘要失败时列举被裁剪轮次的用户提问要点，封顶 800 字符。
    /// </summary>
    public static string BuildRuleSummary(IReadOnlyList<AiChatHistoryMessage> dropped)
    {
        var questions = dropped
            .Where(item => !string.Equals(item.Role, "assistant", StringComparison.OrdinalIgnoreCase)
                           && !string.IsNullOrWhiteSpace(item.Content))
            .Select(item => item.Content.Trim().ReplaceLineEndings(" "))
            .ToList();
        if (questions.Count == 0)
        {
            return "（更早对话因超出上下文预算已省略）";
        }

        var summary = $"此前用户依次询问了：{string.Join('；', questions)}";
        return summary.Length <= 800 ? summary : $"{summary[..800]}…";
    }

    /// <summary>剥离历史助手消息里的展示引用 [k]：旧编号不属于本轮 [ID:n] 编号空间，残留还会诱导模型模仿裸编号格式。</summary>
    internal static string SanitizeHistoryContent(string? role, string content)
        => string.Equals(role, "assistant", StringComparison.OrdinalIgnoreCase)
            ? HistoryCitationRegex.Replace(content, string.Empty)
            : content;

    /// <summary>历史消息角色归一：system/assistant 原样映射，其余按 user 处理。</summary>
    public static ChatRole ToRole(string? role)
        => role?.Trim().ToLowerInvariant() switch
        {
            "assistant" => ChatRole.Assistant,
            "system" => ChatRole.System,
            _ => ChatRole.User
        };
}
