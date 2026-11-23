using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Application.System;

/// <summary>新增岗位（对应源 POST /system/post；部门数据范围 + 部门有效性 + 名称/编码唯一校验）</summary>
public sealed record AddSysPostCommand(SysPostBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改岗位（对应源 PUT /system/post；唯一校验 + 已分配用户禁止停用 + 新部门数据范围与有效性）</summary>
public sealed record UpdateSysPostCommand(SysPostBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>删除岗位（对应源 DELETE /system/post/{postIds}；已分配岗位禁止删除；不可见 ID 整体拒绝）</summary>
public sealed record DeleteSysPostCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>
/// 新增岗位 Handler：部门数据范围 → 部门存在且未停用（C5，对齐源 @NotNull）→
/// 同部门名称唯一 → 编码唯一 → 聚合工厂（不变量在领域内）→ 持久化。
/// </summary>
public sealed class AddSysPostCommandHandler(ISysPostRepository repository, ISysDeptRepository deptRepository,
    ICurrentUser currentUser)
    : ICommandHandler<AddSysPostCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysPostCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var deptId = body.DeptId ?? 0;

        await SysUserGuards.EnsureDeptDataScopeAsync(deptRepository, currentUser, body.DeptId, cancellationToken);
        var dept = await deptRepository.GetAsync(deptId, cancellationToken)
                   ?? throw new ServiceException("部门不存在，无法新增岗位");
        if (dept.Status != SystemConstants.Normal)
        {
            throw new ServiceException("部门停用，不允许新增岗位");
        }

        // W5/B6：插入前清理同编码墓碑行，避免唯一索引 (post_code, del_flag) 被已删数据占用
        if (body.PostCode is not null)
        {
            await repository.PurgeDeletedAsync(body.PostCode, cancellationToken);
        }
        if (body.PostName is not null && await repository.ExistsByNameAsync(body.PostName, deptId, null, cancellationToken))
        {
            throw new ServiceException($"新增岗位'{body.PostName}'失败，岗位名称已存在");
        }
        if (body.PostCode is not null && await repository.ExistsByCodeAsync(body.PostCode, null, cancellationToken))
        {
            throw new ServiceException($"新增岗位'{body.PostName}'失败，岗位编码已存在");
        }

        var entity = SysPost.Create(deptId, body.PostCode, body.PostName, body.PostCategory,
            body.PostSort ?? 0, body.Status, body.Remark);
        await repository.AddAsync(entity, cancellationToken);
        return null;
    }
}

/// <summary>
/// 修改岗位 Handler：唯一校验 → 停用前置校验（已分配用户不可停用）→ 加载聚合 →
/// 新部门数据范围与有效性（C5）→ 领域行为更新。校验顺序与源控制器一致，错误文案逐字复刻。
/// </summary>
public sealed class UpdateSysPostCommandHandler(ISysPostRepository repository, ISysDeptRepository deptRepository,
    ISysUserReader userReader, ICurrentUser currentUser)
    : ICommandHandler<UpdateSysPostCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysPostCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.PostId is not { } postId)
        {
            throw new ServiceException("岗位主键不能为空");
        }

        var deptId = body.DeptId ?? 0;
        if (body.PostName is not null && await repository.ExistsByNameAsync(body.PostName, deptId, postId, cancellationToken))
        {
            throw new ServiceException($"修改岗位'{body.PostName}'失败，岗位名称已存在");
        }
        if (body.PostCode is not null && await repository.ExistsByCodeAsync(body.PostCode, postId, cancellationToken))
        {
            throw new ServiceException($"修改岗位'{body.PostName}'失败，岗位编码已存在");
        }
        if (body.Status == SystemConstants.Disable && await userReader.CountByPostAsync(postId, cancellationToken) > 0)
        {
            throw new ServiceException("该岗位下存在已分配用户，不能禁用!");
        }

        var entity = await repository.GetAsync(postId, cancellationToken) ?? throw new ServiceException("岗位不存在，无法修改");
        // W8：编辑主链强 CAS——期望版本来自客户端提交，检测表单停留期间他人修改
        entity.MarkExpectedVersion(body.Version);
        var targetDeptId = body.DeptId ?? entity.DeptId;
        if (body.DeptId is not null && body.DeptId != entity.DeptId)
        {
            await SysUserGuards.EnsureDeptDataScopeAsync(deptRepository, currentUser, body.DeptId, cancellationToken);
            var dept = await deptRepository.GetAsync(targetDeptId, cancellationToken)
                       ?? throw new ServiceException("部门不存在，无法修改岗位");
            if (dept.Status != SystemConstants.Normal)
            {
                throw new ServiceException("部门停用，不允许选择");
            }
        }
        entity.UpdateDetails(targetDeptId, body.PostCode, body.PostName, body.PostCategory,
            body.PostSort ?? entity.PostSort, body.Status, body.Remark);

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return null;
    }
}

/// <summary>
/// 删除岗位 Handler（对应源 deletePostByIds）：可见数量与请求数量不一致整体拒绝（fail-fast，
/// 不可见行等价于不存在），逐项校验已分配即中止，然后批量逻辑删除。
/// </summary>
public sealed class DeleteSysPostCommandHandler(ISysPostRepository repository, ISysUserReader userReader)
    : ICommandHandler<DeleteSysPostCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysPostCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length == 0)
        {
            return null;
        }

        var list = await repository.GetByIdsAsync(command.Ids, cancellationToken);
        if (list.Count != command.Ids.Distinct().Count())
        {
            throw new ServiceException("没有权限访问岗位的数据或岗位不存在");
        }
        foreach (var post in list)
        {
            if (await userReader.CountByPostAsync(post.PostId, cancellationToken) > 0)
            {
                throw new ServiceException($"{post.PostName}已分配，不能删除!");
            }
        }

        await repository.DeleteAsync(command.Ids, cancellationToken);
        return null;
    }
}
