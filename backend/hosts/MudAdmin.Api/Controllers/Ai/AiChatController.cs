using System.Text.Json;

using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Push;
using MudAdmin.Application.Ai;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.Ai;

/// <summary>
/// AI 助手控制器（docs v2.0 §5.3.3）：原 /snail-ai 前缀是 Java 侧车遗留标识，.NET 栈内统一为 /ai。
/// 未启用时 /ai/chat 返回明确业务错误，/ai/config 供前端决定展示对话区还是配置引导态。
/// 权限统一 ai:chat:use（原为仅登录），会话按用户隔离（键见 AiSessionKeys）。
/// [SkipXss]：聊天内容可能包含代码片段，不能被 HTML 清洗改写。
/// </summary>
[ApiController]
[Route("ai")]
[Authorize]
[SkipXss]
[RequirePermission("ai:chat:use")]
public sealed partial class AiChatController(
    IAiChatClient chatClient,
    IAiChatStreamClient streamClient,
    IAiRuntimeInfoProvider runtimeInfo,
    IOptions<Microsoft.AspNetCore.Mvc.JsonOptions> jsonOptions,
    ILogger<AiChatController> logger,
    IMediator mediator) : ControllerBase
{
    /// <summary>上游失败的统一用户可见文案（原始异常只进日志，避免泄漏端点/账号/配额细节）</summary>
    private const string UpstreamErrorMessage = "AI 服务调用失败，请稍后重试";
    /// <summary>发送对话（POST /ai/chat）</summary>
    [HttpPost("chat")]
    [RateLimit(Count = 30, Seconds = 60, Partition = RateLimitPartition.User)]
    public async Task<R<AiChatReply>> Chat([FromBody] AiChatRequest body, CancellationToken ct)
        => R.Ok(await chatClient.ChatAsync(body, ct));

    /// <summary>
    /// 流式对话（POST /ai/chat/stream，text/event-stream）：
    /// 逐帧下发 <c>event: message</c>（data 为 AiChatStreamChunk），结束下发 <c>event: done</c>，
    /// 失败下发 <c>event: error</c>（此时响应已开始，不能再改写成 R 错误体）。
    /// </summary>
    [HttpPost("chat/stream")]
    [SseEndpoint]
    [RateLimit(Count = 30, Seconds = 60, Partition = RateLimitPartition.User)]
    public async Task ChatStream([FromBody] AiChatRequest body, CancellationToken ct)
    {
        // 请求内短流：不登记推送会话，仅复用 SSE 帧写出（写失败不抛异常，转为结束本次流）
        await using var sse = await SseClient.BeginStreamAsync(Response, ct, ct);
        var serializerOptions = jsonOptions.Value.JsonSerializerOptions;

        try
        {
            await foreach (var chunk in streamClient.ChatStreamAsync(body, ct))
            {
                await sse.SendEventAsync("message", JsonSerializer.Serialize(chunk, serializerOptions));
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
            var message = known ? ex.Message : UpstreamErrorMessage;
            if (!known)
            {
                Log.LogStreamChatFailed(logger, ex, body.SessionId, body.ModelKey);
            }

            await sse.SendEventAsync("error",
                JsonSerializer.Serialize(new { message }, serializerOptions));
        }
    }

    /// <summary>AI 能力信息（GET /ai/config；前端据此决定是否展示对话区）</summary>
    [OperLog("AI 助手", BusinessType.Other, Action = "查询 AI 能力", Target = "AI 助手")]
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

    /// <summary>清空当前用户的会话（DELETE /ai/session/{sessionId}；仅清缓存，不涉及推送会话）</summary>
    [HttpDelete("session/{sessionId}")]
    public async Task<R<bool>> DeleteSession([FromRoute] string sessionId, CancellationToken ct)
        => R.Ok(await mediator.Send(new DeleteAiSessionCommand(sessionId), ct));


    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "AI 流式对话失败（sessionId={SessionId}, modelKey={ModelKey}）")]
        public static partial void LogStreamChatFailed(ILogger logger, Exception exception, string? sessionId, string? modelKey);
    }
}
