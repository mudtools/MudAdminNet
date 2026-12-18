using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>下载 Handler（读侧含存储 IO）：读记录 → 按记录服务商读存储 → 组装文件名与内容类型</summary>
public sealed class DownloadSysOssQueryHandler(IOssProviderResolver resolver, ISysOssRepository repository)
    : IQueryHandler<DownloadSysOssQuery, SysOssDownloadVo>
{
    public async ValueTask<SysOssDownloadVo> Handle(DownloadSysOssQuery query, CancellationToken cancellationToken)
    {
        var entity = await repository.GetAsync(query.OssId, cancellationToken)
                     ?? throw new ServiceException("文件不存在或已被删除");
        if (entity.FileName.StartsWith(DocumentFileStore.PrivateObjectPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new NotPermissionException("文档中心文件必须通过文档接口访问");
        }

        var provider = await resolver.ResolveAsync(entity.Service, cancellationToken);
        var result = await provider.GetAsync(entity.FileName, cancellationToken);
        if (result.Content is null)
        {
            throw new ServiceException("文件不存在或已被删除");
        }

        var contentType = result.ContentType ?? SysOssQueries.FromContentType(entity.FileSuffix);
        return new SysOssDownloadVo(result.Content, contentType,
            string.IsNullOrEmpty(entity.OriginalName) ? entity.FileName : entity.OriginalName!);
    }
}

/// <summary>
/// 预签名地址 Handler（源 OssClient.getPrivateUrl）：按记录所属服务商生成临时直链。
/// 过期时间默认 1 小时，上限 7 天（S3 签名有效期上限），避免前端传入超长有效期。
/// </summary>
public sealed class GetSysOssPresignedUrlQueryHandler(
    IOssProviderResolver resolver,
    ISysOssRepository repository)
    : IQueryHandler<GetSysOssPresignedUrlQuery, string>
{
    private const int DefaultExpireSeconds = 3600;
    private const int MaxExpireSeconds = 7 * 24 * 3600;

    public async ValueTask<string> Handle(GetSysOssPresignedUrlQuery query, CancellationToken cancellationToken)
    {
        var entity = await repository.GetAsync(query.OssId, cancellationToken)
                     ?? throw new ServiceException("文件不存在或已被删除");
        if (entity.FileName.StartsWith(DocumentFileStore.PrivateObjectPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new NotPermissionException("文档中心文件必须通过文档接口访问");
        }

        var seconds = query.ExpireSeconds <= 0
            ? DefaultExpireSeconds
            : Math.Min(query.ExpireSeconds, MaxExpireSeconds);

        var provider = await resolver.ResolveAsync(entity.Service, cancellationToken);
        return await provider.GetPresignedUrlAsync(entity.FileName, TimeSpan.FromSeconds(seconds), cancellationToken);
    }
}
