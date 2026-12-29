using FreeSql.Aop;
using FreeSql;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.Modules.Workflow.Persistence;
using MudAdmin.Modules.Workflow.ReadModels;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Exceptions;
using NSubstitute;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>表单分类领域规则（与流程分类同构的祖级链与名称约束，不触达数据库）</summary>
public class FlowFormCategoryDomainTests
{
    [Fact]
    public void 新增_祖级列表应拼接父级祖先与父级ID()
    {
        var child = FlowFormCategory.Create(100, "0", "假勤表单", 0);

        Assert.Equal(100, child.ParentId);
        Assert.Equal("0,100", child.Ancestors);
    }

    [Fact]
    public void 新增_顶级分类祖级列表只保留根()
    {
        var root = FlowFormCategory.Create(FlowFormCategory.RootParentId, "0", "顶级表单", 0);

        Assert.Equal(FlowFormCategory.RootAncestors, root.Ancestors);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void 新增_名称不能为空(string? categoryName)
        => Assert.Throws<DomainException>(() => FlowFormCategory.Create(0, "0", categoryName, 0));

    [Fact]
    public void 新增_名称超长应拒绝()
    {
        var tooLong = new string('表', FlowFormCategory.MaxCategoryNameLength + 1);

        Assert.Throws<DomainException>(() => FlowFormCategory.Create(0, "0", tooLong, 0));
    }

    [Fact]
    public void 迁移父级_后代祖级链应只替换首次出现的前缀()
    {
        // 与 FlowCategory.RebaseAncestors 同语义：只替换首个旧前缀，保留更深层级
        var child = new FlowFormCategory { CategoryId = 102, ParentId = 101, Ancestors = "0,100,101,102" };

        child.RebaseAncestors("0,100,101", "0,200");

        Assert.Equal("0,200,102", child.Ancestors);
    }
}

/// <summary>
/// 表单分类读写（Sqlite 临时库）：同级重名、父级迁移级联、删除守卫、树组树与分页含后代筛选。
/// </summary>
public sealed class FlowFormCategorySqliteTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_wf_form_category_{Guid.NewGuid():N}.db");
    private long _idSeed;
    private IFreeSql _fsql = null!;
    private FlowFormCategoryRepository _categories = null!;
    private FlowFormRepository _forms = null!;
    private AddFlowFormCategoryCommandHandler _add = null!;
    private UpdateFlowFormCategoryCommandHandler _update = null!;
    private DeleteFlowFormCategoryCommandHandler _delete = null!;

