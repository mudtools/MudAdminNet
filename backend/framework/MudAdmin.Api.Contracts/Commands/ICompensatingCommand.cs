namespace MudAdmin.Api.Contracts.Commands;

/// <summary>事务失败补偿标记：管道在 Handler 或 Commit 失败时调用，用于清理已写入的外部副作用。</summary>
public interface ICompensatingCommand
{
    Task CompensateAsync(CancellationToken ct = default);
}
