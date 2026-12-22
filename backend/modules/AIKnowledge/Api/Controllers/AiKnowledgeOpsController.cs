using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.AiKnowledge.Application.Commands;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.AiKnowledge.Controllers;

/// <summary>
/// AI 知识库跨库运维台（只读队列 + 后续批量/诊断）：全站可见范围内的文档处理阶段、
/// 失败原因、OCR 诊断与死信。独立控制器，避免继续膨胀 <c>AiKnowledgeController</c>。
/// </summary>
[ApiController]
[Route("ai/knowledge/ops")]
[Authorize]
public sealed class AiKnowledgeOpsController(IMediator mediator) : ControllerBase
{
    /// <summary>跨库文档队列：可见性下推 + 固定更新时间倒序 + 行级能力位。</summary>
    [HttpGet("documents")]
    [RequirePermission("ai:knowledge:document:list")]
    [OperLog("知识库跨库文档查询", BusinessType.Query, Action = "查询", Target = "知识库")]
    public async Task<R<PageResult<AiKnowledgeOpsDocumentVo>>> Documents(
        [FromQuery] PageQuery page,
        [FromQuery] string? keyword,
        [FromQuery] long? knowledgeId,
        [FromQuery] string? status,
        [FromQuery] string? vectorSyncStatus,
        [FromQuery] string? ocrMode,
        [FromQuery] bool onlyFailed,
        [FromQuery] bool onlyUnreadable,
        [FromQuery] string? ocrFailureKind,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeOpsDocumentsQuery(page, keyword, knowledgeId, status,
            vectorSyncStatus, ocrMode, onlyFailed, onlyUnreadable, ocrFailureKind), ct));

    /// <summary>可见库范围的文档处理计数（含死信），口径与跨库文档列表一致。</summary>
    [HttpGet("summary")]
    [RequirePermission("ai:knowledge:document:list")]
    [OperLog("知识库跨库文档计数", BusinessType.Query, Action = "查询", Target = "知识库")]
    public async Task<R<AiKnowledgeOpsSummaryVo>> Summary(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeOpsSummaryQuery(), ct));

    /// <summary>
    /// 向量删除死信分页（Tab 2）：可见性 ReadBit 下推、行级重置能力位按 EditBit。
    /// 重置复用单库既有端点 <c>POST ai/knowledge/{id}/vector-deletes/{deleteId}/reset</c>。
    /// </summary>
    [HttpGet("vector-deletes")]
    [RequirePermission("ai:knowledge:document:reprocess")]
    [OperLog("知识库向量删除死信查询", BusinessType.Query, Action = "查询", Target = "知识库")]
    public async Task<R<PageResult<AiKnowledgeVectorDeleteVo>>> VectorDeletes(
        [FromQuery] PageQuery page,
        [FromQuery] long? knowledgeId,
        [FromQuery] string? keyword,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeVectorDeletesQuery(page, knowledgeId, keyword), ct));

    /// <summary>
    /// 跨库批量重新索引：按所属库分组后逐组复用单库批量重跑；部分成功语义，失败明细逐条返回。
    /// </summary>
    [HttpPost("documents/batch-reprocess")]
    [RepeatSubmit]
    [RequirePermission("ai:knowledge:document:reprocess")]
    [OperLog("跨库批量重新索引知识文档", BusinessType.Update, Action = "批量重新索引", Target = "知识库")]
    public async Task<R<AiKnowledgeBatchResultVo>> BatchReprocess(
        [FromBody] AiKnowledgeBatchReprocessBo body,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new CrossKnowledgeBatchReprocessCommand(body.DocumentIds, body.OcrMode), ct));

    /// <summary>
    /// 跨库批量删除：按所属库分组后逐组复用单库批量删除；部分成功语义，失败明细逐条返回。
    /// </summary>
    [HttpPost("documents/batch-remove")]
    [RepeatSubmit]
    [RequirePermission("ai:knowledge:document:remove")]
    [OperLog("跨库批量删除知识文档", BusinessType.Delete, Action = "批量删除", Target = "知识库")]
    public async Task<R<AiKnowledgeBatchResultVo>> BatchRemove(
        [FromBody] AiKnowledgeBatchBo body,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new CrossKnowledgeBatchRemoveCommand(body.DocumentIds), ct));

    /// <summary>
    /// 全量重建索引：可见范围内全部文档回到待索引（digest 升版、分块参数模型升级后的强制重建入口）。
    /// 部分成功语义；正在索引且租约有效的文档跳过，由当前运行自然结束。
    /// </summary>
    [HttpPost("rebuild-all-indexes")]
    [RepeatSubmit]
    [RequirePermission("ai:knowledge:document:reprocess")]
    [OperLog("知识库全量重建索引", BusinessType.Update, Action = "全量重建", Target = "知识库")]
    public async Task<R<AiKnowledgeBatchResultVo>> RebuildAllIndexes(
        [FromBody] AiKnowledgeRebuildAllIndexesBo body,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new RebuildAllAiKnowledgeIndexesCommand(body.OcrMode), ct));

    /// <summary>运行期诊断：配置快照 + OCR 引擎可用性 + 向量存储健康，只读。</summary>
    [HttpGet("status")]
    [RequirePermission("ai:knowledge:document:list")]
    [OperLog("知识库运行期诊断", BusinessType.Query, Action = "查询", Target = "知识库")]
    public async Task<R<AiKnowledgeOpsStatusVo>> Status(CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeOpsStatusQuery(), ct));
}
