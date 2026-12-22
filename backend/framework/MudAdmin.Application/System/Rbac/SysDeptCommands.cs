using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.TreeImport;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Application.System;

/// <summary>新增部门（同父级名称唯一 + 父部门必须正常）</summary>
public sealed record AddSysDeptCommand(SysDeptBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改部门（数据范围校验 + 祖级列表级联 + 父级自动启用）</summary>
public sealed record UpdateSysDeptCommand(SysDeptBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>删除部门（默认部门/下级/用户/岗位四类前置校验）</summary>
public sealed record DeleteSysDeptCommand(long DeptId) : ICommand<object?>, ITransactionalCommand;

/// <summary>部门用例公共守卫（超管放行，否则按可见行判定）</summary>
internal static class SysDeptGuards
{
    public static async Task EnsureDataScopeAsync(ISysDeptRepository repository, ICurrentUser currentUser,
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
/// 新增部门 Handler
/// 名称唯一 → 父部门存在且为正常状态（停用部门不允许新增子节点）→ 父部门数据范围（非超管拦截）→
/// 聚合工厂（祖级列表 = 父 ancestors + parentId）。
/// </summary>
public sealed class AddSysDeptCommandHandler(ISysDeptRepository repository, ICurrentUser currentUser, ICacheStore cache)
    : ICommandHandler<AddSysDeptCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysDeptCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.ParentId is not { } parentId)
        {
            throw new ServiceException("父部门ID不能为空");
        }

        // 插入前清理同父级同名墓碑行，避免唯一索引 (parent_id, dept_name, del_flag) 被已删数据占用
        if (body.DeptName is not null)
        {
            await repository.PurgeDeletedAsync(parentId, body.DeptName, cancellationToken);
        }
        if (body.DeptName is not null && await repository.ExistsByNameAsync(body.DeptName, parentId, null, cancellationToken))
        {
            throw new ServiceException($"新增部门'{body.DeptName}'失败，部门名称已存在");
        }

        var parent = await repository.GetAsync(parentId, cancellationToken) ?? throw new ServiceException("父部门不存在");
        if (parent.Status != SystemConstants.Normal)
        {
            throw new ServiceException("部门停用，不允许新增");
        }
        // 单节点入口同样受层级上限约束，避免手工新增绕过批量导入的 8 层限制
        if (AncestorPath.DepthOf(parent.Ancestors) + 1 > TreeImportLimits.MaxDepth)
        {
            throw new ServiceException($"新增部门'{body.DeptName}'失败，层级深度最多 {TreeImportLimits.MaxDepth} 层");
        }
        await SysDeptGuards.EnsureDataScopeAsync(repository, currentUser, parentId, cancellationToken);

        var entity = SysDept.Create(parentId, body.DeptName, body.DeptCategory, body.OrderNum ?? 0,
            body.Leader, body.Phone, body.Email, body.Status, parent.Ancestors);
        await repository.AddAsync(entity, cancellationToken);
        // 部门结构变更：递增全局版本号，整体失效部门子树缓存
        await cache.IncrementAsync(CacheConstants.DeptScopeVersionKey, ct: cancellationToken);
        return null;
    }
}

/// <summary>
/// 修改部门 Handler
/// 数据范围 → 加载聚合 → 上级缺省取库中现值（根修）→ 上级不能是自己 →
/// 同父级名称唯一 → 停用前置校验（未停用子部门/已分配用户）→
/// 父级变更时校验新父级（数据范围/存在性/停用/环检测 B1）并重算祖级列表、级联后代 →
/// 状态启用时自动启用所有上级部门。
/// </summary>
public sealed partial class UpdateSysDeptCommandHandler(
    ISysDeptRepository repository,
    ISysDeptReader deptReader,
    ISysUserReader userReader,
    ICurrentUser currentUser,
    ICacheStore cache,
    ITranslationCacheInvalidator translationCache,
    ILogger<UpdateSysDeptCommandHandler> logger)
    : ICommandHandler<UpdateSysDeptCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysDeptCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.DeptId is not { } deptId)
        {
            throw new ServiceException("部门主键不能为空");
        }

        await SysDeptGuards.EnsureDataScopeAsync(repository, currentUser, deptId, cancellationToken);

        var entity = await repository.GetAsync(deptId, cancellationToken) ?? throw new ServiceException("部门不存在，无法修改");

        // 编辑主链强 CAS——期望版本来自客户端提交，检测表单停留期间他人修改
        entity.MarkExpectedVersion(body.Version);

        // 根修：缺省取库中现值，唯一性校验与迁移判定都在真实父级下执行
        var parentId = body.ParentId ?? entity.ParentId;
        if (parentId == deptId)
        {
            throw new ServiceException($"修改部门'{body.DeptName}'失败，上级部门不能是自己");
        }
        if (body.DeptName is not null && await repository.ExistsByNameAsync(body.DeptName, parentId, deptId, cancellationToken))
        {
            throw new ServiceException($"修改部门'{body.DeptName}'失败，部门名称已存在");
        }
        if (body.Status == SystemConstants.Disable)
        {
            if (await deptReader.CountNormalDescendantsAsync(deptId, cancellationToken) > 0)
            {
                throw new ServiceException("该部门包含未停用的子部门!");
            }
            if (await userReader.ExistsInDeptAsync(deptId, cancellationToken))
            {
                throw new ServiceException("该部门下存在已分配用户，不能禁用!");
            }
        }

        if (entity.ParentId != parentId)
        {
            // 新父部门也必须落在当前用户数据范围内，避免越权迁移（parentId=0 时非超管自然被拒）
            await SysDeptGuards.EnsureDataScopeAsync(repository, currentUser, parentId, cancellationToken);

            SysDept? newParent = null;
            if (parentId != 0)
            {
                newParent = await repository.GetAsync(parentId, cancellationToken)
                            ?? throw new ServiceException($"修改部门'{body.DeptName}'失败，上级部门不存在");
                if (newParent.Status != SystemConstants.Normal)
                {
                    throw new ServiceException($"修改部门'{body.DeptName}'失败，部门停用，不允许选择");
                }
                if (SysDept.ParseAncestors(newParent.Ancestors).Contains(deptId))
                {
                    throw new ServiceException($"修改部门'{body.DeptName}'失败，不能将部门移动到自身或其子部门下");
                }
            }

            var oldAncestors = entity.Ancestors;
            var children = await repository.GetDescendantsAsync(entity.DeptId, cancellationToken);

            // 迁移前校验目标父级 + 自身子树合并后的最大深度，避免单节点编辑绕过批量导入的层级上限
            var targetDepth = newParent is null ? 1 : AncestorPath.DepthOf(newParent.Ancestors) + 1;
            var maxRelativeDepth = children.Count == 0
                ? 0
                : children.Max(static child => AncestorPath.DepthOf(child.Ancestors))
                    - AncestorPath.DepthOf(oldAncestors);
            if (targetDepth + maxRelativeDepth > TreeImportLimits.MaxDepth)
            {
                throw new ServiceException($"修改部门'{body.DeptName}'失败，层级深度最多 {TreeImportLimits.MaxDepth} 层");
            }

            if (newParent is not null)
            {
                entity.MoveTo(newParent);
            }
            else
            {
                entity.MoveToRoot();
            }

            foreach (var child in children)
            {
                child.RebaseAncestors(oldAncestors, entity.Ancestors);
                // 后代祖级链重算失败即并发冲突，整体回滚避免树不一致
                if (!await repository.UpdateAsync(child, cancellationToken))
                {
                    throw new ConcurrencyConflictException();
                }
            }
        }

        entity.UpdateDetails(body.DeptName, body.DeptCategory, body.OrderNum ?? entity.OrderNum,
            body.Leader, body.Phone, body.Email, body.Status);

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }

        // 源端语义：部门启用时，其所有上级部门一并启用（祖级列表非根时）；
        // 不可见祖先跳过启用并记 Warning（防御脏数据，避免越权写放大）
        if (entity.Status == SystemConstants.Normal
            && !string.IsNullOrEmpty(entity.Ancestors)
            && entity.Ancestors != SystemConstants.RootDeptAncestors)
        {
            var parents = await repository.GetByIdsAsync(SysDept.ParseAncestors(entity.Ancestors), cancellationToken);
            foreach (var parent in parents)
            {
                if (!currentUser.IsAdmin && !await repository.IsVisibleAsync(parent.DeptId, cancellationToken))
                {
                    Log.LogWarning1(logger, parent.DeptId);
                    continue;
                }
                parent.Enable();
                // 级联启用失败即并发冲突，整体回滚
                if (!await repository.UpdateAsync(parent, cancellationToken))
                {
                    throw new ConcurrencyConflictException();
                }
            }
        }

        // 部门结构/状态变更：递增全局版本号，整体失效部门子树缓存
        await cache.IncrementAsync(CacheConstants.DeptScopeVersionKey, ct: cancellationToken);
        // 部门名称可能变更：精确失效翻译缓存（TTL 仍作兜底）
        await translationCache.InvalidateAsync(TranslationTypes.DeptIdToName, deptId, cancellationToken);
        return null;
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "级联启用跳过不可见祖先部门：deptId={DeptId}")]
        public static partial void LogWarning1(ILogger logger, long deptId);

    }
}

