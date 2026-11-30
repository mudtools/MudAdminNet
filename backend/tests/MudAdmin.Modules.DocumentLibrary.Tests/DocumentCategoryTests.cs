using MudAdmin.Modules.DocumentLibrary.Application;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.Modules.DocumentLibrary.Dtos;
using MudAdmin.Modules.DocumentLibrary.Persistence;
using MudAdmin.Modules.DocumentLibrary.ReadModels;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.DocumentLibrary.Tests;

public sealed class DocumentCategoryTests : IAsyncLifetime
{
    private static readonly DateTime Now = new(2026, 11, 30, 4, 0, 0, DateTimeKind.Utc);
    private readonly DocumentTestDatabase _database = new();

    public Task InitializeAsync() => _database.InitializeAsync();

    public Task DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public void 分类深度应允许第8层但拒绝第9层()
    {
        var chain = Enumerable.Range(1, 8).Select(id => Category(id, id == 1 ? 0 : id - 1)).ToArray();

        DocumentCategory.ValidatePlacement(9, 7, chain);
        var error = Assert.Throws<DomainException>(() => DocumentCategory.ValidatePlacement(9, 8, chain));
        Assert.Contains("不能超过 8 层", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 分类移动应拒绝自父节点缺失父节点与间接成环()
    {
        var categories = new[] { Category(1, 0), Category(2, 1), Category(3, 2) };

        Assert.Throws<DomainException>(() => DocumentCategory.ValidatePlacement(1, 1, categories));
        Assert.Throws<DomainException>(() => DocumentCategory.ValidatePlacement(1, 2, categories));
        Assert.Throws<DomainException>(() => DocumentCategory.ValidatePlacement(1, 3, categories));
        Assert.Throws<DomainException>(() => DocumentCategory.ValidatePlacement(4, 99, categories));
        Assert.Throws<DomainException>(() => DocumentCategory.ValidatePlacement(4, -1, categories));
        DocumentCategory.ValidatePlacement(4, 0, categories);
    }

    [Fact]
    public void 内置分类不可修改且更新时再次校验父节点()
    {
        var system = Category(1, 0);
        system.IsSystem = 1;
        Assert.Throws<DomainException>(() => system.EnsureMutable());

        var root = Category(2, 0);
        var child = Category(3, 2);
        var error = Assert.Throws<DomainException>(() => root.Update("root", "ROOT", null, null, 0, null, 3, [root, child]));
        Assert.Contains("自身或其子节点", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, root.ParentId);
    }

    [Fact]
    public async Task 非空分类存在子分类时禁止删除()
    {
        var root = Category(10, 0);
        var child = Category(11, 10);
        await _database.Fsql.Insert(root).ExecuteAffrowsAsync();
        await _database.Fsql.Insert(child).ExecuteAffrowsAsync();
        var handler = new DeleteDocumentCategoryCommandHandler(new DocumentCategoryRepository(_database.Fsql, TimeProvider.System));

        var error = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new DeleteDocumentCategoryCommand(10), CancellationToken.None));

        Assert.Contains("子分类或文档", error.Message, StringComparison.Ordinal);
        Assert.NotNull(await _database.Fsql.Select<DocumentCategory>().Where(a => a.Id == 10).FirstAsync());
    }

    [Fact]
    public async Task 非空分类存在文档时禁止删除()
    {
        await _database.Fsql.Insert(Category(20, 0)).ExecuteAffrowsAsync();
        await _database.Fsql.Insert(DocumentRow(30, 20)).ExecuteAffrowsAsync();
        var handler = new DeleteDocumentCategoryCommandHandler(new DocumentCategoryRepository(_database.Fsql, TimeProvider.System));

        var error = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new DeleteDocumentCategoryCommand(20), CancellationToken.None));

        Assert.Contains("子分类或文档", error.Message, StringComparison.Ordinal);
        Assert.NotNull(await _database.Fsql.Select<Document>().Where(a => a.Id == 30).FirstAsync());
    }

    [Fact]
    public async Task 分类树应挂载子分类且保持根节点排序()
    {
        await _database.Fsql.Insert(Category(12, 0)).ExecuteAffrowsAsync();
        await _database.Fsql.Insert(Category(11, 0)).ExecuteAffrowsAsync();
        await _database.Fsql.Insert(Category(13, 11)).ExecuteAffrowsAsync();
        var handler = new GetCategoryTreeQueryHandler(new DocumentCategoryRepository(_database.Fsql, TimeProvider.System));

        var tree = await handler.Handle(new GetCategoryTreeQuery(), CancellationToken.None);

        Assert.Equal([11L, 12L], tree.Select(a => a.Id));
        var child = Assert.Single(tree[0].Children);
        Assert.Equal(13, child.Id);
    }

    [Fact]
    public async Task 分类编码应统一大写并由唯一索引阻止重复()
    {
        var repository = new DocumentCategoryRepository(_database.Fsql, TimeProvider.System);
        var first = DocumentCategory.Create(0, "财务", "finance", null, null, 40, null, Now);
        first.Id = 40;
        await repository.AddAsync(first);
        Assert.Equal("FINANCE", first.Code);

        var duplicate = DocumentCategory.Create(0, "财务重复", "FINANCE", null, null, 41, null, Now);
        duplicate.Id = 41;
        await Assert.ThrowsAnyAsync<Exception>(async () => await repository.AddAsync(duplicate));
        Assert.Equal(1, await _database.Fsql.Select<DocumentCategory>().CountAsync());
    }

    private static DocumentCategory Category(long id, long parentId, string? code = null) => new()
    {
        Id = id,
        ParentId = parentId,
        Name = $"分类{id}",
        Code = code ?? $"CATEGORY_{id}",
        Sort = (int)id,
        Version = 1,
        CreateTime = Now
    };

    private static Document DocumentRow(long id, long categoryId) => new()
    {
        Id = id,
        Name = $"文档{id}",
        Code = $"DOC_{id}",
        CategoryId = categoryId,
        OssId = id + 1000,
        FileSuffix = ".txt",
        ContentType = "text/plain",
        FileSize = 10,
        Status = DocumentStatuses.Draft,
        OwnerId = 1,
        DelFlag = "0",
        CreateTime = Now,
        Version = 1
    };
}
