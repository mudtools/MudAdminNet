using MudAdmin.Install;
using MudAdmin.Seeding;

namespace MudAdmin.UnitTests.Install;

public sealed class InstallStateSafetyTests
{
    [Fact]
    public void 首次校验失败的安装重试不得绕过冲突保护()
    {
        var database = Database();
        var state = FailedState(database);

        state.Steps[0].Status = InstallStepStatuses.Failed;
        Assert.False(InstallService.CanResumeInterruptedInstall(state, database));

        state.Steps[0].Status = InstallStepStatuses.Success;
        Assert.True(InstallService.CanResumeInterruptedInstall(state, database));

        state.LastConfig!.DatabaseName = "another";
        Assert.False(InstallService.CanResumeInterruptedInstall(state, database));
    }

    [Fact]
    public void 进程中断后同目标且已通过校验的安装应允许续跑()
    {
        var database = Database();
        var state = FailedState(database);
        state.Status = InstallStatuses.Installing;

        Assert.True(InstallService.CanResumeInterruptedInstall(state, database));

        state.Steps[0].Status = InstallStepStatuses.Running;
        Assert.False(InstallService.CanResumeInterruptedInstall(state, database));
    }

    [Fact]
    public void 已完成安装或未通过校验的状态不得续跑已有表()
    {
        var database = Database();
        var state = FailedState(database);
        state.Status = InstallStatuses.Installed;
        Assert.False(InstallService.CanResumeInterruptedInstall(state, database));

        state.Status = InstallStatuses.Failed;
        state.Steps.Clear();
        Assert.False(InstallService.CanResumeInterruptedInstall(state, database));
    }

    [Fact]
    public void 演示种子尚未开始时允许在原库关闭演示开关()
    {
        var database = Database();
        var state = FailedState(database);
        state.DemoData = true;

        Assert.True(InstallService.CanDisableDemoData(state, database));

        state.DemoData = false;
        state.Steps.Add(new InstallStepState
        {
            Key = InstallSteps.Seed,
            Status = InstallStepStatuses.Success
        });
        Assert.True(InstallService.CanDisableDemoData(state, database));
    }

    [Theory]
    [InlineData(InstallStepStatuses.Running)]
    [InlineData(InstallStepStatuses.Failed)]
    [InlineData(InstallStepStatuses.Success)]
    public void 演示种子已开始后不得在原库关闭演示开关(string seedStatus)
    {
        var database = Database();
        var state = FailedState(database);
        state.DemoData = true;
        state.DemoDataSeedStarted = true;
        state.Steps =
        [
            new InstallStepState
            {
                Key = InstallSteps.Validate,
                Status = InstallStepStatuses.Success
            }
        ];

        Assert.False(InstallService.CanDisableDemoData(state, database));

        state.DemoDataSeedStarted = false;
        state.Steps.Add(new InstallStepState
        {
            Key = InstallSteps.Seed,
            Status = seedStatus
        });
        Assert.False(InstallService.CanDisableDemoData(state, database));
    }

    [Fact]
    public void 切换数据库目标时允许关闭演示开关()
    {
        var database = Database();
        var state = FailedState(database);
        state.DemoData = true;
        state.DemoDataSeedStarted = true;
        state.LastConfig!.DatabaseName = "another";

        Assert.True(InstallService.CanDisableDemoData(state, database));
    }

    [Theory]
    [InlineData("postgresql", "SELECT 1 FROM \"sys_user\" LIMIT 1")]
    [InlineData("mysql", "SELECT 1 FROM `sys_user` LIMIT 1")]
    [InlineData("sqlserver", "SELECT TOP 1 1 FROM [sys_user]")]
    [InlineData("oracle", "SELECT 1 FROM \"sys_user\" WHERE ROWNUM <= 1")]
    public void 空表探测应使用对应方言且有界查询(string provider, string expected)
        => Assert.Equal(expected, InstallService.BuildHasRowsSql(provider, "sys_user"));

    [Fact]
    public void 空表探测应转义表名()
    {
        Assert.Equal("SELECT 1 FROM `sys``user` LIMIT 1",
            InstallService.BuildHasRowsSql("mysql", "sys`user"));
        Assert.Equal("SELECT TOP 1 1 FROM [sys]]user]",
            InstallService.BuildHasRowsSql("sqlserver", "sys]user"));
    }

    [Fact]
    public void 数据库连接串口令包含分隔符时应完整解析()
    {
        var spec = InstallService.ParseDatabaseConnectionString(
            "Server=db.internal;Port=3307;Database=app;Uid=root;Password=\"p;w=d\";", "mysql");

        Assert.Equal("db.internal", spec.Host);
        Assert.Equal(3307, spec.Port);
        Assert.Equal("app", spec.Database);
        Assert.Equal("p;w=d", spec.Password);
    }

    [Fact]
    public void 缓存连接串应使用运行期同一解析器并强制独立库号()
    {
        var spec = InstallService.ParseRedisConfiguration(
            "cache.internal:6380,password=p=a,defaultDatabase=9", database: 4);

        Assert.Equal("cache.internal", spec.Host);
        Assert.Equal(6380, spec.Port);
        Assert.Equal("p=a", spec.Password);
        Assert.Equal(4, spec.Database);
    }

    [Fact]
    public void 缓存连接串口令含逗号时应明确拒绝而不是静默截断()
    {
        Assert.Throws<ArgumentException>(() => InstallService.ParseRedisConfiguration(
            "cache.internal:6380,password=\"p,a=s\",defaultDatabase=9", database: 4));
    }

    [Fact]
    public void 已安装状态必须记录当前数据库目标()
    {
        var database = Database();
        var state = FailedState(database);
        state.Status = InstallStatuses.Installed;

        Assert.True(InstallService.InstalledTargetMatches(state, database));

        state.LastConfig = null;
        Assert.False(InstallService.InstalledTargetMatches(state, database));

        state = FailedState(database);
        state.LastConfig!.DatabaseName = "another.db";
        Assert.False(InstallService.InstalledTargetMatches(state, database));
    }

    private static InstallService.DbSpec Database() => new(
        "sqlite", string.Empty, 0, "audit.db", string.Empty, string.Empty, false);

    private static InstallState FailedState(InstallService.DbSpec database) => new()
    {
        Status = InstallStatuses.Failed,
        LastConfig = new InstallConnectionState
        {
            DatabaseProvider = database.Provider,
            DatabaseHost = database.Host,
            DatabasePort = database.Port,
            DatabaseName = database.Database,
            DatabaseUserName = database.UserName
        },
        Steps =
        [
            new InstallStepState
            {
                Key = InstallSteps.Validate,
                Status = InstallStepStatuses.Success
            }
        ]
    };
}
