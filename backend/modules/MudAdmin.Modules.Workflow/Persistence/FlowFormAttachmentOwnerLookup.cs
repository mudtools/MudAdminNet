using MudAdmin.Modules.Workflow.Application.Ports;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>
/// 附件归属只读查询：直查 sys_oss（模块不引用 System 聚合）。
/// 断言用 count 标量返回，避开不同数据库对可空映射的差异。
/// </summary>
public sealed class FlowFormAttachmentOwnerLookup(IFreeSql fsql) : IFlowFormAttachmentOwnerLookup
{
    public async Task<IReadOnlyDictionary<long, FlowFormAttachmentOwnership>> GetOwnershipAsync(
        IReadOnlyCollection<long> ossIds, long userId, CancellationToken ct = default)
    {
        var result = new Dictionary<long, FlowFormAttachmentOwnership>();
        foreach (var ossId in ossIds)
        {
            var exists = (await fsql.Ado.QueryAsync<long>(
                "select count(1) from sys_oss where oss_id = @ossId", new { ossId }, ct)).FirstOrDefault() > 0;
            if (!exists)
            {
                result[ossId] = new FlowFormAttachmentOwnership(false, false);
                continue;
            }
            var owned = (await fsql.Ado.QueryAsync<long>(
                "select count(1) from sys_oss where oss_id = @ossId and create_by = @userId",
                new { ossId, userId }, ct)).FirstOrDefault() > 0;
            result[ossId] = new FlowFormAttachmentOwnership(true, owned);
        }
        return result;
    }
}
