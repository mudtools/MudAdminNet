using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>办理回执 FreeSql 仓储；唯一键竞争由数据库拒绝，由应用协调器转换稳定错误。</summary>
public sealed class FlowTaskWriteReceiptStore(IFreeSql fsql, TimeProvider timeProvider) : IFlowTaskWriteReceiptStore
{
    public async Task<FlowTaskWriteReceipt?> GetAsync(long userId, string idempotencyKey, CancellationToken ct = default)
        => await fsql.Select<FlowTaskWriteReceipt>()
            .Where(item => item.UserId == userId && item.IdempotencyKey == idempotencyKey)
            .FirstAsync(ct);

    public async Task AddAsync(FlowTaskWriteReceipt receipt, CancellationToken ct = default)
    {
        receipt.CreateTime = timeProvider.GetUtcNow().UtcDateTime;
        receipt.UpdateTime = receipt.CreateTime;
        await fsql.Insert(receipt).ExecuteAffrowsAsync(ct);
    }

    public async Task CompleteAsync(long receiptId, string resultType, string resultJson,
        CancellationToken ct = default)
    {
        var affected = await fsql.Update<FlowTaskWriteReceipt>()
            .Set(item => item.Status, FlowTaskWriteReceiptStatus.Completed)
            .Set(item => item.ResultType, resultType)
            .Set(item => item.ResultJson, resultJson)
            .Set(item => item.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(item => item.Id == receiptId && item.Status == FlowTaskWriteReceiptStatus.Pending)
            .ExecuteAffrowsAsync(ct);
        if (affected != 1)
        {
            throw new ConcurrencyConflictException("办理回执状态冲突，请刷新后重试");
        }
    }
}