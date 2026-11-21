using System.Text.Json;

using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Ai;
using RuoYi.Api.Push;
using RuoYi.SharedKernel.Domain;
using RuoYi.SharedKernel.Options;
using RuoYi.SharedKernel.Web;

namespace RuoYi.Api.Controllers.Ai;

/// <summary>
/// AI 聊天控制器（对应源 ruoyi-ai 的 /snail-ai 契约精简版，docs §5.8）：
/// 未启用时 /snail-ai/chat 返回明确业务错误，config 端点供前端决定是否展示入口。
/// [SkipXss]：聊天内容可能包含代码片段，不能被 HTML 清洗改写。
/// </summary>
[ApiController]
[Route("snail-ai")]
[Authorize]
[SkipXss]
public sealed class SnailAiController(
    IAiChatClient chatClient,
    IAiChatStreamClient streamClient,
    IOptionsMonitor<AiOptions> options,
    IOptions<Microsoft.AspNetCore.Mvc.JsonOptions> jsonOptions) : ControllerBase
{
    /// <summary>发送对话（POST /snail-ai/chat）</summary>
    [HttpPost("chat")]
    [RateLimit(Count = 30, Seconds = 60, Partition = RateLimitPartition.User)]
    public async Task<R<AiChatReply>> Chat([FromBody] AiChatRequest body, CancellationToken ct)
        => R.Ok(await chatClient.ChatAsync(body, ct));

    /// <summary>
    /// 流式对话（POST /snail-ai/chat/stream，text/event-stream）：
    /// 逐帧下发 <c>event: message</c>（data 为 AiChatStreamChunk），结束下发 <c>event: done</c>，
    /// 失败下发 <c>event: error</c>（此时响应已开始，不能再改写成 R 错误体）。
    /// </summary>
    [HttpPost("chat/stream")]
    [SseEndpoint]
    [RateLimit(Count = 30, Seconds = 60, Partition = RateLimitPartition.User)]
    public async Task ChatStream([FromBody] AiChatRequest body, CancellationToken ct)
    {
        // 请求内短流：不登记推送会话，仅复用 SSE 帧写出（写失败不抛异常，转为结束本次流）
        var sse = await SseClient.BeginStreamAsync(Response, ct, ct);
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
            await sse.SendEventAsync("error",
                JsonSerializer.Serialize(new { message = ex.Message }, serializerOptions));
        }
    }

    /// <summary>AI 能力信息（GET /snail-ai/config；前端据此决定是否显示聊天入口）</summary>
    [HttpGet("config")]
    public R<AiRuntimeInfo> Config()
        => R.Ok(new AiRuntimeInfo(options.CurrentValue.Enabled, options.CurrentValue.Model));
}
