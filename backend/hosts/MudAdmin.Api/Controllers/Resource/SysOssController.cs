using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Filters;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Utils;


using MudAdmin.SharedKernel.Log;

using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Controllers.Resource;

/// <summary>
/// 文件上传控制器（对应源 SysOssController，/resource/oss 路由 1:1 复刻 + 预签名直链端点）。
/// 存储实现由 IOssProviderResolver 按 sys_oss_config 选择（本地磁盘 / S3 兼容）。
/// </summary>
[ApiController]
[OperLog("OSS对象存储")]
[Route("resource/oss")]
[Authorize]
public sealed class SysOssController(IMediator mediator) : ControllerBase
{
    /// <summary>分页查询文件列表（GET /resource/oss/list）</summary>
    [OperLog("OSS对象存储", BusinessType.Query, Action = "查询文件列表", Target = "OSS 文件")]
    [HttpGet("list")]
    [RequirePermission("system:oss:list")]
    public async Task<R<PageResult<SysOssVo>>> List(
        [FromQuery] SysOssBo bo,
        [FromQuery(Name = "params[beginTime]")] string? beginTime,
        [FromQuery(Name = "params[endTime]")] string? endTime,
        [FromQuery] PageQuery page,
        [FromQuery] string? keyword,
        CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysOssPageQuery(page, bo.FileName, bo.OriginalName, bo.Service,
            QueryDateRange.Begin(beginTime), QueryDateRange.EndExclusive(endTime), keyword), ct));

    /// <summary>按 ID 批量查询（GET /resource/oss/listByIds/{ossIds}）</summary>
    [OperLog("OSS对象存储", BusinessType.Query, Action = "查询文件详情", Target = "OSS 文件", TargetRouteKey = "ossIds")]
    [HttpGet("listByIds/{ossIds}")]
    [RequirePermission("system:oss:query")]
    public async Task<R<IReadOnlyList<SysOssVo>>> ListByIds([FromRoute] string ossIds, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysOssByIdsQuery(IdListUtils.ParseLongIds(ossIds)), ct));

    /// <summary>
    /// 上传文件（POST /resource/oss/upload；multipart，字段名 file）。
    /// 采用流式直通：IFormFile.OpenReadStream() 直接交给存储服务，不再整体读入内存（docs/需求说明-01-系统基础设施.md）。
    /// </summary>
    [HttpPost("upload")]
    [RequirePermission("system:oss:upload")]
    [OperLog("OSS对象存储", BusinessType.Insert, Action = "上传文件", Target = "文件")]
    public async Task<R<SysOssUploadVo>> Upload([FromForm] IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            throw new ServiceException("上传文件不能为空");
        }

        await using var stream = file.OpenReadStream();
        return R.Ok(await mediator.Send(
            new UploadSysOssStreamCommand(file.FileName, file.ContentType, file.Length, stream), ct));
    }

    /// <summary>
    /// 获取预签名下载地址（GET /resource/oss/presignedUrl/{ossId}；私有桶回显）。
    /// 新增端点：源端无对应路由，不影响 plus-ui 既有契约。
    /// </summary>
    [OperLog("OSS对象存储", BusinessType.Query, Action = "获取文件访问地址", Target = "OSS 文件", TargetRouteKey = "ossId", IsSaveResponseData = false)]
    [HttpGet("presignedUrl/{ossId:long}")]
    [RequirePermission("system:oss:query")]
    public async Task<R<string>> PresignedUrl(long ossId, [FromQuery] int? expireSeconds, CancellationToken ct)
        => R.Ok(await mediator.Send(new GetSysOssPresignedUrlQuery(ossId, expireSeconds ?? 3600), ct));

    /// <summary>下载文件（GET /resource/oss/download/{ossId}）</summary>
    [OperLog("OSS对象存储", BusinessType.Query, Action = "下载文件", Target = "OSS 文件", TargetRouteKey = "ossId", IsSaveResponseData = false)]
    [HttpGet("download/{ossId:long}")]
    [RequirePermission("system:oss:download")]
    public async Task<FileContentResult> Download(long ossId, CancellationToken ct)
    {
        var file = await mediator.Send(new DownloadSysOssQuery(ossId), ct);
        return new FileContentResult(file.Content, file.ContentType) { FileDownloadName = file.FileName };
    }

    /// <summary>删除文件（DELETE /resource/oss/{ossIds}，逗号分隔）</summary>
    [HttpDelete("{ossIds}")]
    [RequirePermission("system:oss:remove")]
    [OperLog("OSS对象存储", BusinessType.Delete, Action = "删除文件", Target = "文件", TargetRouteKey = "ossIds")]
    public async Task<R<object?>> Remove([FromRoute] string ossIds, CancellationToken ct)
    {
        await mediator.Send(new DeleteSysOssCommand(IdListUtils.ParseLongIds(ossIds)), ct);
        return R.Ok();
    }

}
