using NSubstitute;

using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.TreeImport;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 流程分类批量导入用例：自动补齐、逐层落库与祖级链、墓碑清理、重复行零落库。
/// </summary>
public sealed class FlowCategoryTreeImportTests
{
    private readonly FakeFlowCategoryRepository _repository = new();
    private readonly FlowCategoryTreeImportHandler _handler;

    public FlowCategoryTreeImportTests()
    {
        _handler = new FlowCategoryTreeImportHandler(_repository, Substitute.For<IExcelImporter>());
    }

    [Fact]
    public async Task 文本预览应产出自动补齐树()
    {
        var preview = await _handler.Handle(
            new PreviewFlowCategoryImportTextCommand("A/B/C"), CancellationToken.None);

        Assert.Empty(preview.Errors);
        Assert.Equal(3, preview.Nodes.Count);
        Assert.True(preview.Nodes[0].IsSupplement);
        Assert.False(preview.Nodes[2].IsSupplement);
    }

    [Fact]
    public async Task 确认导入应逐层落库并维护祖级链()
    {
        var result = await _handler.Handle(
            new ImportFlowCategoryTreeTextCommand("A\nA/B\nA/B/C"), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(3, result.SuccessRows);
        Assert.Equal(3, _repository.All.Count);

        var root = _repository.All.Single(item => item.CategoryName == "A");
        var middle = _repository.All.Single(item => item.CategoryName == "B");
        var leaf = _repository.All.Single(item => item.CategoryName == "C");

        Assert.Equal(FlowCategory.RootParentId, root.ParentId);
        Assert.Equal(root.CategoryId, middle.ParentId);
        Assert.Equal(middle.CategoryId, leaf.ParentId);
        Assert.Contains(root.CategoryId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            middle.Ancestors!.Split(','));
        Assert.Contains(middle.CategoryId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            leaf.Ancestors!.Split(','));
    }

    [Fact]
    public async Task 排序应优先使用显式值缺省按同级自增()
    {
        var result = await _handler.Handle(
            new ImportFlowCategoryTreeTextCommand("A\nB"), CancellationToken.None);

        Assert.True(result.Success);
        var expectedOrders = new[] { 1, 2 };
        Assert.Equal(expectedOrders,
            _repository.All.OrderBy(item => item.CategoryName).Select(item => item.OrderNum));
    }

    [Fact]
    public async Task 同名墓碑应被清理后允许重建()
    {
        _repository.SeedDeleted(9001, FlowCategory.RootParentId, "归档");

        var result = await _handler.Handle(
            new ImportFlowCategoryTreeTextCommand("归档"), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Empty(_repository.Deleted);
        Assert.Contains(_repository.All, item => item.CategoryName == "归档" && item.CategoryId != 9001);
    }

    [Fact]
    public async Task 已存在叶节点路径应拒绝且零落库()
    {
        _repository.AddExisting(FlowCategory.Create(0, null, "审批", 1));

        var result = await _handler.Handle(
            new ImportFlowCategoryTreeTextCommand("审批"), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, error => error.Code == TreeImportErrorCodes.DuplicateExisting);
        Assert.Single(_repository.All);
    }

    [Fact]
    public async Task 超过单批行数上限应结构化拒绝且不触碰仓储()
    {
        var text = string.Join('\n', Enumerable.Range(1, TreeImportLimits.MaxRows + 1)
            .Select(number => $"C{number}"));

        var result = await _handler.Handle(
            new ImportFlowCategoryTreeTextCommand(text), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(TreeImportLimits.MaxRows + 1, result.TotalRows);
        var error = Assert.Single(result.Errors);
        Assert.Equal(TreeImportErrorCodes.TooManyRows, error.Code);
        Assert.Equal(TreeImportLimits.MaxRows + 1, error.RowNumber);
        Assert.Empty(_repository.All);
    }

    private sealed class FakeFlowCategoryRepository : IFlowCategoryRepository
    {
        private long _nextId = 5000;

        public List<FlowCategory> All { get; } = [];

        public List<FlowCategory> Deleted { get; } = [];

        public void AddExisting(FlowCategory category)
        {
            category.CategoryId = _nextId++;
            All.Add(category);
        }

        public void SeedDeleted(long id, long parentId, string name)
        {
            Deleted.Add(new FlowCategory
            {
                CategoryId = id,
                ParentId = parentId,
                CategoryName = name,
                Ancestors = FlowCategory.RootAncestors,
                DelFlag = "1"
            });
        }

        public Task<IReadOnlyList<FlowCategory>> ListAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<FlowCategory>>(All.ToList());

        public Task<int> PurgeDeletedAsync(long parentId, string categoryName, CancellationToken ct = default)
        {
            var removed = Deleted.RemoveAll(item => item.ParentId == parentId && item.CategoryName == categoryName);
            return Task.FromResult(removed);
        }

        public Task AddAsync(FlowCategory entity, CancellationToken ct = default)
        {
            entity.CategoryId = _nextId++;
            All.Add(entity);
            return Task.CompletedTask;
        }

        public Task<FlowCategory?> GetAsync(long categoryId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<FlowCategory>> GetListAsync(long? categoryId, long? parentId, string? categoryName,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<FlowCategory>> GetDescendantsAsync(long categoryId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> ExistsByNameAsync(string categoryName, long parentId, long? excludeId = null,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> ExistsChildAsync(long categoryId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> ExistsDefinitionAsync(long categoryId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> UpdateAsync(FlowCategory entity, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<int> DeleteAsync(long categoryId, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
