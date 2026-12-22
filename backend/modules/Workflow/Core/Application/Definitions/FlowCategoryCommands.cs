using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.TreeImport;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>新增流程分类（名称唯一 + 父分类必须存在）</summary>
public sealed record AddFlowCategoryCommand(FlowCategoryBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改流程分类（名称唯一 + 上级不能自己 + 顶级分类父级不可改 + 后代祖级链级联）</summary>
public sealed record UpdateFlowCategoryCommand(FlowCategoryBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>删除流程分类（默认分类/下级/流程定义占用 → 警告码 601）</summary>
public sealed record DeleteFlowCategoryCommand(long CategoryId) : ICommand<object?>, ITransactionalCommand;

/// <summary>
/// 新增 Handler：名称唯一 → 父分类存在 → 聚合工厂
/// （祖级列表 = 父 ancestors + parentId）。
/// </summary>
public sealed class AddFlowCategoryCommandHandler(IFlowCategoryRepository repository)
    : ICommandHandler<AddFlowCategoryCommand, object?>
{
    public async ValueTask<object?> Handle(AddFlowCategoryCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.ParentId is not { } parentId)
        {
            throw new ServiceException("父级流程分类id不能为空");
        }
        if (string.IsNullOrWhiteSpace(body.CategoryName))
        {
            throw new ServiceException("流程分类名称不能为空");
        }

        if (await repository.ExistsByNameAsync(body.CategoryName!, parentId, null, cancellationToken))
        {
            throw new ServiceException($"新增流程分类'{body.CategoryName}'失败，流程分类名称已存在");
        }

        var parent = await repository.GetAsync(parentId, cancellationToken) ?? throw new ServiceException("父级流程分类不存在!");
        // 单节点入口同样受层级上限约束，避免手工新增绕过批量导入的 8 层限制
        if (AncestorPath.DepthOf(parent.Ancestors) + 1 > TreeImportLimits.MaxDepth)
        {
            throw new ServiceException($"新增流程分类'{body.CategoryName}'失败，层级深度最多 {TreeImportLimits.MaxDepth} 层");
        }
        var entity = FlowCategory.Create(parentId, parent.Ancestors, body.CategoryName, body.OrderNum ?? 0);
        await repository.AddAsync(entity, cancellationToken);
        return null;
    }
}

/// <summary>
/// 修改 Handler
/// 名称唯一 → 上级不能自己 → 顶级分类不允许改父级 → 父级变更时重算祖级列表并级联后代。
/// </summary>
public sealed class UpdateFlowCategoryCommandHandler(IFlowCategoryRepository repository)
    : ICommandHandler<UpdateFlowCategoryCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateFlowCategoryCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.CategoryId is not { } categoryId)
        {
            throw new ServiceException("流程分类ID不能为空");
        }
        if (body.ParentId is not { } parentId)
        {
            throw new ServiceException("父级流程分类id不能为空");
        }
        if (string.IsNullOrWhiteSpace(body.CategoryName))
        {
            throw new ServiceException("流程分类名称不能为空");
        }

        var entity = await repository.GetAsync(categoryId, cancellationToken) ?? throw new ServiceException("流程分类不存在，无法修改");

        if (await repository.ExistsByNameAsync(body.CategoryName!, parentId, categoryId, cancellationToken))
        {
            throw new ServiceException($"修改流程分类'{body.CategoryName}'失败，流程分类名称已存在");
        }
        if (parentId == categoryId)
        {
            throw new ServiceException($"修改流程分类'{body.CategoryName}'失败，上级流程分类不能是自己");
        }

        var oldParentId = entity.ParentId;
        var oldAncestors = entity.Ancestors;
        var parentChanged = oldParentId != parentId;

        if (oldParentId == FlowCategory.RootParentId && parentChanged)
        {
            throw new ServiceException("不允许修改顶级分类的父级节点");
        }

        // 后代在迁移前一次性取出：既用于深度上限校验，也用于后续祖级链级联
        IReadOnlyList<FlowCategory>? children = null;
        if (parentChanged)
        {
            var newParent = await repository.GetAsync(parentId, cancellationToken) ?? throw new ServiceException("父级流程分类不存在!");

            children = await repository.GetDescendantsAsync(categoryId, cancellationToken);
            var targetDepth = AncestorPath.DepthOf(newParent.Ancestors) + 1;
            var maxRelativeDepth = children.Count == 0
                ? 0
                : children.Max(static child => AncestorPath.DepthOf(child.Ancestors))
                    - AncestorPath.DepthOf(oldAncestors);
            if (targetDepth + maxRelativeDepth > TreeImportLimits.MaxDepth)
            {
                throw new ServiceException($"修改流程分类'{body.CategoryName}'失败，层级深度最多 {TreeImportLimits.MaxDepth} 层");
            }

            entity.MoveTo(newParent);
        }

        var newAncestors = entity.Ancestors;
        entity.UpdateDetails(body.CategoryName, body.OrderNum ?? entity.OrderNum);

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }

        if (!parentChanged)
        {
            return null;
        }

        // 后代祖级链级联（源 updateCategoryChildren：只替换首次出现的旧前缀，后续层级保持不变）
        foreach (var child in children ?? [])
        {
            child.RebaseAncestors(oldAncestors, newAncestors);
            await repository.UpdateAsync(child, cancellationToken);
        }
        return null;
    }
}

/// <summary>删除 Handler：默认分类/存在下级/存在流程定义 → 业务警告（601）</summary>
public sealed class DeleteFlowCategoryCommandHandler(
    IFlowCategoryRepository repository,
    IResourceGrantService grants)
    : ICommandHandler<DeleteFlowCategoryCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteFlowCategoryCommand command, CancellationToken cancellationToken)
    {
        var categoryId = command.CategoryId;

        if (categoryId == FlowCategory.DefaultCategoryId)
        {
            throw new ServiceWarnException("默认流程分类,不允许删除");
        }
        if (await repository.ExistsChildAsync(categoryId, cancellationToken))
        {
            throw new ServiceWarnException("存在下级流程分类,不允许删除");
        }
        if (await repository.ExistsDefinitionAsync(categoryId, cancellationToken))
        {
            throw new ServiceWarnException("流程分类存在流程定义,不允许删除");
        }

        await grants.DeleteAsync(WorkflowResourceAccess.CategoryType, [categoryId], cancellationToken);
        if (await repository.DeleteAsync(categoryId, cancellationToken) == 0)
        {
            throw new ServiceException("流程分类不存在，无法删除");
        }
        return null;
    }
}
