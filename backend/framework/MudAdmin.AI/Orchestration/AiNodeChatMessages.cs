using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Application.AI.Ports;

namespace MudAdmin.AI.Orchestration;

/// <summary>
/// 节点消息互转：role 归一化为 MAF 角色，附件引用按当前用户归属装载为图片/文本内容。
/// </summary>
internal static class AiNodeChatMessages
{
    public static async Task<IReadOnlyList<ChatMessage>> ConvertAsync(IReadOnlyList<AiNodeChatMessage> messages,
        long userId, IAiAttachmentContentLoader attachmentLoader, CancellationToken ct)
    {
        var result = new List<ChatMessage>(messages.Count);
        foreach (var message in messages)
        {
            var role = ToRole(message.Role);
            if (message.Attachments is not { Count: > 0 })
            {
                result.Add(new ChatMessage(role, message.Content));
                continue;
            }

            var references = message.Attachments
                .Select(static reference => new AiChatAttachment(reference.Kind, reference.OssId))
                .ToArray();
            var resolved = await attachmentLoader.LoadAsync(userId, references, ct: ct).ConfigureAwait(false);
            var contents = new List<AIContent>();
            if (!string.IsNullOrEmpty(message.Content))
            {
                contents.Add(new TextContent(message.Content));
            }

            foreach (var item in resolved)
            {
                if (item.Bytes is { Length: > 0 } && !string.IsNullOrEmpty(item.MimeType))
                {
                    contents.Add(new DataContent(item.Bytes, item.MimeType));
                }
                else if (!string.IsNullOrEmpty(item.Text))
                {
                    contents.Add(new TextContent($"[附件 {item.Name}]\n{item.Text}"));
                }

                if (!string.IsNullOrEmpty(item.Note))
                {
                    contents.Add(new TextContent(item.Note));
                }
            }

            result.Add(new ChatMessage(role, contents));
        }

        return result;
    }

    public static ChatRole ToRole(string role) => role switch
    {
        "system" => ChatRole.System,
        "assistant" => ChatRole.Assistant,
        _ => ChatRole.User
    };
}
