using Mediator;
using RuoYi.Api.Contracts.Dtos;
using RuoYi.Domain.Demo;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Application.Demo;

/// <summary>新增（对应源 POST /demo/testDemo，body=TestDemoBo；自动填充 create_*/update_*、雪花主键）</summary>
public sealed record AddTestDemoCommand(TestDemoBo Body) : ICommand<long>;

/// <summary>修改（对应源 PUT /demo/testDemo，body=TestDemoBo）</summary>
public sealed record UpdateTestDemoCommand(TestDemoBo Body) : ICommand<long?>;

/// <summary>删除（对应源 DELETE /demo/testDemo/{ids}；逻辑删除 del_flag='1'）</summary>
public sealed record DeleteTestDemoCommand(long[] Ids) : ICommand<int>;

/// <summary>
/// 新增 Handler：仅做用例编排与领域对象装配，持久化细节由仓储端口负责
/// （雪花主键 + 审计字段由 Infrastructure 的 FreeSql AOP 自动填充）。
/// </summary>
public sealed class AddTestDemoCommandHandler(ITestDemoRepository repository) : ICommandHandler<AddTestDemoCommand, long>
{
    public async ValueTask<long> Handle(AddTestDemoCommand command, CancellationToken ct)
    {
        var bo = command.Body;
        var entity = new TestDemo
        {
            DeptId = bo.DeptId,
            UserId = bo.UserId,
            OrderNum = bo.OrderNum,
            TestKey = bo.TestKey,
            Value = bo.Value,
            Remark = bo.Remark,
            Version = bo.Version ?? 1
        };
        await repository.AddAsync(entity, ct);
        return entity.Id;
    }
}

/// <summary>修改 Handler：目标不存在（全局过滤器已排除逻辑删除行）→ 返回 null（源端 Controller → R 失败）</summary>
public sealed class UpdateTestDemoCommandHandler(ITestDemoRepository repository) : ICommandHandler<UpdateTestDemoCommand, long?>
{
    public async ValueTask<long?> Handle(UpdateTestDemoCommand command, CancellationToken ct)
    {
        var bo = command.Body;
        if (bo.Id is not { } id)
        {
            throw new ServiceException("主键不能为空");
        }
        if (!await repository.ExistsAsync(id, ct))
        {
            return null;
        }

        await repository.UpdateAsync(new TestDemo
        {
            Id = id,
            DeptId = bo.DeptId,
            UserId = bo.UserId,
            OrderNum = bo.OrderNum,
            TestKey = bo.TestKey,
            Value = bo.Value,
            Remark = bo.Remark,
            Version = bo.Version
        }, ct);
        return id;
    }
}

/// <summary>删除 Handler：逻辑删除（del_flag='1'），与源端 deleteByIds 一致</summary>
public sealed class DeleteTestDemoCommandHandler(ITestDemoRepository repository) : ICommandHandler<DeleteTestDemoCommand, int>
{
    public async ValueTask<int> Handle(DeleteTestDemoCommand command, CancellationToken ct)
        => command.Ids.Length == 0 ? 0 : await repository.DeleteAsync(command.Ids, ct);
}
