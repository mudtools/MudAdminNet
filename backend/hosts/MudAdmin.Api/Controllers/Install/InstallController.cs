using System.Net;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using MudAdmin.Api.Contracts.Dtos.Install;
using MudAdmin.Api.Serialization;
using MudAdmin.Application.Install;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Api.Controllers.Install;

/// <summary>
/// 首次安装向导（公开入口）。仅在未安装/安装失败状态下允许执行安装动作，
/// 安装完成后服务层会直接返回“已安装”，入口不再可用。
/// 跳过响应翻译：安装入口必须能在未配置数据库时使用，不能提前实例化依赖 FreeSql 的翻译服务。
/// </summary>
[ApiController]
[Route("install")]
[AllowAnonymous]
[SkipResponseTranslation]
public sealed class InstallController(IInstallService install) : ControllerBase
{
    private const string TokenHeader = "X-Install-Token";

    private string? Token => Request.Headers[TokenHeader].FirstOrDefault();

    /// <summary>是否来自服务器本机（本机访问默认免令牌，PRD D2）。</summary>
    private bool IsLocalRequest
    {
        get
        {
            // 经过反向代理的请求 RemoteIpAddress 会是代理地址（常见为本机），不能据此免令牌
            if (Request.Headers.ContainsKey("X-Forwarded-For")
                || Request.Headers.ContainsKey("X-Real-IP")
                || Request.Headers.ContainsKey("Forwarded"))
            {
                return false;
            }

            var address = HttpContext.Connection.RemoteIpAddress;
            if (address is null)
            {
                return false;
            }

            if (IPAddress.IsLoopback(address))
            {
                return true;
            }

            return address.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(address.MapToIPv4());
        }
    }

    /// <summary>读取安装状态（GET /install/status）。</summary>
    [HttpGet("status")]
    public async Task<R<InstallStatusVo>> Status(CancellationToken ct)
        => R.Ok(await install.GetStatusAsync(Token, IsLocalRequest, ct));

    /// <summary>环境预检（GET /install/precheck）。</summary>
    [HttpGet("precheck")]
    public async Task<R<InstallPrecheckVo>> Precheck(CancellationToken ct)
        => R.Ok(await install.PrecheckAsync(Token, IsLocalRequest, ct));

    /// <summary>校验安装令牌（POST /install/token/verify）。</summary>
    [HttpPost("token/verify")]
    public async Task<R<object?>> VerifyToken([FromBody] InstallTokenBo? body, CancellationToken ct)
    {
        await install.PrecheckAsync(body?.Token ?? Token, IsLocalRequest, ct);
        return R.Ok();
    }

    /// <summary>测试数据库连接（POST /install/database/test）。</summary>
    [HttpPost("database/test")]
    public async Task<R<InstallTestResultVo>> TestDatabase([FromBody] InstallDatabaseBo body, CancellationToken ct)
        => R.Ok(await install.TestDatabaseAsync(body, Token, IsLocalRequest, ct));

    /// <summary>测试缓存连接（POST /install/redis/test）。</summary>
    [HttpPost("redis/test")]
    public async Task<R<InstallTestResultVo>> TestRedis([FromBody] InstallRedisBo body, CancellationToken ct)
        => R.Ok(await install.TestRedisAsync(body, Token, IsLocalRequest, ct));

    /// <summary>测试向量存储（POST /install/vector/test）：pgvector 扩展检测 / Qdrant 就绪探针。</summary>
    [HttpPost("vector/test")]
    public async Task<R<InstallVectorTestResultVo>> TestVectorStore([FromBody] InstallVectorTestBo? body,
        CancellationToken ct)
        => R.Ok(await install.TestVectorStoreAsync(body, Token, IsLocalRequest, ct));

    /// <summary>启动安装（POST /install/execute），后台执行，前端轮询状态。</summary>
    [HttpPost("execute")]
    public async Task<R<InstallStatusVo>> Execute([FromBody] InstallExecuteBo body, CancellationToken ct)
        => R.Ok(await install.ExecuteAsync(body, Token, IsLocalRequest, ct));

    /// <summary>下载安装报告（GET /install/report，内容脱敏，安装完成后仍需令牌或本机访问）。</summary>
    [HttpGet("report")]
    public async Task<FileContentResult> Report(CancellationToken ct)
    {
        var bytes = await install.GetReportAsync(Token, IsLocalRequest, ct);
        return new FileContentResult(bytes, "application/json")
        {
            FileDownloadName = $"mudadmin-install-report-{DateTime.UtcNow:yyyyMMddHHmmss}.json"
        };
    }

    /// <summary>下载安装日志（GET /install/logs，内容脱敏，安装完成后仍需令牌或本机访问）。</summary>
    [HttpGet("logs")]
    public async Task<FileContentResult> Logs(CancellationToken ct)
    {
        var bytes = await install.GetLogsAsync(Token, IsLocalRequest, ct);
        return new FileContentResult(bytes, "text/plain; charset=utf-8")
        {
            FileDownloadName = $"mudadmin-install-{DateTime.UtcNow:yyyyMMddHHmmss}.log"
        };
    }
}
