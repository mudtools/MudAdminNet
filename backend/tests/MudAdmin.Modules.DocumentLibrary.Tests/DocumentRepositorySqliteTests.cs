using FreeSql;

using NSubstitute;

using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.DocumentLibrary.Domain;
using MudAdmin.Modules.DocumentLibrary.Events;
using MudAdmin.Modules.DocumentLibrary.Persistence;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.DocumentLibrary.Tests;

public sealed class DocumentRepositorySqliteTests : IAsyncLifetime
{
    private static readonly DateTime Now = new(2026, 11, 30, 4, 0, 0, DateTimeKind.Utc);
    private readonly DocumentTestDatabase _database = new();
    private DocumentRepository _repository = null!;

    public Task InitializeAsync()
    {
        _database.InitializeAsync().GetAwaiter().GetResult();
        _repository = new DocumentRepository(_database.Fsql, TimeProvider.System,
            Substitute.For<ITransactionState>());
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task 文档更新应按版本CAS成功递增并拒绝过期实体()
    {
        var document = DocumentRow(100);
        await _repository.AddAsync(document);
        var stale = (await _repository.GetAsync(100))!;

        document.Name = "第一次修改";
        Assert.True(await _repository.UpdateAsync(document, Now.AddMinutes(1)));
        Assert.Equal(2, document.Version);

        stale.Name = "过期页面修改";
        Assert.False(await _repository.UpdateAsync(stale, Now.AddMinutes(2)));
        var current = await _repository.GetAsync(100);
        Assert.Equal("第一次修改", current!.Name);
        Assert.Equal(2, current.Version);
    }

    [Fact]
    public async Task 文档锁定应拒绝非事务调用并在SQLite事务内通过写锁路径读取()
    {
        var state = Substitute.For<ITransactionState>();
        state.IsActive.Returns(false);
        var inactive = new DocumentRepository(_database.Fsql, TimeProvider.System, state);
        await inactive.AddAsync(DocumentRow(240));

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await inactive.GetForUpdateAsync(240));

        using var manager = new UnitOfWorkManager(_database.Fsql);
        using var unitOfWork = manager.Begin(Propagation.Required);
        unitOfWork.GetOrBeginTransaction();
        state.IsActive.Returns(true);
        var transactional = new DocumentRepository(manager.Orm, TimeProvider.System, state);

        Assert.NotNull(await transactional.GetForUpdateAsync(240));
        Assert.Null(await transactional.GetForUpdateAsync(999));
        unitOfWork.Commit();
    }

    [Fact]
    public async Task ACL整批替换应在同一版本CAS下删除旧授权并写入新授权()
    {
        var document = DocumentRow(110);
        await _repository.AddAsync(document);
        await _database.Fsql.Insert(new DocumentPermission
        {
            Id = 1, DocumentId = 110, SubjectType = DocumentPermissionSubjects.User, SubjectId = 2,
            CanView = true, CreateTime = Now
        }).ExecuteAffrowsAsync();
        var stale = (await _repository.GetAsync(110))!;
        var replacement = new[]
        {
            Permission(2, 110, DocumentPermissionSubjects.Dept, 3, canView: false, canDownload: true)
        };

        await _repository.ReplacePermissionsAsync(document, replacement, Now.AddMinutes(1));

        Assert.Equal(2, document.Version);
        var rows = await _database.Fsql.Select<DocumentPermission>().Where(a => a.DocumentId == 110).ToListAsync();
        var row = Assert.Single(rows);
        Assert.Equal(DocumentPermissionSubjects.Dept, row.SubjectType);
        Assert.Equal(3, row.SubjectId);
        Assert.False(row.CanView);
        Assert.True(row.CanDownload);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(async () =>
            await _repository.ReplacePermissionsAsync(stale,
                [Permission(3, 110, DocumentPermissionSubjects.Role, 4)], Now.AddMinutes(2)));
        Assert.Equal(1, await _database.Fsql.Select<DocumentPermission>().Where(a => a.DocumentId == 110).CountAsync());
    }

