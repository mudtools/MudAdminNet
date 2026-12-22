using System.Globalization;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Application.System;

/// <summary>知识文件上传复用 SysOssUploader，权限与存储语义不另起一套</summary>
public sealed class KnowledgeFileWriter(
    IOssProviderResolver resolver,
    ISysOssRepository repository,
    ICurrentUser currentUser,
    IOptions<OssOptions> options,
    IOptions<AiRagOptions> ragOptions,
    TimeProvider timeProvider) : IKnowledgeFileWriter
{
    public async Task<AiStoredFileRef> WriteAsync(string originalName, string? contentType, long length,
        Stream content, string? objectKeyPrefix = null, CancellationToken ct = default)
    {
        // 知识库单文件上限独立于通用 OSS（FR-A.6）：显式放宽本次调用的限额校验。
        var knowledgeLimit = ragOptions.Value.MaxDocumentBytes;
        var result = await SysOssUploader.UploadAsync(resolver, repository, currentUser, timeProvider,
            options.Value, content, length, originalName, contentType, ct,
            objectKeyPrefix: objectKeyPrefix,
            maxFileSizeOverride: knowledgeLimit > 0 ? knowledgeLimit : null);
        return new AiStoredFileRef(long.Parse(result.OssId!, CultureInfo.InvariantCulture),
            result.FileName ?? originalName, contentType, length);
    }
}
