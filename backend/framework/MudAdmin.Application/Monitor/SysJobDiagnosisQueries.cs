using Mediator;

using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Scheduling;

namespace MudAdmin.Application.Monitor;

/// <summary>
/// 单任务失败诊断（AI 工具 A4）：窗口内该任务的执行统计、失败时间线、异常聚类与 misfire 计数。
/// 只陈述客观指标与命中的规则编号，不给出根因断言。
/// </summary>
public sealed record GetJobDiagnosisQuery(string JobName, string? Group, int Hours)
    : IQuery<JobDiagnosisVo>;
