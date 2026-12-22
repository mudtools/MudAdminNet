using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>发起回执端口；读写必须加入命令的同一事务。</summary>
public interface IFlowStartWriteReceiptStore
{
    Task<FlowStartWriteReceipt?> GetAsync(long userId, string idempotencyKey, CancellationToken ct = default);

    Task AddAsync(FlowStartWriteReceipt receipt, CancellationToken ct = default);

    Task CompleteAsync(long receiptId, string resultType, string resultJson, CancellationToken ct = default);
}
