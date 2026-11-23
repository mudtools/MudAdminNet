using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>新增表单分类（名称同父级唯一）</summary>
public sealed record AddFlowFormCategoryCommand(FlowFormCategoryBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改表单分类（名称唯一 + 上级不能自己 + 顶级不改父级 + 后代祖级链级联）</summary>
public sealed record UpdateFlowFormCategoryCommand(FlowFormCategoryBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>删除表单分类（存在下级或表单占用时拒绝）</summary>
public sealed record DeleteFlowFormCategoryCommand(long CategoryId) : ICommand<object?>, ITransactionalCommand;

/// <summary>新增 Handler：名称唯一 → 父分类存在（顶级靠 0 占位）→ 聚合工厂</summary>
public sealed class AddFlowFormCategoryCommandHandler(IFlowFormCategoryRepository repository)
    : ICommandHandler<AddFlowFormCategoryCommand, object?>
{
    public async ValueTask<object?> Handle(AddFlowFormCategoryCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var parentId = body.ParentId ?? FlowFormCategory.RootParentId;
        if (string.IsNullOrWhiteSpace(body.CategoryName))
        {
            throw new ServiceException("表单分类名称不能为空");
        }
        if (await repository.ExistsByNameAsync(body.CategoryName.Trim(), parentId, null, cancellationToken))
        {
            throw new ServiceException($"新增表单分类'{body.CategoryName}'失败，表单分类名称已存在");
        }

        var parentAncestors = FlowFormCategory.RootAncestors;
        if (parentId != FlowFormCategory.RootParentId)
        {
            var parent = await repository.GetAsync(parentId, cancellationToken)
                         ?? throw new ServiceException("父级表单分类不存在!");
            parentAncestors = parent.Ancestors;
        }
        var entity = FlowFormCategory.Create(parentId, parentAncestors, body.CategoryName, body.OrderNum ?? 0);
        await repository.AddAsync(entity, cancellationToken);
        return null;
    }
}

/// <summary>修改 Handler：名称唯一 → 上级不能自己 → 顶级不改父级 → 迁移时级联后代祖级链</summary>
public sealed class UpdateFlowFormCategoryCommandHandler(IFlowFormCategoryRepository repository)
    : ICommandHandler<UpdateFlowFormCategoryCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateFlowFormCategoryCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.CategoryId is not { } categoryId)
        {
            throw new ServiceException("表单分类ID不能为空");
        }
        var parentId = body.ParentId ?? FlowFormCategory.RootParentId;
        if (string.IsNullOrWhiteSpace(body.CategoryName))
        {
            throw new ServiceException("表单分类名称不能为空");
        }

        var entity = await repository.GetAsync(categoryId, cancellationToken)
                     ?? throw new ServiceException("表单分类不存在，无法修改");
        if (await repository.ExistsByNameAsync(body.CategoryName.Trim(), parentId, categoryId, cancellationToken))
        {
            throw new ServiceException($"修改表单分类'{body.CategoryName}'失败，表单分类名称已存在");
        }
        if (parentId == categoryId)
        {
            throw new ServiceException($"修改表单分类'{body.CategoryName}'失败，上级表单分类不能是自己");
        }

        var oldParentId = entity.ParentId;
        var oldAncestors = entity.Ancestors;
        var parentChanged = oldParentId != parentId;
        if (oldParentId == FlowFormCategory.RootParentId && parentChanged)
        {
            throw new ServiceException("不允许修改顶级表单分类的父级节点");
        }
        if (parentChanged)
        {
            if ((await repository.GetDescendantsAsync(categoryId, cancellationToken))
                .Any(item => item.CategoryId == parentId))
            {
                throw new ServiceException("上级表单分类不能选择自己的下级");
            }
            var newParent = await repository.GetAsync(parentId, cancellationToken)
                            ?? throw new ServiceException("父级表单分类不存在!");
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

        foreach (var child in await repository.GetDescendantsAsync(categoryId, cancellationToken))
        {
            child.RebaseAncestors(oldAncestors, newAncestors);
            await repository.UpdateAsync(child, cancellationToken);
        }
        return null;
    }
}

/// <summary>删除 Handler：存在下级分类或分类下有表单时拒绝</summary>
public sealed class DeleteFlowFormCategoryCommandHandler(IFlowFormCategoryRepository repository)
    : ICommandHandler<DeleteFlowFormCategoryCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteFlowFormCategoryCommand command, CancellationToken cancellationToken)
    {
        if (await repository.ExistsChildAsync(command.CategoryId, cancellationToken))
        {
            throw new ServiceWarnException("存在下级表单分类,不允许删除");
        }
        if (await repository.ExistsFormAsync(command.CategoryId, cancellationToken))
        {
            throw new ServiceWarnException("表单分类下存在表单,不允许删除");
        }
        if (await repository.DeleteAsync(command.CategoryId, cancellationToken) == 0)
        {
            throw new ServiceException("表单分类不存在，无法删除");
        }
        return null;
    }
}
