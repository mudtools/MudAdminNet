using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Commands;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Dtos.System;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;
using RuoYi.SharedKernel.Constants;

namespace RuoYi.Application.System;

/// <summary>新增部门（对应源 POST /system/dept；同父级名称唯一 + 父部门必须正常）</summary>
public sealed record AddSysDeptCommand(SysDeptBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改部门（对应源 PUT /system/dept；数据范围校验 + 祖级列表级联 + 父级自动启用）</summary>
public sealed record UpdateSysDeptCommand(SysDeptBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>删除部门（对应源 DELETE /system/dept/{deptId}；默认部门/下级/用户/岗位四类前置校验）</summary>
public sealed record DeleteSysDeptCommand(long DeptId) : ICommand<object?>, ITransactionalCommand;

/// <summary>
/// 新增部门 Handler（对应源 insertDept）：
/// 名称唯一 → 父部门存在且为正常状态（停用部门不允许新增子节点）→ 聚合工厂（祖级列表 = 父 ancestors + parentId）。
/// </summary>
public sealed class AddSysDeptCommandHandler(ISysDeptRepository repository, ICacheStore cache)
    : ICommandHandler<AddSysDeptCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysDeptCommand command, CancellationToken ct)
    {
        var body = command.Body;
        if (body.ParentId is not { } parentId)
        {
            throw new ServiceException("父部门ID不能为空");
        }

        if (body.DeptName is not null && await repository.ExistsByNameAsync(body.DeptName, parentId, null, ct))
        {
            throw new ServiceException($"新增部门'{body.DeptName}'失败，部门名称已存在");
        }

        var parent = await repository.GetAsync(parentId, ct) ?? throw new ServiceException("父部门不存在");
        if (parent.Status != SystemConstants.NORMAL)
        {
            throw new ServiceException("部门停用，不允许新增");
        }

        var entity = SysDept.Create(parentId, body.DeptName, body.DeptCategory, body.OrderNum ?? 0,
            body.Leader, body.Phone, body.Email, body.Status, parent.Ancestors);
        await repository.AddAsync(entity, ct);
        // 部门结构变更：递增全局版本号，整体失效部门子树缓存
        await cache.IncrementAsync(CacheConstants.DEPT_SCOPE_VERSION_KEY, ct: ct);
        return null;
    }
}

