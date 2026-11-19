using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Ai;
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
    IOptionsMonitor<AiOptions> options) : ControllerBase
{
    /// <summary>发送对话（POST /snail-ai/chat）</summary>
    [HttpPost("chat")]
    [RateLimit(Count = 30, Seconds = 60, Partition = RateLimitPartition.User)]
    public async Task<R<AiChatReply>> Chat([FromBody] AiChatRequest body, CancellationToken ct)
        => R.Ok(await chatClient.ChatAsync(body, ct));

    /// <summary>AI 能力信息（GET /snail-ai/config；前端据此决定是否显示聊天入口）</summary>
    [HttpGet("config")]
    public R<AiRuntimeInfo> Config()
        => R.Ok(new AiRuntimeInfo(options.CurrentValue.Enabled, options.CurrentValue.Model));
}
