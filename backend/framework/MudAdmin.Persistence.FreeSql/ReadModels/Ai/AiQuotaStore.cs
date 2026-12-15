using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Ai;

/// <summary>
/// 额度配置读取实现（sys_ai_quota）：解析器快照与分页列表共用同一查询口径。
/// </summary>
public sealed class AiQuotaStore(IFreeSql fsql) : IAiQuotaStore
{
    public async Task<AiQuotaRecord?> FindAsync(string targetType, long targetId, string modelKey,
        CancellationToken ct = default)
    {
        var entity = await fsql.Select<SysAiQuota>()
            .Where(a => a.TargetType == targetType && a.TargetId == targetId && a.ModelKey == modelKey)
            .FirstAsync(ct);
        return entity is null ? null : ToRecord(entity);
    }

    public async Task<PageResult<AiQuotaRecord>> ListAsync(AiQuotaQueryFilter filter, CancellationToken ct = default)
    {
        var select = fsql.Select<SysAiQuota>()
            .WhereIf(!string.IsNullOrWhiteSpace(filter.TargetType), a => a.TargetType == filter.TargetType)
            .WhereIf(filter.TargetId.HasValue, a => a.TargetId == filter.TargetId.Value)
            .WhereIf(!string.IsNullOrWhiteSpace(filter.Keyword), a =>
                a.ModelKey.Contains(filter.Keyword!) || a.Remark!.Contains(filter.Keyword!));

        var total = await select.CountAsync(ct);
        var entities = await select
            .OrderBy(a => a.TargetType)
            .OrderBy(a => a.TargetId)
            .OrderBy(a => a.Id)
            .Page(Math.Max(1, filter.PageNum), Math.Clamp(filter.PageSize, 1, 200))
            .ToListAsync(ct);

        return PageResult.Build(entities.Select(ToRecord).ToList(), total);
    }

    public async Task<IReadOnlyList<AiQuotaRecord>> ListAllAsync(CancellationToken ct = default)
    {
        var entities = await fsql.Select<SysAiQuota>()
            .OrderBy(a => a.TargetType)
            .OrderBy(a => a.TargetId)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);
        return entities.Select(ToRecord).ToList();
    }

    public async Task<AiQuotaRecord?> GetAsync(long id, CancellationToken ct = default)
    {
        var entity = await fsql.Select<SysAiQuota>().Where(a => a.Id == id).FirstAsync(ct);
        return entity is null ? null : ToRecord(entity);
    }

    private static AiQuotaRecord ToRecord(SysAiQuota entity) => new(
        entity.Id,
        entity.TargetType,
        entity.TargetId,
        entity.ModelKey,
        entity.DailyCallLimit,
        entity.DailyTokenLimit,
        entity.Remark,
        entity.CreateTime,
        entity.UpdateTime);
}
