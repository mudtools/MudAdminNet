using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.Workflow.Controllers;

/// <summary>
/// Webhook 回调入口（POST /workflow/hooks/{code}）：匿名访问，安全由触发器自身的 HMAC 签名、
/// 时间戳窗口、nonce 幂等与限流保证（见 <see cref="WorkflowTriggerDispatcher"/>）。
/// 请求体按原始字节读取后计算签名，不做模型绑定；受理返回 HTTP 202。
/// </summary>
[ApiController]
[AllowAnonymous]
[SkipXss]
[SkipApiCrypto]
[Route("workflow/hooks")]
public sealed class WorkflowWebhookController(WorkflowTriggerDispatcher dispatcher) : ControllerBase
{
    /// <summary>请求体最大字节数；chunked 请求也按同一上限截断读取。</summary>
    private const int MaxBodyBytes = 64 * 1024;

    private static readonly string[] SecurityHeaders =
    [
        WorkflowTriggerDispatcher.SignatureHeader,
        WorkflowTriggerDispatcher.TimestampHeader,
        WorkflowTriggerDispatcher.NonceHeader
    ];

    /// <summary>接收 Webhook（POST /workflow/hooks/{code}）</summary>
    [HttpPost("{code}")]
    public async Task<R<FlowWebhookResultVo>> Receive(string code, CancellationToken ct)
    {
        byte[] rawBody;
        if (Request.ContentLength is > MaxBodyBytes)
        {
            return TooLarge();
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (buffer.Length <= MaxBodyBytes)
        {
            var remaining = MaxBodyBytes + 1 - (int)buffer.Length;
            var read = await Request.Body.ReadAsync(chunk.AsMemory(0, Math.Min(chunk.Length, remaining)), ct);
            if (read <= 0)
            {
                break;
            }
            buffer.Write(chunk, 0, read);
        }
        if (buffer.Length > MaxBodyBytes)
        {
            return TooLarge();
        }
        rawBody = buffer.ToArray();

        var headers = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, values) in Request.Headers)
        {
            if (SecurityHeaders.Contains(name, StringComparer.OrdinalIgnoreCase) && values.Count != 1)
            {
                return BadWebhookRequest();
            }
            headers[name] = values.Count == 1 ? values[0] : values.ToString();
        }
        try
        {
            var result = await dispatcher.HandleWebhookAsync(code, rawBody, headers, ct);
            Response.StatusCode = StatusCodes.Status202Accepted;
            return R.Ok("已受理", new FlowWebhookResultVo
            {
                RecordId = result.Record.Id,
                Duplicate = result.Reused,
                Status = result.Record.Status,
                InstanceId = result.Record.InstanceId
            });
        }
        catch (DomainException)
        {
            // 不向外部调用方披露触发器是否存在、密钥状态或签名细节。
            return BadWebhookRequest();
        }
    }

    private R<FlowWebhookResultVo> BadWebhookRequest()
    {
        Response.StatusCode = StatusCodes.Status400BadRequest;
        return R.Fail<FlowWebhookResultVo>("Webhook 请求校验失败");
    }

    private R<FlowWebhookResultVo> TooLarge()
    {
        Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
        return R.Fail<FlowWebhookResultVo>("请求体超过 64KB 上限");
    }
}
