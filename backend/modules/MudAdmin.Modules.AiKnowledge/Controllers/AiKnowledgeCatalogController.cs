using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Modules.AiKnowledge.Application;
using MudAdmin.Modules.AiKnowledge.Dtos;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.AiKnowledge.Controllers;

/// <summary>
/// 业务端只读知识库目录。与后台管理端点分离路由，避免与 <c>GET ai/knowledge/{id}</c> 冲突。
/// 只返回 QueryBit 可见且启用的知识库；原文下载仍走 <c>ai:knowledge:read</c> + ReadBit。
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
    public async Task<R<IReadOnlyList<AiKnowledgeCatalogItemVo>>> List([FromQuery] string? keyword,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeCatalogQuery(keyword), ct));

    [HttpGet("{id:long}")]
    [RequirePermission("ai:knowledge:apply")]
    [OperLog("查看知识库", BusinessType.Query, Action = "查看", Target = "知识库")]
    public async Task<R<AiKnowledgeCatalogDetailVo?>> Get(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeCatalogDetailQuery(id), ct));

    [HttpGet("{id:long}/documents")]
    [RequirePermission("ai:knowledge:apply")]
    [OperLog("查看知识库文档", BusinessType.Query, Action = "查看", Target = "知识文档")]
    public async Task<R<IReadOnlyList<AiKnowledgeCatalogDocumentVo>>> Documents(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiKnowledgeCatalogDocumentsQuery(id), ct));
}
