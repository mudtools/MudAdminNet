using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.AiKnowledge.Controllers;

/// <summary>
/// OCR 人工校对端点：查询与写操作统一要求 <c>ai:knowledge:document:reprocess</c> 权限码，
/// 命令处理器再叠加 EditBit 资源校验。
/// </summary>
[ApiController]
[Route("ai/knowledge")]
[Authorize]
public sealed class AiKnowledgeProofreadController(IMediator mediator) : ControllerBase
{
    /// <summary>获取校对工作区：基线页信息与当前页生效行（服务端已合并草稿）。</summary>
    [HttpGet("{id:long}/documents/{documentId:long}/proofread")]
    [RequirePermission("ai:knowledge:document:reprocess")]
    [OperLog("查询OCR校对内容", BusinessType.Query, Action = "查询", Target = "知识文档校对")]
    public async Task<R<AiKnowledgeOcrProofreadWorkspaceVo>> Workspace(long id, long documentId,
        [FromQuery] int? page, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeProofreadWorkspaceQuery(id, documentId, page), ct));

    /// <summary>按页保存草稿：整页最终行序列 + 乐观锁版本，返回新版本与变更页数。</summary>
    [HttpPut("{id:long}/documents/{documentId:long}/proofread/pages/{page:int}")]
    [RequirePermission("ai:knowledge:document:reprocess")]
    [OperLog("保存OCR校对页草稿", BusinessType.Update, Action = "保存草稿", Target = "知识文档校对",
        IsSaveRequestData = false, IsSaveResponseData = false)]
    public async Task<R<AiKnowledgeOcrProofreadSaveResultVo>> SavePageDraft(long id, long documentId, int page,
        [FromBody] SaveAiKnowledgeProofreadPageBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(
            new SaveAiKnowledgeProofreadPageCommand(id, documentId, page, body), ct));

    /// <summary>发布校对：固化载荷、入队非阻断重分块任务并推进同步态。</summary>
    [HttpPost("{id:long}/documents/{documentId:long}/proofread/publish")]
    [RequirePermission("ai:knowledge:document:reprocess")]
    [OperLog("发布OCR人工校对", BusinessType.Update, Action = "发布校对", Target = "知识文档校对")]
    public async Task<R<AiKnowledgeOcrProofreadPublishVo>> Publish(long id, long documentId,
        [FromBody] AiKnowledgeProofreadVersionBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new PublishAiKnowledgeProofreadCommand(id, documentId, body), ct));

    /// <summary>放弃未发布草稿：恢复到最近一次已发布载荷或机器基线。</summary>
    [HttpPost("{id:long}/documents/{documentId:long}/proofread/discard-draft")]
    [RequirePermission("ai:knowledge:document:reprocess")]
    [OperLog("放弃OCR校对草稿", BusinessType.Update, Action = "放弃草稿", Target = "知识文档校对")]
    public async Task<R<AiKnowledgeOcrProofreadSaveResultVo>> DiscardDraft(long id, long documentId,
        [FromBody] AiKnowledgeProofreadVersionBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new DiscardAiKnowledgeProofreadDraftCommand(id, documentId, body), ct));

    /// <summary>恢复机器原文：清空人工校对生效状态并入队 restore 任务。</summary>
    [HttpPost("{id:long}/documents/{documentId:long}/proofread/restore-machine")]
    [RequirePermission("ai:knowledge:document:reprocess")]
    [OperLog("恢复OCR机器原文索引", BusinessType.Update, Action = "恢复机器原文", Target = "知识文档校对")]
    public async Task<R<AiKnowledgeOcrProofreadPublishVo>> RestoreMachine(long id, long documentId,
        [FromBody] AiKnowledgeProofreadVersionBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new RestoreMachineProofreadCommand(id, documentId, body), ct));

    /// <summary>标记/取消本页已核对：轻量进度标记，只更新 reviewed_pages 与版本号。</summary>
    [HttpPut("{id:long}/documents/{documentId:long}/proofread/pages/{page:int}/reviewed")]
    [RequirePermission("ai:knowledge:document:reprocess")]
    [OperLog("标记OCR校对页已核对", BusinessType.Update, Action = "标记已核对", Target = "知识文档校对")]
    public async Task<R<AiKnowledgeOcrProofreadSaveResultVo>> MarkReviewed(long id, long documentId, int page,
        [FromBody] MarkAiKnowledgeProofreadPageReviewedBo body, CancellationToken ct)
    {
        // 页码以路由为准，请求体只承载 reviewed/version，客户端传入的页码不得改变目标页
        body.Page = page;
        return R.Ok(await mediator.Send(
            new MarkAiKnowledgeProofreadPageReviewedCommand(id, documentId, body), ct));
    }

    /// <summary>轮询校对发布进度：直读文档行与最新任务，不走缓存避免读到旧值。</summary>
    [HttpGet("{id:long}/documents/{documentId:long}/proofread/status")]
    [RequirePermission("ai:knowledge:document:reprocess")]
    [OperLog("查询OCR校对发布状态", BusinessType.Query, Action = "查询进度", Target = "知识文档校对",
        IsSaveResponseData = false)]
    public async Task<R<AiKnowledgeOcrProofreadStatusVo>> Status(long id, long documentId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeProofreadStatusQuery(id, documentId), ct));

    /// <summary>
    /// 原页 PNG 渲染：读取与权限校验在查询处理器内完成，前端无法借此访问任意 OSS 对象；
    /// 响应显式禁止代理缓存，浏览器仅在会话内复用当前页图。
    /// </summary>
    [HttpGet("{id:long}/documents/{documentId:long}/proofread/pages/{page:int}/image")]
    [RequirePermission("ai:knowledge:document:reprocess")]
    [OperLog("查看OCR校对原页图", BusinessType.Query, Action = "查看原页图", Target = "知识文档校对",
        IsSaveResponseData = false)]
    public async Task<FileContentResult> PageImage(long id, long documentId, int page, CancellationToken ct)
    {
        var image = await mediator.Send(new GetAiKnowledgeProofreadPageImageQuery(id, documentId, page), ct);
        Response.Headers.CacheControl = "private, no-cache";
        return File(image!.Bytes, image.MimeType);
    }
}
