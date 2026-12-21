using System.Text.Json;

using FreeSql;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.Platform.Serialization.Encryption;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.AiKnowledge.Tests.Persistence;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class McpSqliteTestGroup
{
    public const string Name = "MCP SQLite";
}

[Collection(McpSqliteTestGroup.Name)]
public sealed class AiMcpServerSqliteTests : IDisposable
{
    private const string AesPassword = "0123456789abcdef";
    private const string HeaderSecret = "Bearer mcp-super-secret";

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_mcp_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly SysAiMcpServerRepository _repository;
    private readonly AiAgentMcpStore _store;

    public AiMcpServerSqliteTests()
    {
        SnowflakeId.Initialize();
        File.Copy(SqliteSchemaTemplate.Get(GetType().FullName, fsql =>
        {
            new AiAssetEntityMappings().Configure(fsql);
            fsql.CodeFirst.SyncStructure<SysAiMcpServer>();
            fsql.CodeFirst.SyncStructure<SysAiAgentVersion>();
        }), _dbPath, overwrite: true);
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .UseNoneCommandParameter(true)
            .Build();
        new AiAssetEntityMappings().Configure(_fsql);
        _fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        AuditAop.Register(_fsql, TimeProvider.System);
        EncryptFieldAop.Register(_fsql, new EncryptorManager(Options.Create(new EncryptionOptions
        {
            Enabled = true,
            Algorithm = EncryptAlgorithm.Aes,
            Encode = EncryptEncode.Base64,
            Password = AesPassword
        })));
        _store = new AiAgentMcpStore(_fsql, new SnowflakeIdGenerator());
        _store.EnsureSchemaAsync().GetAwaiter().GetResult();
        _repository = new SysAiMcpServerRepository(_fsql);
    }

