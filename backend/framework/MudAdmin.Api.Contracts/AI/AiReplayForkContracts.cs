using System.Text.Json;

namespace MudAdmin.Api.Contracts.AI;

/// <summary>检查点列表摘要：绝不携带 StateJson 或完整画布正文。</summary>
public sealed record AiCheckpointSummaryVo(
    long CheckpointId,
    long RunId,
    string? NodeId,
    int Cursor,
    DateTime? CreateTime,
    int UsedNodes,
    string? Status = null);

/// <summary>节点输出覆盖项：仅允许覆盖检查点已完成/已有输出的节点。</summary>
public sealed record AiReplayNodeOutputOverride(string? Content);

/// <summary>从检查点分叉新运行入参。</summary>
public sealed record AiReplayForkRequest(
    long RunId,
    long CheckpointId,
    IReadOnlyDictionary<string, JsonElement>? Variables = null,
    IReadOnlyDictionary<string, AiReplayNodeOutputOverride>? NodeOutputs = null,
    string? RunKey = null);

/// <summary>分叉新运行标识（后台独立作用域推进）。</summary>
public sealed record AiReplayForkResult(long NewRunId, string NewRunKey);
