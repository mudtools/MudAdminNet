using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>版本 ZIP 下载地址读模型（presigned URL；本地存储回直链）。</summary>
public sealed class GetSysAiSkillDownloadUrlQueryHandler(
    ISysAiSkillRepository skillRepository,
    ISysAiSkillVersionRepository versionRepository,
    ISysOssRepository ossRepository,
    IOssProviderResolver ossResolver)
    : IQueryHandler<GetAiSkillDownloadUrlQuery, string>
{
    private const int DefaultExpireSeconds = 3600;
    private const int MaxExpireSeconds = 7 * 24 * 3600;

    public async ValueTask<string> Handle(GetAiSkillDownloadUrlQuery query, CancellationToken cancellationToken)
    {
        var version = await versionRepository.GetAsync(query.VersionId, cancellationToken)
                      ?? throw new ServiceException("技能版本不存在或已删除");
        _ = await skillRepository.GetAsync(version.SkillId, cancellationToken)
            ?? throw new ServiceException("技能不存在或已删除");
        var oss = await ossRepository.GetAsync(version.ZipOssId, cancellationToken)
                  ?? throw new ServiceException("技能源文件不存在或已被回收");
        var seconds = query.ExpireSeconds is > 0
            ? Math.Min(query.ExpireSeconds.Value, MaxExpireSeconds)
            : DefaultExpireSeconds;
        var provider = await ossResolver.ResolveAsync(oss.Service, cancellationToken);
        return await provider.GetPresignedUrlAsync(oss.FileName, TimeSpan.FromSeconds(seconds), cancellationToken);
    }
}

/// <summary>单个文本资源内容预览读模型。</summary>
public sealed class GetSysAiSkillResourceContentQueryHandler(
    ISysAiSkillVersionRepository versionRepository,
    ISysOssRepository ossRepository,
    IOssProviderResolver ossResolver,
    IOptionsMonitor<AiOptions> aiOptions)
    : IQueryHandler<GetAiSkillResourceContentQuery, AiSkillResourceContentVo>
{
    public async ValueTask<AiSkillResourceContentVo> Handle(GetAiSkillResourceContentQuery query,
        CancellationToken cancellationToken)
    {
        var version = await versionRepository.GetAsync(query.VersionId, cancellationToken)
                      ?? throw new ServiceException("技能版本不存在或已删除");
        var oss = await ossRepository.GetAsync(version.ZipOssId, cancellationToken)
                  ?? throw new ServiceException("技能源文件不存在或已被回收");
        var provider = await ossResolver.ResolveAsync(oss.Service, cancellationToken);
        var result = await provider.GetAsync(oss.FileName, cancellationToken);
        if (result.Content is null)
        {
            throw new ServiceException("读取技能源文件失败，请稍后重试");
        }
        var resource = AiSkillZipValidator.ReadTextResource(result.Content, query.Path,
            aiOptions.CurrentValue.Skill);
        return new AiSkillResourceContentVo(resource.Path, resource.Bytes, resource.Content);
    }
}
