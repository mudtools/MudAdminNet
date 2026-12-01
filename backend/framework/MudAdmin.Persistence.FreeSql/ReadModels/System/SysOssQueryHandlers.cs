using FreeSql;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// OSS 文件分页 Handler（对应源 queryPageList：默认 oss_id 降序）。
/// 可见范围由系统参数 <c>sys.oss.previewListResource</c> 控制：false 时只返回本人上传的资源
/// （源端同名开关语义）；参数缺失或为 true 时保持"返回全部"。
/// </summary>
public sealed class GetSysOssPageQueryHandler(
    IFreeSql fsql,
    ISysConfigRepository configRepository,
    ICurrentUser currentUser)
    : IQueryHandler<GetSysOssPageQuery, PageResult<SysOssVo>>
{
    /// <summary>OSS 列表可见范围开关（源端 sys.oss.previewListResource）</summary>
    public const string PreviewListResourceConfigKey = "sys.oss.previewListResource";

    public async ValueTask<PageResult<SysOssVo>> Handle(GetSysOssPageQuery query, CancellationToken cancellationToken)
    {
        var previewAll = await PreviewAllAsync(configRepository, cancellationToken);

        var select = fsql.Select<SysOss>()
            .Where(a => !a.FileName.StartsWith(DocumentFileStore.PrivateObjectPrefix))
            .WhereIf(!previewAll, a => a.CreateBy == currentUser.UserId)
            .WhereIf(!string.IsNullOrEmpty(query.FileName), a => a.FileName.Contains(query.FileName!))
            .WhereIf(!string.IsNullOrEmpty(query.OriginalName), a => a.OriginalName.Contains(query.OriginalName!))
            .WhereIf(!string.IsNullOrEmpty(query.Service), a => a.Service == query.Service)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.FileName.Contains(query.Keyword!) ||
                a.OriginalName.Contains(query.Keyword!))
            .WhereIf(query.BeginTime.HasValue, a => a.CreateTime >= query.BeginTime)
            .WhereIf(query.EndTime.HasValue, a => a.CreateTime < query.EndTime);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderByDescending(a => a.OssId);
        foreach (var order in OrderByMapper.Map<SysOss>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new SysOssVo
            {
                OssId = a.OssId,
                FileName = a.FileName,
                OriginalName = a.OriginalName,
                FileSuffix = a.FileSuffix,
                Url = a.Url,
                Service = a.Service,
                CreateBy = a.CreateBy,
                CreateTime = a.CreateTime,
                UpdateTime = a.UpdateTime
            }, cancellationToken);

        return PageResult.Build(rows, total);
    }

    /// <summary>读取预览列表范围开关：参数缺失视为"全部可见"（与源端默认一致）</summary>
    private static async ValueTask<bool> PreviewAllAsync(ISysConfigRepository repository, CancellationToken cancellationToken)
    {
        var config = await repository.GetByKeyAsync(PreviewListResourceConfigKey, cancellationToken);
        return config is null
               || !string.Equals(config.ConfigValue, "false", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>按 ID 批量查询 Handler（对应源 listByIds；预览列表按主键回显）</summary>
public sealed class GetSysOssByIdsQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysOssByIdsQuery, IReadOnlyList<SysOssVo>>
{
    public async ValueTask<IReadOnlyList<SysOssVo>> Handle(GetSysOssByIdsQuery query, CancellationToken cancellationToken)
    {
        if (query.OssIds.Length == 0)
        {
            return [];
        }

        return await fsql.Select<SysOss>()
            .Where(a => query.OssIds.Contains(a.OssId))
            .Where(a => !a.FileName.StartsWith(DocumentFileStore.PrivateObjectPrefix))
            .OrderBy(a => a.OssId)
            .ToListAsync(a => new SysOssVo
            {
                OssId = a.OssId,
                FileName = a.FileName,
                OriginalName = a.OriginalName,
                FileSuffix = a.FileSuffix,
                Url = a.Url,
                Service = a.Service,
                CreateBy = a.CreateBy,
                CreateTime = a.CreateTime,
                UpdateTime = a.UpdateTime
            }, cancellationToken);
    }
}

/// <summary>对象存储配置分页 Handler（对应源 queryPageList：默认 oss_config_id 升序）</summary>
public sealed class GetSysOssConfigPageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysOssConfigPageQuery, PageResult<SysOssConfigVo>>
{
    public async ValueTask<PageResult<SysOssConfigVo>> Handle(GetSysOssConfigPageQuery query, CancellationToken cancellationToken)
    {
        var select = fsql.Select<SysOssConfig>()
            .WhereIf(!string.IsNullOrEmpty(query.ConfigKey), a => a.ConfigKey == query.ConfigKey)
            .WhereIf(!string.IsNullOrEmpty(query.BucketName), a => a.BucketName!.Contains(query.BucketName!))
            .WhereIf(!string.IsNullOrEmpty(query.Status), a => a.Status == query.Status)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                (a.ConfigKey != null && a.ConfigKey.Contains(query.Keyword!)) ||
                a.BucketName!.Contains(query.Keyword!) ||
                a.Domain!.Contains(query.Keyword!));

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        var entities = await select.OrderBy(a => a.OssConfigId)
            .Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(cancellationToken);

        return PageResult.Build(entities.Select(Map).ToList(), total);
    }

    private static SysOssConfigVo Map(SysOssConfig a) => new()
    {
        OssConfigId = a.OssConfigId,
        ConfigKey = a.ConfigKey,
        AccessKey = a.AccessKey,
        SecretKey = a.SecretKey,
        BucketName = a.BucketName,
        Prefix = a.Prefix,
        Domain = a.Domain,
        Endpoint = a.Endpoint,
        IsHttps = a.IsHttps,
        Region = a.Region,
        Status = a.Status,
        AccessPolicy = a.AccessPolicy,
        Ext1 = a.Ext1,
        Ext2 = a.Ext2,
        Remark = a.Remark
    };
}

/// <summary>对象存储配置详情 Handler（对应源 queryById）</summary>
public sealed class GetSysOssConfigQueryHandler(IFreeSql fsql) : IQueryHandler<GetSysOssConfigQuery, SysOssConfigVo?>
{
    public async ValueTask<SysOssConfigVo?> Handle(GetSysOssConfigQuery query, CancellationToken cancellationToken)
    {
        var entity = await fsql.Select<SysOssConfig>()
            .Where(a => a.OssConfigId == query.OssConfigId)
            .FirstAsync(cancellationToken);

        return entity is null
            ? null
            : new SysOssConfigVo
            {
                OssConfigId = entity.OssConfigId,
                ConfigKey = entity.ConfigKey,
                AccessKey = entity.AccessKey,
                SecretKey = entity.SecretKey,
                BucketName = entity.BucketName,
                Prefix = entity.Prefix,
                Domain = entity.Domain,
                Endpoint = entity.Endpoint,
                IsHttps = entity.IsHttps,
                Region = entity.Region,
                Status = entity.Status,
                AccessPolicy = entity.AccessPolicy,
                Ext1 = entity.Ext1,
                Ext2 = entity.Ext2,
                Remark = entity.Remark
            };
    }
}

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

        var contentType = result.ContentType ?? SysOssContentType.FromSuffix(entity.FileSuffix);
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

/// <summary>后缀 → 常见 MIME（源端 FileUtils.getMimeType 的等价最小实现）</summary>
internal static class SysOssContentType
{
    public static string FromSuffix(string? suffix) => suffix?.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".svg" => "image/svg+xml",
        ".pdf" => "application/pdf",
        ".txt" or ".log" => "text/plain",
        ".json" => "application/json",
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".zip" => "application/zip",
        _ => "application/octet-stream"
    };
}