    public Task InitializeAsync()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .Build();
        new WorkflowEntityMappings().Apply(_fsql);
        // 生产由 FreeSqlConfigurator 的雪花 AOP 填充主键；测试用递增序号替代
        _fsql.Aop.AuditValue += (_, e) =>
        {
            if (e.AuditValueType is AuditValueType.Insert or AuditValueType.InsertOrUpdate
                && e.Column.Attribute?.IsPrimary == true
                && e.Property.PropertyType == typeof(long)
                && e.Value is 0L)
            {
                e.Value = Interlocked.Increment(ref _idSeed);
            }
        };
        _fsql.CodeFirst.SyncStructure<FlowFormCategory>();
        _fsql.CodeFirst.SyncStructure<FlowForm>();
        _fsql.CodeFirst.SyncStructure<FlowFormVersionRecord>();
        _categories = new FlowFormCategoryRepository(_fsql);
        _forms = new FlowFormRepository(_fsql, TimeProvider.System, Substitute.For<ITransactionState>());
        _add = new AddFlowFormCategoryCommandHandler(_categories);
        _update = new UpdateFlowFormCategoryCommandHandler(_categories);
        _delete = new DeleteFlowFormCategoryCommandHandler(_categories);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _fsql.Dispose();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
        return Task.CompletedTask;
    }

    private async Task<FlowFormCategory> AddAsync(string name, long parentId = 0)
    {
        await _add.Handle(new AddFlowFormCategoryCommand(new FlowFormCategoryBo
        {
            CategoryName = name,
            ParentId = parentId
        }), CancellationToken.None);
        return (await _categories.GetAllAsync()).Single(item => item.CategoryName == name && item.ParentId == parentId);
    }

    [Fact]
    public async Task 新增_同级重名拒绝_不同父级可同名()
    {
        var root = await AddAsync("行政表单");

        var ex = await Assert.ThrowsAsync<ServiceException>(() => AddAsync("行政表单"));
        Assert.Contains("已存在", ex.Message);

        await AddAsync("行政表单", root.CategoryId);
    }

    [Fact]
    public async Task 新增子分类_祖级链继承父级()
    {
        var root = await AddAsync("人事表单");
        var child = await AddAsync("请假表单", root.CategoryId);

        Assert.Equal($"0,{root.CategoryId}", child.Ancestors);
    }

    [Fact]
    public async Task 修改_顶级分类不允许改父级()
    {
        var first = await AddAsync("甲");
        var second = await AddAsync("乙");

        var ex = await Assert.ThrowsAsync<ServiceException>(async () => await _update.Handle(
            new UpdateFlowFormCategoryCommand(new FlowFormCategoryBo
            {
                CategoryId = first.CategoryId,
                ParentId = second.CategoryId,
                CategoryName = first.CategoryName
            }), CancellationToken.None));
        Assert.Contains("不允许修改顶级", ex.Message);
    }

    [Fact]
    public async Task 修改_迁移子分类应级联后代祖级链()
    {
        var oldRoot = await AddAsync("旧根");
        var newRoot = await AddAsync("新根");
        var child = await AddAsync("子", oldRoot.CategoryId);
        var grandchild = await AddAsync("孙", child.CategoryId);

        await _update.Handle(new UpdateFlowFormCategoryCommand(new FlowFormCategoryBo
        {
            CategoryId = child.CategoryId,
            ParentId = newRoot.CategoryId,
            CategoryName = child.CategoryName
        }), CancellationToken.None);

        var movedChild = await _categories.GetAsync(child.CategoryId);
        var movedGrandchild = await _categories.GetAsync(grandchild.CategoryId);
        Assert.Equal(newRoot.CategoryId, movedChild!.ParentId);
        Assert.Equal($"0,{newRoot.CategoryId}", movedChild.Ancestors);
        Assert.Equal($"0,{newRoot.CategoryId},{child.CategoryId}", movedGrandchild!.Ancestors);
    }

    [Fact]
    public async Task 修改_上级不能选择自己的下级()
    {
        var root = await AddAsync("根");
        var middle = await AddAsync("中", root.CategoryId);
        var leaf = await AddAsync("叶", middle.CategoryId);

        var ex = await Assert.ThrowsAsync<ServiceException>(async () => await _update.Handle(
            new UpdateFlowFormCategoryCommand(new FlowFormCategoryBo
            {
                CategoryId = middle.CategoryId,
                ParentId = leaf.CategoryId,
                CategoryName = middle.CategoryName
            }), CancellationToken.None));
        Assert.Contains("下级", ex.Message);
    }

    [Fact]
    public async Task 删除_存在下级分类拒绝()
    {
        var root = await AddAsync("有子级");
        await AddAsync("下级", root.CategoryId);

        var ex = await Assert.ThrowsAsync<ServiceWarnException>(async () => await _delete.Handle(
            new DeleteFlowFormCategoryCommand(root.CategoryId), CancellationToken.None));
        Assert.Contains("存在下级", ex.Message);
    }

    [Fact]
    public async Task 删除_分类下存在表单拒绝()
    {
        var root = await AddAsync("有表单");
        var form = FlowForm.Create("leave", "请假表单", FlowForm.TypeInternal, null, null, root.CategoryId);
        form.Id = 1;
        await _forms.AddAsync(form, FlowFormVersionRecord.CreateDraft(1, 1, null));

        var ex = await Assert.ThrowsAsync<ServiceWarnException>(async () => await _delete.Handle(
            new DeleteFlowFormCategoryCommand(root.CategoryId), CancellationToken.None));
        Assert.Contains("存在表单", ex.Message);
    }

    [Fact]
    public async Task 树查询_按父级组树()
    {
        var root = await AddAsync("根");
        var child = await AddAsync("子", root.CategoryId);

        var tree = await new GetFlowFormCategoryTreeQueryHandler(_categories)
            .Handle(new GetFlowFormCategoryTreeQuery(), CancellationToken.None);

        var rootNode = Assert.Single(tree);
        Assert.Equal(root.CategoryId, rootNode.Id);
        Assert.Equal(child.CategoryId, Assert.Single(rootNode.Children).Id);
    }

    [Fact]
    public async Task 分页按分类筛选_包含后代分类()
    {
        var root = await AddAsync("根");
        var child = await AddAsync("子", root.CategoryId);
        var sibling = await AddAsync("旁支");

        await AddFormAsync(1, child.CategoryId);
        await AddFormAsync(2, sibling.CategoryId);
        await AddFormAsync(3, null);

        var (total, rows) = await _forms.GetPageAsync(
            new FlowFormQueryBo { CategoryId = root.CategoryId }, new PageQuery(), CancellationToken.None);

        Assert.Equal(1, total);
        Assert.Equal(1L, Assert.Single(rows).Id);
    }

    private async Task AddFormAsync(long id, long? categoryId)
    {
        var form = FlowForm.Create($"form_{id}", $"表单{id}", FlowForm.TypeInternal, null, null, categoryId);
        form.Id = id;
        await _forms.AddAsync(form, FlowFormVersionRecord.CreateDraft(id, 1, null));
    }
}
