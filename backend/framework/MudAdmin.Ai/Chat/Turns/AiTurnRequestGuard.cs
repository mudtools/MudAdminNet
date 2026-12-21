using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// 请求护栏（一次请求一次）：总开关、入参角色/条数/长度校验、作用域互斥、会话标识合法性、
/// 预览判定与用户输入掩码。产出 <see cref="AiTurnPreparedInput"/> 冻结本轮原始输入。
/// </summary>
internal sealed partial class AiTurnRequestGuard(
    IOptionsMonitor<AiOptions> options,
    IAiContentMasker contentMasker)
{
    /// <summary>单条消息最大字符数（入参上限，防止超长内容直接打爆上游上下文）</summary>
    internal const int MaxMessageChars = 8000;

    /// <summary>校验并归一化本轮请求。</summary>
    public async Task<AiTurnPreparedInput> ValidateAsync(AiChatRequest request, CancellationToken ct)
    {
        var settings = options.CurrentValue;
        if (!settings.Enabled)
        {
            throw new AiChatException(AiChatErrorCodes.ModelUnavailable,
                "AI 能力未启用：请在「AI 模型配置」中启用一个模型");
        }
        if (request.Messages is not { Count: > 0 })
        {
            throw new DomainException("对话消息不能为空");
        }

        ValidateMessages(settings, request.Messages);

        // 服务端历史是唯一真相：每轮只能提交 1 条 user，客户端不得伪造 assistant/system
        if (request.Messages.Count != 1
            || !string.Equals(request.Messages[0].Role?.Trim(), "user", StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException("每轮只能提交 1 条 user 消息");
        }

        var only = request.Messages[0];
        var userContent = await contentMasker.MaskAsync(only.Content ?? string.Empty, ct);
        var attachments = only.Attachments ?? [];
        if (string.IsNullOrWhiteSpace(userContent) && attachments.Count == 0)
        {
            throw new DomainException("消息内容不能为空");
        }

        // 作用域互斥：智能体作用域与知识库作用域只能二选一，不静默取其一
        if (request.AgentId is > 0 && request.KnowledgeBaseId is > 0)
        {
            throw new AiChatException(AiChatErrorCodes.ScopeConflict, "不能同时指定智能体与知识库");
        }

        // 前端传入的会话序号必须与删除端点同口径校验（限长、不含 ':'），否则可拼接出越权键
        if (!string.IsNullOrWhiteSpace(request.SessionId) && !AiSessionKeys.IsValid(request.SessionId))
        {
            throw new DomainException("会话标识不合法");
        }

        var preview = request.PreviewAgentVersionId is not null;
        // 预览模式每轮新上下文：忽略客户端 sessionId，避免草稿调试污染真实会话历史
        var sessionId = preview || string.IsNullOrWhiteSpace(request.SessionId)
            ? Guid.NewGuid().ToString("N")
            : request.SessionId.Trim();

        return new AiTurnPreparedInput(userContent, attachments,
            AiAttachmentJson.Serialize(attachments) ?? string.Empty, preview, sessionId,
            request.AgentId ?? 0, request.KnowledgeBaseId, request.ModelKey,
            request.Override, request.PreviewAgentVersionId, request.AutoRun);
    }

    /// <summary>
    /// 入参白名单与上限：角色只允许 user/assistant（拒绝 system 注入），
    /// 单条限 <see cref="MaxMessageChars"/>，条数不超过 <see cref="AiOptions.MaxMessages"/>。
    /// </summary>
    internal static void ValidateMessages(AiOptions settings, IReadOnlyList<AiChatMessage> messages)
    {
        var maxCount = Math.Max(1, settings.MaxMessages);
        if (messages.Count > maxCount)
        {
            throw new DomainException($"消息条数不能超过 {maxCount} 条");
        }

        foreach (var message in messages)
        {
            var role = message.Role?.Trim().ToLowerInvariant();
            if (role is not ("user" or "assistant"))
            {
                throw new DomainException("不支持的消息角色");
            }

            if ((message.Content?.Length ?? 0) > MaxMessageChars)
            {
                throw new DomainException($"单条消息不能超过 {MaxMessageChars} 字符");
            }
        }
    }
}
