using FreeSql;

using MudAdmin.Infrastructure.Abstractions.Persistence.ResourceAuthorization;
using MudAdmin.Modules.AiKnowledge.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Tests.Testing;

/// <summary>阶段单测用最小 SQLite 库：只同步可见性查询涉及的映射表。</summary>
internal sealed class TestSqliteDatabase : IDisposable
{
    private readonly string _path;

    public IFreeSql Fsql { get; }

    public TestSqliteDatabase(string prefix)
    {
        _path = Path.Combine(Path.GetTempPath(), $"mudadmin_{prefix}_{Guid.NewGuid():N}.db");
        Fsql = new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, $"Data Source={_path}")
            .UseAutoSyncStructure(false).Build();
        new AiKnowledgeEntityMappings().Apply(Fsql);
        Fsql.CodeFirst.SyncStructure<AiKnowledgeRow>();
        Fsql.CodeFirst.SyncStructure<ResourceGrant>();
    }

    public void Dispose()
    {
        Fsql.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_path);
        }
        catch (IOException)
        {
        }
    }
}
