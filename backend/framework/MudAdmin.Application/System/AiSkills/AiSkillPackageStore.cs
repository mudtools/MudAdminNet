using System.Globalization;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Application.System;

/// <summary>技能 ZIP 包上传入参（字节与原始文件名）。</summary>
public sealed record AiSkillPackageUpload(byte[] ZipBytes, string OriginalName);

/// <summary>技能 ZIP 对象存储读写：上传登记补偿删除，读取还原源 ZIP 字节。</summary>
public sealed partial class AiSkillPackageStore(
    IOssProviderResolver ossResolver,
    ISysOssRepository ossRepository,
    ICurrentUser currentUser,
    IOptions<OssOptions> ossOptions,
    TimeProvider timeProvider,
    ILogger<AiSkillPackageStore> logger) : IAiSkillPackageReader
{
    public async Task<byte[]> ReadZipAsync(long zipOssId, CancellationToken ct)
    {
        var oss = await ossRepository.GetAsync(zipOssId, ct)
                  ?? throw new ServiceException("技能源文件不存在或已被回收");
        var provider = await ossResolver.ResolveAsync(oss.Service, ct);
        var result = await provider.GetAsync(oss.FileName, ct);
        if (result.Content is null)
        {
            throw new ServiceException("读取技能源文件失败，请稍后重试");
        }
        return result.Content;
    }

    public async Task<long> UploadAsync(AiSkillPackageUpload upload, Action<Func<Task>> setCompensation,
        CancellationToken ct)
    {
        using var stream = new MemoryStream(upload.ZipBytes, writable: false);
        var uploaded = await SysOssUploader.UploadAsync(ossResolver, ossRepository, currentUser, timeProvider,
            ossOptions.Value, stream, upload.ZipBytes.LongLength, upload.OriginalName, "application/zip", ct,
            objectKeyPrefix: "ai-skill", onCompensationFailure: (ex, _, _) => Log.CompensationFailed(logger, ex));
        setCompensation(async () =>
        {
            try
            {
                var provider = await ossResolver.ResolveAsync(uploaded.Service, CancellationToken.None);
                await provider.DeleteAsync(uploaded.ObjectKey!, CancellationToken.None);
            }
            catch (Exception ex)
            {
                Log.CompensationFailed(logger, ex);
            }
        });
        var ossIdText = uploaded.OssId ?? throw new ServiceException("OSS 对象 ID 缺失");
        return long.Parse(ossIdText, CultureInfo.InvariantCulture);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "技能上传的 OSS 对象补偿删除失败，可能残留无主文件")]
        internal static partial void CompensationFailed(ILogger logger, Exception exception);
    }
}
