using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Modules.AiKnowledge.Application.Queries;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.AiKnowledge.Controllers;

/// <summary>
/// 业务端只读知识库目录。与后台管理端点分离路由，避免与 <c>GET ai/knowledge/{id}</c> 冲突。
/// 只返回 QueryBit 可见且启用的知识库；原文下载仍走 <c>ai:knowledge:read</c> + ReadBit。
/// <para>
/// 分段定位端点落在 <c>/ai/knowledge/catalog/**</c> 下，已被客户端种子的
/// <c>AiKnowledgeAccessPath</c> 放行（无需新增 access_path）；权限仍是原文读取码，
/// 服务端再按 ReadBit 逐库裁决。
/// </para>
/// </summary>
[ApiController]
[Route("ai/knowledge/catalog")]
[Authorize]
[ClientAccess("admin,biz", "pc,app")]
public sealed class AiKnowledgeCatalogController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission("ai:knowledge:apply")]
    [OperLog("浏览知识库", BusinessType.Query, Action = "浏览", Target = "知识库")]
    public async Task<R<PageResult<AiKnowledgeCatalogItemVo>>> List([FromQuery] PageQuery page,
        [FromQuery] string? keyword, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeCatalogQuery(page, keyword), ct));

    [HttpGet("{id:long}")]
    [RequirePermission("ai:knowledge:apply")]
    [OperLog("查看知识库", BusinessType.Query, Action = "查看", Target = "知识库")]
    public async Task<R<AiKnowledgeCatalogDetailVo?>> Get(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeCatalogDetailQuery(id), ct));

    [HttpGet("{id:long}/documents")]
    [RequirePermission("ai:knowledge:apply")]
    [OperLog("查看知识库文档", BusinessType.Query, Action = "查看", Target = "知识文档")]
    public async Task<R<PageResult<AiKnowledgeCatalogDocumentVo>>> Documents(long id, [FromQuery] PageQuery page,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeCatalogDocumentsQuery(id, page), ct));

    /// <summary>
    /// 分段定位（引用回跳）：按 <c>chunkId</c> 取单条，或按页/关键词浏览。
    /// 与后台分段查看共用同一查询处理器与 ReadBit 裁决，不另起一套读取逻辑。
    /// </summary>
    [HttpGet("{id:long}/documents/{documentId:long}/chunks")]
    [RequirePermission("ai:knowledge:read")]
    [OperLog("查看知识分段", BusinessType.Query, Action = "查看", Target = "知识分段")]
    public async Task<R<PageResult<AiKnowledgeChunkVo>>> Chunks(long id, long documentId, [FromQuery] PageQuery page,
        [FromQuery] string? keyword, [FromQuery] long? chunkId, CancellationToken ct)
        => R.Ok(await mediator.Send(
            new GetAiKnowledgeDocumentChunksQuery(id, documentId, page, keyword, chunkId), ct));
}
