using RuoYi.Api.Contracts.Commands;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Dtos.System;
using RuoYi.Api.Contracts.Querying;
using RuoYi.Application.Behaviors;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Application.System;

/// <summary>上传文件（对应源 POST /resource/oss/upload）</summary>
public sealed record UploadSysOssCommand(string OriginalName, string? ContentType, byte[] Content)
    : ICommand<SysOssUploadVo>;

/// <summary>删除文件（对应源 DELETE /resource/oss/{ossIds}；先删存储再删记录）</summary>
public sealed record DeleteSysOssCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>
/// 文件分页（对应源 GET /resource/oss/list）：
/// fileName 模糊、originalName 模糊、service 等值、创建时间区间；默认 oss_id 降序。
/// </summary>
public sealed record GetSysOssPageQuery(PageQuery Page, string? FileName, string? OriginalName, string? Service,
    DateTime? BeginTime, DateTime? EndTime) : IQuery<PageResult<SysOssVo>>;

/// <summary>按 ID 批量查询（对应源 GET /resource/oss/listByIds/{ossIds}）</summary>
public sealed record GetSysOssByIdsQuery(long[] OssIds) : IQuery<IReadOnlyList<SysOssVo>>;

/// <summary>下载文件（对应源 GET /resource/oss/download/{ossId}）</summary>
public sealed record DownloadSysOssQuery(long OssId) : IQuery<SysOssDownloadVo>;

/// <summary>
/// 上传 Handler：按 yyyy/MM/dd 生成对象 key，写入存储后落库 sys_oss。
/// 存储实现由 IOssStorageProvider 决定（当前为本地磁盘；S3 多配置随后按 sys_oss_config 装配）。
/// </summary>
public sealed class UploadSysOssCommandHandler(
    IOssProviderResolver resolver,
    ISysOssRepository repository,
    ICurrentUser currentUser,
    TimeProvider timeProvider) : ICommandHandler<UploadSysOssCommand, SysOssUploadVo>
{
    public async ValueTask<SysOssUploadVo> Handle(UploadSysOssCommand command, CancellationToken ct)
    {
        if (command.Content.Length == 0)
        {
            throw new ServiceException("上传文件不能为空");
        }

        // 上传走默认配置（源 OssFactory.instance()）
        var provider = await resolver.ResolveAsync(null, ct);
        var originalName = Path.GetFileName(command.OriginalName);
        var suffix = Path.GetExtension(originalName);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var key = $"{now:yyyy/MM/dd}/{Guid.NewGuid():N}{suffix}";

        using var stream = new MemoryStream(command.Content, writable: false);
        var result = await provider.PutAsync(stream, key, command.ContentType, ct);

        var entity = new SysOss
        {
            FileName = key,
            OriginalName = originalName,
            FileSuffix = suffix,
            Url = result.Url,
            Service = provider.ServiceName,
            CreateBy = currentUser.UserId,
            CreateTime = now
        };
        await repository.AddAsync(entity, ct);

        return new SysOssUploadVo
        {
            Url = entity.Url,
            FileName = originalName,
            OssId = entity.OssId.ToString()
        };
    }
}

/// <summary>删除 Handler：按记录的服务商删除存储对象（失败不阻断），再删记录</summary>
public sealed class DeleteSysOssCommandHandler(IOssProviderResolver resolver, ISysOssRepository repository)
    : ICommandHandler<DeleteSysOssCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysOssCommand command, CancellationToken ct)
    {
        if (command.Ids.Length == 0)
        {
            return null;
        }

        var entities = await repository.GetByIdsAsync(command.Ids, ct);
        foreach (var entity in entities)
        {
            try
            {
                var provider = await resolver.ResolveAsync(entity.Service, ct);
                await provider.DeleteAsync(entity.FileName, ct);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 存储对象删除失败不阻断记录清理（与源端 delete 后统一删库一致）
            }
        }

        await repository.DeleteAsync(command.Ids, ct);
        return null;
    }
}

// 下载查询的实现位于 Infrastructure/ReadModels/System/SysOssQueryHandlers.cs（方案 B：应用层不含查询处理器）。
