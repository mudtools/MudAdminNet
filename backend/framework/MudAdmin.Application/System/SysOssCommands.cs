using System.Globalization;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Application.System;

/// <summary>上传文件（对应源 POST /resource/oss/upload；字节数组路径，供内部/小文件调用）</summary>
public sealed record UploadSysOssCommand(string OriginalName, string? ContentType, byte[] Content)
    : ICommand<SysOssUploadVo>;

/// <summary>
/// 上传文件（流式路径）：HTTP multipart 文件流直通存储服务，不做整体内存缓冲（docs/需求说明-01-系统基础设施.md）。
/// 流由调用方持有并释放（控制器 `await using`），Handler 只读不弃。
/// </summary>
public sealed record UploadSysOssStreamCommand(string OriginalName, string? ContentType, long Length, Stream Content)
    : ICommand<SysOssUploadVo>;

/// <summary>获取文件预签名地址（私有桶回显；新增端点，不改变源端既有契约）</summary>
public sealed record GetSysOssPresignedUrlQuery(long OssId, int ExpireSeconds) : IQuery<string>;

/// <summary>删除文件（对应源 DELETE /resource/oss/{ossIds}；先删存储再删记录）</summary>
public sealed record DeleteSysOssCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>
/// 文件分页（对应源 GET /resource/oss/list）：
/// fileName 模糊、originalName 模糊、service 等值、创建时间区间；默认 oss_id 降序。
/// </summary>
public sealed record GetSysOssPageQuery(PageQuery Page, string? FileName, string? OriginalName, string? Service,
    DateTime? BeginTime, DateTime? EndTime, string? Keyword) : IQuery<PageResult<SysOssVo>>;

/// <summary>按 ID 批量查询（对应源 GET /resource/oss/listByIds/{ossIds}）</summary>
public sealed record GetSysOssByIdsQuery(long[] OssIds) : IQuery<IReadOnlyList<SysOssVo>>;

/// <summary>下载文件（对应源 GET /resource/oss/download/{ossId}）</summary>
public sealed record DownloadSysOssQuery(long OssId) : IQuery<SysOssDownloadVo>;

/// <summary>
/// 上传 Handler（字节数组路径）：交给共享上传逻辑，存储实现由 IOssProviderResolver 按 sys_oss_config 决定。
/// </summary>
public sealed class UploadSysOssCommandHandler(
    IOssProviderResolver resolver,
    ISysOssRepository repository,
    ICurrentUser currentUser,
    IOptions<OssOptions> ossOptions,
    TimeProvider timeProvider) : ICommandHandler<UploadSysOssCommand, SysOssUploadVo>
{
    public async ValueTask<SysOssUploadVo> Handle(UploadSysOssCommand command, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(command.Content, writable: false);
        return await SysOssUploader.UploadAsync(resolver, repository, currentUser, timeProvider, ossOptions.Value,
            stream, command.Content.LongLength, command.OriginalName, command.ContentType, cancellationToken);
    }
}

/// <summary>上传 Handler（流式路径）：不缓冲整个文件，直接把请求流交给存储服务</summary>
public sealed class UploadSysOssStreamCommandHandler(
    IOssProviderResolver resolver,
    ISysOssRepository repository,
    ICurrentUser currentUser,
    IOptions<OssOptions> ossOptions,
    TimeProvider timeProvider) : ICommandHandler<UploadSysOssStreamCommand, SysOssUploadVo>
{
    public async ValueTask<SysOssUploadVo> Handle(UploadSysOssStreamCommand command, CancellationToken cancellationToken)
        => await SysOssUploader.UploadAsync(resolver, repository, currentUser, timeProvider, ossOptions.Value,
            command.Content, command.Length, command.OriginalName, command.ContentType, cancellationToken);
}

