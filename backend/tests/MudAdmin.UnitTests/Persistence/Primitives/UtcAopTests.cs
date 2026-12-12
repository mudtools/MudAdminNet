using FreeSql;
using FreeSql.DataAnnotations;

using Microsoft.Extensions.Time.Testing;

using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Attributes;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Persistence.Primitives;

/// <summary>
/// 持久化 UTC 基准 AOP 回归（docs/需求说明-01-系统基础设施.md）：
/// 写入归一 UTC、读取标记 Kind=Utc（实体与 DTO 投影一致）；[CalendarDate] 日历字段两向不换算。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class UtcAopTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin-utc-{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    [Table(Name = "utc_probe")]
    private sealed class Probe
    {
        [Column(IsPrimary = true)]
        public long Id { get; set; }

        public DateTime OccursAt { get; set; }

        [CalendarDate]
        public DateTime Day { get; set; }
    }

    /// <summary>读模型投影（页面展示主路径），验证 AOP 在 DTO 映射时同样生效</summary>
    private sealed class ProbeDto
    {
        public DateTime OccursAt { get; set; }

        [CalendarDate]
        public DateTime Day { get; set; }
    }

    public UtcAopTests()
    {
        SnowflakeId.Initialize();
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(true)
            .UseNoneCommandParameter(true)
            .Build();

        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 11, 19, 2, 0, 0, TimeSpan.Zero));
        AuditAop.Register(_fsql, timeProvider);
        UtcAop.Register(_fsql);
        _fsql.CodeFirst.SyncStructure<Probe>();
    }

    [Fact]
    public async Task 未指定Kind的时刻写入后读出应为Utc()
    {
        var probe = new Probe
        {
            OccursAt = new DateTime(2026, 11, 19, 10, 0, 0, DateTimeKind.Unspecified),
            Day = new DateTime(2026, 11, 19, 0, 0, 0, DateTimeKind.Unspecified)
        };
        await _fsql.Insert(probe).ExecuteAffrowsAsync();

        var loaded = await _fsql.Select<Probe>().Where(a => a.Id == probe.Id).FirstAsync();

        Assert.NotNull(loaded);
        Assert.Equal(DateTimeKind.Utc, loaded!.OccursAt.Kind);
        Assert.Equal(new DateTime(2026, 11, 19, 10, 0, 0), loaded.OccursAt);
    }

    [Fact]
    public async Task 日历日期字段读写均保持浮空()
    {
        var probe = new Probe
        {
            OccursAt = new DateTime(2026, 11, 19, 10, 0, 0, DateTimeKind.Unspecified),
            Day = new DateTime(2026, 11, 19, 0, 0, 0, DateTimeKind.Unspecified)
        };
        await _fsql.Insert(probe).ExecuteAffrowsAsync();

        var loaded = await _fsql.Select<Probe>().Where(a => a.Id == probe.Id).FirstAsync();

        Assert.NotNull(loaded);
        Assert.Equal(DateTimeKind.Unspecified, loaded!.Day.Kind);
        Assert.Equal(new DateTime(2026, 11, 19, 0, 0, 0), loaded.Day);
    }

    [Fact]
    public async Task Dto投影读出应同样标记Utc()
    {
        var probe = new Probe
        {
            OccursAt = new DateTime(2026, 11, 19, 10, 0, 0, DateTimeKind.Unspecified),
            Day = new DateTime(2026, 11, 19, 0, 0, 0, DateTimeKind.Unspecified)
        };
        await _fsql.Insert(probe).ExecuteAffrowsAsync();

        var dto = await _fsql.Select<Probe>()
            .Where(a => a.Id == probe.Id)
            .ToListAsync<ProbeDto>();

        var item = Assert.Single(dto);
        Assert.Equal(DateTimeKind.Utc, item.OccursAt.Kind);
        Assert.Equal(DateTimeKind.Unspecified, item.Day.Kind);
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
