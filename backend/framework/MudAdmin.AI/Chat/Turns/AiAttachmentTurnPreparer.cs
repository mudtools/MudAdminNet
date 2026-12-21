using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// 附件准备阶段：总开关 → 显式同意 → 视觉能力门槛（仅图片硬拒）→ 归属/体积/抽取（由装载端口校验）。
/// 不携带附件时返回空集合，不做任何额外调用。
/// </summary>
internal sealed partial class AiAttachmentTurnPreparer(
    IAiAttachmentContentLoader attachmentLoader,
    IAiUserPreferenceStore preferenceStore,
    ICurrentUser currentUser,
    IOptionsMonitor<AiOptions> options)
{
    /// <summary>按本轮输入与生效模型载入附件内容。</summary>
    public async Task<IReadOnlyList<AiResolvedAttachment>> PrepareAsync(AiTurnPreparedInput input,
        AiModelDescriptor model, CancellationToken ct)
    {
        var attachments = input.Attachments;
        if (attachments.Count == 0)
        {
            return [];
        }

        var settings = options.CurrentValue.Attachment;
        if (!settings.Enabled)
        {
            throw new AiChatException(AiChatErrorCodes.UpstreamError, "管理员已关闭附件功能");
        }

        var userId = currentUser.UserId ?? 0;
        if (settings.RequireConsent && !await preferenceStore.HasAttachmentConsentAsync(userId, ct))
        {
            throw new AiChatException(AiChatErrorCodes.ConsentRequired,
                "请先确认上传内容使用条款后再发送附件");
        }

        // 视觉能力门槛：图片直接送模型；PDF 不可读页可由同一模型「页面图像转录」兜底
        // （用户未上传图片时，模型无视觉能力不属于参数错误，属于能力降级，由上下文自行关闭）
        if (attachments.Any(attachment => attachment.IsImage) && !model.SupportsVision)
        {
            throw new ServiceException("该模型不支持图片输入，请切换支持视觉的模型或移除图片");
        }

        var vision = new AiAttachmentVisionContext(settings.VisionFallbackEnabled, model);
        return await attachmentLoader.LoadAsync(userId, attachments, vision, ct);
    }
}
