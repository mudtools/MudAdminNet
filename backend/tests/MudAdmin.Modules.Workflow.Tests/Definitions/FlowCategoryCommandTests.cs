using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.TreeImport;
using NSubstitute;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 流程分类单节点用例：名称唯一之外，新增/迁移同样受 8 层上限约束（与批量导入口径一致）。
/// </summary>
public sealed class FlowCategoryCommandTests
{
    [Fact]
    public async Task 新增超过八层应拒绝()
    {
        var repository = Substitute.For<IFlowCategoryRepository>();
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), null, Arg.Any<CancellationToken>())
            .Returns(false);
        // 父级位于第 8 层，新子节点将是第 9 层
        repository.GetAsync(100L, Arg.Any<CancellationToken>())
            .Returns(FlowCategory.Create(0, "0,1,2,3,4,5,6,7", "上级", 1));

        var handler = new AddFlowCategoryCommandHandler(repository);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddFlowCategoryCommand(new FlowCategoryBo
            {
                ParentId = 100,
                CategoryName = "子级",
                OrderNum = 1
            }), CancellationToken.None));

        Assert.Equal($"新增流程分类'子级'失败，层级深度最多 {TreeImportLimits.MaxDepth} 层", ex.Message);
        await repository.DidNotReceive().AddAsync(Arg.Any<FlowCategory>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 迁移使子树超过八层应拒绝()
    {
        var entity = new FlowCategory
        {
            CategoryId = 101,
            ParentId = 200,
            Ancestors = "0,200",
            CategoryName = "研发一组"
        };
        var child = new FlowCategory
        {
            CategoryId = 102,
            ParentId = 101,
            Ancestors = "0,200,101",
            CategoryName = "研发二组"
        };

        var repository = Substitute.For<IFlowCategoryRepository>();
        repository.GetAsync(101L, Arg.Any<CancellationToken>()).Returns(entity);
        repository.ExistsByNameAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(false);
        // 新父级位于第 7 层：迁移后原子节点深度为 7+1+1=9
        repository.GetAsync(300L, Arg.Any<CancellationToken>())
            .Returns(FlowCategory.Create(0, "0,1,2,3,4,5,6", "新上级", 1));
        repository.GetDescendantsAsync(101L, Arg.Any<CancellationToken>()).Returns([child]);

        var handler = new UpdateFlowCategoryCommandHandler(repository);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateFlowCategoryCommand(new FlowCategoryBo
            {
                CategoryId = 101,
                ParentId = 300,
                CategoryName = "研发一组",
                OrderNum = 1
            }), CancellationToken.None));

        Assert.Equal($"修改流程分类'研发一组'失败，层级深度最多 {TreeImportLimits.MaxDepth} 层", ex.Message);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<FlowCategory>(), Arg.Any<CancellationToken>());
    }
}
