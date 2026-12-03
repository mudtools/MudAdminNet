using MudAdmin.Modules.DocumentLibrary.Application;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.Modules.DocumentLibrary.Dtos;
using MudAdmin.Modules.DocumentLibrary.Persistence;
using MudAdmin.Modules.DocumentLibrary.ReadModels;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.DocumentLibrary.Tests;

/// <summary>标签名称唯一：写库前给出业务提示，避免落到唯一索引抛数据库异常。</summary>
public sealed class DocumentTagCrudTests : IAsyncLifetime
{
    private static readonly DateTime Now = new(2026, 11, 30, 4, 0, 0, DateTimeKind.Utc);
    private readonly DocumentTestDatabase _database = new();

    public Task InitializeAsync() => _database.InitializeAsync();

    public Task DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task 新增标签重名应在写库前拒绝()
    {
        await _database.Fsql.Insert(Tag(1, "合同")).ExecuteAffrowsAsync();
        var handler = new CreateDocumentTagCommandHandler(Repository(), new FixedTimeProvider(Now));

        var error = await Assert.ThrowsAsync<ServiceException>(async () => await handler.Handle(
            new CreateDocumentTagCommand(new DocumentTagBo { Name = " 合同 ", Color = "#1677ff" }),
            CancellationToken.None));

        Assert.Contains("标签名称已存在", error.Message, StringComparison.Ordinal);
        Assert.Equal(1, await _database.Fsql.Select<DocumentTag>().CountAsync());
    }

    [Fact]
    public async Task 修改标签重名应拒绝且不改动原值()
    {
        await _database.Fsql.Insert(Tag(1, "合同")).ExecuteAffrowsAsync();
        await _database.Fsql.Insert(Tag(2, "发票")).ExecuteAffrowsAsync();
        var handler = new UpdateDocumentTagCommandHandler(Repository(), new FixedTimeProvider(Now));

        var error = await Assert.ThrowsAsync<ServiceException>(async () => await handler.Handle(
            new UpdateDocumentTagCommand(new DocumentTagBo { Id = 2, Name = "合同", Color = "#ff0000" }),
            CancellationToken.None));

        Assert.Contains("标签名称已存在", error.Message, StringComparison.Ordinal);
        var stored = await Repository().GetAsync(2);
        Assert.Equal("发票", stored!.Name);
    }

    [Fact]
    public async Task 标签列表应返回使用数量与修改记录时间()
    {
        await _database.Fsql.Insert(Tag(1, "合同")).ExecuteAffrowsAsync();
        await _database.Fsql.Insert(Tag(2, "发票")).ExecuteAffrowsAsync();
        await _database.Fsql.Insert(new DocumentTagBinding { DocumentId = 10, TagId = 1 }).ExecuteAffrowsAsync();
        var handler = new GetTagPageQueryHandler(_database.Fsql, Repository());

        var page = await handler.Handle(new GetTagPageQuery(new MudAdmin.Api.Contracts.Querying.PageQuery(), null),
            CancellationToken.None);

        Assert.Equal(2, page.Total);
        var contract = Assert.Single(page.Rows, row => row.Id == 1);
        Assert.Equal(1, contract.UseCount);
        Assert.Equal(Now, contract.CreateTime);
        Assert.Equal(0, Assert.Single(page.Rows, row => row.Id == 2).UseCount);
    }

    private DocumentTagRepository Repository() => new(_database.Fsql, TimeProvider.System);

    private static DocumentTag Tag(long id, string name) => new()
    {
        Id = id,
        Name = name,
        Color = "#1677ff",
        CreateTime = Now
    };
}