    public void Dispose()
    {
        _fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task MCP服务应加密落库且查询与运行时目录正确投影()
    {
        var server = await AddServerAsync();
        var raw = ReadRawHeaders(server.Id);
        Assert.StartsWith(EncryptFieldAttribute.EncryptHeader, raw);
        Assert.DoesNotContain(HeaderSecret, raw);

        var loaded = await _repository.GetAsync(server.Id);
        Assert.NotNull(loaded);
        Assert.Equal(HeaderSecret, SysAiMcpServer.ParseHeaders(loaded.HeadersJson)["Authorization"]);
        Assert.NotNull(loaded.CreateTime);

        var detail = await new GetSysAiMcpServerQueryHandler(_fsql)
            .Handle(new GetSysAiMcpServerQuery(server.Id), default);
        Assert.NotNull(detail);
        Assert.Equal(["Authorization"], detail.HeaderNames);
        var response = JsonSerializer.Serialize(detail);
        Assert.DoesNotContain(HeaderSecret, response);
        Assert.DoesNotContain("HeadersJson", response);

        var directory = new AiMcpServerDirectory(_repository);
        var connection = Assert.Single(await directory.ListEnabledAsync());
        Assert.Equal(HeaderSecret, connection.Headers["Authorization"]);
        Assert.Equal(server.Id, connection.Id);
    }

    [Fact]
    public async Task MCP服务更新与删除应使用强CAS并保留加密()
    {
        var server = await AddServerAsync();
        var stale = await _repository.GetAsync(server.Id);
        var current = await _repository.GetAsync(server.Id);
        Assert.NotNull(stale);
        Assert.NotNull(current);

        current.UpdateDetails(null, null,
            new Dictionary<string, string> { ["Authorization"] = "Bearer rotated-secret" }, false, null, null);
        Assert.True(await _repository.UpdateAsync(current));
        Assert.Equal(2, current.Version);
        Assert.StartsWith(EncryptFieldAttribute.EncryptHeader, ReadRawHeaders(server.Id));
        Assert.DoesNotContain("rotated-secret", ReadRawHeaders(server.Id));

        stale!.MarkExpectedVersion(1);
        stale.UpdateDetails(null, null, null, false, "过期修改", null);
        Assert.False(await _repository.UpdateAsync(stale));
        Assert.Equal(1, stale.Version);
        Assert.False(await _repository.DeleteAsync(stale));
        Assert.Equal("0", stale.DelFlag);

        var saved = await _repository.GetAsync(server.Id);
        Assert.NotNull(saved);
        Assert.Null(saved.Description);
        Assert.Equal("Bearer rotated-secret", SysAiMcpServer.ParseHeaders(saved.HeadersJson)["Authorization"]);
        Assert.True(await _repository.DeleteAsync(saved));
        Assert.Null(await _repository.GetAsync(server.Id));
        Assert.True(await _repository.ExistsByNameAsync(server.Name));
    }

    [Fact]
    public async Task MCP服务名称唯一索引应包含逻辑删除墓碑()
    {
        var server = await AddServerAsync();
        Assert.True(await _repository.DeleteAsync(server));

        var duplicate = SysAiMcpServer.Create(server.Name, "https://example.com/mcp", null, null, null);
        duplicate.Id = 10_001;
        await Assert.ThrowsAnyAsync<Exception>(() => _repository.AddAsync(duplicate));
    }

    [Fact]
    public async Task 智能体MCP引用应去重复制且删除服务前检查引用()
    {
        var first = await AddServerAsync();
        var second = SysAiMcpServer.Create("mcp-second", "https://example.com/second", null, null, null);
        second.Id = 10_002;
        await _repository.AddAsync(second);
        var sourceVersion = await AddVersionAsync(20_001, 1);
        var targetVersion = await AddVersionAsync(20_002, 2);
        using var uow = _fsql.CreateUnitOfWork();
        var store = new AiAgentMcpStore(uow.Orm, new SnowflakeIdGenerator());
        var repository = new SysAiMcpServerRepository(uow.Orm);

        await store.ReplaceServerRefsAsync(sourceVersion.Id, [first.Id, first.Id]);
        Assert.Equal([first.Id], await store.GetServerIdsAsync(sourceVersion.Id));
        await store.CopyServerRefsAsync(sourceVersion.Id, targetVersion.Id);
        Assert.Equal([first.Id], await store.GetServerIdsAsync(targetVersion.Id));
        Assert.True(await store.HasReferencesAsync(first.Id));
        Assert.False(await store.HasReferencesAsync(second.Id));

        var duplicate = SysAiAgentMcpRef.Create(sourceVersion.Id, first.Id, 99_999);
        duplicate.Id = 30_001;
        await Assert.ThrowsAnyAsync<Exception>(() => uow.Orm.Insert(duplicate).ExecuteAffrowsAsync());

        var deleteHandler = new DeleteSysAiMcpServerCommandHandler(repository, store);
        await Assert.ThrowsAsync<ServiceException>(async () => await deleteHandler.Handle(
            new DeleteSysAiMcpServerCommand([first.Id], [1]), default).AsTask());
        Assert.NotNull(await repository.GetAsync(first.Id));

        await store.ReplaceServerRefsAsync(sourceVersion.Id, []);
        await store.ReplaceServerRefsAsync(targetVersion.Id, []);
        Assert.False(await store.HasReferencesAsync(first.Id));
        await deleteHandler.Handle(new DeleteSysAiMcpServerCommand([first.Id], [1]), default);
        Assert.Null(await repository.GetAsync(first.Id));
        uow.Commit();
    }

    [Fact]
    public async Task 草稿引用应拒绝不存在或已停用的服务且失败不清空原引用()
    {
        var first = await AddServerAsync();
        var version = await AddVersionAsync(20_003, 3);
        using var uow = _fsql.CreateUnitOfWork();
        var store = new AiAgentMcpStore(uow.Orm, new SnowflakeIdGenerator());
        var repository = new SysAiMcpServerRepository(uow.Orm);
        await store.ReplaceServerRefsAsync(version.Id, [first.Id]);

        await Assert.ThrowsAsync<DomainException>(() =>
            store.ReplaceServerRefsAsync(version.Id, [9_999_999]));
        Assert.Equal([first.Id], await store.GetServerIdsAsync(version.Id));

        first.ChangeStatus(SystemConstants.Disable);
        Assert.True(await repository.UpdateAsync(first));
        await Assert.ThrowsAsync<DomainException>(() =>
            store.ReplaceServerRefsAsync(version.Id, [first.Id]));
        Assert.Equal([first.Id], await store.GetServerIdsAsync(version.Id));
        uow.Commit();
    }

    [Fact]
    public async Task 并发新增引用与删除服务不得产生悬空引用或丢失保护()
    {
        var server = await AddServerAsync();
        var version = await AddVersionAsync(20_004, 4);

        async Task<bool> ExecuteAsync(Func<IRepositoryUnitOfWork, Task> action)
        {
            try
            {
                using var uow = _fsql.CreateUnitOfWork();
                await action(uow);
                uow.Commit();
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        var replaceTask = ExecuteAsync(async uow =>
        {
            var store = new AiAgentMcpStore(uow.Orm, new SnowflakeIdGenerator());
            await store.ReplaceServerRefsAsync(version.Id, [server.Id]);
        });
        var deleteTask = ExecuteAsync(async uow =>
        {
            var repository = new SysAiMcpServerRepository(uow.Orm);
            var store = new AiAgentMcpStore(uow.Orm, new SnowflakeIdGenerator());
            var handler = new DeleteSysAiMcpServerCommandHandler(repository, store);
            await handler.Handle(new DeleteSysAiMcpServerCommand([server.Id], [1]), default);
        });

        var results = await Task.WhenAll(replaceTask, deleteTask);
        Assert.Contains(true, results);
        Assert.False(results.All(succeeded => succeeded));
        var remaining = await _repository.GetAsync(server.Id);
        var store = new AiAgentMcpStore(_fsql, new SnowflakeIdGenerator());
        var hasReference = await store.HasReferencesAsync(server.Id);
        Assert.True(remaining is not null || !hasReference);
        if (hasReference)
        {
            Assert.NotNull(remaining);
        }
    }

    private async Task<SysAiMcpServer> AddServerAsync()
    {
        var server = SysAiMcpServer.Create("mcp-docs", "https://example.com/mcp",
            new Dictionary<string, string> { ["Authorization"] = HeaderSecret }, null, null);
        server.Id = 10_000;
        await _repository.AddAsync(server);
        return server;
    }

    private async Task<SysAiAgentVersion> AddVersionAsync(long id, int versionNo)
    {
        const string config = "{}";
        var version = SysAiAgentVersion.CreateDraft(1, versionNo, config, AiAgentConfigJson.ComputeHash(config));
        version.Id = id;
        await _fsql.Insert(version).ExecuteAffrowsAsync();
        return version;
    }

    private string ReadRawHeaders(long id)
    {
        var table = _fsql.CodeFirst.GetTableByEntity(typeof(SysAiMcpServer))!;
        var primary = table.Primarys.First().Attribute?.Name ?? "id";
        var column = table.Columns.Values.First(item => item.CsName == nameof(SysAiMcpServer.HeadersJson));
        var columnName = column.Attribute?.Name ?? column.CsName;
        using var raw = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .Build();
        return raw.Ado.Query<string>($"select \"{columnName}\" from \"{table.DbName}\" where \"{primary}\" = @id",
            new { id }).FirstOrDefault() ?? string.Empty;
    }
}
