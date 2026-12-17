using System.Globalization;

using Mediator;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.Monitor;

/// <summary>新建自定义定时任务</summary>
public sealed record AddSysJobCommand(CustomJobBo Body) : ICommand<CustomJobVo>, ITransactionalCommand;

/// <summary>修改自定义定时任务（执行器不可变）</summary>
public sealed record UpdateSysJobCommand(CustomJobBo Body) : ICommand<CustomJobVo>, ITransactionalCommand;

/// <summary>删除自定义定时任务（硬删除定义，历史日志保留）</summary>
public sealed record DeleteSysJobCommand(long JobId) : ICommand<bool>, ITransactionalCommand;

/// <summary>暂停自定义定时任务（更新定义 paused，执行端收敛）</summary>
public sealed record PauseSysJobCommand(long JobId) : ICommand<bool>, ITransactionalCommand;

/// <summary>恢复自定义定时任务（更新定义 paused，执行端收敛）</summary>
public sealed record ResumeSysJobCommand(long JobId) : ICommand<bool>, ITransactionalCommand;

/// <summary>
/// 新增自定义任务：执行器必须存在且已开放（CustomSchedulable），参数必填由执行器元数据决定，
/// Cron 语法经端口校验；名称全局唯一。定义落库后由执行端下一同步周期物化。
/// </summary>
public sealed class AddSysJobCommandHandler(
    ISysJobRepository repository,
    IJobExecutorRegistry executorRegistry,
    ICronScheduleValidator cronValidator,
    IIdGenerator idGenerator) : ICommandHandler<AddSysJobCommand, CustomJobVo>
{
    public async ValueTask<CustomJobVo> Handle(AddSysJobCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var descriptor = SysJobCommandRules.ResolveOpenExecutor(executorRegistry, body.ExecutorName);
        SysJobCommandRules.ValidateTrigger(body, cronValidator);
        SysJobCommandRules.ValidateRequiredParams(descriptor, body.JobParams);
        SysJobCommandRules.ValidateParameterSchema(descriptor, body.JobParams);

        var normalizedName = (body.JobName ?? string.Empty).Trim();
        if (await repository.ExistsByNameAsync(normalizedName, null, cancellationToken))
        {
            throw new DomainException($"任务名称已存在：{normalizedName}");
        }

        var entity = SysJob.Create(idGenerator.NextId(), normalizedName, descriptor.Name,
            CustomJobTriggerTypes.Normalize(body.TriggerType), body.CronExpression, body.IntervalSeconds,
            body.JobParams, body.MaxRetryTimes, body.RetryInterval, body.Description, body.Paused);
        await repository.AddAsync(entity, cancellationToken);
        return SysJobVoMapper.ToVo(entity);
    }
}

/// <summary>修改自定义任务：执行器不可变，其余字段按创建同一套规则校验</summary>
public sealed class UpdateSysJobCommandHandler(
    ISysJobRepository repository,
    IJobExecutorRegistry executorRegistry,
    ICronScheduleValidator cronValidator) : ICommandHandler<UpdateSysJobCommand, CustomJobVo>
{
    public async ValueTask<CustomJobVo> Handle(UpdateSysJobCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.JobId is not { } jobId)
        {
            throw new DomainException("任务主键不能为空");
        }

        var entity = await repository.GetAsync(jobId, cancellationToken)
                      ?? throw new DomainException($"任务不存在或已被删除：{jobId}");

        if (!string.Equals(body.ExecutorName, entity.ExecutorName, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException("执行器创建后不可修改");
        }

        var descriptor = SysJobCommandRules.ResolveOpenExecutor(executorRegistry, entity.ExecutorName);
        SysJobCommandRules.ValidateTrigger(body, cronValidator);
        SysJobCommandRules.ValidateRequiredParams(descriptor, body.JobParams);
        SysJobCommandRules.ValidateParameterSchema(descriptor, body.JobParams);

        var normalizedName = (body.JobName ?? string.Empty).Trim();
        if (await repository.ExistsByNameAsync(normalizedName, jobId, cancellationToken))
        {
            throw new DomainException($"任务名称已存在：{normalizedName}");
        }

        entity.UpdateDetails(normalizedName, CustomJobTriggerTypes.Normalize(body.TriggerType ?? entity.TriggerType),
            body.CronExpression, body.IntervalSeconds, body.JobParams, body.MaxRetryTimes,
            body.RetryInterval, body.Description, body.Paused);
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new DomainException("任务修改失败，请刷新后重试");
        }

        return SysJobVoMapper.ToVo(entity);
    }
}

/// <summary>删除自定义任务：只删定义，触发器/JobDetail 由执行端清理，历史日志保留</summary>
public sealed class DeleteSysJobCommandHandler(ISysJobRepository repository)
    : ICommandHandler<DeleteSysJobCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteSysJobCommand command, CancellationToken cancellationToken)
    {
        if (!await repository.DeleteAsync(command.JobId, cancellationToken))
        {
            throw new DomainException($"任务不存在或已被删除：{command.JobId}");
        }

        return true;
    }
}

