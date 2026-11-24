using System.Text;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Controllers;

/// <summary>
/// Webhook 回调入口（POST /workflow/hooks/{code}）：匿名访问，安全由触发器自身的 HMAC 签名、
/// 时间戳窗口、nonce 幂等与限流保证（见 <see cref="WorkflowTriggerDispatcher"/>）。
/// 请求体按原始字节读取后计算签名，不做模型绑定；受理返回 HTTP 202。
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("workflow/hooks")]
public sealed class WorkflowWebhookController(WorkflowTriggerDispatcher dispatcher) : ControllerBase
{
    /// <summary>请求体最大字节数（与调度中心落库截断口径一致）</summary>
    private const int MaxBodyBytes = 64 * 1024;

    /// <summary>接收 Webhook（POST /workflow/hooks/{code}）</summary>
    [HttpPost("{code}")]
    public async Task<R<FlowWebhookResultVo>> Receive(string code, CancellationToken ct)
    {
        var tooLarge = Request.ContentLength is > MaxBodyBytes;
        string body = string.Empty;
        if (!tooLarge)
        {
            using var reader = new StreamReader(Request.Body, Encoding.UTF8, leaveOpen: true);
            body = await reader.ReadToEndAsync(ct);
            tooLarge = Encoding.UTF8.GetByteCount(body) > MaxBodyBytes;
        }
        if (tooLarge)
        {
            Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            return R.Fail<FlowWebhookResultVo>("请求体超过 64KB 上限");
        }

        var headers = Request.Headers.ToDictionary(item => item.Key, item => (string?)item.Value.ToString());
        try
        {
            var result = await dispatcher.HandleWebhookAsync(code, body, headers, ct);
            Response.StatusCode = StatusCodes.Status202Accepted;
            return R.Ok("已受理", new FlowWebhookResultVo
            {
                RecordId = result.Record.Id,
                Duplicate = result.Reused,
                Status = result.Record.Status,
                InstanceId = result.Record.InstanceId
            });
        }
        catch (DomainException ex)
        {
            // 外部调用方只看得到统一失败体，签名/密钥细节不落响应
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return R.Fail<FlowWebhookResultVo>(ex.Message);
        }
    }
}
