using System.Text.Json;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Push;
using MudAdmin.Application.Ai;
using MudAdmin.Application.System;
using MudAdmin.Application.System.AiAsset.Projection;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Utils;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.Ai;

[ApiController]
[OperLog("AI 智能体")]
[Route("ai/agent")]
[Authorize]
public sealed partial class AiAgentController(
    IMediator mediator,
    IAiChatStreamClient streamClient,
    IOptions<Microsoft.AspNetCore.Mvc.JsonOptions> jsonOptions,
    ILogger<AiAgentController> logger) : ControllerBase
{
    [HttpGet("list")]
    [OperLog("AI 智能体", BusinessType.Query, Action = "查询智能体列表", Target = "AI 智能体")]
    [RequirePermission("ai:agent:query")]
    public async Task<R<PageResult<SysAiAgentVo>>> List([FromQuery] SysAiAgentQueryBo query,
        [FromQuery] PageQuery page, [FromQuery] string? keyword, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysAiAgentPageQuery(page, query, keyword), ct));

    [HttpGet("{id:long}")]
    [OperLog("AI 智能体", BusinessType.Query, Action = "查询智能体详情", Target = "AI 智能体", TargetRouteKey = "id")]
    [RequirePermission("ai:agent:query")]
    public async Task<R<SysAiAgentVo?>> GetInfo(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysAiAgentQuery(id), ct));

    [HttpGet("config-schema")]
    [OperLog("AI 智能体", BusinessType.Query, Action = "查询智能体配置 Schema", Target = "AI 智能体")]
    [RequirePermission("ai:agent:query")]
    public Task<R<JsonElement>> ConfigSchema(CancellationToken ct)
        => Task.FromResult(R.Ok(AiAgentConfigSchema.Create()));

    [HttpGet("compare")]
    [OperLog("AI 智能体", BusinessType.Query, Action = "对比智能体版本", Target = "AI 智能体")]
    [RequirePermission("ai:agent:query")]
    public async Task<R<SysAiAgentVersionCompareResult>> Compare([FromQuery] long baseVersionId,
        [FromQuery] long targetVersionId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysAiAgentVersionCompareQuery(baseVersionId, targetVersionId), ct));

    [HttpGet("{agentId:long}/versions")]
    [OperLog("AI 智能体", BusinessType.Query, Action = "查询智能体版本", Target = "AI 智能体",
        TargetRouteKey = "agentId")]
    [RequirePermission("ai:agent:query")]
    public async Task<R<IReadOnlyList<SysAiAgentVersionVo>>> Versions(long agentId, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysAiAgentVersionsQuery(agentId), ct));

    [HttpGet("version/{id:long}")]
    [OperLog("AI 智能体", BusinessType.Query, Action = "查询智能体版本详情", Target = "AI 智能体",
        TargetRouteKey = "id")]
    [RequirePermission("ai:agent:query")]
    public async Task<R<SysAiAgentVersionVo?>> Version(long id, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysAiAgentVersionQuery(id), ct));

    [HttpPost]
    [OperLog("AI 智能体", BusinessType.Insert, Action = "新增智能体", Target = "AI 智能体")]
    [RequirePermission("ai:agent:add")]
    public async Task<R<object?>> Add([FromBody] SysAiAgentBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new AddSysAiAgentCommand(body), ct));

    [HttpPut]
    [OperLog("AI 智能体", BusinessType.Update, Action = "修改智能体", Target = "AI 智能体")]
    [RequirePermission("ai:agent:edit")]
    public async Task<R<object?>> Edit([FromBody] SysAiAgentBo body, CancellationToken ct)
    {
        await mediator.Send(new UpdateSysAiAgentCommand(body), ct);
        return R.Ok();
    }

    [HttpPost("draft")]
    [OperLog("AI 智能体", BusinessType.Insert, Action = "保存智能体草稿", Target = "AI 智能体")]
    [RequirePermission("ai:agent:add")]
    public async Task<R<SysAiAgentDraftResult>> SaveDraft([FromBody] SysAiAgentDraftBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new CreateSysAiAgentDraftCommand(body), ct));

    /// <summary>
    /// 配置→初始编排图投影（只读计算，不落库）：返回可编译的初始 DSL 与未映射项。
    /// 前端写入草稿后仍走既有草稿保存接口，保持单一保存路径。
    /// </summary>
    [HttpPost("{agentId:long}/orchestration/project")]
    [OperLog("AI 智能体", BusinessType.Query, Action = "生成智能体编排初始图", Target = "AI 智能体",
        TargetRouteKey = "agentId")]
    [RequirePermission("ai:agent:edit")]
    public async Task<R<AiWorkflowProjectionResult>> ProjectOrchestration(long agentId, CancellationToken ct)
        => R.Ok(await mediator.Send(new ProjectAiWorkflowCommand(agentId), ct));

    [HttpPut("draft")]
    [OperLog("AI 智能体", BusinessType.Update, Action = "保存智能体草稿", Target = "AI 智能体")]
    [RequirePermission("ai:agent:edit")]
    public async Task<R<SysAiAgentDraftResult>> UpdateDraft([FromBody] SysAiAgentDraftBo body, CancellationToken ct)
        => R.Ok(await mediator.Send(new UpdateSysAiAgentDraftCommand(body), ct));

    [HttpGet("{agentId:long}/publish-check")]
    [OperLog("AI 智能体", BusinessType.Query, Action = "发布体检", Target = "AI 智能体",
        TargetRouteKey = "agentId")]
    [RequirePermission("ai:agent:publish")]
    public async Task<R<AiAgentPublishCheckResult>> PublishCheck(long agentId, [FromQuery] long agentVersionId,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetAiAgentPublishCheckQuery(agentId, agentVersionId), ct));

    [HttpPut("{agentId:long}/publish")]
    [OperLog("AI 智能体", BusinessType.Update, Action = "发布智能体", Target = "AI 智能体",
        TargetRouteKey = "agentId")]
    [RequirePermission("ai:agent:publish")]
    public async Task<R<object?>> Publish(long agentId, [FromBody] SysAiAgentPublishBo body, CancellationToken ct)
    {
        await mediator.Send(new PublishSysAiAgentCommand(agentId, body.AgentVersionId, body.Version), ct);
        return R.Ok();
    }

    [HttpPost("{agentId:long}/rollback")]
    [OperLog("AI 智能体", BusinessType.Insert, Action = "回滚智能体版本", Target = "AI 智能体",
        TargetRouteKey = "agentId")]
    [RequirePermission("ai:agent:rollback")]
    public async Task<R<SysAiAgentDraftResult>> Rollback(long agentId, [FromBody] SysAiAgentRollbackBo body,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new RollbackSysAiAgentCommand(agentId, body.SourceVersionId, body.AgentVersion), ct));

    [HttpPut("{agentId:long}/archive")]
    [OperLog("AI 智能体", BusinessType.Update, Action = "归档智能体版本", Target = "AI 智能体",
        TargetRouteKey = "agentId")]
    [RequirePermission("ai:agent:archive")]
    public async Task<R<object?>> Archive(long agentId, [FromBody] SysAiAgentArchiveBo body, CancellationToken ct)
    {
        await mediator.Send(new ArchiveSysAiAgentCommand(agentId, body.AgentVersionId, body.Version), ct);
        return R.Ok();
    }

    [HttpDelete("{agentId:long}/draft")]
    [OperLog("AI 智能体", BusinessType.Delete, Action = "丢弃智能体草稿", Target = "AI 智能体",
        TargetRouteKey = "agentId")]
    [RequirePermission("ai:agent:remove")]
    public async Task<R<object?>> DiscardDraft(long agentId, [FromBody] SysAiAgentDiscardDraftBo body,
        CancellationToken ct)
    {
        await mediator.Send(new DiscardSysAiAgentDraftCommand(agentId, body.AgentVersionId, body.Version), ct);
        return R.Ok();
    }

    [HttpDelete("{ids}")]
    [OperLog("AI 智能体", BusinessType.Delete, Action = "删除智能体", Target = "AI 智能体", TargetRouteKey = "ids")]
    [RequirePermission("ai:agent:remove")]
    public async Task<R<object?>> Remove([FromRoute] string ids, [FromBody] SysAiAssetDeleteBo body,
        CancellationToken ct)
    {
        var idArray = IdListUtils.ParseLongIds(ids);
        if (body.Versions.Length != idArray.Length)
        {
            throw new ServiceException("智能体主键与版本数量不一致");
        }
        await mediator.Send(new DeleteSysAiAgentCommand(idArray, body.Versions), ct);
        return R.Ok();
    }

    /// <summary>
    /// 草稿预览流式对话（POST /ai/agent/preview-chat/stream）：仅配置者可用（ai:agent:edit）。
    /// 请求携带 <c>previewAgentVersionId</c>（草稿版本），服务端按草稿快照执行整轮对话；
    /// 不落会话/用量、不占配额、忽略客户端 sessionId（每轮新上下文）、不召回长期记忆。
    /// 用于「保存前知道效果」的配置闭环；正常对话请走 /ai/chat/stream。
    /// </summary>
    [HttpPost("preview-chat/stream")]
    [SseEndpoint]
    [OperLog("AI 智能体", BusinessType.Other, Action = "试聊智能体草稿", Target = "AI 智能体")]
    [RateLimit(Count = 30, Seconds = 60, Partition = RateLimitPartition.User)]
    [RequirePermission("ai:agent:edit")]
    public async Task PreviewChatStream([FromBody] AiChatRequest body, CancellationToken ct)
    {
        if (body.PreviewAgentVersionId is null or <= 0)
        {
            throw new ServiceException("缺少草稿版本标识");
        }

        // 预览固定智能体作用域：调用方无需也不得传 agentId/knowledgeBaseId/sessionId；自动运行上下文只能服务端构造
        body = body with { AgentId = null, KnowledgeBaseId = null, SessionId = null, AutoRun = null };
        await using var sse = await SseClient.BeginStreamAsync(Response, ct, ct);
        var serializerOptions = jsonOptions.Value.JsonSerializerOptions;

        using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var heartbeat = HeartbeatAsync(sse, heartbeatCts.Token);
        try
        {
            await foreach (var chunk in streamClient.ChatStreamAsync(body, ct))
            {
                // 与 /ai/chat/stream 同口径：引用补帧走 citations 事件名
                var eventName = chunk.Phase == "citations" ? "citations" : "message";
                await sse.SendEventAsync(eventName, JsonSerializer.Serialize(chunk, serializerOptions));
            }

            await sse.SendEventAsync("done", "[DONE]");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 客户端断开属正常路径
        }
        catch (Exception ex)
        {
            // 与 /ai/chat/stream 同口径：业务异常文案脱敏后回传，其余只写日志
            var known = ex is ServiceException or DomainException;
            var code = ex is AiChatException aiException
                ? aiException.ErrorCode
                : AiChatErrorCodes.UpstreamError;
            var message = known ? ex.Message : "AI 服务调用失败，请稍后重试";
            if (!known)
            {
                Log.LogPreviewChatFailed(logger, ex, body.PreviewAgentVersionId);
            }
            else
            {
                // 字段键与正式对话入口对齐；预览语义下会话/智能体固定为空，显式占位而不是省略属性
                Log.LogPreviewChatBusinessRule(logger, ex, code, sessionId: body.SessionId,
                    modelKey: body.ModelKey, agentId: body.AgentId,
                    previewAgentVersionId: body.PreviewAgentVersionId);
            }

            await sse.SendEventAsync("error",
                JsonSerializer.Serialize(new { code, message }, serializerOptions));
        }
        finally
        {
            await heartbeatCts.CancelAsync();
            await heartbeat;
        }
    }

    /// <summary>预览流心跳：与 /ai/chat/stream 同口径的注释帧，防止网关空闲断流。</summary>
    private static async Task HeartbeatAsync(SseClient sse, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                if (!await sse.SendCommentAsync("ping"))
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 正常收敛
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "智能体草稿预览流式对话失败（previewAgentVersionId={PreviewAgentVersionId}）")]
        public static partial void LogPreviewChatFailed(ILogger logger, Exception exception, long? previewAgentVersionId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "智能体草稿预览业务规则拒绝（code={Code}, sessionId={SessionId}, modelKey={ModelKey}, agentId={AgentId}, previewAgentVersionId={PreviewAgentVersionId}）")]
        public static partial void LogPreviewChatBusinessRule(ILogger logger, Exception exception, string code,
            string? sessionId, string? modelKey, long? agentId, long? previewAgentVersionId);
    }
}
