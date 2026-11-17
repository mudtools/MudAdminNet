using FreeSql;
using RuoYi.Api.Contracts.Dtos.System;
using RuoYi.Api.Contracts.Querying;
using RuoYi.Application.System;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;
using RuoYi.SharedKernel.Domain;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Infrastructure.ReadModels.System;

/// <summary>OSS 文件分页 Handler（对应源 queryPageList：默认 oss_id 降序）</summary>
public sealed class GetSysOssPageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysOssPageQuery, PageResult<SysOssVo>>
{
    public async ValueTask<PageResult<SysOssVo>> Handle(GetSysOssPageQuery query, CancellationToken ct)
    {
        var select = fsql.Select<SysOss>()
            .WhereIf(!string.IsNullOrEmpty(query.FileName), a => a.FileName.Contains(query.FileName!))
            .WhereIf(!string.IsNullOrEmpty(query.OriginalName), a => a.OriginalName.Contains(query.OriginalName!))
            .WhereIf(!string.IsNullOrEmpty(query.Service), a => a.Service == query.Service)
            .WhereIf(query.BeginTime.HasValue, a => a.CreateTime >= query.BeginTime)
            .WhereIf(query.EndTime.HasValue, a => a.CreateTime <= query.EndTime);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(ct);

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
            }, ct);

        return PageResult<SysOssVo>.Build(rows, total);
    }
}

/// <summary>按 ID 批量查询 Handler（对应源 listByIds；预览列表按主键回显）</summary>
public sealed class GetSysOssByIdsQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysOssByIdsQuery, IReadOnlyList<SysOssVo>>
{
    public async ValueTask<IReadOnlyList<SysOssVo>> Handle(GetSysOssByIdsQuery query, CancellationToken ct)
    {
        if (query.OssIds.Length == 0)
        {
            return [];
        }

        return await fsql.Select<SysOss>()
            .Where(a => query.OssIds.Contains(a.OssId))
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
            }, ct);
    }
}

/// <summary>下载 Handler（读侧含存储 IO）：读记录 → 读存储 → 组装文件名与内容类型</summary>
public sealed class DownloadSysOssQueryHandler(IOssStorageProvider provider, ISysOssRepository repository)
    : IQueryHandler<DownloadSysOssQuery, SysOssDownloadVo>
{
    public async ValueTask<SysOssDownloadVo> Handle(DownloadSysOssQuery query, CancellationToken ct)
    {
        var entity = await repository.GetAsync(query.OssId, ct)
                     ?? throw new ServiceException("文件不存在或已被删除");

        var result = await provider.GetAsync(entity.FileName, ct);
        if (result.Content is null)
        {
            throw new ServiceException("文件不存在或已被删除");
        }

        var contentType = result.ContentType ?? SysOssContentType.FromSuffix(entity.FileSuffix);
        return new SysOssDownloadVo(result.Content, contentType,
            string.IsNullOrEmpty(entity.OriginalName) ? entity.FileName : entity.OriginalName!);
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
