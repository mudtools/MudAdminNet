using System.Text.RegularExpressions;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>新增流程触发器（编码唯一；按来源类型做必填校验并预排定时触发时间）</summary>
public sealed record AddFlowTriggerCommand(FlowTriggerBo Body) : ICommand<long>, ITransactionalCommand;

/// <summary>修改流程触发器（编码唯一，排除自身；密钥留空保持原值）</summary>
public sealed record UpdateFlowTriggerCommand(FlowTriggerBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>批量删除流程触发器（逻辑删除；执行记录保留）</summary>
public sealed record DeleteFlowTriggerCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>触发器新增 Handler</summary>
public sealed class AddFlowTriggerCommandHandler(
    IWorkflowIntegrationRepository repository,
    IFlowDefinitionRepository definitions,
    TimeProvider timeProvider) : ICommandHandler<AddFlowTriggerCommand, long>
{
    public async ValueTask<long> Handle(AddFlowTriggerCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var code = RequireText(body.Code, "触发器编码", 64);
        if (!FlowTriggerRules.CodePattern.IsMatch(code))
        {
            throw new ServiceException("触发器编码只允许字母、数字、下划线、点与中划线，长度 2~64");
        }
        if (await repository.ExistsTriggerCodeAsync(code, null, cancellationToken))
        {
            throw new ServiceException($"触发器编码[{code}]已存在");
        }

        var entity = new FlowTrigger { Code = code };
        await FlowTriggerRules.ApplyAsync(entity, body, repository, definitions, timeProvider, null, cancellationToken);
        await repository.AddTriggerAsync(entity, cancellationToken);
        return entity.Id;
    }

    private static string RequireText(string? value, string label, int max)
    {
        var text = value?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            throw new ServiceException($"{label}不能为空");
        }
        if (text.Length > max)
        {
            throw new ServiceException($"{label}长度不能超过 {max}");
        }
        return text;
    }
}

/// <summary>触发器修改 Handler</summary>
public sealed class UpdateFlowTriggerCommandHandler(
    IWorkflowIntegrationRepository repository,
    IFlowDefinitionRepository definitions,
    TimeProvider timeProvider) : ICommandHandler<UpdateFlowTriggerCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateFlowTriggerCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.Id is not { } id)
        {
            throw new ServiceException("主键不能为空");
        }

        var existing = await repository.GetTriggerAsync(id, cancellationToken)
                       ?? throw new ServiceException("触发器不存在，无法修改");
        var code = body.Code?.Trim();
        if (string.IsNullOrEmpty(code) || !FlowTriggerRules.CodePattern.IsMatch(code))
        {
            throw new ServiceException("触发器编码格式不合法");
        }
        if (await repository.ExistsTriggerCodeAsync(code, id, cancellationToken))
        {
            throw new ServiceException($"触发器编码[{code}]已存在");
        }

        existing.Code = code;
        await FlowTriggerRules.ApplyAsync(existing, body, repository, definitions, timeProvider, existing,
            cancellationToken);
        if (!await repository.UpdateTriggerAsync(existing, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return null;
    }
}

/// <summary>触发器删除 Handler</summary>
public sealed class DeleteFlowTriggerCommandHandler(IWorkflowIntegrationRepository repository)
    : ICommandHandler<DeleteFlowTriggerCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteFlowTriggerCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length > 0)
        {
            await repository.DeleteTriggersAsync(command.Ids, cancellationToken);
        }
        return null;
    }
}

/// <summary>
/// 触发器配置规则（新增/修改共用）：来源类型必填项、定义/版本、过滤与映射语法、定时排期。
/// 保存期把所有能在不发起流程的前提下发现的错误前移给配置人。
/// </summary>
public static partial class FlowTriggerRules
{
    /// <summary>编码字符集</summary>
    public static readonly Regex CodePattern = GetCodePattern();

    /// <summary>Webhook 密钥最小长度</summary>
    public const int MinSecretLength = 16;

    /// <summary>把业务对象写入实体并校验；<paramref name="existing"/> 为编辑前的实体（密钥回填用）</summary>
    public static async Task ApplyAsync(FlowTrigger entity, FlowTriggerBo body, IWorkflowIntegrationRepository repository,
        IFlowDefinitionRepository definitions, TimeProvider timeProvider, FlowTrigger? existing,
        CancellationToken ct)
    {
        var name = body.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 100)
        {
            throw new ServiceException("触发器名称不能为空且长度不超过 100");
        }

        var sourceType = body.SourceType?.Trim().ToUpperInvariant();
        if (sourceType is null || !WorkflowTriggerSourceType.All.Contains(sourceType))
        {
            throw new ServiceException($"来源类型[{body.SourceType}]不支持，仅允许 WEBHOOK/TIMER/EVENT");
        }

        if (body.DefinitionId is not { } definitionId)
        {
            throw new ServiceException("必须绑定流程定义");
        }
        var definition = await definitions.GetAsync(definitionId, ct)
                         ?? throw new ServiceException("绑定的流程定义不存在");

        var versionPolicy = (body.VersionPolicy?.Trim() ?? WorkflowTriggerVersionPolicy.Latest).ToLowerInvariant();
        if (versionPolicy is not (WorkflowTriggerVersionPolicy.Latest or WorkflowTriggerVersionPolicy.Fixed))
        {
            throw new ServiceException($"版本策略[{body.VersionPolicy}]不支持，仅允许 latest/fixed");
        }