/// <summary>
/// 删除部门 Handler：数据范围最先（不可见等价于不存在，不泄露占用信息）→
/// 默认部门/存在下级/存在用户/存在岗位 → 业务警告（601）→
/// 清理 sys_role_dept 孤儿引用（W9-C6）→ 逻辑删除。
/// </summary>
public sealed class DeleteSysDeptCommandHandler(
    ISysDeptRepository repository,
    ISysDeptReader deptReader,
    ISysPostReader postReader,
    ISysUserReader userReader,
    ISysRoleRepository roleRepository,
    ICurrentUser currentUser,
    ICacheStore cache,
    ITranslationCacheInvalidator translationCache)
    : ICommandHandler<DeleteSysDeptCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysDeptCommand command, CancellationToken cancellationToken)
    {
        var deptId = command.DeptId;

        await SysDeptGuards.EnsureDataScopeAsync(repository, currentUser, deptId, cancellationToken);

        if (deptId == SystemConstants.DefaultDeptId)
        {
            throw new ServiceWarnException("默认部门,不允许删除");
        }
        if (await deptReader.CountChildrenAsync(deptId, cancellationToken) > 0)
        {
            throw new ServiceWarnException("存在下级部门,不允许删除");
        }
        if (await userReader.ExistsInDeptAsync(deptId, cancellationToken))
        {
            throw new ServiceWarnException("部门存在用户,不允许删除");
        }
        if (await postReader.CountByDeptAsync(deptId, cancellationToken) > 0)
        {
            throw new ServiceWarnException("部门存在岗位,不允许删除");
        }

        // 删除前清理自定义数据权限（sys_role_dept）中该部门的孤儿引用
        await roleRepository.RemoveDeptScopesByDeptAsync(deptId, cancellationToken);
        await repository.DeleteAsync(deptId, cancellationToken);
        // 部门结构变更：递增全局版本号，整体失效部门子树缓存
        await cache.IncrementAsync(CacheConstants.DeptScopeVersionKey, ct: cancellationToken);
        await translationCache.InvalidateAsync(TranslationTypes.DeptIdToName, deptId, cancellationToken);
        return null;
    }
}
