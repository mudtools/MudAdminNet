using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Models;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.AiOrchestration.Controllers;

/// <summary>
/// 编排运行 REST 端点（FR-A.11 / FR-B.2 / FR-B.3）：组件描述符下发、DSL 编译校验、会话运行时间线、
/// 挂起快照与显式恢复。<para>
/// 权限复用现有 <c>ai:agent:*</c> 与 <c>ai:chat:use</c>——graph 只是智能体的一种编排模式，无独立治理对象；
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
    IAiWorkflowRunStore runs) : ControllerBase
{
    /// <summary>单次时间线的默认与最大条数。</summary>
    private const int DefaultLimit = 20;
    private const int MaxLimit = 100;

    /// <summary>
    /// 下发全部组件描述符（调色板分组 + paramSchema + 输出契约）。
    /// 前端只缓存渲染，不得持有 schema 副本（FR-A.11 单一事实来源）。
    /// </summary>
    [HttpGet("components")]
    [RequirePermission("ai:agent:query")]
    [OperLog("获取编排组件清单", BusinessType.Query, Action = "查询", Target = "智能体编排")]
    public R<IReadOnlyList<AiNodeComponentDescriptor>> Components()
        => R.Ok(components.List());

    /// <summary>
    /// 编译校验 DSL（保存/发布校验与前端即时镜像共用同一后端编译器，FR-A.3）。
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
    /// 按运行 ID 拉取 <c>WaitingForUser</c> 快照（断线重连重渲染待办卡片，FR-B.2）。
    /// 状态非挂起或检查点无挂起明细时返回 null，禁止依赖本地内存态。
    /// </summary>
    [HttpGet("runs/{runId:long}/pending")]
    [RequirePermission("ai:chat:use")]
    [OperLog("拉取编排挂起快照", BusinessType.Query, Action = "查询", Target = "智能体编排")]
    public async Task<R<AiOrchestrationPendingSnapshot?>> Pending(long runId, CancellationToken ct)
        => R.Ok(await runner.GetPendingSnapshotAsync(runId, ct).ConfigureAwait(false));

    /// <summary>
    /// 恢复挂起运行：注入用户填写内容或审批结论，CAS + 租约单飞推进一次（FR-B.3）。
    /// </summary>
    [HttpPost("runs/{runId:long}/resume")]
    [RequirePermission("ai:chat:use")]
    [OperLog("恢复挂起运行", BusinessType.Update, Action = "恢复", Target = "智能体编排")]
    public async Task<R<AiOrchestrationResumeResult>> Resume(
        long runId, [FromBody] AiOrchestrationResumeRequest request, CancellationToken ct)
        => R.Ok(await runner.ResumeAsync(runId, request, ct).ConfigureAwait(false));
}