        var definitionVersion = body.DefinitionVersion?.Trim();
        if (versionPolicy == WorkflowTriggerVersionPolicy.Fixed)
        {
            if (string.IsNullOrEmpty(definitionVersion))
            {
                throw new ServiceException("固定版本策略必须指定版本号");
            }
            if (!string.Equals(definitionVersion, definition.Version, StringComparison.Ordinal))
            {
                throw new ServiceException($"绑定定义的版本为 {definition.Version}，与固定版本[{definitionVersion}]不一致");
            }
        }
        else
        {
            definitionVersion = null;
        }

        var eventKey = body.EventKey?.Trim();
        var timerCron = body.TimerCron?.Trim();
        var timerTimezone = body.TimerTimezone?.Trim();
        var secret = body.WebhookSecret?.Trim();

        switch (sourceType)
        {
            case WorkflowTriggerSourceType.Event:
                if (string.IsNullOrEmpty(eventKey) || eventKey.Length > 200)
                {
                    throw new ServiceException("EVENT 触发器必须填写事件名（不超过 200 字符）");
                }
                break;
            case WorkflowTriggerSourceType.Timer:
                if (string.IsNullOrEmpty(timerCron))
                {
                    throw new ServiceException("TIMER 触发器必须填写 cron 表达式");
                }
                if (!WorkflowTriggerSchedule.IsValidTimeZone(timerTimezone))
                {
                    throw new ServiceException($"时区[{timerTimezone}]无法识别");
                }
                // 语法与排期在保存期校验一次，避免运行期每条记录失败
                _ = WorkflowTriggerSchedule.ComputeNextFire(timerCron, timerTimezone,
                    timeProvider.GetUtcNow().UtcDateTime);
                break;
            case WorkflowTriggerSourceType.Webhook:
                var secretValue = secret;
                if (string.IsNullOrEmpty(secretValue) && existing is not null)
                {
                    secretValue = existing.WebhookSecret;
                }
                if (string.IsNullOrEmpty(secretValue))
                {
                    throw new ServiceException("WEBHOOK 触发器必须配置签名密钥");
                }
                if (secretValue.Length < MinSecretLength)
                {
                    throw new ServiceException($"Webhook 签名密钥长度不能少于 {MinSecretLength} 位");
                }
                secret = secretValue;
                break;
        }

        var filter = body.Filter?.Trim();
        if (!string.IsNullOrEmpty(filter))
        {
            if (filter.Length > 2000)
            {
                throw new ServiceException("过滤表达式长度不能超过 2000");
            }
            WorkflowCondition.Validate(filter);
        }

        var inputMapping = body.InputMapping?.Trim();
        if (!string.IsNullOrEmpty(inputMapping))
        {
            if (inputMapping.Length > 20_000)
            {
                throw new ServiceException("入参映射长度不能超过 20000");
            }
            if (WorkflowInputMapping.ParseJsonObject(inputMapping) is null)
            {
                throw new ServiceException("入参映射必须是 JSON 对象");
            }
        }

        var dedupeKey = body.DedupeKey?.Trim();
        if (dedupeKey is { Length: > 200 })
        {
            throw new ServiceException("幂等键模板长度不能超过 200");
        }

        entity.Name = name;
        entity.SourceType = sourceType;
        entity.EventKey = sourceType == WorkflowTriggerSourceType.Event ? eventKey : null;
        entity.Filter = string.IsNullOrEmpty(filter) ? null : filter;
        entity.DefinitionId = definitionId;
        entity.VersionPolicy = versionPolicy;
        entity.DefinitionVersion = definitionVersion;
        entity.InputMapping = string.IsNullOrEmpty(inputMapping) ? null : inputMapping;
        entity.DedupeKey = string.IsNullOrEmpty(dedupeKey) ? null : dedupeKey;
        entity.WebhookSecret = sourceType == WorkflowTriggerSourceType.Webhook ? secret : null;
        entity.TimerCron = sourceType == WorkflowTriggerSourceType.Timer ? timerCron : null;
        entity.TimerTimezone = sourceType == WorkflowTriggerSourceType.Timer ? timerTimezone : null;
        entity.Enabled = body.Enabled ?? existing?.Enabled ?? 1;
        if (entity.Enabled is not (0 or 1))
        {
            throw new ServiceException("启用状态只能是 0 或 1");
        }
        var remark = body.Remark?.Trim();
        if (remark is { Length: > 255 })
        {
            throw new ServiceException("备注长度不能超过 255");
        }
        entity.Remark = string.IsNullOrEmpty(remark) ? null : remark;

        // 定时触发器保存时预排下一次触发时间；非定时或停用时清空
        entity.NextFireAt = sourceType == WorkflowTriggerSourceType.Timer && entity.Enabled == 1
            ? WorkflowTriggerSchedule.ComputeNextFire(timerCron, timerTimezone,
                timeProvider.GetUtcNow().UtcDateTime)
            : null;
    }

    [GeneratedRegex("^[A-Za-z0-9_.-]{2,64}$", RegexOptions.Compiled)]
    private static partial Regex GetCodePattern();
}
