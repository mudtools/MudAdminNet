using System.Text.Json;

using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Push;
using MudAdmin.Application.AI;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.AI;

/// <summary>
/// AI 对话控制器（docs/需求说明-01-系统基础设施.md）：原 /snail-ai 前缀是 Java 侧车遗留标识，.NET 栈内统一为 /ai。
/// 未启用时 /ai/chat 返回明确业务错误，/ai/config 供前端决定展示对话区还是配置引导态。
/// 权限统一 ai:chat:use，会话按用户隔离（键见 AiSessionKeys）。
/// <para>
/// [ClientAccess("admin,biz","pc,app")]：对话是业务普惠入口，三端共用；
/// 治理端点（/ai/model、/ai/agent 等）保持默认 admin/pc，不在此控制器内。
/// 客户端种子 access_path 必须同步放行这些路径，否则会在中间件被二次拦截。
/// </para>
/// [SkipXss]：聊天内容可能包含代码片段，不能被 HTML 清洗改写。
/// <para>
/// 限流三维叠加（User + Ip + Cluster）：共享演示账号所有人同一个 User 维度，只按 User 限流无法区分个体；
/// Ip 维度隔离单来源，Cluster 维度做集群总闸（部署可调）。
/// </para>
/// </summary>
[ApiController]
[Route("ai")]
[Authorize]
[ClientAccess("admin,biz", "pc,app")]
[SkipXss]
[RequirePermission("ai:chat:use")]
public sealed partial class AiChatController(
    IAiChatClient chatClient,
    IAiChatStreamClient streamClient,
    IAiChatRunController runController,
    IAiRuntimeInfoProvider runtimeInfo,
    IOptions<AiOptions> aiOptions,
    IOptions<Microsoft.AspNetCore.Mvc.JsonOptions> jsonOptions,
    ILogger<AiChatController> logger,
    IMediator mediator,
    ICurrentUser currentUser) : ControllerBase
{
    /// <summary>上游失败的统一用户可见文案（原始异常只进日志，避免泄漏端点/账号/配额细节）</summary>
    private const string UpstreamErrorMessage = "AI 服务调用失败，请稍后重试";
    /// <summary>发送对话（POST /ai/chat）</summary>
    [HttpPost("chat")]
    [RateLimit(Count = 20, Seconds = 60, Partition = RateLimitPartition.User)]
[RateLimit(Count = 20, Seconds = 60, Partition = RateLimitPartition.Ip)]
[RateLimit(Count = 200, Seconds = 60, Partition = RateLimitPartition.Cluster)]
    public async Task<R<AiChatReply>> Chat([FromBody] AiChatRequest body, CancellationToken ct)
        // 自动运行上下文只能由服务端运行时构造：HTTP 入口显式清空（与 DTO 的 JsonIgnore 双重兜底）
        => R.Ok(await chatClient.ChatAsync(body with { AutoRun = null }, ct));

    /// <summary>
    /// 对话附件上传（POST /ai/attachment；multipart，字段名 file）。
    /// 与 <c>/resource/oss/upload</c> 的区别：后者要求 <c>system:oss:upload</c>（文件管理权限），
    /// 业务用户通常不具备且不应为其开文件管理权限。此处只要求登录 + <c>ai:chat:use</c>，
    /// 附件仍落 <c>sys_oss</c>，归属由 create_by 记录、发送时由加载器二次校验。
    /// 反向索引：与 <c>WorkflowFormUploadController</c> 的表单附件同一范式。
    /// </summary>
    [HttpPost("attachment")]
    [RateLimit(Count = 20, Seconds = 60, Partition = RateLimitPartition.User)]
[RateLimit(Count = 20, Seconds = 60, Partition = RateLimitPartition.Ip)]
[RateLimit(Count = 200, Seconds = 60, Partition = RateLimitPartition.Cluster)]
    [OperLog("AI 对话", BusinessType.Insert, Action = "上传对话附件", Target = "AI 附件",
        IsSaveRequestData = false, IsSaveResponseData = false)]
    public async Task<R<SysOssUploadVo>> UploadAttachment([FromForm] IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            throw new ServiceException("上传文件不能为空");
        }

        // 与发送时的加载器同口径提前拒绝：关闭附件功能或超限时不再白占 OSS
        var attachment = aiOptions.Value.Attachment;
        if (!attachment.Enabled)
        {
            throw new ServiceException("AI 附件功能未启用");
        }
        if (file.Length > attachment.MaxBytes)
        {
            throw new ServiceException($"单个附件不能超过 {attachment.MaxBytes / (1024 * 1024)}MB");
        }

        await using var stream = file.OpenReadStream();
        return R.Ok(await mediator.Send(
            new UploadSysOssStreamCommand(file.FileName, file.ContentType, file.Length, stream), ct));
    }

    /// <summary>
    /// 流式对话（POST /ai/chat/stream，text/event-stream）：
    /// 逐帧下发 <c>event: message</c>（data 为 AiChatStreamChunk），结束下发 <c>event: done</c>，
    /// 失败下发 <c>event: error</c>（此时响应已开始，不能再改写成 R 错误体）。
    /// </summary>
    [HttpPost("chat/stream")]
    [SseEndpoint]
    [RateLimit(Count = 20, Seconds = 60, Partition = RateLimitPartition.User)]
