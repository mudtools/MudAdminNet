using NSubstitute;

using MudAdmin.Api.Contracts.Documents.Excel;
using MudAdmin.Modules.DocumentLibrary.Application;
using MudAdmin.Modules.DocumentLibrary.Application.Ports;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.Modules.DocumentLibrary.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Excel;
using MudAdmin.SharedKernel.TreeImport;

namespace MudAdmin.Modules.DocumentLibrary.Tests;

/// <summary>
/// 文档分类批量导入用例：编码生成、层级边界、跨父重名、整批失败零落库与真实 SQLite 落库链路。
/// </summary>
public sealed class DocumentCategoryTreeImportTests : IAsyncLifetime
{
    private static readonly DateTime Now = new(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc);

    private readonly DocumentTestDatabase _database = new();
    private DocumentCategoryRepository _repository = null!;
    private DocumentCategoryTreeImportHandler _handler = null!;

    public Task InitializeAsync()
    {
        _database.InitializeAsync().GetAwaiter().GetResult();
        // 与生产一致：插入时回填雪花主键与审计字段，否则实体 Id=0 无法连续落库
        AuditAop.Register(_database.Fsql, new FixedTimeProvider(Now));
        _repository = new DocumentCategoryRepository(_database.Fsql);
        _handler = new DocumentCategoryTreeImportHandler(_repository, new FixedTimeProvider(Now),
            Substitute.For<IExcelImporter>());
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => _database.DisposeAsync();

    [Theory]
    [InlineData("Research & Dev!", "RESEARCHDEV")]
    [InlineData("a-b_c", "ABC")]
    [InlineData("!!!", "NODE")]
    [InlineData("", "NODE")]
    public void 编码生成应取ASCII字母数字大写并为空名兜底(string name, string expected)
    {
        var code = DocumentCategoryTreeImportHandler.GenerateUniqueCode(name, []);

        Assert.Equal(expected, code);
    }

    [Fact]
    public void 编码生成应在冲突时追加序号()
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "DOCS" };

        var first = DocumentCategoryTreeImportHandler.GenerateUniqueCode("docs", taken);
        Assert.Equal("DOCS-002", first);
        taken.Add(first);

