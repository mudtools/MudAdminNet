using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.Ai;

/// <summary>
/// 保存当前用户的默认模型（POST /ai/preference；docs/ai-config-remediation-plan.md §5.3 / P3）。
/// <c>ModelKey</c> 为空表示清除偏好（恢复跟随系统默认）。
/// 单表单行写入，无跨聚合不变量，故不声明事务（避免为一次 upsert 开启事务）。
/// </summary>
public sealed record SetAiUserPreferenceCommand(string? ModelKey) : ICommand<object?>;

/// <summary>
/// 偏好保存 Handler：模型必须存在且启用（否则下次进入对话页仍会回落默认，保存无意义）。
/// 校验复用注册表快照，不额外查库（与对话链路同一口径）。
/// </summary>
public sealed class SetAiUserPreferenceCommandHandler(
    IAiModelRegistry modelRegistry,
    IAiUserPreferenceStore preferenceStore,
    ICurrentUser currentUser) : ICommandHandler<SetAiUserPreferenceCommand, object?>
{
    public async ValueTask<object?> Handle(SetAiUserPreferenceCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new NotLoginException("未登录，无法保存 AI 偏好");

        var modelKey = command.ModelKey?.Trim();
        if (string.IsNullOrEmpty(modelKey))
        {
            await preferenceStore.SaveAsync(userId, null, cancellationToken);
            return null;
        }

        _ = await modelRegistry.FindAsync(modelKey, cancellationToken)
            ?? throw new ServiceException("所选模型不可用，请刷新页面后重选");

        await preferenceStore.SaveAsync(userId, modelKey, cancellationToken);
        return null;
    }
}

/// <summary>
/// 记录/撤回"上传内容将发送给第三方模型"的显式同意（POST/DELETE /ai/consent；ADR-12）：
/// 同意只存时间戳（一人一行），撤回置空；幂等，重复调用不改变已记录的首次同意时间之外的语义。
/// </summary>
public sealed record SetAiAttachmentConsentCommand(bool Consented) : ICommand<bool>;

/// <summary>同意状态写入：复用偏好表 upsert（单行写入，无需跨聚合事务）</summary>
public sealed class SetAiAttachmentConsentCommandHandler(
    IAiUserPreferenceStore preferenceStore,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : ICommandHandler<SetAiAttachmentConsentCommand, bool>
{
    public async ValueTask<bool> Handle(SetAiAttachmentConsentCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new NotLoginException("未登录，无法保存附件使用同意");
        await preferenceStore.SaveAttachmentConsentAsync(userId, command.Consented,
            timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        return true;
    }
}
