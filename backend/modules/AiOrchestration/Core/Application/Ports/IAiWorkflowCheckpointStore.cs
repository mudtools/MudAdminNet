using MudAdmin.Modules.AiOrchestration.Domain;

namespace MudAdmin.Modules.AiOrchestration.Application.Ports;

/// <summary>
/// 图执行检查点端口（FR-B.1/B.7）：追加只读；恢复时按游标取最近一条，
/// 并以 <c>dsl_hash</c>/<c>workflow_schema_version</c>/<c>compiler_version</c> 三元组拒绝旧图续跑。
/// </summary>
public interface IAiWorkflowCheckpointStore
{
    /// <summary>追加检查点：主键由 <c>IIdGenerator</c> 预生成，返回检查点 ID。</summary>
    Task<long> AppendAsync(SysAiWorkflowCheckpoint checkpoint, CancellationToken ct = default);

    /// <summary>读取指定运行的最近检查点（游标最大；游标相同按 Id 最大）；不存在返回 null。</summary>
    Task<SysAiWorkflowCheckpoint?> GetLatestAsync(long runId, CancellationToken ct = default);

    /// <summary>按运行读取全部检查点（游标升序），供时间线与回放定位。</summary>
    Task<IReadOnlyList<SysAiWorkflowCheckpoint>> ListByRunAsync(long runId, CancellationToken ct = default);
}
