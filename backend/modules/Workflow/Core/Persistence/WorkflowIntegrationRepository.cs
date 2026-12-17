using Microsoft.Extensions.Options;

using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>
/// 集成子系统仓储实现（触发器 / 执行记录 / 连接器）。
/// 事务随工作单元传递；并发收敛点：配置编码唯一（存活行）、执行记录幂等键唯一、定时下次触发时间 CAS。
/// </summary>
public sealed partial class WorkflowIntegrationRepository(
    IFreeSql fsql,
    IOptions<EncryptionOptions> encryptionOptions) : IWorkflowIntegrationRepository
{
    private const int MaxCleanupBatchSize = 500;

    private readonly EncryptionOptions _encryption = encryptionOptions.Value;
    private static ISelect<FlowTrigger> LiveTriggers(IFreeSql fsql)
        => fsql.Select<FlowTrigger>().Where(a => a.DelFlag == null || a.DelFlag != "1");

    private static ISelect<FlowConnector> LiveConnectors(IFreeSql fsql)
        => fsql.Select<FlowConnector>().Where(a => a.DelFlag == null || a.DelFlag != "1");

    // ---------------- 触发器 ----------------

    public async Task<FlowTrigger?> GetTriggerAsync(long id, CancellationToken ct = default)
        => await LiveTriggers(fsql).Where(a => a.Id == id).FirstAsync(ct);

    public async Task<FlowTrigger?> GetTriggerByCodeAsync(string code, CancellationToken ct = default)
        => await LiveTriggers(fsql).Where(a => a.Code == code).FirstAsync(ct);

    public async Task<bool> ExistsTriggerCodeAsync(string code, long? excludeId = null,
        CancellationToken ct = default)
    {
        var select = LiveTriggers(fsql).Where(a => a.Code == code);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.Id != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task<IReadOnlyList<FlowTrigger>> ListEnabledEventTriggersAsync(string eventName,
        CancellationToken ct = default)
        => await LiveTriggers(fsql)
            .Where(a => a.SourceType == WorkflowTriggerSourceType.Event
                        && a.Enabled == 1
                        && (a.EventKey == null || a.EventKey == "" || a.EventKey == "*" || a.EventKey == eventName))
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<FlowTrigger>> ListDueTimerTriggersAsync(DateTime nowUtc, int limit,
        CancellationToken ct = default)
        => await LiveTriggers(fsql)
            .Where(a => a.SourceType == WorkflowTriggerSourceType.Timer
                        && a.Enabled == 1
                        && (a.NextFireAt == null || a.NextFireAt <= nowUtc))
            .OrderBy(a => a.Id)
            .Limit(Math.Max(1, limit))
            .ToListAsync(ct);

    public async Task<bool> AdvanceTimerAsync(long id, DateTime? expectedNextFireAt, DateTime nextFireAt,
        CancellationToken ct = default)
    {
        var update = fsql.Update<FlowTrigger>()
            .Set(a => a.NextFireAt, nextFireAt)
            .Set(a => a.UpdateTime, DateTime.UtcNow)
            .Where(a => a.Id == id
                        && a.SourceType == WorkflowTriggerSourceType.Timer
                        && a.Enabled == 1
                        && (a.DelFlag == null || a.DelFlag != "1"));
        update = expectedNextFireAt.HasValue
            ? update.Where(a => a.NextFireAt == expectedNextFireAt.Value)
            : update.Where(a => a.NextFireAt == null);
        return await update.ExecuteAffrowsAsync(ct) == 1;
    }

    public async Task AddTriggerAsync(FlowTrigger entity, CancellationToken ct = default)
    {
        if (entity.SourceType == WorkflowTriggerSourceType.Webhook)
        {
            EnsureSecretEncryption();
        }
        await PurgeDeletedTriggerAsync(entity.Code, ct);
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateTriggerAsync(FlowTrigger entity, CancellationToken ct = default)
    {
        if (entity.SourceType == WorkflowTriggerSourceType.Webhook)
        {
            EnsureSecretEncryption();
        }
        // SetSource 才会经过 AuditValue → [EncryptField]；逐列 Set 会把密钥明文写回。
        var affected = await fsql.Update<FlowTrigger>()
            .SetSource(entity)
            .Where(a => a.Id == entity.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<int> DeleteTriggersAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? ids.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await fsql.Update<FlowTrigger>()
            .Set(a => a.DelFlag, "1")
            .Where(a => idArray.Contains(a.Id) && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
    }

    private void EnsureSecretEncryption()
    {
        if (!_encryption.Enabled)
        {
            throw new DomainException("保存 Webhook/连接器密钥前必须开启 Encryption:Enabled");
        }
        if (!_encryption.HasValidAesPassword)
        {
            throw new DomainException("保存 Webhook/连接器密钥前必须配置 UTF-8 长度为 16/24/32 的 Encryption:Password");
        }
    }

    private async Task<int> PurgeDeletedTriggerAsync(string code, CancellationToken ct)
        => await fsql.Delete<FlowTrigger>().DisableGlobalFilter()
            .Where(a => a.Code == code && a.DelFlag == "1")
            .ExecuteAffrowsAsync(ct);


    /// <summary>
    /// 触发器记录/投递行的创建与更新时间不变量。
    /// <see cref="FlowTriggerRecord"/> / <see cref="FlowTriggerDelivery"/> 继承 <c>EntityBase</c>（无审计列，不走
    /// <c>AuditAop</c>），时间必须由调用方按 <c>TimeProvider</c> 显式写入；此处兜住漏填，避免落库 0001-01-01。
    /// </summary>
    private static void EnsureTimestamps(DateTime createTime, DateTime updateTime)
    {
        if (createTime == default || updateTime == default)
        {
            throw new DomainException("流程触发器记录缺少创建/更新时间");
        }
    }
}
