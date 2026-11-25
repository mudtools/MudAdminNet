using FreeSql;

using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 单据编号规则仓储实现。规则为全平台共享字典，不叠加数据权限；
/// 逻辑删除改 del_flag，更新按 Version 乐观锁 CAS。
/// </summary>
public sealed class SysBillRuleRepository(IFreeSql fsql, TimeProvider timeProvider) : ISysBillRuleRepository
{
    public async Task<SysBillRule?> GetAsync(long id, CancellationToken ct = default)
        => await fsql.Select<SysBillRule>().Where(a => a.Id == id).FirstAsync(ct);

    public async Task<IReadOnlyList<SysBillRule>> GetByIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? ids.ToArray();
        if (idArray.Length == 0)
        {
            return [];
        }
        return await fsql.Select<SysBillRule>().Where(a => idArray.Contains(a.Id)).ToListAsync(ct);
    }

    public async Task<SysBillRule?> GetByCodeAsync(string ruleCode, CancellationToken ct = default)
        => await fsql.Select<SysBillRule>().Where(a => a.RuleCode == ruleCode).FirstAsync(ct);

    public async Task<bool> ExistsByCodeAsync(string ruleCode, long? excludeId = null,
        CancellationToken ct = default)
    {
        var select = fsql.Select<SysBillRule>().Where(a => a.RuleCode == ruleCode);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.Id != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task<int> PurgeDeletedAsync(string ruleCode, CancellationToken ct = default)
        => await fsql.Delete<SysBillRule>().DisableGlobalFilter()
            .Where(a => a.RuleCode == ruleCode && a.DelFlag == "1")
            .ExecuteAffrowsAsync(ct);

    /// <summary>
    /// 在线表单把规则编码写在 form_content JSON 内，五方言下直接解析 JSON 不统一，
    /// 因此按已发布表单内容做子串匹配；表不存在（未安装工作流模块）视为无引用。
    /// </summary>
    public async Task<bool> IsReferencedByPublishedFormAsync(string ruleCode, CancellationToken ct = default)
    {
        if (!await FlowFormTableExistsAsync(ct))
        {
            return false;
        }

        var pattern = "%" + ruleCode.Replace("'", "''", StringComparison.Ordinal) + "%";
        var sql = fsql.Ado.DataType == DataType.Oracle
            ? $"SELECT COUNT(1) FROM \"flow_form\" WHERE \"is_publish\" = 1 AND \"form_content\" LIKE '{pattern}'"
            : $"SELECT COUNT(1) FROM flow_form WHERE is_publish = 1 AND form_content LIKE '{pattern}'";
        var count = await fsql.Ado.ExecuteScalarAsync(sql, cancellationToken: ct);
        return Convert.ToInt64(count, System.Globalization.CultureInfo.InvariantCulture) > 0;
    }

    public async Task AddAsync(SysBillRule entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(SysBillRule entity, CancellationToken ct = default)
    {
        var currentVersion = entity.Version ?? 1;
        var nextVersion = currentVersion + 1;
        var affected = await fsql.Update<SysBillRule>()
            .Set(a => a.RuleName, entity.RuleName)
            .Set(a => a.Category, entity.Category)
            .Set(a => a.SegmentsJson, entity.SegmentsJson)
            .Set(a => a.UniqueFlag, entity.UniqueFlag)
            .Set(a => a.TimeZone, entity.TimeZone)
            .Set(a => a.Status, entity.Status)
            .Set(a => a.Sort, entity.Sort)
            .Set(a => a.Remark, entity.Remark)
            .Set(a => a.Version, nextVersion)
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.Id == entity.Id && a.Version == currentVersion)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        entity.Version = nextVersion;
        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? ids.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }
        return await fsql.Update<SysBillRule>()
            .Set(a => a.DelFlag, "1")
            .Where(a => idArray.Contains(a.Id))
            .ExecuteAffrowsAsync(ct);
    }

    private async Task<bool> FlowFormTableExistsAsync(CancellationToken ct)
    {
        var sql = fsql.Ado.DataType switch
        {
            DataType.Sqlite => "SELECT COUNT(1) FROM sqlite_master WHERE type = 'table' AND name = 'flow_form'",
            DataType.MySql => "SELECT COUNT(1) FROM information_schema.tables WHERE table_schema = DATABASE() AND table_name = 'flow_form'",
            DataType.PostgreSQL => "SELECT COUNT(1) FROM pg_tables WHERE schemaname = current_schema() AND tablename = 'flow_form'",
            DataType.SqlServer => "SELECT COUNT(1) FROM sys.tables WHERE name = 'flow_form'",
            DataType.Oracle => "SELECT COUNT(1) FROM user_tables WHERE table_name = 'FLOW_FORM'",
            _ => null
        };
        if (sql is null)
        {
            return false;
        }
        var count = await fsql.Ado.ExecuteScalarAsync(sql, cancellationToken: ct);
        return Convert.ToInt64(count, System.Globalization.CultureInfo.InvariantCulture) > 0;
    }
}
