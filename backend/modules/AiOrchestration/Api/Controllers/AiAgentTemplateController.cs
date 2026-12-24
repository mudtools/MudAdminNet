using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.ReadModels;
using MudAdmin.Modules.AiOrchestration.Templates;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.AiOrchestration.Controllers;

/// <summary>
/// 内置智能体模板库 REST 端点（FR-E.3/E.4）：列表、只读预览与「从模板创建」套用预填。
/// <para>
/// 权限只新增 <c>ai:template:list</c>——模板是种子声明的只读资产，套用仍是草稿创建，
/// 实际写入必须由前端携带返回载荷调用既有 <c>POST ai/agent/draft</c>（本模块不引用应用层，不重复落库入口）。
/// </para>
/// <para>模板不入 <c>/mcp</c>、不直接运行：必须先套用为草稿再走发布体检。</para>
/// </summary>
[ApiController]
[Route("ai/orchestration/templates")]
[Authorize]
[ClientAccess("admin,biz", "pc,app")]
public sealed class AiAgentTemplateController(
    IAiAgentTemplateStore templates,
    TimeProvider clock) : ControllerBase
{
    /// <summary>模板库列表：可按画布分类筛选，按主键升序。</summary>
    [HttpGet]
    [RequirePermission("ai:template:list")]
    [OperLog("查询智能体模板库", BusinessType.Query, Action = "查询", Target = "智能体模板")]
    public async Task<R<IReadOnlyList<AiAgentTemplateDto>>> List(
        [FromQuery] string? canvasCategory, CancellationToken ct)
    {
        var rows = await templates.ListAsync(canvasCategory, ct).ConfigureAwait(false);
        return R.Ok<IReadOnlyList<AiAgentTemplateDto>>(rows.Select(AiAgentTemplateReadModel.ToDto).ToList());
    }

    /// <summary>模板详情（含完整编排图与版本快照），供管理端只读预览画布渲染。</summary>
    [HttpGet("{templateKey}")]
    [RequirePermission("ai:template:list")]
    [OperLog("预览智能体模板", BusinessType.Query, Action = "预览", Target = "智能体模板")]
    public async Task<R<AiAgentTemplateDto>> Preview(string templateKey, CancellationToken ct)
    {
        var template = await templates.GetByTemplateKeyAsync(templateKey, ct).ConfigureAwait(false);
        return template is null
            ? R.Fail<AiAgentTemplateDto>($"模板 {templateKey} 不存在")
            : R.Ok(AiAgentTemplateReadModel.ToDto(template));
    }

    /// <summary>
    /// 套用为草稿：返回既有 <c>POST ai/agent/draft</c> 的预填载荷（可自由修改后提交）。
    /// 知识库选择同时替换 DSL 检索节点占位并作为草稿知识引用入参。
    /// </summary>
    [HttpPost("{templateKey}/apply")]
    [RequirePermission("ai:template:list")]
    [OperLog("套用智能体模板", BusinessType.Insert, Action = "套用", Target = "智能体模板")]
    public async Task<R<SysAiAgentDraftBo>> Apply(string templateKey,
        [FromBody] AiAgentTemplateApplyRequest? request, CancellationToken ct)
    {
        var template = await templates.GetByTemplateKeyAsync(templateKey, ct).ConfigureAwait(false);
        if (template is null)
        {
            return R.Fail<SysAiAgentDraftBo>($"模板 {templateKey} 不存在");
        }

        var draft = AiAgentTemplateApplier.BuildDraft(
            template, request ?? new AiAgentTemplateApplyRequest(), clock.GetUtcNow().UtcDateTime);
        return R.Ok(draft);
    }
}