    [Fact]
    public async Task ACL替换后续写入失败应回滚版本与旧授权()
    {
        var document = DocumentRow(120);
        await _repository.AddAsync(document);
        await _database.Fsql.Insert(Permission(4, 120, DocumentPermissionSubjects.User, 2)).ExecuteAffrowsAsync();
        await _database.Fsql.Ado.ExecuteNonQueryAsync(
            "CREATE TRIGGER fail_document_permission_insert BEFORE INSERT ON document_permission " +
            "BEGIN SELECT RAISE(ABORT, 'forced permission failure'); END;");

        try
        {
            using var manager = new UnitOfWorkManager(_database.Fsql);
            using var uow = manager.Begin(Propagation.Required);
            uow.GetOrBeginTransaction();
            var transactional = new DocumentRepository(manager.Orm, TimeProvider.System,
                Substitute.For<ITransactionState>());
            var loaded = (await transactional.GetAsync(120))!;
            var error = await Assert.ThrowsAnyAsync<Exception>(async () =>
                await transactional.ReplacePermissionsAsync(loaded,
                    [Permission(5, 120, DocumentPermissionSubjects.Role, 9)], Now.AddMinutes(1)));
            Assert.Contains("forced permission failure", error.ToString(), StringComparison.OrdinalIgnoreCase);
            uow.Rollback();
        }
        finally
        {
            await _database.Fsql.Ado.ExecuteNonQueryAsync("DROP TRIGGER IF EXISTS fail_document_permission_insert");
        }

        var current = await _repository.GetAsync(120);
        Assert.Equal(1, current!.Version);
        var permission = await _database.Fsql.Select<DocumentPermission>().Where(a => a.DocumentId == 120).FirstAsync();
        Assert.Equal(2, permission.SubjectId);
        Assert.Equal(DocumentPermissionSubjects.User, permission.SubjectType);
    }

