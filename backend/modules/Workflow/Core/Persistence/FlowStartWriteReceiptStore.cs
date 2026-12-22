using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>发起回执 FreeSql 仓储；唯一键竞争由数据库拒绝，由应用协调器转换稳定错误。</summary>
public sealed class FlowStartWriteReceiptStore(IFreeSql fsql, TimeProvider timeProvider) : IFlowStartWriteReceiptStore
{
    public async Task<FlowStartWriteReceipt?> GetAsync(long userId, string idempotencyKey, CancellationToken ct = default)
        => await fsql.Select<FlowStartWriteReceipt>()
            .Where(item => item.UserId == userId && item.IdempotencyKey == idempotencyKey)
            .FirstAsync(ct);

    public async Task AddAsync(FlowStartWriteReceipt receipt, CancellationToken ct = default)
    {
        receipt.CreateTime = timeProvider.GetUtcNow().UtcDateTime;
        receipt.UpdateTime = receipt.CreateTime;
        await fsql.Insert(receipt).ExecuteAffrowsAsync(ct);
    }

    public async Task CompleteAsync(long receiptId, string resultType, string resultJson,
        CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowStartWriteReceipt>()
            .Set(item => item.Status, FlowStartWriteReceiptStatus.Completed)
            .Set(item => item.ResultType, resultType)
            .Set(item => item.ResultJson, resultJson)
            .Set(item => item.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(item => item.Id == receiptId && item.Status == FlowStartWriteReceiptStatus.Pending)
            .ExecuteAffrowsAsync(ct);
        if (affected != 1)
        {
            throw new ConcurrencyConflictException("发起回执状态冲突，请刷新后重试");
        }
    }
}