/// <summary>
/// 上传公共逻辑（唯一收口点）：大小上限校验 → 按 yyyy/MM/dd 生成对象 key → 写存储 → 落库 sys_oss。
/// 两条路径（byte[]/Stream）与所有上传入口（OSS 上传、个人头像）共用同一套校验与命名语义，避免行为漂移。
/// </summary>
internal static class SysOssUploader
{
    public static async Task<SysOssUploadVo> UploadAsync(IOssProviderResolver resolver,
        ISysOssRepository repository, ICurrentUser currentUser, TimeProvider timeProvider, OssOptions ossOptions,
        Stream content, long length, string originalName, string? contentType, CancellationToken ct,
        Action<Exception, string, long?>? onCompensationFailure = null, string? objectKeyPrefix = null,
        string? service = null, bool requirePrivate = false)
    {
        if (length <= 0)
        {
            throw new ServiceException("上传文件不能为空");
        }

        if (ossOptions.MaxFileSize > 0 && length > ossOptions.MaxFileSize)
        {
            throw new ServiceException(
                $"上传文件大小 {length / 1024d / 1024d:0.#}MB 超过上限 {ossOptions.MaxFileSizeText}");
        }

        // 上传默认走默认配置；文档中心显式指定专用配置并要求私有桶。
        var provider = requirePrivate
            ? await resolver.ResolvePrivateAsync(service, ct)
            : await resolver.ResolveAsync(service, ct);
        var safeOriginalName = Path.GetFileName(originalName);
        var suffix = Path.GetExtension(safeOriginalName);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var keyPrefix = string.IsNullOrWhiteSpace(objectKeyPrefix)
            ? string.Empty
            : objectKeyPrefix.Trim().TrimEnd('/') + "/";
        var key = $"{keyPrefix}{now:yyyy/MM/dd}/{Guid.NewGuid():N}{suffix}";

        long? ossId = null;
        try
        {
            var result = await provider.PutAsync(content, key, contentType, ct);

            var entity = new SysOss
            {
                FileName = key,
                OriginalName = safeOriginalName,
                FileSuffix = suffix,
                Url = result.Url,
                Service = provider.ServiceName,
                CreateBy = currentUser.UserId,
                CreateTime = now
            };
            await repository.AddAsync(entity, ct);
            ossId = entity.OssId;

            return new SysOssUploadVo
            {
                Url = entity.Url,
                FileName = safeOriginalName,
                OssId = entity.OssId.ToString(CultureInfo.CurrentCulture),
                ObjectKey = key,
                Service = provider.ServiceName
            };
        }
        catch
        {
            // 存储写入或元数据落库失败时补偿对象，避免文档中心继续上传时留下无主文件。
            try
            {
                await provider.DeleteAsync(key, CancellationToken.None);
            }
            catch (Exception compensationException)
            {
                onCompensationFailure?.Invoke(compensationException, key, ossId);
            }

            throw;
        }
    }
}

/// <summary>删除 Handler：按记录的服务商删除存储对象（失败不阻断），再删记录</summary>
public sealed class DeleteSysOssCommandHandler(IOssProviderResolver resolver, ISysOssRepository repository,
    ITranslationCacheInvalidator translationCache)
    : ICommandHandler<DeleteSysOssCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysOssCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length == 0)
        {
            return null;
        }

        var entities = await repository.GetByIdsAsync(command.Ids, cancellationToken);
        if (entities.Any(a => a.FileName.StartsWith(DocumentFileStore.PrivateObjectPrefix,
                StringComparison.OrdinalIgnoreCase)))
        {
            throw new ServiceException("文档中心文件必须通过文档接口删除");
        }
        foreach (var entity in entities)
        {
            try
            {
                var provider = await resolver.ResolveAsync(entity.Service, cancellationToken);
                await provider.DeleteAsync(entity.FileName, cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 存储对象删除失败不阻断记录清理（与源端 delete 后统一删库一致）
            }
        }

        await repository.DeleteAsync(command.Ids, cancellationToken);
        // 记录已删：清掉 ID→URL 的翻译缓存，避免列表继续引用失效地址
        await translationCache.InvalidateAsync(TranslationTypes.OssIdToUrl, command.Ids, cancellationToken);
        return null;
    }
}

// 下载查询的实现位于 Infrastructure/ReadModels/System/SysOssQueryHandlers.cs（方案 B：应用层不含查询处理器）。