/// <summary>
/// 修改部门 Handler（对应源 updateDept + 控制器前置校验）：
/// 数据范围 → 名称唯一 → 上级不能是自己 → 停用前置校验（未停用子部门/已分配用户）→
/// 父级变更时重算祖级列表并级联后代 → 状态启用时自动启用所有上级部门。
/// </summary>
public sealed class UpdateSysDeptCommandHandler(
    ISysDeptRepository repository,
    ISysDeptReader deptReader,
    ISysUserReader userReader,
    ICurrentUser currentUser,
    ICacheStore cache)
    : ICommandHandler<UpdateSysDeptCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysDeptCommand command, CancellationToken ct)
    {
        var body = command.Body;
        if (body.DeptId is not { } deptId)
        {
            throw new ServiceException("部门主键不能为空");
        }

        await EnsureDataScopeAsync(repository, currentUser, deptId, ct);

        var parentId = body.ParentId ?? 0;
        if (body.DeptName is not null && await repository.ExistsByNameAsync(body.DeptName, parentId, deptId, ct))
        {
            throw new ServiceException($"修改部门'{body.DeptName}'失败，部门名称已存在");
        }
        if (parentId == deptId)
        {
            throw new ServiceException($"修改部门'{body.DeptName}'失败，上级部门不能是自己");
        }
        if (body.Status == SystemConstants.DISABLE)
        {
            if (await deptReader.CountNormalDescendantsAsync(deptId, ct) > 0)
            {
                throw new ServiceException("该部门包含未停用的子部门!");
            }
            if (await userReader.ExistsInDeptAsync(deptId, ct))
            {
                throw new ServiceException("该部门下存在已分配用户，不能禁用!");
            }
        }

        var entity = await repository.GetAsync(deptId, ct) ?? throw new ServiceException("部门不存在，无法修改");

        if (entity.ParentId != parentId)
        {
            // 新父部门也必须落在当前用户数据范围内，避免越权迁移
            await EnsureDataScopeAsync(repository, currentUser, parentId, ct);
            var newParent = await repository.GetAsync(parentId, ct);
            if (newParent is not null)
            {
                var oldAncestors = entity.Ancestors;
                entity.MoveTo(newParent);

                var children = await repository.GetDescendantsAsync(entity.DeptId, ct);
                foreach (var child in children)
                {
                    child.RebaseAncestors(oldAncestors, entity.Ancestors);
                    await repository.UpdateAsync(child, ct);
                }
            }
        }

        entity.UpdateDetails(body.DeptName, body.DeptCategory, body.OrderNum ?? entity.OrderNum,
            body.Leader, body.Phone, body.Email, body.Status);

        if (!await repository.UpdateAsync(entity, ct))
        {
            throw new ServiceException("操作失败");
        }

        // 源端语义：部门启用时，其所有上级部门一并启用（祖级列表非根时）
        if (entity.Status == SystemConstants.NORMAL
            && !string.IsNullOrEmpty(entity.Ancestors)
            && entity.Ancestors != SystemConstants.ROOT_DEPT_ANCESTORS)
        {
            var parents = await repository.GetByIdsAsync(SysDept.ParseAncestors(entity.Ancestors), ct);
            foreach (var parent in parents)
            {
                parent.Enable();
                await repository.UpdateAsync(parent, ct);
            }
        }

        // 部门结构/状态变更：递增全局版本号，整体失效部门子树缓存
        await cache.IncrementAsync(CacheConstants.DEPT_SCOPE_VERSION_KEY, ct: ct);
        return null;
    }

    /// <summary>数据范围校验（对应源 checkDeptDataScope：超管放行，否则按可见行判定）</summary>
    private static async Task EnsureDataScopeAsync(ISysDeptRepository repository, ICurrentUser currentUser,
        long deptId, CancellationToken ct)
    {
        if (currentUser.IsAdmin)
        {
            return;
        }
        if (!await repository.IsVisibleAsync(deptId, ct))
        {
            throw new ServiceException("没有权限访问部门数据！");
        }
    }
}

/// <summary>
/// 删除部门 Handler（对应源 remove）：默认部门/存在下级/存在用户/存在岗位 → 业务警告（601），
/// 通过后校验数据范围并逻辑删除。
/// </summary>
public sealed class DeleteSysDeptCommandHandler(
    ISysDeptRepository repository,
    ISysDeptReader deptReader,
    ISysPostReader postReader,
    ISysUserReader userReader,
    ICurrentUser currentUser,
    ICacheStore cache)
    : ICommandHandler<DeleteSysDeptCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysDeptCommand command, CancellationToken ct)
    {
        var deptId = command.DeptId;

        if (deptId == SystemConstants.DEFAULT_DEPT_ID)
        {
            throw new ServiceWarnException("默认部门,不允许删除");
        }
        if (await deptReader.CountChildrenAsync(deptId, ct) > 0)
        {
            throw new ServiceWarnException("存在下级部门,不允许删除");
        }
        if (await userReader.ExistsInDeptAsync(deptId, ct))
        {
            throw new ServiceWarnException("部门存在用户,不允许删除");
        }
        if (await postReader.CountByDeptAsync(deptId, ct) > 0)
        {
            throw new ServiceWarnException("部门存在岗位,不允许删除");
        }

        if (!currentUser.IsAdmin && !await repository.IsVisibleAsync(deptId, ct))
        {
            throw new ServiceException("没有权限访问部门数据！");
        }

        await repository.DeleteAsync(deptId, ct);
        // 部门结构变更：递增全局版本号，整体失效部门子树缓存
        await cache.IncrementAsync(CacheConstants.DEPT_SCOPE_VERSION_KEY, ct: ct);
        return null;
    }
}
