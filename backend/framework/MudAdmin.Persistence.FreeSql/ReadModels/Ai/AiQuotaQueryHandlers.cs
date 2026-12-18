using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Ai;

/// <summary>额度绑定分页 Handler：读取走 <see cref="IAiQuotaStore"/>，主体名称由目录端口批量回填。</summary>
public sealed class GetAiQuotaPageQueryHandler(IAiQuotaStore store, ISystemDirectory directory)
    : IQueryHandler<GetAiQuotaPageQuery, PageResult<AiQuotaAssignmentVo>>
{
    public async ValueTask<PageResult<AiQuotaAssignmentVo>> Handle(GetAiQuotaPageQuery query,
        CancellationToken cancellationToken)
    {
        var page = await store.ListAsync(query.Query, cancellationToken);
        var rows = await AiQuotaAssignmentMapper.ToVoListAsync(page.Rows, directory, cancellationToken);
        return PageResult.Build(rows, page.Total);
    }
}

/// <summary>额度绑定详情 Handler：主键不存在返回 null（由控制器包装为 R）。</summary>
public sealed class GetAiQuotaQueryHandler(IAiQuotaStore store, ISystemDirectory directory)
    : IQueryHandler<GetAiQuotaQuery, AiQuotaAssignmentVo?>
{
    public async ValueTask<AiQuotaAssignmentVo?> Handle(GetAiQuotaQuery query, CancellationToken cancellationToken)
    {
        var entry = await store.GetAsync(query.Id, cancellationToken);
        if (entry is null)
        {
            return null;
        }

        var rows = await AiQuotaAssignmentMapper.ToVoListAsync([entry], directory, cancellationToken);
        return rows.Count == 0 ? null : rows[0];
    }
}
