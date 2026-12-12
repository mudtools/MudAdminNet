using FreeSql;
using FreeSql.DataAnnotations;

using MudAdmin.Persistence.FreeSql.Persistence;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Persistence.Primitives;

/// <summary>
/// 审计 AOP 雪花主键回填专项（docs/需求说明-01-系统基础设施.md）：
/// Insert/InsertOrUpdate 主键 0 自动回填、预设主键保留不覆盖。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class AuditAopPrimaryKeyTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin-pk-{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    [Table(Name = "pk_probe")]
    private sealed class Probe
    {
        [Column(IsPrimary = true)]
        public long Id { get; set; }

        public string Name { get; set; } = string.Empty;
    }

    public AuditAopPrimaryKeyTests()
    {
        SnowflakeId.Initialize();
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(true)
            .UseNoneCommandParameter(true)
            .Build();

        AuditAop.Register(_fsql, TimeProvider.System);
        _fsql.CodeFirst.SyncStructure<Probe>();
    }

    [Fact]
    public async Task Insert主键为0应回填互不相同的雪花ID()
    {
        var probes = new[] { new Probe { Name = "甲" }, new Probe { Name = "乙" } };
        await _fsql.Insert(probes).ExecuteAffrowsAsync();

        Assert.All(probes, p => Assert.True(p.Id > 0));
        Assert.NotEqual(probes[0].Id, probes[1].Id);

        var loaded = await _fsql.Select<Probe>().Where(a => a.Id == probes[0].Id).FirstAsync();
        Assert.NotNull(loaded);
        Assert.Equal("甲", loaded!.Name);
    }

    [Fact]
    public async Task Insert预设主键应保留不覆盖()
    {
        var probe = new Probe { Id = 12345, Name = "预设" };
        await _fsql.Insert(probe).ExecuteAffrowsAsync();

        Assert.Equal(12345, probe.Id);
        var loaded = await _fsql.Select<Probe>().Where(a => a.Id == 12345).FirstAsync();
        Assert.NotNull(loaded);
    }

    [Fact]
    public async Task InsertOrUpdate主键为0应回填雪花ID()
    {
        var probe = new Probe { Name = "新增或更新" };
        await _fsql.InsertOrUpdate<Probe>().SetSource(probe).ExecuteAffrowsAsync();

        Assert.True(probe.Id > 0);
        var loaded = await _fsql.Select<Probe>().Where(a => a.Id == probe.Id).FirstAsync();
        Assert.NotNull(loaded);
        Assert.Equal("新增或更新", loaded!.Name);
    }

    public void Dispose()
    {
        _fsql.Dispose();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }
}