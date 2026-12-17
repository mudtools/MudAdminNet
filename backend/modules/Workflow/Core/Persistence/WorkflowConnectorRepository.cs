using Microsoft.Extensions.Options;

using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>连接器持久化（配置编码唯一）。</summary>
public sealed partial class WorkflowIntegrationRepository
{
    // ---------------- 连接器 ----------------

    public async Task<FlowConnector?> GetConnectorAsync(long id, CancellationToken ct = default)
        => await LiveConnectors(fsql).Where(a => a.Id == id).FirstAsync(ct);

    public async Task<FlowConnector?> GetConnectorByCodeAsync(string code, CancellationToken ct = default)
        => await LiveConnectors(fsql).Where(a => a.Code == code).FirstAsync(ct);

    public async Task<bool> ExistsConnectorCodeAsync(string code, long? excludeId = null,
        CancellationToken ct = default)
    {
        var select = LiveConnectors(fsql).Where(a => a.Code == code);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.Id != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task AddConnectorAsync(FlowConnector entity, CancellationToken ct = default)
    {
        if (entity.CredentialType != WorkflowConnectorCredentialType.None
            || !string.IsNullOrWhiteSpace(entity.CredentialSecret))
        {
            EnsureSecretEncryption();
        }
        await fsql.Delete<FlowConnector>().DisableGlobalFilter()
            .Where(a => a.Code == entity.Code && a.DelFlag == "1")
            .ExecuteAffrowsAsync(ct);
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateConnectorAsync(FlowConnector entity, CancellationToken ct = default)
    {
        if (entity.CredentialType != WorkflowConnectorCredentialType.None
            || !string.IsNullOrWhiteSpace(entity.CredentialSecret))
        {
            EnsureSecretEncryption();
        }
        // 凭据 Secret 标记了字段级 AES，必须经 SetSource/AuditValue 写入。
        var affected = await fsql.Update<FlowConnector>()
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

    public async Task<int> DeleteConnectorsAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? ids.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await fsql.Update<FlowConnector>()
            .Set(a => a.DelFlag, "1")
            .Where(a => idArray.Contains(a.Id) && (a.DelFlag == null || a.DelFlag != "1"))
            .ExecuteAffrowsAsync(ct);
    }
}
