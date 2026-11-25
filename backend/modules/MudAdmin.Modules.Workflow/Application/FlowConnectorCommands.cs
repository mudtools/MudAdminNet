using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>新增流程连接器（编码唯一；地址/Header/凭据按 ADR-08 校验）</summary>
public sealed record AddFlowConnectorCommand(FlowConnectorBo Body) : ICommand<long>, ITransactionalCommand;

/// <summary>修改流程连接器（编码唯一，排除自身；同类型密钥留空保留，切换类型必须重输）</summary>
public sealed record UpdateFlowConnectorCommand(FlowConnectorBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>批量删除流程连接器（逻辑删除）</summary>
public sealed record DeleteFlowConnectorCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>连接器连通性测试（受控单次调用，不落触发记录）</summary>
public sealed record TestFlowConnectorCommand(long Id, FlowConnectorTestBo Body) : ICommand<FlowConnectorTestVo>;

/// <summary>连接器新增 Handler</summary>
public sealed class AddFlowConnectorCommandHandler(
    IWorkflowIntegrationRepository repository,
    WorkflowConnectorExecutor executor) : ICommandHandler<AddFlowConnectorCommand, long>
{
    public async ValueTask<long> Handle(AddFlowConnectorCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var code = body.Code?.Trim() ?? string.Empty;
        if (code.Length is < 2 or > 64)
        {
            throw new ServiceException("连接器编码长度必须在 2~64 之间");
        }
        if (await repository.ExistsConnectorCodeAsync(code, null, cancellationToken))
        {
            throw new ServiceException($"连接器编码[{code}]已存在");
        }

        var entity = new FlowConnector { Code = code };
        Apply(entity, body, null);
        FlowConnectorRules.EnsureValid(executor, entity);
        await repository.AddConnectorAsync(entity, cancellationToken);
        return entity.Id;
    }

    internal static void Apply(FlowConnector entity, FlowConnectorBo body, FlowConnector? existing)
    {
        entity.Name = body.Name?.Trim() ?? string.Empty;
        entity.BaseUrl = body.BaseUrl?.Trim() ?? string.Empty;
        entity.Method = (body.Method?.Trim() ?? "POST").ToUpperInvariant();
        entity.Headers = string.IsNullOrWhiteSpace(body.Headers) ? null : body.Headers.Trim();
        entity.TimeoutMs = body.TimeoutMs ?? existing?.TimeoutMs ?? 10_000;
        entity.RetryCount = body.RetryCount ?? existing?.RetryCount ?? 0;
        entity.CredentialType = (body.CredentialType?.Trim() ?? WorkflowConnectorCredentialType.None).ToUpperInvariant();
        var secret = body.CredentialSecret?.Trim();
        var sameCredentialType = existing is not null
                                 && string.Equals(existing.CredentialType, entity.CredentialType,
                                     StringComparison.OrdinalIgnoreCase);
        entity.CredentialSecret = entity.CredentialType == WorkflowConnectorCredentialType.None
            ? null
            : !string.IsNullOrEmpty(secret)
                ? secret
                : sameCredentialType && !body.ClearCredentialSecret
                    ? existing!.CredentialSecret
                    : null;
        entity.Signature = string.IsNullOrWhiteSpace(body.Signature) ? null : body.Signature.Trim();
        entity.Enabled = body.Enabled ?? existing?.Enabled ?? 1;
        var remark = body.Remark?.Trim();
        entity.Remark = string.IsNullOrEmpty(remark) ? null : remark;
    }
}

/// <summary>连接器修改 Handler</summary>
public sealed class UpdateFlowConnectorCommandHandler(
    IWorkflowIntegrationRepository repository,
    WorkflowConnectorExecutor executor) : ICommandHandler<UpdateFlowConnectorCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateFlowConnectorCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.Id is not { } id)
        {
            throw new ServiceException("主键不能为空");
        }

        var existing = await repository.GetConnectorAsync(id, cancellationToken)
                       ?? throw new ServiceException("连接器不存在，无法修改");
        var code = body.Code?.Trim() ?? string.Empty;
        if (code.Length is < 2 or > 64)
        {
            throw new ServiceException("连接器编码长度必须在 2~64 之间");
        }
        if (await repository.ExistsConnectorCodeAsync(code, id, cancellationToken))
        {
            throw new ServiceException($"连接器编码[{code}]已存在");
        }

        existing.Code = code;
        AddFlowConnectorCommandHandler.Apply(existing, body, existing);
        FlowConnectorRules.EnsureValid(executor, existing);
        if (!await repository.UpdateConnectorAsync(existing, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return null;
    }
}

/// <summary>连接器删除 Handler</summary>
public sealed class DeleteFlowConnectorCommandHandler(IWorkflowIntegrationRepository repository)
    : ICommandHandler<DeleteFlowConnectorCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteFlowConnectorCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length > 0)
        {
            await repository.DeleteConnectorsAsync(command.Ids, cancellationToken);
        }
        return null;
    }
}

/// <summary>连接器测试 Handler：调用失败转为结果（不抛异常），便于页面直接展示原因</summary>
public sealed class TestFlowConnectorCommandHandler(
    IWorkflowIntegrationRepository repository,
    WorkflowConnectorExecutor executor) : ICommandHandler<TestFlowConnectorCommand, FlowConnectorTestVo>
{
    public async ValueTask<FlowConnectorTestVo> Handle(TestFlowConnectorCommand command,
        CancellationToken cancellationToken)
    {
        var connector = await repository.GetConnectorAsync(command.Id, cancellationToken)
                        ?? throw new ServiceException("连接器不存在");
        if (connector.Enabled != 1)
        {
            return new FlowConnectorTestVo { Success = false, Message = "连接器已停用，禁止测试" };
        }
        try
        {
            var path = command.Body.Path?.Trim();
            if (!string.IsNullOrEmpty(path)
                && (Uri.TryCreate(path, UriKind.Absolute, out _) || path.StartsWith("//", StringComparison.Ordinal)))
            {
                return new FlowConnectorTestVo { Success = false, Message = "连通性测试路径只允许相对路径" };
            }
            var result = await executor.CallAsync(connector, path, command.Body.Body,
                new Dictionary<string, object?>(), null, cancellationToken);
            return new FlowConnectorTestVo { Success = true, StatusCode = result.StatusCode, Body = result.Body };
        }
        catch (DomainException ex)
        {
            return new FlowConnectorTestVo { Success = false, Message = ex.Message };
        }
    }
}

/// <summary>连接器配置校验入口（与运行期共用执行器的校验规则）</summary>
public static class FlowConnectorRules
{
    /// <summary>校验失败抛业务异常</summary>
    public static void EnsureValid(WorkflowConnectorExecutor executor, FlowConnector connector)
    {
        var errors = executor.Validate(connector);
        if (errors.Count > 0)
        {
            throw new ServiceException(string.Join("；", errors));
        }
    }
}