        Assert.Equal("DOCS-003", DocumentCategoryTreeImportHandler.GenerateUniqueCode("DOCS", taken));
    }

    [Fact]
    public async Task 文本预览应产出自动补齐树并回显生成的编码()
    {
        var preview = await _handler.Handle(
            new PreviewDocumentCategoryImportTextCommand("A/B/C"), CancellationToken.None);

        Assert.Empty(preview.Errors);
        Assert.Equal(3, preview.Nodes.Count);
        Assert.True(preview.Nodes[0].IsSupplement);
        Assert.Equal("C", preview.Nodes[2].Name);
        Assert.Equal("C", preview.Nodes[2].Code);
        Assert.All(preview.Nodes, node => Assert.False(string.IsNullOrWhiteSpace(node.Code)));
    }

    [Fact]
    public async Task 确认导入应逐层落库并维护父子关系与排序()
    {
        var result = await _handler.Handle(
            new ImportDocumentCategoryTreeTextCommand("A\nA/B\nA/B/C"), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(3, result.SuccessRows);

        var all = await _repository.ListAsync();
        Assert.Equal(3, all.Count);
        var root = all.Single(item => item.Name == "A");
        var middle = all.Single(item => item.Name == "B");
        var leaf = all.Single(item => item.Name == "C");

        Assert.Equal(0, root.ParentId);
        Assert.Equal(root.Id, middle.ParentId);
        Assert.Equal(middle.Id, leaf.ParentId);
        var expectedSorts = new[] { 1, 1, 1 };
        Assert.Equal(expectedSorts, new[] { root.Sort, middle.Sort, leaf.Sort });
    }

    [Fact]
    public async Task 八层路径应通过而九层应整批拒绝且零落库()
    {
        var allowed = string.Join("/", Enumerable.Range(1, TreeImportLimits.MaxDepth));
        var ok = await _handler.Handle(
            new ImportDocumentCategoryTreeTextCommand(allowed), CancellationToken.None);
        Assert.True(ok.Success);
        Assert.Equal(TreeImportLimits.MaxDepth, ok.SuccessRows);

        var tooDeep = string.Join("/", Enumerable.Range(1, TreeImportLimits.MaxDepth + 1));
        var rejected = await _handler.Handle(
            new ImportDocumentCategoryTreeTextCommand(tooDeep), CancellationToken.None);
        Assert.False(rejected.Success);
        Assert.Contains(rejected.Errors, error => error.Code == TreeImportErrorCodes.DepthExceeded);
    }

    [Fact]
    public async Task 含非法行的批次应零落库()
    {
        var result = await _handler.Handle(
            new ImportDocumentCategoryTreeTextCommand("A\nA//B\nA/B"), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, error => error.Code == TreeImportErrorCodes.PathInvalid);
        Assert.Empty(await _repository.ListAsync());
    }

    [Fact]
    public async Task 跨父级同名应允许且同父级同名应拒绝()
    {
        var crossParent = await _handler.Handle(
            new ImportDocumentCategoryTreeTextCommand("A/X\nB/X"), CancellationToken.None);
        Assert.True(crossParent.Success);
        Assert.Equal(4, (await _repository.ListAsync()).Count);

        var sameParent = await _handler.Handle(
            new ImportDocumentCategoryTreeTextCommand("P/X\nP/x"), CancellationToken.None);
        Assert.False(sameParent.Success,
            string.Join("; ", sameParent.Errors.Select(error => $"{error.RowNumber}:{error.Code}:{error.Message}")));
        Assert.Contains(TreeImportErrorCodes.DuplicateInSheet,
            sameParent.Errors.Select(error => error.Code));
    }

    [Fact]
    public async Task 同名节点编码应在本批内去重()
    {
        var result = await _handler.Handle(
            new ImportDocumentCategoryTreeTextCommand("A/NODE\nB/NODE"), CancellationToken.None);

        Assert.True(result.Success);
        var all = await _repository.ListAsync();
        Assert.Equal(4, all.Count);
        var leafCodes = all.Where(item => item.Name == "NODE").Select(item => item.Code).ToList();
        Assert.Equal(2, leafCodes.Count);
        Assert.Equal(2, leafCodes.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains(leafCodes, code => code.StartsWith("NODE-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 生成编码应避开库内既有编码()
    {
        var existing = DocumentCategory.Create(0, "既有分类", "DOCS", null, null, 1, null, Now);
        existing.Id = 9001;
        await _repository.AddAsync(existing);

        var result = await _handler.Handle(
            new ImportDocumentCategoryTreeTextCommand("Docs"), CancellationToken.None);

        Assert.True(result.Success);
        var created = (await _repository.ListAsync()).Single(item => item.Name == "Docs");
        Assert.Equal("DOCS-002", created.Code);
    }

    [Fact]
    public async Task 已存在叶节点路径应报重复且不改写库()
    {
        var existing = DocumentCategory.Create(0, "归档", "ARCHIVE", null, null, 1, null, Now);
        existing.Id = 9002;
        await _repository.AddAsync(existing);

        var result = await _handler.Handle(
            new ImportDocumentCategoryTreeTextCommand("归档"), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, error => error.Code == TreeImportErrorCodes.DuplicateExisting);
    }

    [Fact]
    public async Task 编码冲突导致父级失败时子节点应安全跳过且不抛异常()
    {
        var existing = DocumentCategory.Create(0, "既有分类", "DOCS", null, null, 1, null, Now);
        existing.Id = 9003;
        await _repository.AddAsync(existing);

        var importer = Substitute.For<IExcelImporter>();
        importer.Import<DocumentCategoryImportRowVo>(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(new ExcelReadResult<DocumentCategoryImportRowVo>(
            [
                new() { RowNumber = 2, Path = "文档", Code = "DOCS" },
                new() { RowNumber = 3, Path = "文档/子级" },
            ],
            []));
        var handler = new DocumentCategoryTreeImportHandler(_repository, new FixedTimeProvider(Now), importer);

        var preview = await handler.Handle(
            new PreviewDocumentCategoryImportCommand([]), CancellationToken.None);

        Assert.Empty(preview.Nodes);
        Assert.Equal(0, preview.ValidRows);
        Assert.Equal(2, preview.ErrorCount);
        Assert.Contains(preview.Errors,
            error => error.Code == TreeImportErrorCodes.CodeDuplicate && error.RowNumber == 2);
        // 父级未通过校验：子节点不得再触发 KeyNotFoundException，而是登记 PATH_INVALID
        Assert.Contains(preview.Errors,
            error => error.Code == TreeImportErrorCodes.PathInvalid && error.RowNumber == 3);
    }

    [Fact]
    public async Task 选填字段非法行应被排除在规划之外()
    {
        var importer = Substitute.For<IExcelImporter>();
        importer.Import<DocumentCategoryImportRowVo>(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(new ExcelReadResult<DocumentCategoryImportRowVo>(
            [
                new() { RowNumber = 2, Path = "A", Description = new string('x', 501) },
                new() { RowNumber = 3, Path = "B" },
            ],
            []));
        var handler = new DocumentCategoryTreeImportHandler(_repository, new FixedTimeProvider(Now), importer);

        var preview = await handler.Handle(
            new PreviewDocumentCategoryImportCommand([]), CancellationToken.None);

        Assert.Equal(2, preview.TotalRows);
        Assert.Equal(1, preview.ValidRows);
        var node = Assert.Single(preview.Nodes);
        Assert.Equal("B", node.Name);
        var error = Assert.Single(preview.Errors);
        Assert.Equal(TreeImportErrorCodes.FieldTooLong, error.Code);
        Assert.Equal(2, error.RowNumber);
    }
}