[RateLimit(Count = 20, Seconds = 60, Partition = RateLimitPartition.Ip)]
[RateLimit(Count = 200, Seconds = 60, Partition = RateLimitPartition.Cluster)]
    public async Task ChatStream([FromBody] AiChatRequest body, CancellationToken ct)
    {
        // 自动运行上下文只能由服务端运行时构造：HTTP 入口显式清空（先取登记条件再清空）
        var requested = body;
        body = body with { AutoRun = null };
        var serializerOptions = jsonOptions.Value.JsonSerializerOptions;

        // 交互运行态：非预览且未被 Push 门控覆盖（自动运行 / 指定智能体）的请求登记进程内 runId，
        // 长任务继续走 DB 权威 Push 运行时，两套真相源不互转、不重复登记。
        // 总闸关闭时 BeginAsync 返回 null，链路保持既有行为；句柄绑定到本次异步流，供规划/护栏读取。
        var run = requested.PreviewAgentVersionId is null
                     && requested.AutoRun is null
                     && (requested.AgentId is null || requested.AgentId <= 0)
            ? await runController.BeginAsync(requested.SessionId, ct).ConfigureAwait(false)
            : null;
        using var runScope = run is null ? null : runController.Bind(run.RunId);
        if (run is not null)
        {
            body = body with { ChatRunId = run.RunId };
        }

        await using var sse = await SseClient.BeginStreamAsync(Response, ct, ct);

        // 心跳与业务帧共用 SseClient 内部信号量串行化；finally 中必须取消并等待后台任务收敛，避免写已释放的响应
        using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var heartbeat = HeartbeatAsync(sse, heartbeatCts.Token);
        var status = run is null ? null : AiChatRunStatuses.Completed;
        var acceptedAppends = 0;

        try
        {
            if (run is not null)
            {
                // 首帧告知客户端稳定 runId；sessionId 为新建会话时由首块回填到快照
                await sse.SendEventAsync("run", JsonSerializer.Serialize(
                    new { runId = run.RunId, sessionId = body.SessionId }, serializerOptions));
            }

            await foreach (var chunk in streamClient.ChatStreamAsync(body, ct))
            {
                if (run is not null && !string.IsNullOrWhiteSpace(chunk.SessionId))
                {
                    await runController.BindSessionAsync(run.RunId, chunk.SessionId).ConfigureAwait(false);
                }

                // 入队回执：本帧之前有尚未回执的新增追加则补发 input_accepted 控制帧（与 run/stopped/end 同族）
                if (run is not null)
                {
                    var snapshot = await runController.GetAsync(run.RunId, ct).ConfigureAwait(false);
                    var appended = snapshot?.AppendedCount ?? acceptedAppends;
                    if (appended > acceptedAppends)
                    {
                        acceptedAppends = appended;
                        await sse.SendEventAsync("input_accepted", JsonSerializer.Serialize(
                            new { runId = run.RunId, status = snapshot?.Status ?? AiChatRunStatuses.Running, appendedCount = appended },
                            serializerOptions));
                    }
                }

                // 分级停止已生效：补发 stopped 控制帧（与客户端断连的静默结束区分）
                if (run is not null && chunk.Phase == AiChatStreamPhases.Stopped)
                {
                    status = AiChatRunStatuses.Stopped;
                    await sse.SendEventAsync("stopped", JsonSerializer.Serialize(
                        new { runId = run.RunId, status }, serializerOptions));
                }

                // 引用补帧走独立事件名；其余负载仍归 message
                var eventName = chunk.Phase == "citations" ? "citations" : "message";
                await sse.SendEventAsync(eventName, JsonSerializer.Serialize(chunk, serializerOptions));
            }

            await sse.SendEventAsync("done", "[DONE]");
            if (run is not null)
            {
                await sse.SendEventAsync("end", JsonSerializer.Serialize(
                    new { runId = run.RunId, status }, serializerOptions));
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 客户端断开属正常路径：静默结束，不伪造 stopped/end（与用户主动停止区分）
            status = run is null ? null : AiChatRunStatuses.Stopped;
        }
        catch (Exception ex)
        {
            // 业务异常（模型不可用/密钥缺失等）文案本身已脱敏，可直接回传；
            // 其余异常（上游 HTTP 错误、SDK 内部异常）可能与端点/账号/配额相关，只写日志。
            var known = ex is ServiceException or DomainException;
            var code = ex is AiChatException aiException
                ? aiException.ErrorCode
                : AiChatErrorCodes.UpstreamError;
            var message = known ? ex.Message : UpstreamErrorMessage;
            if (!known)
            {
                Log.LogStreamChatFailed(logger, ex, body.SessionId, body.ModelKey);
            }
            else
            {
                // 业务异常（模型不可用/智能体缺失/锁定/配额等）是配置治理问题：
                // 文案脱敏后直接回传，但必须留 Warning 痕迹，否则线上完全不可诊断
                Log.LogStreamChatBusinessRule(logger, ex, code, body.SessionId, body.ModelKey, body.AgentId);
            }

            if (run is not null)
            {
                status = AiChatRunStatuses.Failed;
            }

            await sse.SendEventAsync("error",
                JsonSerializer.Serialize(new { code, message }, serializerOptions));
            if (run is not null)
            {
                await sse.SendEventAsync("end", JsonSerializer.Serialize(
                    new { runId = run.RunId, status }, serializerOptions));
            }
        }
        finally
        {
            if (run is not null && status is not null)
            {
                // 统一收尾：置终态、释放取消源并从注册表摘除（幂等）；纯内存清账，有意不传播请求令牌
                await runController.FinishAsync(run.RunId, status, CancellationToken.None).ConfigureAwait(false);
            }

            await heartbeatCts.CancelAsync();
            await heartbeat;
        }
    }

    /// <summary>
    /// 停止交互运行（POST /ai/chat/{runId}/stop）：
    /// graceful 在下一模型步安全边界收口；immediate 取消在途调用并保留已产生增量。
    /// 仅会话归属人（超管旁路）可操作；请求不采集（mode 无业务内容，避免无谓审计负载）。
    /// </summary>
    [HttpPost("chat/{runId:long}/stop")]
    [RateLimit(Count = 10, Seconds = 60, Partition = RateLimitPartition.User)]
    [RateLimit(Count = 10, Seconds = 60, Partition = RateLimitPartition.Ip)]
    [OperLog("AI 对话", BusinessType.Update, Action = "停止对话运行", Target = "AI 对话",
        TargetRouteKey = "runId", IsSaveRequestData = false, IsSaveResponseData = false)]
    public async Task<R<AiChatRunControlAck>> StopRun(long runId, [FromBody] AiChatRunStopRequest? body,
        CancellationToken ct)
    {
        if (!await CanControlRunAsync(runId).ConfigureAwait(false))
        {
            return R.Fail<AiChatRunControlAck>("无权操作该运行");
        }

        var ack = await runController.StopAsync(runId, body?.Mode ?? AiPushStopModes.Graceful, ct)
            .ConfigureAwait(false);
        return ack.Applied ? R.Ok(ack) : FailAck(ack);
    }

    /// <summary>
    /// 追加输入（POST /ai/chat/{runId}/input）：
    /// 内容去空白非空、单条字节受限，入队 <c>PendingInputs</c>；在下一个模型步边界由护栏合并进
    /// 该步请求消息副本（作为新的 user 消息），不新开运行、不重置账本与配额；仅生成中可追加。
    /// </summary>
    [HttpPost("chat/{runId:long}/input")]
    [RateLimit(Count = 10, Seconds = 60, Partition = RateLimitPartition.User)]
    [RateLimit(Count = 10, Seconds = 60, Partition = RateLimitPartition.Ip)]
    [OperLog("AI 对话", BusinessType.Update, Action = "追加对话输入", Target = "AI 对话",
        TargetRouteKey = "runId", IsSaveRequestData = false, IsSaveResponseData = false)]
    public async Task<R<AiChatRunControlAck>> AppendRun(long runId, [FromBody] AiChatRunAppendRequest body,
        CancellationToken ct)
    {
        if (!await CanControlRunAsync(runId).ConfigureAwait(false))
        {
            return R.Fail<AiChatRunControlAck>("无权操作该运行");
        }

        var ack = await runController.AppendAsync(runId, body.Content ?? string.Empty, ct).ConfigureAwait(false);
        return ack.Applied ? R.Ok(ack) : FailAck(ack);
    }

    /// <summary>
    /// 查询交互运行快照（GET /ai/chat/runs/{runId}）：供前端恢复控件状态与断线重连后同步；
    /// 越权与不存在同语义返回失败。纯内存快照，不落库。
    /// </summary>
    [HttpGet("chat/runs/{runId:long}")]
    [OperLog("AI 对话", BusinessType.Query, Action = "查询对话运行状态", Target = "AI 对话",
        TargetRouteKey = "runId", IsSaveResponseData = false)]
    public async Task<R<AiChatRunSnapshot>> GetRun(long runId, CancellationToken ct)
    {
        if (!await CanControlRunAsync(runId).ConfigureAwait(false))
        {
            return R.Fail<AiChatRunSnapshot>("运行不存在或无权访问");
        }

        var snapshot = await runController.GetAsync(runId, ct).ConfigureAwait(false);
        return snapshot is null
            ? R.Fail<AiChatRunSnapshot>("运行不存在或无权访问")
            : R.Ok(snapshot);
    }

    /// <summary>
    /// 运行归属判定：登录用户为运行归属人，或超管旁路；未登录/越权均 false（与不存在同语义）。
    /// </summary>
    private async Task<bool> CanControlRunAsync(long runId)
    {
        var userId = currentUser.UserId;
        return userId is not null
            && (currentUser.IsAdmin
                || await runController.IsOwnerAsync(runId, userId ?? 0).ConfigureAwait(false));
    }

    /// <summary>控制回执转失败响应：保留 Ack 数据位与稳定错误码，便于前端按 errorCode 分流。</summary>
    private static R<AiChatRunControlAck> FailAck(AiChatRunControlAck ack)
        => new()
        {
            Code = HttpStatus.Error,
            Msg = ack.ErrorCode switch
            {
                AiChatRunErrorCodes.NotFound => "运行不存在",
                AiChatRunErrorCodes.NotRunning => "运行当前状态不可接收该指令",
                AiChatRunErrorCodes.Conflict => "同一运行已有指令生效，请勿重复提交",
                AiChatRunErrorCodes.InvalidMode => "停止模式非法",
                AiChatRunErrorCodes.InvalidInput => "追加内容为空或超过单条长度限制",
                AiChatRunErrorCodes.InputRejected => "追加被拒（已达条数上限或运行已结束）",
                _ => "操作失败",
            },
            Data = ack,
            ErrorCode = ack.ErrorCode,
        };

    /// <summary>
    /// SSE 心跳：每 15s 写一行注释帧 <c>: ping</c>，防止网关/代理在首字节前因空闲超时断开长流。
    /// 解析器已按 WHATWG 规范忽略注释帧，前端无需改动。
    /// </summary>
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

    /// <summary>AI 能力信息（GET /ai/config；前端据此决定是否展示对话区）</summary>
    [OperLog("AI 对话", BusinessType.Query, Action = "查询 AI 能力", Target = "AI 对话",
        IsSaveResponseData = false)]
    [HttpGet("config")]
    public async Task<R<AiRuntimeInfo>> Config(CancellationToken ct)
        => R.Ok(await runtimeInfo.GetAsync(ct));

    /// <summary>
    /// 保存默认模型（POST /ai/preference；模型必须存在且启用，空值 = 清除偏好）。
    /// 与 ai:chat:use 同权限：这是"个人使用偏好"，不是模型运营配置。
    /// </summary>
    [HttpPost("preference")]
    public async Task<R<object?>> SavePreference([FromBody] AiPreferenceRequest body, CancellationToken ct)
    {
        await mediator.Send(new SetAiUserPreferenceCommand(body.ModelKey), ct);
        return R.Ok();
    }

    /// <summary>
    /// 确认"上传内容将发送给第三方模型"（POST /ai/consent，幂等）。
    /// 与 ai:chat:use 同权限：这是"个人使用前置条件"，不是模型运营配置。
    /// </summary>
    [HttpPost("consent")]
    [RepeatSubmit]
    [OperLog("AI 对话", BusinessType.Insert, Action = "确认附件使用条款", Target = "AI 对话")]
    public async Task<R<object?>> GrantConsent(CancellationToken ct)
    {
        await mediator.Send(new SetAiAttachmentConsentCommand(true), ct);
        return R.Ok();
    }

    /// <summary>撤回附件使用同意（DELETE /ai/consent；撤回后再次发送附件需重新确认）</summary>
    [HttpDelete("consent")]
    [OperLog("AI 对话", BusinessType.Delete, Action = "撤回附件使用同意", Target = "AI 对话")]
    public async Task<R<object?>> RevokeConsent(CancellationToken ct)
    {
        await mediator.Send(new SetAiAttachmentConsentCommand(false), ct);
        return R.Ok();
    }


    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "AI 流式对话失败（sessionId={SessionId}, modelKey={ModelKey}）")]
        public static partial void LogStreamChatFailed(ILogger logger, Exception exception, string? sessionId, string? modelKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 对话业务规则拒绝（code={Code}, sessionId={SessionId}, modelKey={ModelKey}, agentId={AgentId}）")]
        public static partial void LogStreamChatBusinessRule(ILogger logger, Exception exception, string code, string? sessionId, string? modelKey, long? agentId);
    }
}
