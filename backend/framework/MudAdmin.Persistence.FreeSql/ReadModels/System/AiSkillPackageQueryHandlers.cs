using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 技能包列表读模型（管理端，真分页）：按名称聚合，每行展示该技能的最新版本；
/// 状态 / 时间过滤作用于聚合后的最新版本，避免“历史版本状态”污染列表口径。
/// </summary>
public sealed class GetSysAiSkillPackageListQueryHandler(ISysAiSkillPackageRepository repository)
    : IQueryHandler<GetAiSkillPackageListQuery, PageResult<AiSkillPackageVo>>
{
    public async ValueTask<PageResult<AiSkillPackageVo>> Handle(GetAiSkillPackageListQuery query,
        CancellationToken cancellationToken)
    {
        var rows = await repository.ListAsync(cancellationToken);
        var versionCounts = rows.GroupBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);

        var latest = rows
            .GroupBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(row => row.Version).First())
            .Where(row => Matches(query, row))
            .OrderBy(row => row.Name, StringComparer.Ordinal)
            .ToList();

        var request = PageRequest.Of(query.Page);
        var paged = latest.Skip((request.PageNum - 1) * request.PageSize).Take(request.PageSize).ToList();
        return PageResult.Build(
            paged.Select(row => AiSkillPackageReadMapper.ToListVo(row, versionCounts[row.Name])).ToList(),
            latest.Count);
    }

    private static bool Matches(GetAiSkillPackageListQuery query, SysAiSkillPackage row)
    {
        if (!string.IsNullOrWhiteSpace(query.Name)
            && !row.Name.Contains(query.Name.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (!string.IsNullOrWhiteSpace(query.Status) && query.Status != "-1"
            && !string.Equals(row.Status, query.Status.Trim(), StringComparison.Ordinal))
        {
            return false;
        }
        var createTime = row.CreateTime ?? DateTime.MinValue;
        if (query.BeginTime is { } begin && createTime < begin)
        {
            return false;
        }
        if (query.EndTime is { } end && createTime >= end)
        {
            return false;
        }
        return true;
    }
}

/// <summary>技能包详情读模型（含冻结正文与资源摘要）。</summary>
public sealed class GetSysAiSkillPackageQueryHandler(ISysAiSkillPackageRepository repository)
    : IQueryHandler<GetAiSkillPackageQuery, AiSkillPackageVo?>
{
    public async ValueTask<AiSkillPackageVo?> Handle(GetAiSkillPackageQuery query,
        CancellationToken cancellationToken)
    {
        var entity = await repository.GetAsync(query.Id, cancellationToken);
        return entity is null ? null : AiSkillPackageReadMapper.ToDetailVo(entity);
    }
}

/// <summary>版本历史读模型（同一技能名下的全部未删除版本行，版本降序）。</summary>
public sealed class GetSysAiSkillPackageVersionsQueryHandler(ISysAiSkillPackageRepository repository)
    : IQueryHandler<GetAiSkillPackageVersionsQuery, IReadOnlyList<AiSkillVersionVo>>
{
    public async ValueTask<IReadOnlyList<AiSkillVersionVo>> Handle(GetAiSkillPackageVersionsQuery query,
        CancellationToken cancellationToken)
    {
        var current = await repository.GetAsync(query.Id, cancellationToken)
                      ?? throw new ServiceException("技能包不存在");
        var versions = await repository.ListVersionsByNameAsync(current.Name, includeDeleted: false,
            cancellationToken);
        var latestId = versions[0].Id;
        return versions.Select(version => new AiSkillVersionVo(version.Id, version.Version, version.Status,
            version.ZipSizeBytes, version.ZipSha256, version.Remark, version.CreateTime ?? DateTime.MinValue,
            version.Id == latestId)).ToArray();
    }
}

/// <summary>
/// 引用影响面读模型（哪些智能体的哪些版本绑定；被引用即不允许停 / 删）。
/// 按<b>整包</b>口径：传入任一版本行 id → 解析技能名 → 汇总该名下所有未删除版本的引用，
/// 与整包停用/删除的拒绝判定保持一致（避免"只看到最新版本引用"的漏判）。
/// </summary>
public sealed class GetSysAiSkillPackageReferencesQueryHandler(
    ISysAiSkillPackageRepository repository, IAiAgentSkillStore skillStore)
    : IQueryHandler<GetAiSkillPackageReferencesQuery, IReadOnlyList<AiSkillReferenceVo>>
{
    public async ValueTask<IReadOnlyList<AiSkillReferenceVo>> Handle(GetAiSkillPackageReferencesQuery query,
        CancellationToken cancellationToken)
    {
        var current = await repository.GetAsync(query.Id, cancellationToken)
                      ?? throw new ServiceException("技能包不存在");
        var versions = await repository.ListVersionsByNameAsync(current.Name, includeDeleted: false,
            cancellationToken);
        var versionIds = versions.Select(version => version.Id).ToArray();
        return (await skillStore.ListReferencesBySkillIdsAsync(versionIds, cancellationToken))
            .Select(reference => new AiSkillReferenceVo(reference.AgentId, reference.AgentName,
                reference.VersionNo, reference.Status))
            .ToArray();
    }
}

/// <summary>
/// 原 ZIP 下载地址读模型：按版本行的 <c>zip_oss_id</c> 取 OSS 记录所属服务商，生成 presigned URL；
/// 本地存储无签名语义，回直链。读侧含存储解析但不含写操作，与 <c>GetSysOssPresignedUrlQueryHandler</c> 同构。
/// </summary>
public sealed class GetSysAiSkillPackageDownloadUrlQueryHandler(
    ISysAiSkillPackageRepository packageRepository, ISysOssRepository ossRepository,
    IOssProviderResolver ossResolver)
    : IQueryHandler<GetAiSkillPackageDownloadUrlQuery, string>
{
    private const int DefaultExpireSeconds = 3600;
    private const int MaxExpireSeconds = 7 * 24 * 3600;

    public async ValueTask<string> Handle(GetAiSkillPackageDownloadUrlQuery query,
        CancellationToken cancellationToken)
    {
        var entity = await packageRepository.GetAsync(query.Id, cancellationToken)
                      ?? throw new ServiceException("技能包不存在");
        if (entity.DelFlag == "1")
        {
            throw new ServiceException("技能包已删除，源文件待回收或已清理");
        }

        var oss = await ossRepository.GetAsync(entity.ZipOssId, cancellationToken)
                  ?? throw new ServiceException("技能包源文件不存在或已被回收");

        var seconds = query.ExpireSeconds is > 0
            ? Math.Min(query.ExpireSeconds.Value, MaxExpireSeconds)
            : DefaultExpireSeconds;
        var provider = await ossResolver.ResolveAsync(oss.Service, cancellationToken);
        return await provider.GetPresignedUrlAsync(oss.FileName, TimeSpan.FromSeconds(seconds), cancellationToken);
    }
}

internal static class AiSkillPackageReadMapper
{
    public static AiSkillPackageVo ToListVo(SysAiSkillPackage entity, int versionCount)
        => new(entity.Id, entity.Name, entity.Version, entity.Description, entity.Status,
            entity.GetResources().Select(resource => resource.Path).ToArray(),
            entity.CreateTime ?? DateTime.MinValue, entity.UpdateTime,
            entity.ZipSha256, entity.ZipSizeBytes, versionCount);

    public static AiSkillPackageVo ToDetailVo(SysAiSkillPackage entity)
        => new(entity.Id, entity.Name, entity.Version, entity.Description, entity.Status,
            entity.GetResources().Select(resource => resource.Path).ToArray(),
            entity.CreateTime ?? DateTime.MinValue, entity.UpdateTime,
            entity.ZipSha256, entity.ZipSizeBytes, VersionCount: 1,
            Remark: entity.Remark, Content: entity.SkillMd,
            ResourceDetails: entity.GetResources()
                .Select(resource => new AiSkillResourceSummary(resource.Path, resource.Bytes, resource.Summary))
                .ToArray());
}
