using System.Globalization;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Application.System;

/// <summary>文档中心 OSS 文件适配器：上传复用系统上传器，读取与删除只依赖公开端口。</summary>
public sealed partial class DocumentFileStore(
    IOssProviderResolver resolver,
    ISysOssRepository repository,
    ICurrentUser currentUser,
    IOptions<OssOptions> ossOptions,
    IOptions<DocumentLibraryOptions> documentOptions,
    TimeProvider timeProvider,
    ITranslationCacheInvalidator translationCache,
    ILogger<DocumentFileStore> logger) : IDocumentFileStore
{
    public const string PrivateObjectPrefix = "private/document-library/";

    public async Task<DocumentStoredFile> WriteAsync(
        string originalName,
        string contentType,
        long length,
        Stream content,
        CancellationToken ct = default)
    {
        // 文档中心允许独立于通用 OSS 配置设置更大上限，但不放宽通用 OSS 配置。
        var effectiveOptions = new OssOptions
        {
            RootPath = ossOptions.Value.RootPath,
            PublicBase = ossOptions.Value.PublicBase,
            MaxFileSize = documentOptions.Value.MaxUploadBytes
        };

        var result = await SysOssUploader.UploadAsync(
            resolver,
            repository,
            currentUser,
            timeProvider,
            effectiveOptions,
            content,
            length,
            originalName,
            contentType,
            ct,
            (exception, objectKey, ossId) => Log.CompensationDeleteFailed(logger, exception, objectKey, ossId),
            DocumentFileStore.PrivateObjectPrefix,
            documentOptions.Value.OssConfigKey,
            true);

        if (!long.TryParse(result.OssId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ossId))
        {
            throw new ServiceException("文件存储标识无效");
        }

        return new DocumentStoredFile(
            ossId,
            result.FileName ?? originalName,
            contentType,
            length);
    }

    public async Task<DocumentStoredFile?> ReadAsync(long ossId, CancellationToken ct = default)
    {
        var entity = await repository.GetAsync(ossId, ct);
        if (entity is null)
        {
            return null;
        }
        RequirePrivateDocumentObject(entity.FileName);

        var provider = await resolver.ResolvePrivateAsync(entity.Service, ct);
        var result = await provider.GetAsync(entity.FileName, ct);
        if (result.Content is null)
        {
            return null;
        }

        return new DocumentStoredFile(
            ossId,
            entity.OriginalName,
            result.ContentType ?? "application/octet-stream",
            result.Content.LongLength,
            new MemoryStream(result.Content, writable: false));
    }

    public async Task DeleteAsync(long ossId, CancellationToken ct = default)
    {
        var entity = await repository.GetAsync(ossId, ct);
        if (entity is null)
        {
            return;
        }
        RequirePrivateDocumentObject(entity.FileName);

        var provider = await resolver.ResolvePrivateAsync(entity.Service, ct);
        await provider.DeleteAsync(entity.FileName, ct);
        await repository.DeleteAsync([ossId], ct);
        await translationCache.InvalidateAsync(TranslationTypes.OssIdToUrl, [ossId], ct);
    }

    private static void RequirePrivateDocumentObject(string objectKey)
    {
        if (!objectKey.StartsWith(PrivateObjectPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new ServiceException("对象不是文档中心私有文件");
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error,
            Message = "文档文件上传失败后清理 OSS 对象也失败，对象键：{ObjectKey}，ossId：{OssId}")]
        public static partial void CompensationDeleteFailed(ILogger logger, Exception exception, string objectKey,
            long? ossId);
    }
}
