using NSubstitute;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.TreeImport;

using MudAdmin.UnitTests.Testing;

namespace MudAdmin.UnitTests.SystemManagement.Rbac;

/// <summary>
/// 部门批量导入用例：预览/落库/回滚语义、祖先链、排序、权限与停用父级。
/// 仓储为内存替身（只实现导入链路用到的方法），Excel 通道使用真实导入适配器。
/// </summary>
public class SysDeptTreeImportHandlerTests
{
    private static readonly string[] ImportHeaders = ["节点路径", "排序", "部门类别", "联系电话", "邮箱"];

    private readonly FakeSysDeptRepository _repository = new();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly ICacheStore _cache = Substitute.For<ICacheStore>();

    private SysDeptTreeImportHandler CreateHandler()
        => new(_repository, _currentUser, _cache, ExcelTestSupport.CreateImporter());

    [Fact]
    public async Task 文本预览应产出自动补齐树()
    {
        var preview = await CreateHandler().Handle(
            new PreviewSysDeptImportTextCommand("A/B/C"), CancellationToken.None);

        Assert.Empty(preview.Errors);
        Assert.Equal(3, preview.Nodes.Count);
        var expectedDepths = new[] { 1, 2, 3 };
        Assert.Equal(expectedDepths, preview.Nodes.Select(node => node.Depth));
        Assert.True(preview.Nodes[0].IsSupplement);
        Assert.False(preview.Nodes[2].IsSupplement);
    }

