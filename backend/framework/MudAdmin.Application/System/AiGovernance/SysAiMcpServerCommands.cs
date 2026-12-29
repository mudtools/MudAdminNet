using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Options;

using MudAdmin.Application.AI.Ports;
namespace MudAdmin.Application.System;

/// <summary>新增 MCP 服务；名称在事务内校验唯一。</summary>
public sealed record AddSysAiMcpServerCommand(SysAiMcpServerBo Body)
    : ICommand<object?>;

/// <summary>修改 MCP 服务；名称唯一并使用强 Version CAS。</summary>
public sealed record UpdateSysAiMcpServerCommand(SysAiMcpServerBo Body)
    : ICommand<object?>;

/// <summary>批量逻辑删除 MCP 服务；逐行 CAS，并拒绝仍被智能体版本引用的服务。</summary>
public sealed record DeleteSysAiMcpServerCommand(long[] Ids, int[] Versions)
    : ICommand<object?>;

public sealed class AddSysAiMcpServerCommandHandler(
    ISysAiMcpServerRepository repository,
    IOptions<EncryptionOptions> encryptionOptions)
    : ICommandHandler<AddSysAiMcpServerCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysAiMcpServerCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        SysAiMcpServerHeaderPolicy.EnsureEncryption(body.Headers, body.Environment, encryptionOptions.Value);
        var entity = SysAiMcpServer.Create(body.Name, body.Endpoint, body.Headers, body.Description, body.Status,
            body.TransportType, body.Command, body.Arguments, body.Environment);
        if (await repository.ExistsByNameAsync(entity.Name, null, cancellationToken))
        {
            throw new ServiceException($"MCP 服务名称'{entity.Name}'已存在");
        }
        await repository.AddAsync(entity, cancellationToken);
        return entity.Id;
    }
}

public sealed class UpdateSysAiMcpServerCommandHandler(
    ISysAiMcpServerRepository repository,
    IOptions<EncryptionOptions> encryptionOptions)
    : ICommandHandler<UpdateSysAiMcpServerCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysAiMcpServerCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        SysAiMcpServerHeaderPolicy.EnsureEncryption(body.Headers, body.Environment, encryptionOptions.Value);
        if (body.Id is not { } id)
        {
            throw new ServiceException("MCP 服务主键不能为空");
        }
        var entity = await repository.GetAsync(id, cancellationToken)
                     ?? throw new ServiceException("MCP 服务不存在，无法修改");

        string? nextName = null;
        if (body.Name is not null)
        {
            nextName = SysAiMcpServer.NormalizeName(body.Name);
            if (!string.Equals(nextName, entity.Name, StringComparison.Ordinal)
                && await repository.ExistsByNameAsync(nextName, id, cancellationToken))
            {
                throw new ServiceException($"MCP 服务名称'{nextName}'已存在");
            }
        }

        entity.MarkExpectedVersion(body.Version);
        entity.UpdateDetails(nextName, body.Endpoint, body.Headers, body.ClearHeaders, body.Description, body.Status,
            body.TransportType, body.Command, body.Arguments, body.Environment);
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return null;
    }
}

public sealed class DeleteSysAiMcpServerCommandHandler(
    ISysAiMcpServerRepository repository,
    IAiAgentMcpStore mcpStore) : ICommandHandler<DeleteSysAiMcpServerCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysAiMcpServerCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length != command.Versions.Length)
        {
            throw new ServiceException("MCP 服务主键与版本数量不一致");
        }
        var targets = command.Ids.Select((id, index) => (Id: id, Version: command.Versions[index]))
            .OrderBy(target => target.Id)
            .ToArray();
        foreach (var target in targets)
        {
            var entity = await repository.GetForUpdateAsync(target.Id, cancellationToken);
            if (entity is null)
            {
                continue;
            }
            if (await mcpStore.HasReferencesAsync(entity.Id, cancellationToken))
            {
                throw new ServiceException("MCP 服务已被智能体版本引用，不能删除");
            }
            entity.MarkExpectedVersion(target.Version);
            if (!await repository.DeleteAsync(entity, cancellationToken))
            {
                throw new ConcurrencyConflictException();
            }
        }
        return null;
    }
}

internal static class SysAiMcpServerHeaderPolicy
{
    public static void EnsureEncryption(IReadOnlyDictionary<string, string>? headers,
        IReadOnlyDictionary<string, string>? environment, EncryptionOptions options)
    {
        var needsEncryption = headers is { Count: > 0 } || environment is { Count: > 0 };
        if (needsEncryption && (!options.Enabled || !options.HasValidAesPassword))
        {
            throw new ServiceException("保存 MCP 请求头或环境变量前必须启用 Encryption:Enabled 并配置有效的 Encryption:Password");
        }
    }
}
