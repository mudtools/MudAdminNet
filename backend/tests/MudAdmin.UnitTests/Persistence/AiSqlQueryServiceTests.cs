using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;

namespace MudAdmin.UnitTests.Persistence;

/// <summary>
/// 只读 SQL 查询服务（FR-D.2）：SQLite 真实库验证列/行/NULL/上限，
/// 以及不存在、停用、非只读、无凭证、不支持 provider 与 SSRF 公网门禁。
/// </summary>
public sealed class AiSqlQueryServiceTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin-aisql-{Guid.NewGuid():N}.db");

    [Fact]
    public async Task 正常查询返回列名行值并将NULL转空串()
    {
        using var db = CreateDatabase();
        await db.Ado.ExecuteNonQueryAsync(
            "CREATE TABLE ai_probe(id INTEGER PRIMARY KEY, name TEXT, note TEXT)");
        await db.Ado.ExecuteNonQueryAsync("INSERT INTO ai_probe(name, note) VALUES('甲', NULL)");
        await db.Ado.ExecuteNonQueryAsync("INSERT INTO ai_probe(name, note) VALUES('乙', '备注')");
        var service = CreateService(SqliteEntity());

        var result = await service.QueryAsync(7, "SELECT id, name, note FROM ai_probe ORDER BY id");

        Assert.Null(result.Error);
        Assert.Equal(["id", "name", "note"], result.Columns);
        Assert.Equal(2, result.RowCount);
        Assert.Equal(["1", "甲", ""], result.Rows[0]);
        Assert.Equal(["2", "乙", "备注"], result.Rows[1]);
    }

    [Fact]
    public async Task 结果行数达到上限即截断()
    {
        using var db = CreateDatabase();
        await db.Ado.ExecuteNonQueryAsync("CREATE TABLE ai_probe(id INTEGER PRIMARY KEY)");
        for (var i = 0; i < AiSqlQueryLimits.MaxRows + 100; i++)
        {
            await db.Ado.ExecuteNonQueryAsync($"INSERT INTO ai_probe(id) VALUES({i})");
        }

        var result = await CreateService(SqliteEntity()).QueryAsync(7, "SELECT id FROM ai_probe");

        Assert.Null(result.Error);
        Assert.Equal(AiSqlQueryLimits.MaxRows, result.RowCount);
    }

    [Fact]
    public async Task 非法SQL在读数据源之前就被拒绝()
    {
        var repository = new FakeRepository(SqliteEntity());
        var service = new AiSqlQueryService(repository, NullLogger<AiSqlQueryService>.Instance);

        var result = await service.QueryAsync(7, "DELETE FROM ai_probe");

        Assert.Equal("SQL 查询执行失败（详见服务端日志）", result.Error);
        Assert.Equal(0, repository.GetCount);
    }

    [Fact]
    public async Task 数据源不存在或已停用()
    {
        var missing = await CreateService(null).QueryAsync(7, "SELECT 1");
        Assert.Equal("数据源不存在或已停用", missing.Error);

        var disabled = await CreateService(SqliteEntity(enabled: false)).QueryAsync(7, "SELECT 1");
        Assert.Equal("数据源已停用", disabled.Error);
    }

    [Fact]
    public async Task 数据源未标记为只读时拒绝执行()
    {
        var result = await CreateService(SqliteEntity(readOnly: false)).QueryAsync(7, "SELECT 1");

        Assert.Equal("数据源未标记为只读，拒绝执行查询", result.Error);
    }

    [Fact]
    public async Task 未配置连接凭证时拒绝执行()
    {
        var dataSource = new SysAiDataSource
        {
            Id = 7,
            Name = "本地库",
            Provider = "sqlite",
            ConnectionSecret = null
        };

        var result = await CreateService(dataSource).QueryAsync(7, "SELECT 1");

        Assert.Equal("数据源未配置连接凭证", result.Error);
    }

    [Fact]
    public async Task 不支持的提供者收敛为统一错误信封()
    {
        var dataSource = new SysAiDataSource
        {
            Id = 7,
            Name = "异构库",
            Provider = "oracle",
            ConnectionSecret = "Server=db.example.com;Uid=u;Pwd=p"
        };

        var result = await CreateService(dataSource).QueryAsync(7, "SELECT 1");

        Assert.Equal("SQL 查询执行失败（详见服务端日志）", result.Error);
    }

    [Fact]
    public async Task 私网主机在建立连接前被SSRF门禁拒绝且不回显主机()
    {
        var dataSource = new SysAiDataSource
        {
            Id = 7,
            Name = "内网库",
            Provider = "mysql",
            ConnectionSecret = "Server=127.0.0.1;Uid=root;Pwd=x"
        };

        var result = await CreateService(dataSource).QueryAsync(7, "SELECT 1");

        Assert.Equal("SQL 查询执行失败（详见服务端日志）", result.Error);
        Assert.DoesNotContain("127.0.0.1", result.Error);
        Assert.DoesNotContain("root", result.Error);
    }

    public void Dispose()
    {
        try
        {
            if (File.Exists(_dbPath))
            {
                File.Delete(_dbPath);
            }
        }
        catch (IOException)
        {
            // 临时库清理失败不影响用例结论
        }
    }

    // 构造与辅助

    private IFreeSql CreateDatabase()
        => new FreeSqlBuilder().UseConnectionString(DataType.Sqlite, ConnectionString()).Build();

    private string ConnectionString() => $"Data Source={_dbPath}";

    private SysAiDataSource SqliteEntity(bool readOnly = true, bool enabled = true)
        => new()
        {
            Id = 7,
            Name = "本地库",
            Provider = "sqlite",
            ConnectionSecret = ConnectionString(),
            ReadOnly = readOnly,
            Enabled = enabled
        };

    private static AiSqlQueryService CreateService(SysAiDataSource? dataSource)
        => new(new FakeRepository(dataSource), NullLogger<AiSqlQueryService>.Instance);

    private sealed class FakeRepository(SysAiDataSource? dataSource) : IAiDataSourceRepository
    {
        public int GetCount { get; private set; }

        public Task<SysAiDataSource?> GetAsync(long id, CancellationToken ct = default)
        {
            GetCount++;
            return Task.FromResult(dataSource);
        }
    }
}
