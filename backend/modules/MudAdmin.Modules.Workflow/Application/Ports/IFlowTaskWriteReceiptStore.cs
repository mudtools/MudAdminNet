using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>办理回执端口；读写必须加入命令的同一事务。</summary>
public interface IFlowTaskWriteReceiptStore
{
    Task<FlowTaskWriteReceipt?> GetAsync(long userId, string idempotencyKey, CancellationToken ct = default);

    Task AddAsync(FlowTaskWriteReceipt receipt, CancellationToken ct = default);

    Task CompleteAsync(long receiptId, string resultType, string resultJson, CancellationToken ct = default);
}