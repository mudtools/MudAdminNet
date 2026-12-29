using FreeSql;
using Microsoft.Data.Sqlite;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.Modules.AiKnowledge.Persistence.Stores;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Modules.AiKnowledge.Tests.Testing;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.AiKnowledge.Tests.Persistence;

/// <summary>
/// 切块管线持久化：版本号库内递增、同库版本唯一、仅启用态可绑定生效。
/// </summary>
public sealed class AiKnowledgeChunkPipelineStoreSqliteTests : IDisposable
{
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"mudadmin_ai_chunk_pipeline_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;
    private readonly AiKnowledgeChunkPipelineStore _store;

    public AiKnowledgeChunkPipelineStoreSqliteTests()
    {
        File.Copy(SqliteSchemaTemplate.Get(GetType().FullName, fsql =>
        {
            new AiKnowledgeEntityMappings().Apply(fsql);
            fsql.CodeFirst.SyncStructure<AiKnowledgeBase>();
            fsql.CodeFirst.SyncStructure<AiKnowledgeChunkPipeline>();
        }), _dbPath, overwrite: true);
        _fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false).Build();
        new AiKnowledgeEntityMappings().Apply(_fsql);
        _fsql.GlobalFilter.Apply<LogicalDeleteEntity>("DelFlag", a => a.DelFlag == "0");
        _store = new AiKnowledgeChunkPipelineStore(_fsql);
    }

    public void Dispose()
    {
        _fsql.Dispose();
        SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }

    [Fact]
    public async Task 版本号应按库递增且从1开始()
    {
        await AddPipelineAsync(knowledgeId: 100, id: 1, version: 1);
        await AddPipelineAsync(knowledgeId: 100, id: 2, version: 2);

        Assert.Equal(3, await _store.NextVersionAsync(100));
        // 其它库的既有版本不影响本库计数。
        await AddPipelineAsync(knowledgeId: 200, id: 3, version: 1);
        Assert.Equal(3, await _store.NextVersionAsync(100));
        Assert.Equal(2, await _store.NextVersionAsync(200));
        Assert.Equal(1, await _store.NextVersionAsync(300));
    }

    [Fact]
    public async Task 同一库的同一版本号应被唯一索引拒绝()
    {
        await AddPipelineAsync(knowledgeId: 100, id: 1, version: 1);

        // FreeSql 会把底层 SQLite 错误包装为普通 Exception，断言消息以确认命中唯一索引而非其他约束。
        var exception = await Record.ExceptionAsync(() => AddPipelineAsync(knowledgeId: 100, id: 2, version: 1));
        Assert.NotNull(exception);
        Assert.Contains("UNIQUE constraint failed", exception!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 仅启用且已绑定的管线可生效()
    {
        var enabled = await AddPipelineAsync(knowledgeId: 100, id: 10, version: 1);
        var disabled = await AddPipelineAsync(knowledgeId: 101, id: 11, version: 1);
        disabled.SetEnabled(false);
        await _fsql.Update<AiKnowledgeChunkPipeline>().Set(a => a.Enabled, false)
            .Where(a => a.Id == disabled.Id).ExecuteAffrowsAsync();

        await BindAsync(100, enabled.Id);
        await BindAsync(101, disabled.Id);

        var active = await _store.ListActiveAsync([100, 101], default);
        var row = Assert.Single(active);
        Assert.Equal(enabled.Id, row.Id);

        Assert.NotNull(await _store.GetActiveAsync(100));
        Assert.Null(await _store.GetActiveAsync(101));
        Assert.Null(await _store.GetAsync(disabled.Id));
    }

    [Fact]
    public async Task 列表与绑定读取应按库过滤()
    {
        await AddPipelineAsync(knowledgeId: 100, id: 21, version: 1);
        await AddPipelineAsync(knowledgeId: 100, id: 22, version: 2);
        await AddPipelineAsync(knowledgeId: 200, id: 23, version: 1);

        var rows = await _store.ListAsync(100);
        Assert.Equal([21L, 22L], rows.Select(row => row.Id));
        Assert.Empty(await _store.ListAsync(300));
    }

    private async Task<AiKnowledgeChunkPipeline> AddPipelineAsync(long knowledgeId, long id, int version)
    {
        var entity = AiKnowledgeChunkPipeline.Create(knowledgeId, $"管线{version}", AiKnowledgeChunkPipeline.KindTemplate,
            "{\"version\":1}", null, version, new string('a', 64));
        entity.Id = id;
        await _store.AddAsync(entity);
        return entity;
    }

    private async Task BindAsync(long knowledgeId, long pipelineVersionId)
    {
        var knowledge = await _fsql.Select<AiKnowledgeBase>().Where(a => a.Id == knowledgeId).FirstAsync();
        if (knowledge is null)
        {
            var created = AiKnowledgeBase.Create("测试库", null, "embedding-model", 1, $"KB{knowledgeId}");
            created.Id = knowledgeId;
            created.ActivePipelineVersionId = pipelineVersionId;
            await _fsql.Insert(created).ExecuteAffrowsAsync();
            return;
        }

        knowledge.ActivePipelineVersionId = pipelineVersionId;
        await _fsql.Update<AiKnowledgeBase>().Set(a => a.ActivePipelineVersionId, pipelineVersionId)
            .Where(a => a.Id == knowledgeId).ExecuteAffrowsAsync();
    }
}
