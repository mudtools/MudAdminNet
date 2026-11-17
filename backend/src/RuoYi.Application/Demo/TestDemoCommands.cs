using FreeSql;
using Mediator;
using RuoYi.Domain.Demo;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Application.Demo;

/// <summary>新增（对应源 POST /demo/testDemo，body=TestDemoBo；自动填充 create_*/update_*、雪花主键）</summary>
public sealed record AddTestDemoCommand(TestDemoBo Body) : ICommand<long>;

/// <summary>修改（对应源 PUT /demo/testDemo，body=TestDemoBo）</summary>
public sealed record UpdateTestDemoCommand(TestDemoBo Body) : ICommand<long?>;

/// <summary>删除（对应源 DELETE /demo/testDemo/{ids}；逻辑删除 del_flag='1'）</summary>
public sealed record DeleteTestDemoCommand(long[] Ids) : ICommand<int>;

/// <summary>新增 Handler：Snowflake 主键 + 审计字段由 AuditAop 自动填充，此处仅插入并返回主键</summary>
public sealed class AddTestDemoCommandHandler(IFreeSql fsql) : ICommandHandler<AddTestDemoCommand, long>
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
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        return entity.Id;
    }
}

/// <summary>修改 Handler：按主键整行更新（忽略审计创建列，交付 update_* 自动填充）</summary>
public sealed class UpdateTestDemoCommandHandler(IFreeSql fsql) : ICommandHandler<UpdateTestDemoCommand, long?>
{
    public async ValueTask<long?> Handle(UpdateTestDemoCommand command, CancellationToken ct)
    {
        var bo = command.Body;
        if (bo.Id is not { } id)
        {
            throw new ServiceException("主键不能为空");
        }
        // 目标不存在（全局过滤器已排除逻辑删除行）→ 源端返回 null（Controller → R 失败）
        if (!await fsql.Select<TestDemo>().Where(a => a.Id == id).AnyAsync(ct))
        {
            return null;
        }

        var entity = new TestDemo
        {
            Id = id,
            DeptId = bo.DeptId,
            UserId = bo.UserId,
            OrderNum = bo.OrderNum,
            TestKey = bo.TestKey,
            Value = bo.Value,
            Remark = bo.Remark,
            Version = bo.Version
        };
        await fsql.Update<TestDemo>()
            .SetSource(entity)
            .IgnoreColumns(a => new
            {
                a.CreateBy, a.CreateDept, a.CreateTime, a.DelFlag
            })
            .ExecuteAffrowsAsync(ct);
        return id;
    }
}

/// <summary>删除 Handler：逻辑删除（del_flag='1'），与源端 deleteByIds 一致</summary>
public sealed class DeleteTestDemoCommandHandler(IFreeSql fsql) : ICommandHandler<DeleteTestDemoCommand, int>
{
    public async ValueTask<int> Handle(DeleteTestDemoCommand command, CancellationToken ct)
    {
        if (command.Ids.Length == 0)
        {
            return 0;
        }
        return await fsql.Update<TestDemo>()
            .Set(a => a.DelFlag, "1")
            .Where(a => command.Ids.Contains(a.Id))
            .ExecuteAffrowsAsync(ct);
    }
}