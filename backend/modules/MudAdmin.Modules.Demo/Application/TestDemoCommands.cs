using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.Demo.Application.Ports;
using MudAdmin.Modules.Demo.Domain;
using MudAdmin.Modules.Demo.Dtos;

namespace MudAdmin.Modules.Demo.Application;

/// <summary>新增（对应源 POST /demo/testDemo，body=TestDemoBo；自动填充 create_*/update_*、雪花主键）</summary>
public sealed record AddTestDemoCommand(TestDemoBo Body) : ICommand<long>, ITransactionalCommand;

/// <summary>修改（对应源 PUT /demo/testDemo，body=TestDemoBo）</summary>
public sealed record UpdateTestDemoCommand(TestDemoBo Body) : ICommand<long?>, ITransactionalCommand;

/// <summary>删除（对应源 DELETE /demo/testDemo/{ids}；逻辑删除 del_flag='1'）</summary>
public sealed record DeleteTestDemoCommand(long[] Ids) : ICommand<int>, ITransactionalCommand;

/// <summary>
/// 新增 Handler：调用聚合工厂（不变量在领域内校验），持久化细节由仓储端口负责。
/// </summary>
public sealed class AddTestDemoCommandHandler(ITestDemoRepository repository) : ICommandHandler<AddTestDemoCommand, long>
{
    public async ValueTask<long> Handle(AddTestDemoCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var entity = TestDemo.Create(body.DeptId, body.UserId, body.OrderNum, body.TestKey, body.Value,
            body.Remark, body.Version);
        await repository.AddAsync(entity, cancellationToken);
        return entity.Id;
    }
}

/// <summary>
/// 修改 Handler：加载聚合 → 行为方法（不变量 + 领域事件）→ 保存（乐观锁 CAS）。
/// 目标不存在或不在数据权限范围内 → 返回 null（源端 Controller → R 失败）。
/// </summary>
public sealed class UpdateTestDemoCommandHandler(ITestDemoRepository repository) : ICommandHandler<UpdateTestDemoCommand, long?>
{
    public async ValueTask<long?> Handle(UpdateTestDemoCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.Id is not { } id)
        {
            throw new ServiceException("主键不能为空");
        }

        var entity = await repository.GetAsync(id, cancellationToken);
        if (entity is null)
        {
            return null;
        }

        entity.UpdateDetails(body.DeptId, body.UserId, body.OrderNum, body.TestKey, body.Value, body.Remark);

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return id;
    }
}

/// <summary>删除 Handler：批量逻辑删除（仅影响当前用户数据权限内可见的行）</summary>
public sealed class DeleteTestDemoCommandHandler(ITestDemoRepository repository) : ICommandHandler<DeleteTestDemoCommand, int>
{
    public async ValueTask<int> Handle(DeleteTestDemoCommand command, CancellationToken cancellationToken)
        => command.Ids.Length == 0 ? 0 : await repository.DeleteAsync(command.Ids, cancellationToken);
}
