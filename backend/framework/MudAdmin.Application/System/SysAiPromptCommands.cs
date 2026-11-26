using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System;

/// <summary>新增提示词（PromptKey 全局唯一）。</summary>
public sealed record AddSysAiPromptCommand(SysAiPromptBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改提示词（名称/正文/备注，强 Version CAS）。</summary>
public sealed record UpdateSysAiPromptCommand(SysAiPromptBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>批量逻辑删除提示词（逐行强 Version CAS）。</summary>
public sealed record DeleteSysAiPromptCommand(long[] Ids, int[] Versions)
    : ICommand<object?>, ITransactionalCommand;

public sealed class AddSysAiPromptCommandHandler(ISysAiPromptRepository repository)
    : ICommandHandler<AddSysAiPromptCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysAiPromptCommand command, CancellationToken cancellationToken)
    {
        var entity = SysAiPrompt.Create(command.Body.PromptKey, command.Body.Name, command.Body.Content,
            command.Body.Remark);
        if (await repository.ExistsByKeyAsync(entity.PromptKey, null, cancellationToken))
        {
            throw new ServiceException($"提示词标识'{entity.PromptKey}'已存在");
        }
        await repository.AddAsync(entity, cancellationToken);
        return entity.Id;
    }
}

public sealed class UpdateSysAiPromptCommandHandler(ISysAiPromptRepository repository)
    : ICommandHandler<UpdateSysAiPromptCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysAiPromptCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.Id is not { } id)
        {
            throw new ServiceException("提示词主键不能为空");
        }
        var entity = await repository.GetAsync(id, cancellationToken)
                     ?? throw new ServiceException("提示词不存在，无法修改");
        entity.MarkExpectedVersion(body.Version);
        entity.UpdateDetails(body.Name, body.Content, body.Remark);
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return null;
    }
}

public sealed class DeleteSysAiPromptCommandHandler(ISysAiPromptRepository repository)
    : ICommandHandler<DeleteSysAiPromptCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysAiPromptCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length != command.Versions.Length)
        {
            throw new ServiceException("提示词主键与版本数量不一致");
        }
        for (var i = 0; i < command.Ids.Length; i++)
        {
            var entity = await repository.GetAsync(command.Ids[i], cancellationToken);
            if (entity is null)
            {
                continue;
            }
            entity.MarkExpectedVersion(command.Versions[i]);
            if (!await repository.DeleteAsync(entity, cancellationToken))
            {
                throw new ConcurrencyConflictException();
            }
        }
        return null;
    }
}
