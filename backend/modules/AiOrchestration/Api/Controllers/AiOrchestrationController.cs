using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.AiOrchestration.Application.Commands;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Dtos;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.AiOrchestration.Controllers;

/// <summary>
/// 编排运行 REST 端点：组件描述符下发、DSL 编译校验、会话运行时间线、
/// 挂起快照与显式恢复。<para>
/// 权限复用现有 <c>ai:agent:*</c>、<c>ai:chat:use</c> 与评测治理 <c>ai:eval:manage</c>——graph 只是智能体的一种编排模式，无独立治理对象；
/// 全部动作显式返回 <c>R&lt;T&gt;</c> 并标注 <c>[OperLog]</c>，落 OpenAPI <c>/ai</c> 资源组。
/// </para><para>
/// 本控制器不承载 SSE：流式通道统一走对话入口（<c>AiChatTurnService</c>），
/// 端点只服务画布渲染、断线重连重渲染待办卡片与恢复提交。
/// </para>
/// </summary>
[ApiController]
[Route("ai/orchestration")]
[Authorize]
[ClientAccess("admin,biz", "pc,app")]
public sealed class AiOrchestrationController(
    IAiNodeComponentRegistry components,
    AiWorkflowCompiler compiler,
    IAiOrchestrationRunner runner,
    IAiWorkflowRunStore runs,
    IAiWorkflowRunOpsQueries workflowOps,
    IExecutionEventStore events,
    IAiPushTurnController push,
    ICurrentUser currentUser,
    IMediator mediator) : ControllerBase
{
    /// <summary>单次时间线的默认与最大条数。</summary>
    private const int DefaultLimit = 20;
    private const int MaxLimit = 100;

    /// <summary>
    /// 下发全部组件描述符（调色板分组 + paramSchema + 输出契约）。
    /// 前端只缓存渲染，不得持有 schema 副本（单一事实来源）。
    /// </summary>
    [HttpGet("components")]
    [RequirePermission("ai:agent:query")]
    [OperLog("获取编排组件清单", BusinessType.Query, Action = "查询", Target = "智能体编排")]
    public R<IReadOnlyList<AiNodeComponentDescriptor>> Components()
        => R.Ok(components.List());

    /// <summary>
    /// 编译校验 DSL（保存 发布校验与前端即时镜像共用同一后端编译器）。
    /// 失败时 Issues 携带节点 id + 字段，供画布按二元组回显中文定位。
    /// </summary>
    [HttpPost("compile")]
    [RequirePermission("ai:agent:edit")]
    [OperLog("校验编排图", BusinessType.Update, Action = "校验", Target = "智能体编排")]
    public R<AiOrchestrationCompileResult> Compile([FromBody] AiOrchestrationCompileRequest request)
        => R.Ok(compiler.Compile(request));

    /// <summary>
    /// 会话维度「我的运行」时间线（交互链路 graph 运行列表，供会话页签展示）。
    /// 仅返回当前会话记录；sessionId 为空时返回空列表而非报错。
    /// </summary>
    [HttpGet("runs")]
    [RequirePermission("ai:chat:use")]
    [OperLog("查询编排运行", BusinessType.Query, Action = "查询", Target = "智能体编排")]
    public async Task<R<IReadOnlyList<AiWorkflowRunSummary>>> Runs(
        [FromQuery] string? sessionId, [FromQuery] int? limit, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return R.Ok<IReadOnlyList<AiWorkflowRunSummary>>([]);
        }

        var effectiveLimit = limit is > 0 ? Math.Clamp(limit.Value, 1, MaxLimit) : DefaultLimit;
        var rows = await runs.ListBySessionIdAsync(sessionId, effectiveLimit, ct).ConfigureAwait(false);
        return R.Ok<IReadOnlyList<AiWorkflowRunSummary>>(rows.Select(AiWorkflowRunViews.ToSummary).ToList());
    }

    /// <summary>
    /// 编排图运行运维列表（GET /ai/orchestration/runs/ops/page）：
    /// 交互与自动来源统一视图，按来源 / 状态 / 智能体 / 任务 / 触发时间筛选，创建时间倒序分页。
    /// 权限码 <c>ai:workflow-run:list</c>（运营观测权限，含全量来源）。
    /// </summary>
    [HttpGet("runs/ops/page")]
    [RequirePermission("ai:workflow-run:list")]
    [OperLog("AI 运行记录", BusinessType.Query, Action = "查询编排运行记录", Target = "编排图运行",
        IsSaveRequestData = false, IsSaveResponseData = false)]
    public async Task<R<PageResult<AiWorkflowRunOpsItem>>> RunsPage([FromQuery] AiWorkflowRunOpsFilter filter,
        CancellationToken ct)
    {
        var page = await workflowOps.ListAsync(filter, ct).ConfigureAwait(false);
        var items = page.Rows.Select(AiRunRecordViews.ToWorkflowOpsItem).ToArray();
        return R.Ok(PageResult.Build(items, page.Total));
    }

    /// <summary>
    /// 编排图运行节点时间线（GET /ai/orchestration/runs/{runId}/timeline）：
    /// 按事件序号正序返回执行事件（节点起止、分支、工具调用、检查点、挂起 / 恢复、错误）；运行不存在返回空列表。
    /// </summary>
    [HttpGet("runs/{runId:long}/timeline")]
    [RequirePermission("ai:workflow-run:list")]
    [OperLog("AI 运行记录", BusinessType.Query, Action = "查询编排运行时间线", Target = "编排图运行",
        TargetRouteKey = "runId", IsSaveRequestData = false, IsSaveResponseData = false)]
    public async Task<R<IReadOnlyList<AiExecutionEventRow>>> RunTimeline(long runId, CancellationToken ct)
    {
        var run = await runs.GetAsync(runId, ct).ConfigureAwait(false);
        if (run is null)
        {
            return R.Ok<IReadOnlyList<AiExecutionEventRow>>([]);
        }

        return R.Ok(await events.ListByRunAsync(runId, ct).ConfigureAwait(false));
    }

    /// <summary>
    /// 按运行 ID 拉取 <c>WaitingForUser</c> 快照（断线重连重渲染待办卡片）。
    /// 状态非挂起或检查点无挂起明细时返回 null，禁止依赖本地内存态。
    /// </summary>
    [HttpGet("runs/{runId:long}/pending")]
    [RequirePermission("ai:chat:use")]
    [OperLog("拉取编排挂起快照", BusinessType.Query, Action = "查询", Target = "智能体编排")]
    public async Task<R<AiOrchestrationPendingSnapshot?>> Pending(long runId, CancellationToken ct)
        => R.Ok(await runner.GetPendingSnapshotAsync(runId, ct).ConfigureAwait(false));

    /// <summary>
    /// 恢复挂起运行：注入用户填写内容或审批结论，CAS + 租约单飞推进一次。
    /// </summary>
    [HttpPost("runs/{runId:long}/resume")]
    [RequirePermission("ai:chat:use")]
    [OperLog("恢复挂起运行", BusinessType.Update, Action = "恢复", Target = "智能体编排")]
    public async Task<R<AiOrchestrationResumeResult>> Resume(
        long runId, [FromBody] AiOrchestrationResumeRequest request, CancellationToken ct)
        => R.Ok(await runner.ResumeAsync(runId, request, ct).ConfigureAwait(false));

    /// <summary>
    /// Push 运行中纠偏（FR-G.2）：安全边界注入续跑、历史保留；归属校验 owner + 超管。
    /// </summary>
    [HttpPost("runs/{runId:long}/preempt")]
    [RequirePermission("ai:chat:use")]
    [OperLog("Push 运行纠偏", BusinessType.Update, Action = "纠偏", Target = "智能体编排")]
    public async Task<R<AiPushTurnSignalResult>> Preempt(long runId,
        [FromBody] AiPushPreemptRequest request, CancellationToken ct)
    {
        if (!await OwnsRunAsync(runId, ct).ConfigureAwait(false))
        {
            return R.Fail<AiPushTurnSignalResult>("无权操作该运行");
        }

        var message = (request?.Message ?? string.Empty).Trim();
        if (message.Length == 0)
        {
            return R.Fail<AiPushTurnSignalResult>("纠偏内容不能为空");
        }

        var result = await push.PreemptAsync(runId, message, ct).ConfigureAwait(false);
        return R.Ok(result);
    }

    /// <summary>
    /// Push 分级停止（FR-G.3）：graceful 保留部分产物；immediate 尽快中断在途调用。
    /// </summary>
    [HttpPost("runs/{runId:long}/stop")]
    [RequirePermission("ai:chat:use")]
    [OperLog("Push 运行停止", BusinessType.Update, Action = "停止", Target = "智能体编排")]
    public async Task<R<AiPushTurnSignalResult>> Stop(long runId,
        [FromBody] AiPushStopRequest request, CancellationToken ct)
    {
        if (!await OwnsRunAsync(runId, ct).ConfigureAwait(false))
        {
            return R.Fail<AiPushTurnSignalResult>("无权操作该运行");
        }

        var mode = AiPushStopModes.Normalize(request?.Mode);
        if (!AiPushStopModes.All.Contains(mode))
        {
            return R.Fail<AiPushTurnSignalResult>("停止模式非法");
        }

        var result = await push.StopAsync(runId, mode, ct).ConfigureAwait(false);
        return R.Ok(result);
    }

    /// <summary>
    /// 叫停编排运行（FR-1.7）：CAS 把 Running/WaitingForUser 迁移到 Cancelled、释放租约；
    /// 执行端在节点边界检测后停止推进并写 run_cancelled，非活动状态返回当前 status 不报错。
    /// </summary>
    [HttpPost("runs/{runId:long}/cancel")]
    [RequirePermission("ai:eval:manage")]
    [OperLog("取消编排运行", BusinessType.Update, Action = "取消", Target = "智能体编排")]
    public async Task<R<AiOrchestrationCancelResult>> Cancel(long runId, CancellationToken ct)
        => R.Ok(await mediator.Send(new CancelAiWorkflowRunCommand(runId), ct).ConfigureAwait(false));

    /// <summary>
    /// Push 运行态查询（FR-G.1）：库行为准，供断线重连重渲染纠偏/停止入口。
    /// </summary>
    [HttpGet("runs/{runId:long}/state")]
    [RequirePermission("ai:chat:use")]
    [OperLog("查询 Push 运行态", BusinessType.Query, Action = "查询", Target = "智能体编排")]
    public async Task<R<AiPushTurnStateDto?>> State(long runId, CancellationToken ct)
    {
        if (!await OwnsRunAsync(runId, ct).ConfigureAwait(false))
        {
            return R.Fail<AiPushTurnStateDto?>("无权查看该运行");
        }

        return R.Ok(await push.GetStateAsync(runId, ct).ConfigureAwait(false));
    }

    /// <summary>归属判定：登录用户为超管，或运行存在且其会话归属该用户。</summary>
    private async Task<bool> OwnsRunAsync(long runId, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        return userId is > 0
            && (currentUser.IsAdmin
                || await push.IsOwnerAsync(runId, userId.Value, ct).ConfigureAwait(false));
    }
}
