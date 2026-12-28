using System.Globalization;

using Mediator;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.Ai.Automation;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.Monitor;

/// <summary>领域实体 → 视图对象（JobId 对外字符串，避免超 JS 安全整数丢精度；供应用层与读模型共用）</summary>
public static class SysJobVoMapper
{
    public static CustomJobVo ToVo(SysJob entity) => new(
        entity.JobId.ToString(CultureInfo.InvariantCulture),
        entity.JobKey,
        entity.JobName,
        entity.ExecutorName,
        entity.JobGroup,
        entity.Description,
        entity.TriggerType,
        entity.CronExpression,
        entity.IntervalSeconds,
        entity.JobParams,
        entity.MaxRetryTimes,
        entity.RetryInterval,
        entity.Paused,
        entity.CreateTime,
        entity.UpdateTime);
}
