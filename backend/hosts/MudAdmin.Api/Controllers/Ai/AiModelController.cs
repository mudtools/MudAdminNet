using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Utils;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.Ai;

/// <summary>
/// AI 模型配置控制器（docs/需求说明-05-AI.md）：
/// 运营层模型清单（端点/密钥/上游模型名/默认项），属系统级基础设施配置，因此与对话端点同前缀 <c>/ai</c>
/// （OpenAPI 仍归属 resource 分组，管理端菜单挂在「系统管理」下——与 /resource/oss/config 同构）。
/// <para>
/// 密钥纪律：接口只回 <c>apiKeyMasked</c>/<c>hasApiKey</c>；操作日志排除 <c>apiKey</c> 参数。
/// </para>
/// </summary>
[ApiController]
[OperLog("AI 模型配置")]
[Route("ai/model")]
[Authorize]
public sealed class AiModelController(IMediator mediator, IAiModelProbe probe) : ControllerBase
{
    /// <summary>分页查询模型列表（GET /ai/model/list）</summary>
    [OperLog("AI 模型配置", BusinessType.Query, Action = "查询模型列表", Target = "AI 模型")]
    [HttpGet("list")]
    [RequirePermission("ai:model:list")]
    public async Task<R<PageResult<SysAiModelVo>>> List([FromQuery] SysAiModelQueryBo query, [FromQuery] PageQuery page,
        [FromQuery] string? keyword, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysAiModelPageQuery(page, query, keyword), ct));

    /// <summary>
    /// 模型模板预设目录（GET /ai/model/presets；按 modelType 过滤，可空=全部）：
    /// 模型页「从模板快速填充」的后端唯一真源，与列表同权限（模型运营配置）。
    /// </summary>
    [OperLog("AI 模型配置", BusinessType.Query, Action = "查询模板预设", Target = "AI 模型")]
    [HttpGet("presets")]
    [RequirePermission("ai:model:list")]
    public async Task<R<IReadOnlyList<AiProviderModelPresetVo>>> Presets([FromQuery] string? modelType,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiProviderModelPresetsQuery(modelType), ct));

    /// <summary>模型详情（GET /ai/model/{id}；密钥只回掩码）</summary>
    [OperLog("AI 模型配置", BusinessType.Query, Action = "查询模型详情", Target = "AI 模型", TargetRouteKey = "id")]
    [HttpGet("{id:long}")]
    [RequirePermission("ai:model:list")]
    public async Task<R<SysAiModelVo?>> GetInfo(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysAiModelQuery(id), ct));

    /// <summary>新增模型（POST /ai/model；modelKey 唯一，新增即默认时同事务清零其它默认）</summary>
    [HttpPost]
    [OperLog("AI 模型配置", BusinessType.Insert, Action = "新增模型", Target = "AI 模型", ExcludeParamNames = "apiKey")]
    [RequirePermission("ai:model:add")]
    public async Task<R<object?>> Add([FromBody] SysAiModelBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new AddSysAiModelCommand(body), ct));

    /// <summary>修改模型（PUT /ai/model；apiKey 留空 = 保持原值）</summary>
    [HttpPut]
    [OperLog("AI 模型配置", BusinessType.Update, Action = "修改模型", Target = "AI 模型", ExcludeParamNames = "apiKey")]
    [RequirePermission("ai:model:edit")]
    public async Task<R<object?>> Edit([FromBody] SysAiModelBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysAiModelCommand(body), ct);
        return R.Ok();
    }

    /// <summary>启用/停用（PUT /ai/model/changeStatus；停用默认模型被拒绝）</summary>
    [HttpPut("changeStatus")]
    [OperLog("AI 模型配置", BusinessType.Update, Action = "模型状态变更", Target = "AI 模型", ExcludeParamNames = "apiKey")]
    [RequirePermission("ai:model:edit")]
    public async Task<R<object?>> ChangeStatus([FromBody] SysAiModelBo body, CancellationToken ct)
    {
        await mediator.Send(new ChangeSysAiModelStatusCommand(body), ct);
        return R.Ok();
    }

    /// <summary>设为默认（PUT /ai/model/setDefault；要求已启用）</summary>
    [HttpPut("setDefault")]
    [OperLog("AI 模型配置", BusinessType.Update, Action = "设为默认模型", Target = "AI 模型", ExcludeParamNames = "apiKey")]
    [RequirePermission("ai:model:edit")]
    public async Task<R<object?>> SetDefault([FromBody] SysAiModelBo body, CancellationToken ct)
    {
        if (body.Id is not { } id)
        {
            throw new ServiceException("模型主键不能为空");
        }
        await mediator.Send(new SetDefaultSysAiModelCommand(id), ct);
        return R.Ok();
    }

    /// <summary>
    /// 连通性测试（POST /ai/model/test；按用途做一次最小调用）：
    /// 带端点与上游模型名 = 保存前验证草稿（不落库、不记用量）；只带主键 = 测试已落库模型。
    /// Chat 走一次 1 token 对话、Embedding 生成一条向量并校验维度、Rerank 调用 <c>POST {baseUrl}/rerank</c>。
    /// </summary>
    [HttpPost("test")]
    [RateLimit(Count = 20, Seconds = 60, Partition = RateLimitPartition.User)]
    [OperLog("AI 模型配置", BusinessType.Other, Action = "模型连通性测试", Target = "AI 模型",
        ExcludeParamNames = "apiKey", IsSaveResponseData = false)]
    [RequirePermission("ai:model:edit")]
    public async Task<R<AiModelTestResult>> Test([FromBody] AiModelTestRequest body, CancellationToken ct)
        => R.Ok(await probe.TestAsync(body, ct));

    /// <summary>批量删除（DELETE /ai/model/{ids}，逗号分隔；默认模型不可删）</summary>
    [HttpDelete("{ids}")]
    [OperLog("AI 模型配置", BusinessType.Delete, Action = "删除模型", Target = "AI 模型", TargetRouteKey = "ids")]
    [RequirePermission("ai:model:remove")]
    public async Task<R<object?>> Remove([FromRoute] string ids, CancellationToken ct)
    {
        var idArray = IdListUtils.ParseLongIds(ids);
        await mediator.Send(new DeleteSysAiModelCommand(idArray), ct);
        return R.Ok();
    }
}
