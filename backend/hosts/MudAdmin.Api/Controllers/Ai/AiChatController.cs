using System.Text.Json;

using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Push;
using MudAdmin.Application.Ai;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.Ai;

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
    IAiRuntimeInfoProvider runtimeInfo,
    IOptions<AiOptions> aiOptions,
    IOptions<Microsoft.AspNetCore.Mvc.JsonOptions> jsonOptions,
    ILogger<AiChatController> logger,
    IMediator mediator) : ControllerBase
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
        // 自动运行上下文只能由服务端运行时构造：HTTP 入口显式清空
        body = body with { AutoRun = null };
        // 请求内短流：不登记推送会话，仅复用 SSE 帧写出（写失败不抛异常，转为结束本次流）
        await using var sse = await SseClient.BeginStreamAsync(Response, ct, ct);
        var serializerOptions = jsonOptions.Value.JsonSerializerOptions;

        // 心跳与业务帧共用 SseClient 内部信号量串行化；finally 中必须取消并等待后台任务收敛，避免写已释放的响应
        using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var heartbeat = HeartbeatAsync(sse, heartbeatCts.Token);

        try
        {
            await foreach (var chunk in streamClient.ChatStreamAsync(body, ct))
            {
                // 引用补帧走独立事件名（FR-E.1）；其余负载仍归 message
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

            await sse.SendEventAsync("error",
                JsonSerializer.Serialize(new { code, message }, serializerOptions));
        }
        finally
        {
            await heartbeatCts.CancelAsync();
            await heartbeat;
        }
    }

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
