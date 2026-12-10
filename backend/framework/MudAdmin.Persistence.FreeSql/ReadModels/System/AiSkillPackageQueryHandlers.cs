using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>技能包列表读模型（管理端）。</summary>
public sealed class GetSysAiSkillPackageListQueryHandler(ISysAiSkillPackageRepository repository)
    : IQueryHandler<GetAiSkillPackageListQuery, IReadOnlyList<AiSkillPackageVo>>
{
    public async ValueTask<IReadOnlyList<AiSkillPackageVo>> Handle(GetAiSkillPackageListQuery query,
        CancellationToken cancellationToken)
        => (await repository.ListAsync(query.Name, query.Status, query.BeginTime, query.EndTime,
            cancellationToken)).Select(AiSkillPackageReadMapper.ToVo).ToArray();
}

/// <summary>技能包详情读模型（含资源清单路径，供注入内容组装与前端展示）。</summary>
public sealed class GetSysAiSkillPackageQueryHandler(ISysAiSkillPackageRepository repository)
    : IQueryHandler<GetAiSkillPackageQuery, AiSkillPackageVo?>
{
    public async ValueTask<AiSkillPackageVo?> Handle(GetAiSkillPackageQuery query,
        CancellationToken cancellationToken)
    {
        var entity = await repository.GetAsync(query.Id, cancellationToken);
        return entity is null ? null : AiSkillPackageReadMapper.ToVo(entity);
    }
}

internal static class AiSkillPackageReadMapper
{
    public static AiSkillPackageVo ToVo(SysAiSkillPackage entity)
        => new(entity.Id, entity.Name, entity.Version, entity.Description, entity.Status,
            entity.GetResources().Select(resource => resource.Path).ToArray(),
            entity.CreateTime ?? DateTime.MinValue, entity.UpdateTime);
}
