namespace MudAdmin.Modules.AiOrchestration.Dtos;

/// <summary>
/// 由单条生产轨迹创建评测集的入参（管理端）：<paramref name="Label"/> 为评测集名称，
/// <paramref name="Expectation"/> 为空时以该 run 实际终答为期望基线，给定时固化人工期望。
/// </summary>
public sealed record AiEvalFromRunRequest(long RunId, string Label, string? Expectation = null);
