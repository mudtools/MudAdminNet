using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>新增流程 SpEL 表达式（对应源 POST /workflow/spel；表达式唯一）</summary>
public sealed record AddFlowSpelCommand(FlowSpelBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改流程 SpEL 表达式（对应源 PUT /workflow/spel；表达式唯一，排除自身）</summary>
public sealed record UpdateFlowSpelCommand(FlowSpelBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>批量删除流程 SpEL 表达式（对应源 DELETE /workflow/spel/{ids}；逻辑删除）</summary>
public sealed record DeleteFlowSpelCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>新增 Handler（对应源 insertByBo + validEntityBeforeSave）：表达式唯一 → 聚合工厂校验 → 落库</summary>
public sealed class AddFlowSpelCommandHandler(IFlowSpelRepository repository)
    : ICommandHandler<AddFlowSpelCommand, object?>
{
    public async ValueTask<object?> Handle(AddFlowSpelCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (!string.IsNullOrWhiteSpace(body.ViewSpel) && await repository.ExistsViewSpelAsync(body.ViewSpel, null, cancellationToken))
        {
            throw new ServiceException("SpEL表达式已存在，请勿重复添加");
        }

        var entity = FlowSpel.Create(body.ComponentName, body.MethodName, body.MethodParams, body.ViewSpel,
            body.Status, body.Remark);
        await repository.AddAsync(entity, cancellationToken);
        return null;
    }
}

/// <summary>修改 Handler（对应源 updateByBo）：表达式唯一（排除自身）→ 聚合校验 → 保存</summary>
public sealed class UpdateFlowSpelCommandHandler(IFlowSpelRepository repository)
    : ICommandHandler<UpdateFlowSpelCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateFlowSpelCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.Id is not { } id)
        {
            throw new ServiceException("主键不能为空");
        }
        if (!string.IsNullOrWhiteSpace(body.ViewSpel) && await repository.ExistsViewSpelAsync(body.ViewSpel, id, cancellationToken))
        {
            throw new ServiceException("SpEL表达式已存在，请勿重复添加");
        }

        var existing = await repository.GetAsync(id, cancellationToken) ?? throw new ServiceException("SpEL表达式不存在，无法修改");
        existing.UpdateDetails(body.ComponentName, body.MethodName, body.MethodParams, body.ViewSpel,
            body.Status, body.Remark);

        if (!await repository.UpdateAsync(existing, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return null;
    }
}

/// <summary>删除 Handler（对应源 deleteWithValidByIds；源端保留扩展校验位，此处无额外业务约束）</summary>
public sealed class DeleteFlowSpelCommandHandler(IFlowSpelRepository repository)
    : ICommandHandler<DeleteFlowSpelCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteFlowSpelCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length > 0)
        {
            await repository.DeleteAsync(command.Ids, cancellationToken);
        }
        return null;
    }
}
