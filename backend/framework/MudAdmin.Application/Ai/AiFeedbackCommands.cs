using Mediator;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.Ai;

/// <summary>
/// 提交/更新一条助手回答反馈（PUT /ai/session/{sessionId}/turns/{seq}/feedback）：
/// 幂等 upsert，同一助手轮次只保留最新一条。校验评级、原因标签与备注，归属由当前登录人强制覆盖。
/// </summary>
public sealed record SetAiTurnFeedbackCommand(
    string SessionId,
    int Seq,
    string Rating,
    IReadOnlyList<string>? ReasonTags = null,
    string? Comment = null) : ICommand<AiTurnFeedback?>, ITransactionalCommand;

/// <summary>清空一条助手轮次的反馈（DELETE /ai/session/{sessionId}/turns/{seq}/feedback）；幂等。</summary>
public sealed record ClearAiTurnFeedbackCommand(string SessionId, int Seq)
    : ICommand<AiTurnFeedback?>, ITransactionalCommand;

/// <summary>
/// 反馈写命令：所有入参在命令层归一化后再落库——
/// 未知原因码 / 超量标签 / 超长备注一律拒绝（不静默丢弃），好评清空原因与备注。
/// </summary>
public sealed class SetAiTurnFeedbackCommandHandler(
    IAiChatSessionStore sessionStore,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : ICommandHandler<SetAiTurnFeedbackCommand, AiTurnFeedback?>
{
    public async ValueTask<AiTurnFeedback?> Handle(SetAiTurnFeedbackCommand command,
        CancellationToken cancellationToken)
    {
        var sessionId = RollbackAiSessionTurnCommandHandler.Normalize(command.SessionId);
        if (command.Seq <= 0)
        {
            throw new DomainException("轮次序号不合法");
        }

        if (!AiFeedbackRatings.IsValid(command.Rating))
        {
            throw new DomainException("反馈评级不合法");
        }

        // 好评不带原因与备注；服务端强制清空，避免「赞 + 原因」这类脏组合
        IReadOnlyList<string> reasonTags = [];
        string? comment = null;
        if (string.Equals(command.Rating, AiFeedbackRatings.Bad, StringComparison.Ordinal))
        {
            reasonTags = NormalizeReasonTags(command.ReasonTags);
            comment = NormalizeComment(command.Comment);
        }

        var userId = currentUser.UserId ?? throw new NotLoginException("未登录，无法提交反馈");
        var feedbackTime = timeProvider.GetUtcNow().UtcDateTime;
        var write = new AiTurnFeedbackWrite(command.Rating, reasonTags, comment, feedbackTime);
        if (!await sessionStore.SetTurnFeedbackAsync(userId, sessionId, command.Seq, write, cancellationToken))
        {
            // 会话不存在/越权/该 seq 不是助手行：统一按不存在处理，不泄漏存在性
            throw new DomainException("会话或轮次不存在");
        }

        return new AiTurnFeedback(command.Rating, reasonTags, comment, feedbackTime);
    }

    /// <summary>原因标签归一化：去重保序、≤3、仅接受稳定码。</summary>
    private static List<string> NormalizeReasonTags(IReadOnlyList<string>? reasonTags)
    {
        if (reasonTags is null || reasonTags.Count == 0)
        {
            return [];
        }

        var result = new List<string>(Math.Min(reasonTags.Count, AiFeedbackReasons.MaxTagsPerFeedback));
        foreach (var tag in reasonTags)
        {
            var value = tag?.Trim();
            if (string.IsNullOrEmpty(value))
            {
                continue;
            }

            if (!AiFeedbackReasons.IsValid(value))
            {
                throw new DomainException($"未知的原因标签「{value}」");
            }

            if (!result.Contains(value, StringComparer.Ordinal))
            {
                result.Add(value);
            }
        }

        if (result.Count > AiFeedbackReasons.MaxTagsPerFeedback)
        {
            throw new DomainException($"原因标签最多选择 {AiFeedbackReasons.MaxTagsPerFeedback} 个");
        }

        return result;
    }

    /// <summary>备注归一化：裁剪首尾空白；超过 200 字符直接拒绝。</summary>
    private static string? NormalizeComment(string? comment)
    {
        var value = comment?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (value.Length > AiFeedbackReasons.MaxCommentLength)
        {
            throw new DomainException($"备注不能超过 {AiFeedbackReasons.MaxCommentLength} 字符");
        }

        return value;
    }
}

/// <summary>清空反馈：定位失败按不存在处理；成功返回 null（前端据此清空本地状态）。</summary>
public sealed class ClearAiTurnFeedbackCommandHandler(
    IAiChatSessionStore sessionStore,
    ICurrentUser currentUser) : ICommandHandler<ClearAiTurnFeedbackCommand, AiTurnFeedback?>
{
    public async ValueTask<AiTurnFeedback?> Handle(ClearAiTurnFeedbackCommand command,
        CancellationToken cancellationToken)
    {
        var sessionId = RollbackAiSessionTurnCommandHandler.Normalize(command.SessionId);
        if (command.Seq <= 0)
        {
            throw new DomainException("轮次序号不合法");
        }

        var userId = currentUser.UserId ?? throw new NotLoginException("未登录，无法取消反馈");
        if (!await sessionStore.ClearTurnFeedbackAsync(userId, sessionId, command.Seq, cancellationToken))
        {
            throw new DomainException("会话或轮次不存在");
        }

        return null;
    }
}
