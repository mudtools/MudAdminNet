using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Modules.DocumentLibrary.Application;
using MudAdmin.Modules.DocumentLibrary.Dtos;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Modules.DocumentLibrary.Controllers;

/// <summary>匿名分享端点：只接受 POST Body，分享码与提取码均不出现在 URL。</summary>
[ApiController]
[Route("document/public/share")]
[AllowAnonymous]
public sealed class DocumentPublicShareController(IMediator mediator, IHttpContextAccessor contextAccessor)
    : ControllerBase
{
    [HttpPost("resolve")]
    [RateLimit(Count = 30, Seconds = 60, Partition = RateLimitPartition.Ip)]
    public async Task<R<DocumentShareResolveVo>> Resolve([FromBody] ResolveDocumentShareBo body,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new ResolveShareQuery(body), ct));

    [HttpPost("content")]
    [RateLimit(Count = 60, Seconds = 60, Partition = RateLimitPartition.Ip)]
    public async Task<FileResult> Content([FromBody] DocumentShareContentBo body, CancellationToken ct)
    {
        var file = await mediator.Send(new ReadDocumentShareContentCommand(body, RemoteIp(), UserAgent()), ct)
                   ?? throw new ServiceException("分享内容不存在");
        var content = file.Content ?? throw new ServiceException("分享内容不存在");
        await using (content)
        {
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            var bytes = await ReadAllAsync(content, ct);
            return body.Download
                ? File(bytes, file.ContentType, file.FileName)
                : File(bytes, file.ContentType);
        }
    }

    private string? RemoteIp() => contextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    private string? UserAgent()
    {
        var value = contextAccessor.HttpContext?.Request.Headers.UserAgent.ToString();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }
}