    [Fact]
    public async Task 确认导入应逐层落库并维护祖级链()
    {
        var result = await CreateHandler().Handle(
            new ImportSysDeptTreeTextCommand("A\nA/B\nA/B/C"), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(3, result.SuccessRows);
        Assert.Equal(3, _repository.All.Count);

        var root = _repository.All.Single(item => item.DeptName == "A");
        var middle = _repository.All.Single(item => item.DeptName == "B");
        var leaf = _repository.All.Single(item => item.DeptName == "C");

        Assert.Equal(root.DeptId, middle.ParentId);
        Assert.Equal(middle.DeptId, leaf.ParentId);
        Assert.Contains(root.DeptId.ToString(System.Globalization.CultureInfo.InvariantCulture), middle.Ancestors!);
        Assert.Contains(middle.DeptId.ToString(System.Globalization.CultureInfo.InvariantCulture), leaf.Ancestors!);
        var expectedOrders = new[] { 1, 1, 1 };
        Assert.Equal(expectedOrders, new[] { root.OrderNum, middle.OrderNum, leaf.OrderNum });
    }

    [Fact]
    public async Task Excel通道应回填行号并按路径落库()
    {
        var bytes = ExcelTestSupport.Build(ImportHeaders,
            row =>
            {
                row.CreateCell(0).SetCellValue("研发中心/平台组");
                row.CreateCell(2).SetCellValue("RD");
            });

        var result = await CreateHandler().Handle(new ImportSysDeptTreeCommand(bytes), CancellationToken.None);

        Assert.True(result.Success);
        var leaf = _repository.All.Single(item => item.DeptName == "平台组");
        Assert.Equal("RD", leaf.DeptCategory);
        Assert.Equal(2, _repository.All.Count);
    }

    [Fact]
    public async Task 与库内叶子同名应整批拒绝且零落库()
    {
        _repository.Seed(SysDept.Create(0, "A", null, 1, null, null, null, null, "0"));

        var result = await CreateHandler().Handle(
            new ImportSysDeptTreeTextCommand("A"), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("DUPLICATE_EXISTING", Assert.Single(result.Errors).Code);
        Assert.Single(_repository.All);
    }

    [Fact]
    public async Task 存在任一行非法时合法行也不得落库()
    {
        var result = await CreateHandler().Handle(
            new ImportSysDeptTreeTextCommand("A/B\nX//Y"), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, error => error.Code == "PATH_INVALID" && error.RowNumber == 2);
        Assert.Empty(_repository.All);
    }

    [Fact]
    public async Task 同批次重复节点应报错且不落库()
    {
        var result = await CreateHandler().Handle(
            new ImportSysDeptTreeTextCommand("A/B\nA/b"), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("DUPLICATE_IN_SHEET", Assert.Single(result.Errors).Code);
        Assert.Empty(_repository.All);
    }

    [Fact]
    public async Task 上级已停用应报PARENT_DISABLED()
    {
        _repository.Seed(SysDept.Create(0, "A", null, 1, null, null, null, null, "0"));
        var stored = _repository.All[0];
        stored.Status = SystemConstants.Disable;

        var result = await CreateHandler().Handle(
            new ImportSysDeptTreeTextCommand("A/B"), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("PARENT_DISABLED", Assert.Single(result.Errors).Code);
        Assert.Single(_repository.All);
    }

    [Fact]
    public async Task 非管理员应对不可见父级报DATA_SCOPE_DENIED()
    {
        _currentUser.IsAdmin.Returns(false);
        _repository.Visible = _ => false;

        var result = await CreateHandler().Handle(
            new ImportSysDeptTreeTextCommand("A/B"), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("DATA_SCOPE_DENIED", Assert.Single(result.Errors).Code);
        Assert.Empty(_repository.All);
    }

    [Fact]
    public async Task 同名墓碑应被清理后允许重建()
    {
        var tombstone = SysDept.Create(0, "A", null, 1, null, null, null, null, "0");
        tombstone.DelFlag = "1";
        _repository.Seed(tombstone);

        var result = await CreateHandler().Handle(
            new ImportSysDeptTreeTextCommand("A"), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Single(_repository.All);
        Assert.Equal("0", _repository.All[0].DelFlag);
    }

    [Fact]
    public async Task 超过单批行数上限应结构化拒绝并定位首个超限行()
    {
        var text = string.Join('\n', Enumerable.Range(1, TreeImportLimits.MaxRows + 1)
            .Select(number => $"D{number}"));

        var result = await CreateHandler().Handle(
            new ImportSysDeptTreeTextCommand(text), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(TreeImportLimits.MaxRows + 1, result.TotalRows);
        var error = Assert.Single(result.Errors);
        Assert.Equal(TreeImportErrorCodes.TooManyRows, error.Code);
        Assert.Equal(TreeImportLimits.MaxRows + 1, error.RowNumber);
        Assert.Empty(_repository.All);
    }

    [Fact]
    public async Task 停用父级的多个子节点应只报首个引用行()
    {
        _repository.Seed(SysDept.Create(0, "A", null, 1, null, null, null, null, "0"));
        _repository.All[0].Status = SystemConstants.Disable;

        var result = await CreateHandler().Handle(
            new ImportSysDeptTreeTextCommand("X\nA/B\nA/C"), CancellationToken.None);

        Assert.False(result.Success);
        var error = Assert.Single(result.Errors);
        Assert.Equal(TreeImportErrorCodes.ParentDisabled, error.Code);
        // 首行合法但与错误无关；错误落在首个引用该父级的节点行（第 2 行）
        Assert.Equal(2, error.RowNumber);
        Assert.Single(_repository.All);
    }

    /// <summary>仅实现导入链路用到的成员，其余抛异常避免误用。</summary>
    private sealed class FakeSysDeptRepository : ISysDeptRepository
    {
        private long _nextId = 1000;

        public Func<long, bool>? Visible { get; set; } = _ => true;

        public List<SysDept> All { get; } = [];

        public void Seed(SysDept dept)
        {
            dept.DeptId = _nextId++;
            All.Add(dept);
        }

        public Task<IReadOnlyList<SysDept>> ListAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<SysDept>>(All.Where(item => item.DelFlag != "1").ToList());

        public Task<int> PurgeDeletedAsync(long parentId, string deptName, CancellationToken ct = default)
        {
            var removed = All.RemoveAll(item => item.DelFlag == "1" && item.ParentId == parentId
                                                      && item.DeptName == deptName);
            return Task.FromResult(removed);
        }

        public Task AddAsync(SysDept entity, CancellationToken ct = default)
        {
            entity.DeptId = _nextId++;
            All.Add(entity);
            return Task.CompletedTask;
        }

        public Task<bool> IsVisibleAsync(long deptId, CancellationToken ct = default)
            => Task.FromResult(Visible?.Invoke(deptId) ?? true);

        public Task<SysDept?> GetAsync(long deptId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<SysDept>> GetByIdsAsync(IReadOnlyCollection<long> deptIds,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<SysDept>> GetDescendantsAsync(long deptId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> ExistsByNameAsync(string deptName, long parentId, long? excludeId = null,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> IsUsableAsync(long deptId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> UpdateAsync(SysDept entity, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<int> DeleteAsync(long deptId, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