/// <summary>暂停自定义任务：仅改定义 paused=true，执行端下一周期收敛为 PauseJob</summary>
public sealed class PauseSysJobCommandHandler(ISysJobRepository repository)
    : ICommandHandler<PauseSysJobCommand, bool>
{
    public async ValueTask<bool> Handle(PauseSysJobCommand command, CancellationToken cancellationToken)
    {
        var entity = await repository.GetAsync(command.JobId, cancellationToken)
                      ?? throw new DomainException($"任务不存在或已被删除：{command.JobId}");
        entity.Pause();
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new DomainException("任务暂停失败，请刷新后重试");
        }

        return true;
    }
}

/// <summary>恢复自定义任务：仅改定义 paused=false，执行端下一周期收敛为 ResumeJob</summary>
public sealed class ResumeSysJobCommandHandler(ISysJobRepository repository)
    : ICommandHandler<ResumeSysJobCommand, bool>
{
    public async ValueTask<bool> Handle(ResumeSysJobCommand command, CancellationToken cancellationToken)
    {
        var entity = await repository.GetAsync(command.JobId, cancellationToken)
                      ?? throw new DomainException($"任务不存在或已被删除：{command.JobId}");
        entity.Resume();
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new DomainException("任务恢复失败，请刷新后重试");
        }

        return true;
    }
}

/// <summary>自定义任务命令公共规则（新增/修改共用，避免两套校验漂移）</summary>
internal static class SysJobCommandRules
{
    /// <summary>解析执行器并确认已开放自定义调度（未注册/未开放一律拒绝，不允许魔法字符串）</summary>
    public static JobExecutorDescriptor ResolveOpenExecutor(IJobExecutorRegistry registry, string? executorName)
    {
        if (string.IsNullOrWhiteSpace(executorName))
        {
            throw new DomainException("执行器不能为空");
        }

        var descriptor = registry.Resolve(executorName)
                          ?? throw new DomainException($"执行器不存在或未开放自定义调度：{executorName}");
        if (!descriptor.CustomSchedulable)
        {
            throw new DomainException($"执行器未开放自定义调度：{executorName}");
        }

        return descriptor;
    }

    /// <summary>触发方式互斥与 Cron 语法校验（语法错误统一中文文案）</summary>
    public static void ValidateTrigger(CustomJobBo body, ICronScheduleValidator cronValidator)
    {
        var triggerType = CustomJobTriggerTypes.Normalize(body.TriggerType);
        switch (triggerType)
        {
            case CustomJobTriggerTypes.Cron:
                if (string.IsNullOrWhiteSpace(body.CronExpression))
                {
                    throw new DomainException("Cron 触发方式必须填写 Cron 表达式");
                }
                if (body.IntervalSeconds is not null)
                {
                    throw new DomainException("Cron 触发方式不能填写固定间隔");
                }
                if (!cronValidator.IsValid(body.CronExpression))
                {
                    throw new DomainException($"Cron 表达式非法：{body.CronExpression}");
                }
                break;

            case CustomJobTriggerTypes.Interval:
                if (!string.IsNullOrWhiteSpace(body.CronExpression))
                {
                    throw new DomainException("固定间隔触发方式不能填写 Cron 表达式");
                }
                break;

            case CustomJobTriggerTypes.Manual:
                if (string.IsNullOrWhiteSpace(body.CronExpression) && body.IntervalSeconds is null)
                {
                    break;
                }
                throw new DomainException("仅手动触发方式不能填写计划字段");

            default:
                throw new DomainException($"不支持的触发方式：{triggerType}");
        }
    }

    /// <summary>执行器声明参数必填时强制非空（格式由执行器自行解析，平台不做通用求值）</summary>
    public static void ValidateRequiredParams(JobExecutorDescriptor descriptor, string? jobParams)
    {
        if (descriptor.ParamsRequired && string.IsNullOrWhiteSpace(jobParams))
        {
            throw new DomainException($"执行器 {descriptor.Name} 要求填写执行参数");
        }
    }

    /// <summary>参数语义契约校验：与 AI 预检、注册期自检共用同一校验器，非法参数落库前拒绝</summary>
    public static void ValidateParameterSchema(JobExecutorDescriptor descriptor, string? jobParams)
    {
        var issues = JobParameterSchemaValidator.Validate(descriptor.ParamsSchema, jobParams);
        if (issues.Count == 0)
        {
            return;
        }

        var detail = string.Join("；", issues.Select(issue => $"{issue.Path} {issue.Message}"));
        throw new DomainException($"执行参数不符合执行器参数契约：{detail}");
    }
}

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