    [Fact]
    public async Task 分享并发访问计数应原子自增且不超过上限()
    {
        var share = await InsertShareAsync(200, maxVisit: 5);
        var repository = new DocumentShareRepository(_database.Fsql, TimeProvider.System);

        var results = await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => Task.Run(async () =>
            await repository.TryIncrementVisitAsync(share.Id, Now, CancellationToken.None))));

        Assert.Equal(5, results.Count(result => result));
        Assert.Equal(27, results.Count(result => !result));
        var current = await repository.GetAsync(share.Id);
        Assert.Equal(5, current!.VisitCount);
    }

    [Fact]
    public async Task 取消过期或耗尽分享不应增加访问计数()
    {
        var cancelled = await InsertShareAsync(210, maxVisit: null);
        cancelled.Cancel(1, Now.AddMinutes(-1));
        await _database.Fsql.Update<DocumentShare>()
            .Set(a => a.CancelledBy, cancelled.CancelledBy)
            .Set(a => a.CancelledTime, cancelled.CancelledTime)
            .Where(a => a.Id == cancelled.Id).ExecuteAffrowsAsync();
        var expired = await InsertShareAsync(211, maxVisit: null);
        expired.ExpireTime = Now;
        await _database.Fsql.Update<DocumentShare>().Set(a => a.ExpireTime, expired.ExpireTime)
            .Where(a => a.Id == expired.Id).ExecuteAffrowsAsync();
        var exhausted = await InsertShareAsync(212, maxVisit: 1);
        exhausted.VisitCount = 1;
        await _database.Fsql.Update<DocumentShare>().Set(a => a.VisitCount, exhausted.VisitCount)
            .Where(a => a.Id == exhausted.Id).ExecuteAffrowsAsync();
        var repository = new DocumentShareRepository(_database.Fsql, TimeProvider.System);

        Assert.False(await repository.TryIncrementVisitAsync(210, Now));
        Assert.False(await repository.TryIncrementVisitAsync(211, Now));
        Assert.False(await repository.TryIncrementVisitAsync(212, Now));
        Assert.Equal(0, (await repository.GetAsync(210))!.VisitCount);
        Assert.Equal(0, (await repository.GetAsync(211))!.VisitCount);
        Assert.Equal(1, (await repository.GetAsync(212))!.VisitCount);
    }

    [Fact]
    public async Task 彻底删除应清理全部子数据且只产生一次OSS清理事件()
    {
        var document = DocumentRow(220);
        document.SoftDelete(1, Now.AddMinutes(-1));
        await _repository.AddAsync(document);
        await _database.Fsql.Insert(new DocumentTag { Id = 1, Name = "标签", CreateTime = Now }).ExecuteAffrowsAsync();
        await _database.Fsql.Insert(new DocumentTagBinding { DocumentId = 220, TagId = 1 }).ExecuteAffrowsAsync();
        await _database.Fsql.Insert(Permission(6, 220, DocumentPermissionSubjects.User, 2)).ExecuteAffrowsAsync();
        await InsertShareAsync(221, maxVisit: null, documentId: 220);
        await _database.Fsql.Insert(new DocumentAccessLog
        {
            Id = 7, DocumentId = 220, ShareId = 221, Action = "SharePreview", CreateTime = Now
        }).ExecuteAffrowsAsync();

        Assert.True(await _repository.PurgeAsync(document));
        Assert.False(await _repository.PurgeAsync(document));

        Assert.Null(await _database.Fsql.Select<Document>().Where(a => a.Id == 220).FirstAsync());
        Assert.Equal(0, await _database.Fsql.Select<DocumentTagBinding>().Where(a => a.DocumentId == 220).CountAsync());
        Assert.Equal(0, await _database.Fsql.Select<DocumentPermission>().Where(a => a.DocumentId == 220).CountAsync());
        Assert.Equal(0, await _database.Fsql.Select<DocumentShare>().Where(a => a.DocumentId == 220).CountAsync());
        Assert.Equal(0, await _database.Fsql.Select<DocumentAccessLog>().Where(a => a.DocumentId == 220).CountAsync());
        var domainEvent = Assert.IsType<DocumentPurgedEvent>(Assert.Single(document.DomainEvents));
        Assert.Equal(220, domainEvent.DocumentId);
        Assert.Equal(1220, domainEvent.OssId);
    }

    [Fact]
    public async Task 到期删除查询应使用严格小于边界并限制批次()
    {
        var cutoff = Now.AddDays(-30);
        await InsertDeletedAsync(230, cutoff.AddTicks(-1));
        await InsertDeletedAsync(231, cutoff);
        await InsertDeletedAsync(232, cutoff.AddTicks(1));

        var first = await _repository.ListExpiredDeletedIdsAsync(cutoff, 1);
        Assert.Equal(new long[] { 230 }, first);
        await _database.Fsql.Delete<Document>().Where(a => a.Id == 230).ExecuteAffrowsAsync();
        var second = await _repository.ListExpiredDeletedIdsAsync(cutoff, 10);

        Assert.Empty(second);
    }

    private async Task<DocumentShare> InsertShareAsync(long id, long? maxVisit, long documentId = 1)
    {
        var share = DocumentShare.Create(documentId, null, Now.AddDays(1), maxVisit, Now);
        share.Id = id;
        await _database.Fsql.Insert(share).ExecuteAffrowsAsync();
        return share;
    }

    private async Task InsertDeletedAsync(long id, DateTime deletedTime)
    {
        var document = DocumentRow(id);
        document.SoftDelete(1, deletedTime);
        await _repository.AddAsync(document);
    }

    private static DocumentPermission Permission(long id, long documentId, string subjectType, long subjectId,
        bool canView = true, bool canDownload = false) => new()
    {
        Id = id,
        DocumentId = documentId,
        SubjectType = subjectType,
        SubjectId = subjectId,
        CanView = canView,
        CanDownload = canDownload,
        CreateTime = Now
    };

    private static Document DocumentRow(long id) => new()
    {
        Id = id,
        Name = $"文档{id}",
        Code = $"DOC_{id}",
        CategoryId = 1,
        OssId = id + 1000,
        FileSuffix = ".txt",
        ContentType = "text/plain",
        FileSize = 10,
        Status = DocumentStatuses.Draft,
        OwnerId = 1,
        OwnerDeptId = 5,
        DelFlag = "0",
        CreateTime = Now,
        Version = 1
    };
}
